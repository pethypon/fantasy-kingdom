using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;

/// <summary>
/// A persistent observed-board AI per faction. Preparation never commits an action;
/// the shared main-thread driver commits ready commands in its alternating order.
/// </summary>
public partial class AICommander
{
    IEnumerator simultaneousDecision, simultaneousRoundSetup;
    bool simultaneousRoundReady;
    AIAction simultaneousPending;
    int simultaneousRound = -1;
    long simultaneousPreparedRevision, simultaneousKnownCompletedAttacks;
    double simultaneousNextDecision, simultaneousNextTactical, simultaneousNextStrategy, simultaneousNextEconomy;
    double simultaneousObservedAt, simultaneousLastSuccess = double.NegativeInfinity, simultaneousDecisionCpu;
    bool simultaneousEconomyDue;
    double simultaneousNextHistoryMaintenance;
    readonly List<AIAction> simultaneousActions = new List<AIAction>(64);
    readonly List<AIAction> simultaneousTop = new List<AIAction>(8);
    readonly Dictionary<AIAction,float> simultaneousLookahead = new Dictionary<AIAction,float>();
    readonly HashSet<string> simultaneousFailures = new HashSet<string>();
    AISearchEngine simultaneousSearch;
    public long SimultaneousSuccessfulActions { get; private set; }
    public long SimultaneousRejectedActions { get; private set; }
    public double SimultaneousMaximumSliceMilliseconds { get; private set; }
    public double SimultaneousTotalMilliseconds { get; private set; }
    public double SimultaneousLastSuccessTime => simultaneousLastSuccess;
    public bool HasPendingSimultaneousAction => simultaneousPending != null;

    public void PrepareSimultaneous(double now)
    {
        var mode = _turnGen?.Simultaneous;
        if (mode?.Enabled != true || mode.Paused || _turnGen.IsGameOver) return;
        long completedAttacks = _actionExecutor.CompletedNormalAttacks;
        if (completedAttacks > simultaneousKnownCompletedAttacks) simultaneousLastProgress = now;
        simultaneousKnownCompletedAttacks = completedAttacks;
        long began = Stopwatch.GetTimestamp();
        try
        {
            // v0.6 owns one persistent planner for the battle, independent of Context.Turn.
            bool realtime=mode.Settings.combatVersion>=6;
            if (simultaneousRound<0 || !realtime && simultaneousRound != _turnGen.Context.Turn)
            {
                StopSimultaneous(); simultaneousRound = _turnGen.Context.Turn;
                simultaneousRoundSetup = BeginSimultaneousRoundSteps(now);
            }
            if (simultaneousRoundSetup != null)
            {
                bool setupRunning;
                AITurnBudget.Begin(100);
                try { setupRunning=simultaneousRoundSetup.MoveNext(); } finally { AITurnBudget.Pause(); }
                if (!setupRunning)
                { (simultaneousRoundSetup as IDisposable)?.Dispose(); simultaneousRoundSetup = null; simultaneousRoundReady = true; }
                return;
            }
            if(realtime && now>=simultaneousNextHistoryMaintenance)
            {
                simultaneousNextHistoryMaintenance=now+5;
                CleanupDeadUnitHistory();
            }
            if (simultaneousPending != null || now < simultaneousNextDecision) return;
            // Scoring holds observed actor references across yields. A committed board
            // change invalidates that work before it can read a moved, now-hidden actor.
            if (simultaneousDecision != null && simultaneousPreparedRevision != mode.ActionRevision)
            {
                (simultaneousDecision as IDisposable)?.Dispose(); simultaneousDecision = null;
            }
            if (simultaneousDecision == null)
            {
                simultaneousObservedAt = now;
                simultaneousPreparedRevision = mode.ActionRevision;
                simultaneousDecisionCpu = 0;
                simultaneousDecision = PrepareSimultaneousDecision(now);
            }
            // Global search helpers use a static CPU guard. Rebind it for this synchronous
            // slice, never leaving another faction's paused clock as this faction's budget.
            AITurnBudget.Begin(Math.Max(10, 100 - simultaneousDecisionCpu));
            bool running;
            try { running = simultaneousDecision.MoveNext(); }
            finally { AITurnBudget.Pause(); }
            if (!running || simultaneousDecisionCpu >= 100)
            {
                (simultaneousDecision as IDisposable)?.Dispose();
                simultaneousDecision = null;
                simultaneousNextDecision = now + mode.Settings.aiDecisionTickSeconds;
            }
        }
        catch (Exception error)
        {
            UnityEngine.Debug.LogException(error);
            (simultaneousDecision as IDisposable)?.Dispose();
            simultaneousDecision = null; simultaneousPending = null;
            if (simultaneousRoundSetup != null)
            { (simultaneousRoundSetup as IDisposable)?.Dispose(); simultaneousRoundSetup=null; simultaneousRound=-1; simultaneousRoundReady=false; }
            simultaneousNextDecision = now + Math.Max(.5,mode.Settings.aiDecisionTickSeconds);
        }
        finally
        {
            double elapsed = (Stopwatch.GetTimestamp()-began)*1000d/Stopwatch.Frequency;
            simultaneousDecisionCpu += elapsed;
            SimultaneousTotalMilliseconds += elapsed;
            SimultaneousMaximumSliceMilliseconds = Math.Max(SimultaneousMaximumSliceMilliseconds,elapsed);
        }
    }

    IEnumerator BeginSimultaneousRoundSteps(double now)
    {
        simultaneousRound = _turnGen.Context.Turn;
        _turnCount = simultaneousRound;
        _actedUnits.Clear(); turnMovementHistory.Clear(); _triedStrategies.Clear();
        _fallbackStrategyPending = false;
        _buildSystem = _turnGen.Systems.BuildSystem;
        _summonSystem = _turnGen.Systems.SummonSystem;
        _actionExecutor.BuildSystem = _buildSystem; _actionExecutor.SummonSystem = _summonSystem;
        yield return null;
        using (AIPerformanceCounters.Measure(AIPerformanceStage.SimultaneousSetupBoard))
        {
        _board = new AIBoardState(_moveGen,_attackPoint,_apSystem,_unitSet,_crystalSystem,_visionGen,
            _buildSystem,_summonSystem,_factionState,_subCrystalSystem,_turnCount,_sharedMemory,_actorTeam);
        _board.DungeonSystem = _turnGen.Systems.DungeonSystem;
        _board.MapCreate = _mapCreate; _board.TerritorySystem = _turnGen.Systems.TerritorySystem;
        _board.ReconThreatLevel = _threatLevel.Level; _board.SpecialSystems = _turnGen.Systems; _board.Governor = _governor;
        }
        yield return null;
        _governor.BreadReserveTurns = GameAuthoringRules.Active?.aiBreadReserveTurns ?? _threatLevel.BreadReserveTurns;
        using (AIPerformanceCounters.Measure(AIPerformanceStage.SimultaneousSetupGovernor)) _governor.Evaluate(_board);
        yield return null;
        using (AIPerformanceCounters.Measure(AIPerformanceStage.SimultaneousSetupStrategy))
        {
        _personality.UpdateBossReference(_board.AliveEnemyUnits);
        _rng.SetTurnSeed(_turnCount);
        var decision = _strategyPlanner.DecideStrategy(_board,_personality,_threatLevel,_turnCount);
        _currentStrategy = decision.Strategy; CurrentStrategyReason = decision.Reason ?? ""; _apBudget = decision.Budget;
        _triedStrategies.Add(_currentStrategy);
        }
        yield return null;
        using (AIPerformanceCounters.Measure(AIPerformanceStage.SimultaneousSetupLearning))
        if (CanLearn && !_hierarchicalMode && AIConfig.IsMLEnabled)
        {
            _mlIntegration.ObservePlayerFormation(_board.AlivePlayerUnits,_board.EnemyCrystalPos,_turnCount);
            _mlIntegration.OnTurnStart(_currentStrategy,_threatLevel.Level,_board,_turnCount);
        }
        yield return null;
        using (AIPerformanceCounters.Measure(AIPerformanceStage.SimultaneousSetupReflection))
        { BeginReflectionTurn(); _evolution.BeginTurn(_board); }
        yield return null;
        using (AIPerformanceCounters.Measure(AIPerformanceStage.SimultaneousSetupOperations))
        { if (CanLearn) _playerModel?.Observe(_board); BeginOperationTurn(); }
        yield return null;
        using (AIPerformanceCounters.Measure(AIPerformanceStage.SimultaneousSetupSearch))
        {
        simultaneousSearch = new AISearchEngine(_threatLevel.SearchDepth,_threatLevel.SearchCandidateLimit,_rng);
        simultaneousSearch.SetSimulationReferences(_moveGen,_unitSet,_crystalSystem,_apSystem);
        simultaneousSearch.ResponseModel = _playerModel?.CreateResponseModel(_threatLevel.Level,
            CanLearn && AIConfig.IsMLEnabled ? _mlIntegration.Profiler.Profile : null);
        simultaneousNextDecision = simultaneousNextTactical = simultaneousNextStrategy = simultaneousNextEconomy = now;
        MaintainRuntimeHistory(++runtimeOwnTurns);
        }
    }

    IEnumerator PrepareSimultaneousDecision(double now)
    {
        var mode = _turnGen.Simultaneous;
        _board.Refresh(); boardReadyAfterAction = false;
        yield return null;
        _board.RemainingPlannedActionSlots = Math.Max(1,(int)((mode.Settings.combatVersion>=6
            ? SimBoardState.SimultaneousHorizonSeconds : mode.Settings.roundSeconds) / mode.Settings.aiActionIntervalSeconds));
        if (_board.EnemyAP <= 0 && !AIActionGenerator.HasFreeBattleAction(_board)) yield break;
        using (AIPerformanceCounters.Measure(AIPerformanceStage.SimultaneousDecisionGovernor)) _governor.Evaluate(_board);
        yield return null;
        simultaneousEconomyDue = now >= simultaneousNextEconomy;
        if (simultaneousEconomyDue) simultaneousNextEconomy = now + mode.Settings.aiEconomyTickSeconds;
        if (now >= simultaneousNextStrategy)
        {
            using (AIPerformanceCounters.Measure(AIPerformanceStage.SimultaneousDecisionStrategy))
            {
            if (!mode.Settings.nonCombatRecovery) ApplyIterationStrategy(_strategyPlanner.DecideStrategy(_board,_personality,_threatLevel,_turnCount));
            _evolution.UpdateObjective(_board);
            if (CanLearn) _playerModel?.Observe(_board);
            simultaneousNextStrategy = now + mode.Settings.aiStrategicTickSeconds;
            }
            yield return null;
        }
        if (now >= simultaneousNextTactical)
        {
            using (AIPerformanceCounters.Measure(AIPerformanceStage.SimultaneousDecisionTactical))
            {
            if (_threatLevel.UseRoleAssignment) _roleAssigner.AssignRoles(_board,_currentStrategy,_personality);
            RefreshOperationPlanning();
            UpdateSimultaneousTacticalStrategy(now);
            simultaneousNextTactical = now + mode.Settings.aiTacticalTickSeconds;
            }
        }
        yield return null;
        var evaluation=AIActionEvaluator.EvaluateAllSteps(simultaneousActions,_personality,_board,_learning,_currentStrategy);
        try
        {
            long sliceBegan=Stopwatch.GetTimestamp();
            while(evaluation.MoveNext())
            {
                if((Stopwatch.GetTimestamp()-sliceBegan)*1000d/Stopwatch.Frequency < mode.Settings.aiFrameBudgetMs) continue;
                yield return null; sliceBegan=Stopwatch.GetTimestamp();
            }
        }
        finally { (evaluation as IDisposable)?.Dispose(); }
        AIOrientation.AppendCandidates(_board,simultaneousActions);
        for(int i=simultaneousActions.Count-1;i>=0;i--)
        {
            var action = simultaneousActions[i];
            if ((!simultaneousEconomyDue && Economic(action)) || action.Unit != null && !mode.CanAct(action.Unit,out _)
                || action.ActionType == AIActionType.Attack && action.Unit != null && mode.AttackCooldownRemaining(action.Unit)>1e-8
                || action.Unit!=null && IsRealtimeMove(action) && mode.MoveCooldownRemaining(action.Unit)>1e-8
                || action.Unit!=null && action.ActionType==AIActionType.Attack && mode.PostMoveAttackDelayRemaining(action.Unit)>1e-8
                || action.APCost > _board.EnemyAP) simultaneousActions.RemoveAt(i);
        }
        yield return null;
        var cognition = PrepareCognitionSteps(simultaneousActions);
        try { while(cognition.MoveNext()) yield return null; }
        finally { (cognition as IDisposable)?.Dispose(); }
        _governor.Filter(simultaneousActions,_board);
        if (!reflectionUnavailable) reflection?.ApplyAdaptivePriorities(simultaneousActions,_board);
        _evolution.Score(simultaneousActions,_board,_playerModel);
        ApplyCognitiveSelectionHint(simultaneousActions);
        var advanced = _advanced.ScoreSteps(simultaneousActions,_board);
        try { while(advanced.MoveNext()) yield return null; }
        finally { (advanced as IDisposable)?.Dispose(); }
        foreach(var action in simultaneousActions)
        {
            action.Score += _threatLevel.GetThreatBonus(action,_board);
            if (_threatLevel.UseRoleAssignment && action.Unit != null) action.Score += _roleAssigner.GetRoleBonus(action.Unit,action,_board);
        }
        if (CanLearn && !_hierarchicalMode && AIConfig.IsMLEnabled) _mlIntegration.EvaluateActions(simultaneousActions,_board);
        yield return null;
        simultaneousActions.Sort(AIAction.ComparePriorityThenScore);
        simultaneousTop.Clear(); simultaneousLookahead.Clear();
        foreach(var action in simultaneousActions)
        {
            if(simultaneousTop.Count >= _threatLevel.SearchCandidateLimit) break;
            if(action.ActionType != AIActionType.Wait && action.ActionType != AIActionType.Rotate) simultaneousTop.Add(action);
        }
        if (_threatLevel.UseSearchEngine && simultaneousTop.Count > 0 && IsCriticalPosition(simultaneousTop,_board))
        {
            var search = simultaneousSearch.EvaluateWithLookaheadSteps(simultaneousTop,_board,simultaneousLookahead,
                Math.Clamp(mode.Settings.aiFrameBudgetMs,1,5));
            try { while(search.MoveNext()) yield return null; }
            finally { (search as IDisposable)?.Dispose(); }
            foreach(var score in simultaneousLookahead) score.Key.Score += score.Value;
            CompleteCognitiveLookahead(simultaneousSearch,simultaneousLookahead,simultaneousActions);
            LastSearchMaxSliceMs = simultaneousSearch.LastMaxSliceMs;
        }
        using (AIPerformanceCounters.Measure(AIPerformanceStage.SimultaneousDecisionSafety))
        {
        ApplySimultaneousTacticalSafety(simultaneousActions);
        ApplyAntiOscillationPenalty(simultaneousActions);
        ApplySimultaneousCombinedReservation(simultaneousActions);
        }
        simultaneousFailures.Clear();
        using (AIPerformanceCounters.Measure(AIPerformanceStage.SimultaneousDecisionSelection))
            simultaneousPending = SelectBestAction(simultaneousActions,simultaneousFailures);
    }

    static bool Economic(AIAction action) => action.ActionType == AIActionType.Build || action.ActionType == AIActionType.Upgrade
        || action.ActionType == AIActionType.Summon || action.ActionType == AIActionType.SubCrystal;
    static bool IsRealtimeMove(AIAction action)=>action.ActionType==AIActionType.Move || action.ActionType==AIActionType.Retreat
        || action.ActionType==AIActionType.Support || action.ActionType==AIActionType.Surround || action.ActionType==AIActionType.DefenseRepos;

    /// <summary>Called only by the common driver after both factions prepared their commands.</summary>
    public bool CommitSimultaneous(double now)
    {
        var mode = _turnGen?.Simultaneous;
        if (mode?.Enabled != true || mode.Paused || _turnGen.IsGameOver || simultaneousPending == null) return false;
        if (mode.Settings.combatVersion<6 && simultaneousRound != _turnGen.Context.Turn) { simultaneousPending=null; return false; }
        if (now - simultaneousObservedAt < mode.Settings.aiReactionDelaySeconds
            || now - simultaneousLastSuccess < mode.Settings.aiActionIntervalSeconds) return false;
        var action = simultaneousPending; simultaneousPending = null;
        if (action.ActionType == AIActionType.Wait) return false;
        long began = Stopwatch.GetTimestamp();
        try
        {
            // The executor refreshes logical vision/occupancy and revalidates every cost,
            // target and mask inside the shared transaction before touching resources.
            using (AIPerformanceCounters.Measure(AIPerformanceStage.SimultaneousCommitVision)) _visionGen.VisionPoint(_mapCreate,_moveGen,_crystalSystem);
            using (AIPerformanceCounters.Measure(AIPerformanceStage.SimultaneousCommitBoard)) _board.Refresh();
            bool hiddenTarget=action.TargetUnit != null && action.TargetUnit.team != _actorTeam
                && !_visionGen.IsActorVisibleTo(_actorTeam,action.TargetUnit);
            // A previously locked shot may execute by its formal rules, but hidden
            // target state must never enter observed learning features.
            bool success;
            using (AIPerformanceCounters.Measure(AIPerformanceStage.SimultaneousCommitAction))
                success = hiddenTarget ? _actionExecutor.Execute(action,_board) : ExecuteReflectedAction(action);
            _governor.Telemetry(action,success);
            if (!success) { SimultaneousRejectedActions++; return false; }
            simultaneousLastSuccess = now; SimultaneousSuccessfulActions++;
            if (action.ActionType == AIActionType.Attack && !mode.CombatV03
                || action.ActionType == AIActionType.SkillUse && action.TargetUnit?.team != _actorTeam) simultaneousLastProgress=now;
            _totalStats.Record(action.ActionType); _totalKills = _actionExecutor.TotalKills;
            using (AIPerformanceCounters.Measure(AIPerformanceStage.SimultaneousCommitLearning))
            {
            if(!hiddenTarget) { RecordCampaignAction(action); _evolution.Record(action); _advanced.Plans.RecordSuccess(action); }
            if(!hiddenTarget && CanLearn && !_hierarchicalMode && AIConfig.IsMLEnabled) _mlIntegration.RecordAction(action,_board,true,_turnCount);
            }
            if(action.Unit != null)
            {
                if(mode.Settings.combatVersion<6) _actedUnits.Add(action.Unit);
                if(action.ActionType == AIActionType.Move || action.ActionType == AIActionType.Retreat
                    || action.ActionType == AIActionType.Support || action.ActionType == AIActionType.Surround || action.ActionType == AIActionType.DefenseRepos)
                    AIRuntimeMaintenance.RecordPosition(_unitPositionHistory,action.Unit,AIBoardState.ToCell(action.TargetPos));
            }
            return true;
        }
        finally
        {
            double elapsed = (Stopwatch.GetTimestamp()-began)*1000d/Stopwatch.Frequency;
            SimultaneousTotalMilliseconds += elapsed;
            SimultaneousMaximumSliceMilliseconds = Math.Max(SimultaneousMaximumSliceMilliseconds,elapsed);
            simultaneousNextDecision = now + mode.Settings.aiDecisionTickSeconds;
        }
    }

    /// <summary>Discard old-round candidates and flush learning once; saved strategic memory stays owned.</summary>
    public void StopSimultaneous(bool endRound = true)
    {
        var setup = simultaneousRoundSetup; simultaneousRoundSetup=null; (setup as IDisposable)?.Dispose();
        var pending = simultaneousDecision; simultaneousDecision=null; simultaneousPending=null;
        (pending as IDisposable)?.Dispose();
        simultaneousActions.Clear(); simultaneousTop.Clear(); simultaneousLookahead.Clear();
        if (simultaneousRound >= 0 && simultaneousRoundReady && endRound) { EndReflectionTurn(); EndExplorationTurn(); }
        simultaneousRound = -1; simultaneousRoundReady = false;
    }
}
