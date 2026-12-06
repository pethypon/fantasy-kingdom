using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>One main-thread transaction owner. Player input state is independent of AI and the round clock.</summary>
public sealed partial class SimultaneousRuntime : IDisposable
{
    [Serializable] public sealed class Cooldown { public string actor; public double remaining; }
    [Serializable] public sealed class Snapshot
    {
        public string settingsJson;
        public double elapsed, roundElapsed, backlog;
        public int round, priority;
        public long revision;
        public SimultaneousResourceRules.Snapshot resources;
        public List<Cooldown> cooldowns = new List<Cooldown>();
        public List<Cooldown> summonAttackLocks = new List<Cooldown>();
        public List<Cooldown> attackCooldowns = new List<Cooldown>();
        public SimultaneousRecoveryRules.Snapshot recovery;
        public SimultaneousProductionLedger.Snapshot production;
        public RealtimeClock.Snapshot clock;
        public RealtimeDeadlineQueue.Snapshot deadlines;
        public RealtimeUnitTimingSnapshot unitTimings;
        public List<RealtimeAbilityDefinitionTiming> abilityDefinitions;
        public List<ActorTiming> actorTimings = new List<ActorTiming>();
        public List<AttackReservation> pendingAttacks = new List<AttackReservation>();
        public List<SkillReservation> pendingSkills = new List<SkillReservation>();
        public long commandHighWater;
        public RealtimeCommandJournal.Snapshot commandJournal;
        public double nextRewardAt = 150;
        public EconomySystem.RealtimeEconomySnapshot economy;
        public BuildSystem.RealtimeSnapshot construction;
        public SubCrystalSystem.RealtimeReturnSnapshot subCrystalReturns;
        public bool hasEconomy,hasConstruction,hasSubCrystalReturns,hasUnitTimings,hasAbilityDefinitions;
        public bool Valid(int expectedRound)
        {
            if (string.IsNullOrEmpty(settingsJson) || settingsJson.Length > 16384) return false;
            var rules = ScriptableObject.CreateInstance<SimultaneousSettings>();
            try
            {
                JsonUtility.FromJsonOverwrite(settingsJson,rules);
                if (!rules.enabled || !rules.Valid || round != expectedRound || !Finite(elapsed) || elapsed < 0 || !Finite(roundElapsed)
                    || roundElapsed < 0 || roundElapsed >= rules.roundSeconds || !Finite(backlog) || backlog < 0 || priority < 0 || priority > 1
                    || revision < 0 || resources == null || !resources.Valid || resources.fatigueFraction >= rules.fatigueRecoverySeconds || cooldowns == null || cooldowns.Count > 65536 || summonAttackLocks == null || summonAttackLocks.Count > 65536) return false;
                var ids = new HashSet<string>();
                foreach(var c in cooldowns) if(c == null || string.IsNullOrEmpty(c.actor) || c.actor.Length > 128 || !ids.Add(c.actor)
                    || !Finite(c.remaining) || c.remaining < 0 || c.remaining > rules.unitActionIntervalSeconds) return false;
                ids.Clear();
                foreach(var c in summonAttackLocks) if(c == null || string.IsNullOrEmpty(c.actor) || c.actor.Length > 128 || !ids.Add(c.actor) || !Finite(c.remaining) || c.remaining < 0 || c.remaining > rules.summonAttackLockSeconds) return false;
                ids.Clear();
                if(attackCooldowns != null && attackCooldowns.Count > 65536) return false;
                if(attackCooldowns != null) foreach(var c in attackCooldowns) if(c == null || string.IsNullOrEmpty(c.actor) || c.actor.Length > 128 || !ids.Add(c.actor) || !Finite(c.remaining) || c.remaining < 0 || c.remaining > (rules.combatVersion>=6?86400:rules.normalAttackCycleSeconds)) return false;
                if(recovery != null && !recovery.Valid) return false;
                foreach(var c in resources.fatigueClocks) if(c.remaining > rules.fatigueRecoverySeconds+1e-7) return false;
                if(recovery != null)
                {
                    if(recovery.soulRemaining > rules.passiveSoulIntervalSeconds+1e-7) return false;
                    foreach(var c in recovery.actors) if(c.hpRemaining > Math.Max(rules.hpQuietSeconds,rules.hpHealIntervalSeconds)+1e-7
                        || c.barrierRemaining > Math.Max(rules.barrierQuietSeconds,rules.barrierHealIntervalSeconds)+1e-7) return false;
                }
                if(production != null && !production.Valid || rules.fractionalProduction && production == null) return false;
                return rules.combatVersion<6 || ValidRealtime(this);
            }
            finally { UnityEngine.Object.DestroyImmediate(rules); }
        }
    }
    readonly TurnGenerator turn;
    readonly SimultaneousResourceRules resources = new SimultaneousResourceRules();
    readonly Func<Status,bool> windingUpQuery;
    public SimultaneousResourceRules Resources => resources;
    public SimultaneousRecoveryRules Recovery { get; } = new SimultaneousRecoveryRules();
    public SimultaneousProductionLedger Production { get; } = new SimultaneousProductionLedger();
    readonly Dictionary<string,double> ready = new Dictionary<string,double>();
    readonly Dictionary<string,double> summonAttackReady = new Dictionary<string,double>();
    readonly List<string> expired = new List<string>();
    IEnumerator third;
    readonly Queue<int> independentRounds = new Queue<int>();
    double roundElapsed, backlog, nextThird;
    bool initialized, boundary, rewardPaused, disposed;
    int priority, depth;
    Status committingActor;
    GameObject rewardPanel;
    Snapshot restored;
    public SimultaneousSettings Settings { get; }
    public EconomySystem Economy => turn?.Systems?.EconomySystem;
    public bool Enabled => Settings != null && Settings.enabled;
    public bool IsCommitting => depth > 0;
    public bool Started => initialized;
    public bool InBoundary => boundary;
    public bool RewardPaused => rewardPaused;
    public bool Paused => boundary || rewardPaused || turn.IsGameOver || Time.timeScale <= 0
        || GameMenuUI.Instance != null && GameMenuUI.Instance.IsOpen;
    public bool CanSave => !boundary && !rewardPaused && depth == 0 && third == null && (RealtimeV06 || attacks.Count == 0);
    public double Elapsed { get; private set; }
    public double RoundRemaining => Math.Max(0, Settings.roundSeconds-roundElapsed);
    public long BoardRevision { get; private set; }
    public long ActionRevision { get; private set; }
    public long SuccessfulActions { get; private set; }
    public double LastTickMilliseconds { get; private set; }
    public double MaximumTickMilliseconds { get; private set; }
    public SimultaneousRuntime(TurnGenerator owner, Snapshot saved = null, bool legacy = false)
    {
        turn = owner;
        windingUpQuery=IsWindingUp;
        if(owner?.Systems?.FactionState != null) owner.Systems.FactionState.Simultaneous = this;
        Settings = SimultaneousSettings.Active.Copy();
        if (legacy) Settings.enabled = false;
        if (saved != null)
        {
            // v15 snapshots lack combatVersion. Start from v0.2, never from the current new-match asset.
            Settings.ApplyV02();
            JsonUtility.FromJsonOverwrite(saved.settingsJson,Settings);
            restored = saved;
            Elapsed = saved.elapsed; roundElapsed = saved.roundElapsed; backlog = saved.backlog;
            priority = saved.priority; BoardRevision = ActionRevision = saved.revision;
            resources.Restore(saved.resources);
            Recovery.Restore(saved.recovery);
            Production.Restore(saved.production);
            foreach(var c in saved.cooldowns) ready[c.actor]=Elapsed+c.remaining;
            foreach(var c in saved.summonAttackLocks) summonAttackReady[c.actor]=Elapsed+c.remaining;
            if(saved.attackCooldowns != null) foreach(var c in saved.attackCooldowns) attackReady[c.actor]=Elapsed+c.remaining;
        }
    }
    public void Start()
    {
        if (!Enabled || initialized) return;
        if(RealtimeV06) { StartRealtime(); return; }
        if (restored == null)
        {
            turn.Context.Turn = 1;
            boundary = true;
            try { BeginRound(); } finally { boundary=false; }
        }
        else { turn.Context.Turn = restored.round; turn.Context.ResumeSavedPlayerTurn=false; }
        initialized=true;
        turn.ChangeState(new PlayerMove(turn));
        PrepareRewards();
        turn.Systems.TimerSystem?.StopTurn();
    }
    public bool CanAct(Status actor, out string reason)
    {
        reason = null;
        if (!Enabled) return true;
        if (Paused || !initialized) { reason="一時停止中です"; return false; }
        if (actor == null) return true; // Construction/recruitment are faction transactions, not unit actions.
        if (!actor.IsAlive) { reason="この駒は行動できません"; return false; }
        if(RealtimeV06 && realtimeClock.Backlog>0 && depth==0) { reason="処理を反映中です"; return false; }
        if(IsWindingUp(actor) && !resolvingAttack && !resolvingSkill) { reason="攻撃の予備動作中です"; return false; }
        if (depth > 0 && committingActor == actor) return true;
        if (ready.TryGetValue(actor.ReflectionLifeId,out double until) && until > Elapsed+1e-8)
        { reason=$"行動待機　{until-Elapsed:0.0}秒"; return false; }
        return true;
    }
    public bool TryCommit(Status actor, Func<bool> action, out string reason)
    {
        if (action == null) throw new ArgumentNullException(nameof(action));
        if(RealtimeV06 && depth==0) return TryCommitCommand(new RealtimeCommandIntent {
            commandId=++nextCommandId,owner=actor!=null?actor.team:Team.None,actorLifeId=actor!=null?actor.ReflectionLifeId:null,
            kind=RealtimeCommandKind.Action,issuedAtMilliseconds=realtimeClock.Now,expectedRevision=BoardRevision},action,out reason);
        if (!CanAct(actor,out reason)) return false;
        if (depth > 0) return action();
        bool success=false; depth++; committingActor=actor;
        try { success=action(); return success; }
        finally { depth--; committingActor=null; if(success) RecordAction(actor); }
    }
    public void RegisterSummonedActor(Status actor)
    { if(actor != null) { summonAttackReady[actor.ReflectionLifeId]=Elapsed+Settings.summonAttackLockSeconds; Recovery.RegisterActor(actor,Settings);
        if(RealtimeV06) SpecialSkillRuntime.TrackRealtimeActor(actor); } }
    public bool IsSummonAttackLocked(Status actor)
        => actor != null && summonAttackReady.TryGetValue(actor.ReflectionLifeId,out var at) && at > Elapsed;
    public void RecordAction(Status actor)
    {
        if(!Enabled || depth > 0) return;
        if(actor != null) ready[actor.ReflectionLifeId]=DeadlineAfter(Settings.unitActionIntervalSeconds);
        BoardRevision++; ActionRevision++; SuccessfulActions++;
        if(RealtimeV06) turn.Systems.BuildSystem?.NotifyRealtimeBoardChanged();
    }
    public void MarkBoardChanged()
    {
        BoardRevision++;ActionRevision++;
        if(RealtimeV06) {turn.Systems.BuildSystem?.NotifyRealtimeBoardChanged();SpecialSkillRuntime.InvalidateRealtimeSchedule();}
    }
    public void Tick(double delta, Action playerInput)
    {
        if(!Enabled || disposed || !initialized) return;
        if(RealtimeV06) { TickRealtime(delta,playerInput); return; }
        if(turn.IsGameOver) { CancelAllAttacks("終局"); StopAI(); return; }
        if(Paused) return;
        long began=System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            if(Finite(delta) && delta > 0) backlog += delta;
            // Catch up in bounded chronological slices. Never accept present input while a past deadline is pending.
            int slices=0;
            while(backlog > 1e-9 && slices++ < 128 && !Paused)
            {
                double step=Math.Min(backlog,Math.Max(0,Settings.roundSeconds-roundElapsed));
                step=Math.Min(step,Math.Min(.1,NextAttackDeadline()));
                step=Math.Min(step,resources.NextDeadline(Settings));
                step=Math.Min(step,Recovery.NextDeadline(Settings));
                bool split=EconomySystem.SplitProductionEnabled(this);
                if(split) step=Math.Min(step,Production.NextDeadline);
                if(step < 1e-9) step=Math.Min(backlog,1e-8);
                backlog-=step; Elapsed+=step; roundElapsed+=step;
                long resourceRevision=resources.Revision;
                resources.Tick(turn.Systems,Settings,step);
                long recoveryRevision=Recovery.Revision;
                long recoveryCombatRevision=Recovery.CombatRevision;
                Recovery.Tick(turn.Systems,Settings,step,windingUpQuery);
                long productionRevision=Production.Revision;
                if(split) turn.Systems.EconomySystem?.TickSplitProduction(step,Production);
                if(resources.Revision != resourceRevision || Recovery.Revision != recoveryRevision) BoardRevision++;
                if(Recovery.CombatRevision != recoveryCombatRevision) ActionRevision++;
                if(Production.Revision != productionRevision) BoardRevision++;
                ReconcileReservations();
                ResolveDueAttacks();
                if(turn.IsGameOver) { CancelAllAttacks("終局"); return; }
                if(roundElapsed+1e-8 >= Settings.roundSeconds && independentRounds.Count < 8) { AdvanceRound(); return; }
            }
            if(backlog > 1e-7) return;
            PumpIndependent();
            if(roundElapsed >= Settings.roundSeconds && independentRounds.Count < 8) { AdvanceRound(); return; }
            if(turn.DeveloperPlayerAIEnabled) turn.Systems.InputHintUI?.SetHints("自動操作　[F8] 手動へ　[中ドラッグ] カメラ");
            var enemy=turn.Systems.AICommander;
            enemy?.PrepareSimultaneous(Elapsed);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            var player=turn.DeveloperPlayerAIEnabled ? turn.PlayerAI?.EnsureCommander() : null;
            player?.PrepareSimultaneous(Elapsed);
#endif
            // Alternate which faction gets the first main-thread commit opportunity each frame.
            if(priority == 0)
            {
                if(!turn.DeveloperPlayerAIEnabled) playerInput?.Invoke();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                else player?.CommitSimultaneous(Elapsed);
#endif
                if(!Paused) enemy?.CommitSimultaneous(Elapsed);
            }
            else
            {
                enemy?.CommitSimultaneous(Elapsed);
                if(!Paused)
                {
                    if(!turn.DeveloperPlayerAIEnabled) playerInput?.Invoke();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                    else player?.CommitSimultaneous(Elapsed);
#endif
                }
            }
            priority=1-priority;

        }
        finally { LastTickMilliseconds=(System.Diagnostics.Stopwatch.GetTimestamp()-began)*1000.0/System.Diagnostics.Stopwatch.Frequency; MaximumTickMilliseconds=Math.Max(MaximumTickMilliseconds,LastTickMilliseconds); }
    }
    void PumpIndependent()
    {
        if(Paused || third == null || Elapsed < nextThird && independentRounds.Count < 8) return;
        nextThird=Elapsed+Math.Min(.1,Settings.unitActionIntervalSeconds);
        if(!third.MoveNext()) { (third as IDisposable)?.Dispose(); third=independentRounds.Count > 0 ? IndependentRound(independentRounds.Dequeue()) : null; }
    }
    void StopAI()
    {
        turn.Systems.AICommander?.StopSimultaneous();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        turn.PlayerAI?.Commander?.StopSimultaneous();
#endif
    }
    void AdvanceRound()
    {
        boundary=true;
        try
        {
            StopAI();
            turn.Context.ConsumeUICommand();
            Team first=turn.Context.Turn%2 == 1 ? Team.Player : Team.Enemy;
            EndOwner(first);
            if(turn.IsGameOver) return;
            EndOwner(first == Team.Player ? Team.Enemy : Team.Player);
            if(turn.IsGameOver) return;
            // The previous round's independent-faction iterator must finish before another boundary.
            // Normal cadence provides at most one step per interval, without stopping player input.
            if(third == null) { third=IndependentRound(turn.Context.Turn); if(!third.MoveNext()) { (third as IDisposable)?.Dispose(); third=null; } }
            else independentRounds.Enqueue(turn.Context.Turn);
            turn.Context.Turn++;
            roundElapsed=0;
            BeginRound();
            BoardRevision++; ActionRevision++;
            expired.Clear(); foreach(var pair in ready) if(pair.Value <= Elapsed) expired.Add(pair.Key);
            foreach(var id in expired) ready.Remove(id);
            expired.Clear(); foreach(var pair in summonAttackReady) if(pair.Value <= Elapsed) expired.Add(pair.Key);
            foreach(var id in expired) summonAttackReady.Remove(id);
            expired.Clear(); foreach(var pair in attackReady) if(pair.Value <= Elapsed) expired.Add(pair.Key);
            foreach(var id in expired) attackReady.Remove(id);
        }
        finally { boundary=false; }
        if(!turn.IsGameOver) PrepareRewards();
    }
    void EndOwner(Team team)
    {
        var s=turn.Systems;
        SpecialAbilitySystem.OnTurnEnd(team == Team.Player ? s.UnitSetting.PlayerUnit : s.UnitSetting.EnemyUnit);
        if(!turn.IsGameOver) s.EconomySystem?.ProcessTurn(team);
        if(!turn.IsGameOver) s.BuildingAttackSystem?.ProcessAttacks(team);
        if(!turn.IsGameOver) SpecialSkillRuntime.OnOwnerTurnEnd(s,team,turn.Context.Turn);
    }
    void BeginRound()
    {
        Team first=turn.Context.Turn%2 == 1 ? Team.Player : Team.Enemy;
        TurnStartHelper.ProcessTurnStart(turn.Systems,first,turn.Context.Turn);
        if(!turn.IsGameOver) TurnStartHelper.ProcessTurnStart(turn.Systems,first == Team.Player ? Team.Enemy : Team.Player,turn.Context.Turn);
        turn.Systems.MoveGenerator?.UnitPointCore();
        turn.Systems.MoveUndoSystem?.Clear();
    }
    IEnumerator IndependentRound(int round)
    {
        var work=turn.Systems.NeutralFactionSystem?.ProcessRoundSteps(round);
        try { while(!turn.IsGameOver && work != null && work.MoveNext()) yield return null; }
        finally { (work as IDisposable)?.Dispose(); }
        if(turn.IsGameOver) yield break;
        var s=turn.Systems;
        SpecialSkillRuntime.OnOwnerTurnStart(s,Team.Obstacle,round);
        StatusEffectSystem.TickAllUnits(Team.Obstacle,s.WildBossSystem?.BossParent);
        s.MapCreate?.Environment?.OnOwnerTurnStart(Team.Obstacle,round,s);
        if(!turn.IsGameOver) s.WildBossSystem?.ProcessTurn();
        if(!turn.IsGameOver) SpecialSkillRuntime.OnOwnerTurnEnd(s,Team.Obstacle,round);
        s.RefreshVision();
    }
    void PrepareRewards()
    {
        var r=turn.Systems.FactionState?.Rewards;
        if(r == null || turn.IsGameOver) return;
        var map=turn.Systems.MapCreate;
        int seed=unchecked(map.SeedX.GetHashCode()*397 ^ map.SeedZ.GetHashCode());
        bool player=r.Prepare(Team.Player,turn.Context.Turn,seed);
        if(r.Prepare(Team.Enemy,turn.Context.Turn,seed)) r.Claim(turn.Systems.FactionState,Team.Enemy,turn.Context.Turn,r.Choose(turn.Systems,Team.Enemy));
        if(!player) return;
        if(turn.DeveloperPlayerAIEnabled) { r.Claim(turn.Systems.FactionState,Team.Player,turn.Context.Turn,r.Choose(turn.Systems,Team.Player)); return; }
        rewardPaused=true;
        rewardPanel=CampaignRewardPanel.Show(r,turn.Context.Turn,index => {
            if(!rewardPaused || !r.Claim(turn.Systems.FactionState,Team.Player,turn.Context.Turn,index)) return;
            rewardPaused=false;
            if(rewardPanel != null) { rewardPanel.SetActive(false); UnityEngine.Object.Destroy(rewardPanel); }
            turn.Context.ConsumeUICommand();
        });
    }
    public Snapshot Capture()
    {
        if(!CanSave) throw new InvalidOperationException("攻撃予備動作・共通ラウンド等の処理完了後に保存してください。");
        var snapshot=new Snapshot { settingsJson=JsonUtility.ToJson(Settings),elapsed=Elapsed,roundElapsed=roundElapsed,backlog=backlog,
            round=turn.Context.Turn,priority=priority,revision=BoardRevision,resources=resources.Capture(),recovery=Recovery.Capture(),production=Production.Capture() };
        var alive=new HashSet<string>();
        var actors=CombatRegistry.Enumerate();
        while(actors.MoveNext()) if(actors.Current != null && actors.Current.IsAlive) alive.Add(actors.Current.ReflectionLifeId);
        foreach(var pair in ready) if(alive.Contains(pair.Key) && pair.Value > Elapsed) snapshot.cooldowns.Add(new Cooldown {actor=pair.Key,remaining=pair.Value-Elapsed});
        foreach(var pair in summonAttackReady) if(alive.Contains(pair.Key) && pair.Value > Elapsed) snapshot.summonAttackLocks.Add(new Cooldown {actor=pair.Key,remaining=pair.Value-Elapsed});
        foreach(var pair in attackReady) if(alive.Contains(pair.Key) && pair.Value > Elapsed) snapshot.attackCooldowns.Add(new Cooldown {actor=pair.Key,remaining=pair.Value-Elapsed});
        if(RealtimeV06) CaptureRealtime(snapshot,alive);
        return snapshot;
    }
    public void Dispose()
    {
        if(disposed) return; disposed=true;
        CancelAllAttacks("終了");
        if(turn.Systems?.FactionState?.Simultaneous == this) turn.Systems.FactionState.Simultaneous=null;
        StopAI(); (third as IDisposable)?.Dispose(); third=null;
        if(rewardPanel != null) UnityEngine.Object.Destroy(rewardPanel);
        if(Settings != null) UnityEngine.Object.Destroy(Settings);
    }
    static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
}
