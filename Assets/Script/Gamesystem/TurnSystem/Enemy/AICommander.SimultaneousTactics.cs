using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Observed 1.5-second tactical risks supplement the existing role/operation/governor model.</summary>
public partial class AICommander
{
    readonly Dictionary<(Status,Vector3Int),float> simultaneousRisks = new Dictionary<(Status,Vector3Int),float>();
    readonly HashSet<AIAction> simultaneousEscapeMoves = new HashSet<AIAction>();
    int simultaneousRetreatReserve;
    TurnStrategy simultaneousProposedStrategy;
    int simultaneousStrategyConfirmations;
    double simultaneousLastProgress, simultaneousLastReplan;
    float simultaneousNearestObjective = float.PositiveInfinity;
    int simultaneousObservedCells;

    static bool SimultaneousMove(AIAction action) => action.ActionType == AIActionType.Move || action.ActionType == AIActionType.Retreat
        || action.ActionType == AIActionType.Support || action.ActionType == AIActionType.Surround || action.ActionType == AIActionType.DefenseRepos;
    static bool SimultaneousDisposable(Status actor) => actor != null && (actor.kind == Kind.BladeSpirit
        || actor.Special?.ritualActive == true);

    void ApplySimultaneousTacticalSafety(List<AIAction> actions)
    {
        simultaneousRetreatReserve=0; simultaneousEscapeMoves.Clear(); simultaneousRisks.Clear();
        var mode=_turnGen.Simultaneous;
        if(!mode.CombatV03 || !mode.Settings.nonCombatRecovery) return;
        foreach(var action in actions)
        {
            var actor=action.Unit;
            if(actor==null || !actor.IsAlive || actor.team!=_actorTeam || actor.type!=Type.Unit || SimultaneousDisposable(actor)) continue;
            float current=SimultaneousObservedRisk(actor,actor.transform.position);
            float hpFraction=actor.HP/Mathf.Max(1f,actor.MaxHP);
            bool threatened=current>=actor.HP || hpFraction<.4f && current>0;
            if(SimultaneousMove(action))
            {
                float after=SimultaneousObservedRisk(actor,action.TargetPos);
                float safety=current-after;
                if(threatened && safety>0)
                {
                    float fraction=Mathf.Clamp01(safety/Mathf.Max(1,actor.HP));
                    action.Score+=20+fraction*45;
                    if(MatchObjectiveRules.IsCommander(actor)) action.Score+=30;
                    action.Score+=Mathf.Clamp(_board.CountAlliesNear(action.TargetPos,actor,3f)
                        -_board.CountAlliesNear(actor.transform.position,actor,3f),-2,2)*3;
                    if(after<actor.HP)
                    {
                        simultaneousEscapeMoves.Add(action);
                        int quote=_apSystem.CalcCost(APSystem.ActionType.Move,actor,actor.transform.position,action.TargetPos);
                        // Reserve for an actually legal escape; never pile this on top of economy reserve.
                        simultaneousRetreatReserve=Math.Max(simultaneousRetreatReserve,quote);
                    }
                }
                else if(threatened && after>=actor.HP) action.Score-=25;
            }
            if(action.ActionType==AIActionType.Attack && action.TargetUnit!=null)
            {
                float incoming=0;
                foreach(var pending in mode.AttacksVisibleTo(_actorTeam))
                    if(pending.Actor.team==_actorTeam && pending.Target==action.TargetUnit && pending.ResolveAt-mode.Elapsed<=1.5)
                        incoming+=AIActionEvaluator.EstimateEffectiveSpecialImpact(pending.Actor,pending.Target,_board,out _)*.7f;
                int durability=action.TargetUnit.HP+(BarrierSystem.UsesBarrier(action.TargetUnit)?action.TargetUnit.Barrier:0);
                if(incoming>=durability) action.Score-=20; // visible target can still evade; never remove candidate
            }
        }
    }
    float SimultaneousObservedRisk(Status actor,Vector3 position)
    {
        var key=(actor,GridHelper.ToGridXZ(position));
        if(simultaneousRisks.TryGetValue(key,out float known)) return known;
        if(!_board.IsTerrainKnown(position)) return 0; // no unseen terrain/occupancy oracle
        var budget=AIObservedDamageBudget.Capture(actor);
        long damage=0;
        // Each visible attacker contributes at most once, whether it has a public tell or a possible next shot.
        foreach(var opponent in _board.AlivePlayerUnits)
        {
            if(opponent==null || !opponent.IsAlive || StatusEffectSystem.IsStunned(opponent)
                || BoardActionProfile.For(opponent)?.CanAttack==false) continue;
            var delta=position-opponent.transform.position;
            if(!AttackPatterns.CanAttack(opponent,opponent.direction,delta.x,delta.z)
                || !_mapCreate.CanAttackAcrossTerrain(opponent,position)) continue;
            int raw=AIActionEvaluator.EstimateSpecialAwareAttack(opponent,actor,_board);
            var facing=opponent.transform.position-position;
            bool front=actor.Special?.shieldStance==true && Mathf.Abs(facing.x)<.01f && facing.z*MovePatterns.DirZ(actor.direction)>0;
            damage+=budget.Apply(actor,_board,raw,HpChangeKind.NormalDamage,normalAttack:true,frontalGuard:front);
        }
        return simultaneousRisks[key]=Mathf.Min(actor.HP,(int)Math.Min(int.MaxValue,damage));
    }
    void ApplySimultaneousCombinedReservation(List<AIAction> actions)
    {
        var mode=_turnGen.Simultaneous;
        if(!mode.CombatV03 || !mode.Settings.nonCombatRecovery) {ApplyAPReservationPenalty(actions,CalcReservedAP());return;}
        int reserve=Math.Max(CalcReservedAP(),simultaneousRetreatReserve);
        if(reserve<=0 || _board.Governor?.Mode==StrategicMode.EmergencyDefense) return;
        foreach(var action in actions)
        {
            if(simultaneousEscapeMoves.Contains(action) || SimultaneousDisposable(action.Unit)) continue;
            bool victory=action.TargetUnit!=null && MatchObjectiveRules.IsDecisive(action.TargetUnit)
                && AIActionEvaluator.CanFinishSpecialTarget(action.Unit,action.TargetUnit,_board);
            if(victory || action.Unit!=null && MatchObjectiveRules.IsCommander(action.Unit) && SimultaneousMove(action)) continue;
            if(_board.EnemyAP-action.APCost>=reserve) continue;
            if(action.ActionType==AIActionType.Attack || action.ActionType==AIActionType.SkillUse)
            { if(action.TargetUnit==null || !AIActionEvaluator.CanFinishSpecialTarget(action.Unit,action.TargetUnit,_board)) action.Score-=8; }
            else if(!Economic(action)) action.Score-=20;
            else if(simultaneousRetreatReserve>0) action.Score-=12;
        }
    }
    void UpdateSimultaneousTacticalStrategy(double now)
    {
        if(!_turnGen.Simultaneous.Settings.nonCombatRecovery) return;
        var decision=_strategyPlanner.DecideStrategy(_board,_personality,_threatLevel,_turnCount);
        bool emergency=_board.Governor?.Mode==StrategicMode.EmergencyDefense;
        if(decision.Strategy==_currentStrategy) simultaneousStrategyConfirmations=0;
        else
        {
            if(simultaneousProposedStrategy==decision.Strategy) simultaneousStrategyConfirmations++;
            else {simultaneousProposedStrategy=decision.Strategy;simultaneousStrategyConfirmations=1;}
            if(emergency || simultaneousStrategyConfirmations>=2) {ApplyIterationStrategy(decision);simultaneousStrategyConfirmations=0;}
        }
        float distance=float.PositiveInfinity;
        if(_board.CanUsePlayerCrystalAsTarget())
            foreach(var actor in _board.AliveEnemyUnits)
                if(actor!=null && actor.IsAlive && !MatchObjectiveRules.IsCommander(actor))
                    distance=Math.Min(distance,GridHelper.ChebyshevDistance(actor.transform.position,_board.PlayerCrystalPos));
        int explored=_board.ObservedTerrainCells.Count;
        if(explored>simultaneousObservedCells || distance<simultaneousNearestObjective)
        {simultaneousLastProgress=now;simultaneousObservedCells=explored;simultaneousNearestObjective=distance;}
        if(now-simultaneousLastProgress<30 || now-simultaneousLastReplan<30 || emergency
            || _board.Governor?.Mode==StrategicMode.EconomicRecovery) return;
        simultaneousLastReplan=now;
        _evolution.UpdateObjective(_board);RefreshOperationPlanning();
        CurrentStrategyReason="30秒進展なし: 既知の目標・退路・補給を再評価 / "+CurrentStrategyReason;
        CombatRuleTelemetry.Record("sim_ai_replan",cause:CurrentStrategyReason);
    }
}
