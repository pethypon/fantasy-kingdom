using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Pure-data projection of the existing simultaneous game clock. No Unity state is mutated.</summary>
public partial class SimBoardState
{
    public const double SimultaneousHorizonSeconds = 3;
    public double SimulationSeconds, RoundSecondsRemaining = 30, APRecoveryFraction, GlobalFatigueFraction;
    public bool IndividualFatigue = true;
    public double ReactionSeconds = .75, UnitActionSeconds = .4, AttackCycleSeconds = .4, AttackWindupSeconds;
    public double FatigueRecoverySeconds = 5, SummonLockSeconds = 15, SummonCooldownSeconds = 15;
    public double EnemyActionCooldown, PlayerActionCooldown, EnemySummonCooldown, PlayerSummonCooldown;
    public double HPHealIntervalSeconds=10, BarrierHealIntervalSeconds=10, PassiveSoulRemaining, PassiveSoulInterval=90;
    public float HPHealPercent=.1f, BarrierHealPercent=.2f;
    public int PassiveSoulAmount;
    public int APPerSecond = 2, NormalAttackBaseAP = 2, EnemyReservedAP, PlayerReservedAP;
    // Opposing AP is NOT observable. The search uses a public-rule upper-bound reply,
    // not a claim about the live faction. Lower bound is zero; never reset at a pseudo-turn.
    public int OpponentAPLowerBound, OpponentAPUpperBound;
    public bool OpponentAPIsPublicEstimate = true;
    public bool ReachedCommonBoundary;
    public bool CompleteRealtime;
    public bool SimulationTimeLimitReached => !CompleteRealtime && ReachedCommonBoundary || SimulationSeconds >= SimultaneousHorizonSeconds - 1e-7;
    public sealed class SimPendingAttack
    {
        public int Actor, Target, Cost;
        public Team Team;
        public long Order;
        public double Remaining;
        public Vector3Int Origin;
        public Direction Facing;
        public SimPendingAttack Copy() => (SimPendingAttack)MemberwiseClone();
    }
    public readonly List<SimPendingAttack> PendingAttacks = new List<SimPendingAttack>();
    long nextAttackOrder;
    public double FactionActionCooldown(Team team) => team == Team.Enemy ? EnemyActionCooldown : PlayerActionCooldown;
    public bool CanActNow(SimUnit unit) => !Simultaneous || unit != null && !unit.AttackWindingUp && unit.ActionCooldown <= 1e-7;
    public bool CanMoveNow(SimUnit unit) => CanActNow(unit) && (!CompleteRealtime || unit != null && unit.MoveCooldown<=1e-7);
    public bool HostilePreparationReady(SimUnit unit) => !CompleteRealtime || unit != null && unit.PostMoveAttackDelay<=1e-7;

    void CaptureTimeModel(SimultaneousRuntime runtime, HashSet<Status> ownedAndObserved)
    {
        var rules = runtime.Settings;
        CompleteRealtime=rules.combatVersion>=6;
        ReactionSeconds = rules.aiActionIntervalSeconds;
        UnitActionSeconds = rules.unitActionIntervalSeconds;
        AttackCycleSeconds = rules.combatVersion >= 3 ? rules.normalAttackCycleSeconds : UnitActionSeconds;
        AttackWindupSeconds = rules.combatVersion >= 3 ? rules.normalAttackWindupSeconds : 0;
        NormalAttackBaseAP = rules.combatVersion >= 3 ? rules.normalAttackBaseAP : APSystem.BaseAttackCost;
        FatigueRecoverySeconds = rules.fatigueRecoverySeconds;
        IndividualFatigue=rules.individualFatigue;
        GlobalFatigueFraction=runtime.Resources.FatigueRecoveryFraction;
        SummonLockSeconds = rules.summonAttackLockSeconds;
        SummonCooldownSeconds = rules.summonCooldownSeconds;
        APPerSecond = rules.apPerSecond;
        HPHealIntervalSeconds=rules.hpHealIntervalSeconds; BarrierHealIntervalSeconds=rules.barrierHealIntervalSeconds;
        HPHealPercent=rules.hpHealPercent; BarrierHealPercent=rules.barrierHealPercent;
        PassiveSoulAmount=rules.passiveSouls ? rules.passiveSoulAmount : 0;
        PassiveSoulInterval=rules.passiveSoulIntervalSeconds; PassiveSoulRemaining=runtime.Recovery.NextSoulRemaining(rules);
        if (PassiveSoulAmount>0) possibleOpponentSouls=(int)Math.Min(soulCap,(long)possibleOpponentSouls+(long)Math.Floor(runtime.Elapsed/PassiveSoulInterval)*PassiveSoulAmount);
        APRecoveryFraction = runtime.APRecoveryFraction;
        RoundSecondsRemaining = runtime.RoundRemaining;
        EnemyReservedAP = runtime.ReservedAP(RealActorTeam);
        EnemyAP = (int)Math.Min(EnemyAPReset,(long)EnemyAP + EnemyReservedAP); // board exposes available AP
        // Max AP and initial AP rules are public, but opponent population/current stock are private.
        OpponentAPLowerBound = 0;
        OpponentAPUpperBound = (int)Math.Min(APSystem.MaximumAP, 30L + (long)Math.Floor(runtime.Elapsed) * APPerSecond);
        PlayerAPReset = APSystem.MaximumAP;
        PlayerAP = OpponentAPUpperBound;
        EnemySummonCooldown = runtime.SummonCooldownRemaining(RealActorTeam);
        PlayerSummonCooldown = 0; // unknown opponent summon clock: conservative possible reply
        foreach (var actor in ownedAndObserved)
        {
            SimUnit unit = FindLife(actor.ReflectionLifeId);
            if (unit == null) continue;
            if(CompleteRealtime) unit.Timing=runtime.UnitTiming(actor);
            if(CompleteRealtime) CaptureTimedEffects(actor,unit,actor.team==RealActorTeam,runtime.Elapsed);
            unit.TimedRecovery=rules.nonCombatRecovery && SimultaneousRecoveryRules.Eligible(actor);
            unit.TimedHealingBlocked=SimultaneousRecoveryRules.HealingBlocked(actor);
            unit.HPQuietSeconds=rules.hpQuietSeconds; unit.BarrierQuietSeconds=rules.barrierQuietSeconds;
            unit.HPRecoveryRemaining=rules.hpQuietSeconds; unit.BarrierRecoveryRemaining=rules.barrierQuietSeconds;
            if (actor.team == RealActorTeam)
            {
                unit.HPRecoveryRemaining=runtime.Recovery.HPRecoveryRemaining(actor);
                unit.BarrierRecoveryRemaining=runtime.Recovery.BarrierRecoveryRemaining(actor);
                unit.ActionCooldown = runtime.ActionCooldownRemaining(actor);
                unit.AttackCooldown = runtime.AttackCooldownRemaining(actor);
                unit.MoveCooldown = CompleteRealtime ? runtime.MoveCooldownRemaining(actor) : 0;
                unit.PostMoveAttackDelay = CompleteRealtime ? runtime.PostMoveAttackDelayRemaining(actor) : 0;
                unit.SummonAttackRemaining = runtime.SummonAttackLockRemaining(actor);
                unit.SummonAttackLocked = unit.SummonAttackRemaining > 1e-7;
                unit.FatigueRecovery = unit.Fatigue<=0 ? 0 : IndividualFatigue ? runtime.FatigueRecoveryRemaining(actor)
                    : Math.Max(0,FatigueRecoverySeconds-GlobalFatigueFraction);
                unit.AttackWindingUp = runtime.IsWindingUp(actor);
                if (unit.AttackWindingUp) unit.ActionCooldown = Math.Max(unit.ActionCooldown,
                    Math.Max(0,(CompleteRealtime?unit.Timing.AttackWindupSeconds:AttackWindupSeconds)
                        -((CompleteRealtime?unit.Timing.AttackCooldownSeconds:AttackCycleSeconds)-unit.AttackCooldown)));
            }
            else
            {
                // Exact opponent input/cooldowns are private. Its current visible fatigue is
                // a public status, so assume one full recovery interval rather than inspect its clock.
                unit.ActionCooldown = unit.AttackCooldown = 0;
                unit.MoveCooldown=unit.PostMoveAttackDelay=0;
                unit.SummonAttackRemaining = 0; unit.SummonAttackLocked = false;
                unit.FatigueRecovery = unit.Fatigue > 0 ? IndividualFatigue ? FatigueRecoverySeconds
                    : Math.Max(0,FatigueRecoverySeconds-GlobalFatigueFraction) : 0;
            }
        }
        foreach (var pending in runtime.AttacksVisibleTo(RealActorTeam))
        {
            var actor = FindLife(pending.Actor.ReflectionLifeId);
            var target = pending.Target != null ? FindLife(pending.Target.ReflectionLifeId) : null;
            if (actor == null) continue;
            int cost = actor.Team == Team.Enemy ? pending.ReservedCost : CalcAttackCost(actor);
            PendingAttacks.Add(new SimPendingAttack { Actor = actor.Id, Target = target != null ? target.Id : -1,
                Cost = cost, Team = actor.Team, Order = ++nextAttackOrder,
                Remaining = Math.Max(0,pending.ResolveAt-runtime.Elapsed), Origin = actor.Position, Facing=actor.Direction });
            actor.AttackWindingUp = true;
            if (actor.Team != Team.Enemy) PlayerReservedAP += cost;
            // Relative order of observed tells is sufficient. Global IDs could disclose unseen command counts.
        }
    }
    SimUnit FindLife(string identity)
    {
        if (string.IsNullOrEmpty(identity)) return null;
        foreach (var unit in Units) if (unit.LifeIdentity == identity) return unit;
        return null;
    }
    void CopyTimeModel(SimBoardState copy)
    {
        copy.HPHealIntervalSeconds=HPHealIntervalSeconds; copy.BarrierHealIntervalSeconds=BarrierHealIntervalSeconds;
        copy.HPHealPercent=HPHealPercent; copy.BarrierHealPercent=BarrierHealPercent;
        copy.PassiveSoulAmount=PassiveSoulAmount; copy.PassiveSoulRemaining=PassiveSoulRemaining; copy.PassiveSoulInterval=PassiveSoulInterval;
        copy.IndividualFatigue=IndividualFatigue; copy.GlobalFatigueFraction=GlobalFatigueFraction;
        copy.SimulationSeconds=SimulationSeconds; copy.RoundSecondsRemaining=RoundSecondsRemaining;
        copy.APRecoveryFraction=APRecoveryFraction; copy.ReactionSeconds=ReactionSeconds; copy.UnitActionSeconds=UnitActionSeconds;
        copy.AttackCycleSeconds=AttackCycleSeconds; copy.AttackWindupSeconds=AttackWindupSeconds;
        copy.FatigueRecoverySeconds=FatigueRecoverySeconds; copy.SummonLockSeconds=SummonLockSeconds;
        copy.SummonCooldownSeconds=SummonCooldownSeconds; copy.APPerSecond=APPerSecond; copy.NormalAttackBaseAP=NormalAttackBaseAP;
        copy.EnemyActionCooldown=EnemyActionCooldown; copy.PlayerActionCooldown=PlayerActionCooldown;
        copy.EnemySummonCooldown=EnemySummonCooldown; copy.PlayerSummonCooldown=PlayerSummonCooldown;
        copy.EnemyReservedAP=EnemyReservedAP; copy.PlayerReservedAP=PlayerReservedAP;
        copy.OpponentAPLowerBound=OpponentAPLowerBound; copy.OpponentAPUpperBound=OpponentAPUpperBound;
        copy.OpponentAPIsPublicEstimate=OpponentAPIsPublicEstimate; copy.ReachedCommonBoundary=ReachedCommonBoundary;
        copy.CompleteRealtime=CompleteRealtime;
        copy.nextAttackOrder=nextAttackOrder; copy.PendingAttacks.Clear();
        foreach (var attack in PendingAttacks) copy.PendingAttacks.Add(attack.Copy());
    }
    bool QueueSimulationAttack(SimAction action)
    {
        var actor=GetUnit(action.UnitId); var target=GetUnit(action.TargetUnitId);
        if(actor==null || target==null || !actor.IsAlive || !target.IsAlive || actor.Team!=action.ActorTeam
            || actor.Team==target.Team || !CanActNow(actor) || actor.IsStunned || actor.SummonAttackLocked
            || actor.AttackCooldown>1e-7 || !HostilePreparationReady(actor) || actor.ATK<=0 || !CanAttack(actor,target.Position)
            || !AttackPatterns.CanAttack(actor,actor.Direction,target.Position.x-actor.Position.x,target.Position.z-actor.Position.z)) return false;
        actor.ResetTimedRecovery();
        actor.AttackCooldown=CompleteRealtime?actor.Timing.AttackCooldownSeconds:AttackCycleSeconds; actor.AttackWindingUp=true;
        PendingAttacks.Add(new SimPendingAttack { Actor=actor.Id,Target=target.Id,Cost=action.APCost,
            Team=actor.Team,Origin=actor.Position,Facing=actor.Direction,
            Remaining=CompleteRealtime?actor.Timing.AttackWindupSeconds:AttackWindupSeconds,Order=++nextAttackOrder });
        if(actor.Team==Team.Enemy) EnemyReservedAP+=action.APCost; else PlayerReservedAP+=action.APCost;
        ResolveReadySimulationAttacks(); // zero-windup comparison uses the identical resolver
        return true;
    }

    /// <summary>Advance the bounded real-time horizon. v0.6 has no shared round boundary.</summary>
    public void AdvanceSimulationTime(double deltaSeconds)
    {
        if(!Simultaneous || double.IsNaN(deltaSeconds) || double.IsInfinity(deltaSeconds) || deltaSeconds<=0 || SimulationTimeLimitReached) return;
        ReconcileSimulationReservations();
        double horizon=SimultaneousHorizonSeconds-SimulationSeconds;
        double remaining=Math.Min(deltaSeconds,CompleteRealtime?horizon:Math.Min(RoundSecondsRemaining,horizon));
        while(remaining>1e-7 && !IsTerminal())
        {
            double step=remaining;
            foreach(var attack in PendingAttacks) if(attack.Remaining>1e-7) step=Math.Min(step,attack.Remaining);
            if(CompleteRealtime) step=NextSimulationDeadline(step);
            if(step<=1e-7) { ResolveReadySimulationAttacks(); break; }
            AdvanceSimulationClocks(step); remaining-=step;
            ResolveReadySimulationAttacks();
            if(CompleteRealtime) AdvanceSimulatedRecovery(0);
        }
        if(!CompleteRealtime && RoundSecondsRemaining<=1e-7) ReachedCommonBoundary=true;
    }
    void AdvanceSimulationClocks(double step)
    {
        SimulationSeconds+=step;
        if(!CompleteRealtime) RoundSecondsRemaining=Math.Max(0,RoundSecondsRemaining-step);
        GlobalFatigueFraction=(GlobalFatigueFraction+step)%FatigueRecoverySeconds;
        APRecoveryFraction+=step;
        int ticks=(int)Math.Floor(APRecoveryFraction+1e-7);
        if(ticks>0)
        {
            APRecoveryFraction=Math.Max(0,APRecoveryFraction-ticks);
            EnemyAP=(int)Math.Min(EnemyAPReset,(long)EnemyAP+(long)ticks*APPerSecond);
            PlayerAP=(int)Math.Min(PlayerAPReset,(long)PlayerAP+(long)ticks*APPerSecond);
        }
        EnemyActionCooldown=Math.Max(0,EnemyActionCooldown-step); PlayerActionCooldown=Math.Max(0,PlayerActionCooldown-step);
        EnemySummonCooldown=Math.Max(0,EnemySummonCooldown-step); PlayerSummonCooldown=Math.Max(0,PlayerSummonCooldown-step);
        if(SummonAPMultiplier==1)
        { if(EnemySummonCooldown<=1e-7) EnemyAvailableSummons=1; if(PlayerSummonCooldown<=1e-7) PlayerAvailableSummons=1; }
        foreach(var unit in Units)
        {
            if(!unit.IsAlive || unit.Type!=Type.Unit || unit.Team!=Team.Player && unit.Team!=Team.Enemy) continue;
            unit.ActionCooldown=Math.Max(0,unit.ActionCooldown-step); unit.AttackCooldown=Math.Max(0,unit.AttackCooldown-step);
            unit.MoveCooldown=Math.Max(0,unit.MoveCooldown-step); unit.PostMoveAttackDelay=Math.Max(0,unit.PostMoveAttackDelay-step);
            unit.SummonAttackRemaining=Math.Max(0,unit.SummonAttackRemaining-step);
            unit.SummonAttackLocked=unit.SummonAttackRemaining>1e-7;
            if(unit.Fatigue<=0) {unit.FatigueRecovery=0;continue;}
            unit.FatigueRecovery-=step;
            while(unit.Fatigue>0 && unit.FatigueRecovery<=1e-7)
            {unit.Fatigue--;unit.FatigueRecovery+=FatigueRecoverySeconds;}
            if(unit.Fatigue<=0) unit.FatigueRecovery=0;
        }
        if(CompleteRealtime)
        {
            foreach(var unit in Units) if(unit.IsAlive && unit.TimedRecovery)
            {unit.HPRecoveryRemaining-=step;unit.BarrierRecoveryRemaining-=step;}
            if(PassiveSoulAmount>0) PassiveSoulRemaining-=step;
            AdvanceTimedEffects(step);
        }
        else AdvanceSimulatedRecovery(step);
        foreach(var attack in PendingAttacks) attack.Remaining=Math.Max(0,attack.Remaining-step);
        foreach(var unit in Units)
        {
            if (!unit.AttackWindingUp || unit.ActionCooldown>1e-7) continue;
            bool known=false; foreach(var attack in PendingAttacks) if(attack.Actor==unit.Id) { known=true;break; }
            if(!known) unit.AttackWindingUp=false; // an owned command whose target has become unobserved
        }
    }
    void AdvanceSimulatedRecovery(double step)
    {
        foreach(var unit in Units)
        {
            if (!unit.TimedRecovery || !unit.IsAlive || unit.Type!=Type.Unit || unit.IsWildBoss) continue;
            unit.HPRecoveryRemaining-=step; unit.BarrierRecoveryRemaining-=step;
            float modifier=unit.HasDebuff(StatusEffectType.Poison)?GameConstants.PoisonHealReduction:1f;
            while(unit.HPRecoveryRemaining<=1e-7)
            {
                unit.HPRecoveryRemaining+=HPHealIntervalSeconds;
                if(!unit.TimedHealingBlocked && !unit.AttackWindingUp)
                    unit.ApplyHeal(Mathf.Max(0,Mathf.FloorToInt(SimultaneousRecoveryRules.FractionAmount(unit.MaxHP,HPHealPercent)*modifier)));
            }
            while(unit.BarrierRecoveryRemaining<=1e-7)
            {
                unit.BarrierRecoveryRemaining+=BarrierHealIntervalSeconds;
                if(!unit.TimedHealingBlocked && !unit.AttackWindingUp && unit.MaxBarrier>0)
                    unit.Barrier=(int)Math.Min(unit.MaxBarrier,(long)unit.Barrier+Mathf.Max(0,Mathf.FloorToInt(SimultaneousRecoveryRules.FractionAmount(unit.MaxBarrier,BarrierHealPercent)*modifier)));
            }
        }
        if(PassiveSoulAmount<=0) return;
        PassiveSoulRemaining-=step;
        while(PassiveSoulRemaining<=1e-7)
        {
            PassiveSoulRemaining+=PassiveSoulInterval;
            ownSouls=(int)Math.Min(soulCap,(long)ownSouls+PassiveSoulAmount);
            possibleOpponentSouls=(int)Math.Min(soulCap,(long)possibleOpponentSouls+PassiveSoulAmount);
        }
    }
    void ReconcileSimulationReservations()
    {
        for(int i=PendingAttacks.Count-1;i>=0;i--)
        {
            var pending=PendingAttacks[i]; var actor=GetUnit(pending.Actor); var target=GetUnit(pending.Target);
            bool invalid=actor==null || !actor.IsAlive || actor.IsStunned || actor.Position!=pending.Origin || actor.Direction!=pending.Facing
                || target!=null && (!target.IsAlive || target.Team==actor.Team);
            if(invalid) CancelSimulationAttack(i);
        }
        // Preserve the oldest paid intentions when a known AP cap reduction invalidates reservations.
        for(int side=0;side<2;side++)
        {
            Team team=side==0?Team.Enemy:Team.Player;
            int raw=team==Team.Enemy?EnemyAP:PlayerAP;
            while((team==Team.Enemy?EnemyReservedAP:PlayerReservedAP)>raw)
            {
                int newest=-1;long order=long.MinValue;
                for(int i=0;i<PendingAttacks.Count;i++)
                    if(PendingAttacks[i].Team==team && PendingAttacks[i].Order>order) {newest=i;order=PendingAttacks[i].Order;}
                if(newest<0) break;
                CancelSimulationAttack(newest);
            }
        }
    }
    void CancelSimulationAttack(int index)
    {
        var pending=PendingAttacks[index];PendingAttacks.RemoveAt(index);
        if(pending.Team==Team.Enemy) EnemyReservedAP=Math.Max(0,EnemyReservedAP-pending.Cost);
        else PlayerReservedAP=Math.Max(0,PlayerReservedAP-pending.Cost);
        var actor=GetUnit(pending.Actor);
        if(actor!=null) {actor.AttackWindingUp=false;actor.ActionCooldown=UnitActionSeconds;}
    }
    void ResolveReadySimulationAttacks()
    {
        // Command IDs establish deterministic ordering, independent of list insertion or clone reuse.
        ReconcileSimulationReservations();
        PendingAttacks.Sort((a,b)=> {int time=a.Remaining.CompareTo(b.Remaining);return time!=0?time:a.Order.CompareTo(b.Order);});
        for(int i=0;i<PendingAttacks.Count;)
        {
            var attack=PendingAttacks[i]; if(attack.Remaining>1e-7) break;
            PendingAttacks.RemoveAt(i);
            if(attack.Team==Team.Enemy) EnemyReservedAP=Math.Max(0,EnemyReservedAP-attack.Cost);
            else PlayerReservedAP=Math.Max(0,PlayerReservedAP-attack.Cost);
            var actor=GetUnit(attack.Actor);var target=GetUnit(attack.Target);
            if(actor==null) continue;
            actor.AttackWindingUp=false; actor.ActionCooldown=UnitActionSeconds;
            if(IsTerminal() || !actor.IsAlive || target==null || !target.IsAlive || actor.IsStunned
                || actor.Position!=attack.Origin || actor.Team==target.Team || GetAP(actor.Team)<attack.Cost
                || !CanAttack(actor,target.Position) || !TeamSeesSimulation(actor.Team,target.Position)
                || !AttackPatterns.CanAttack(actor,actor.Direction,target.Position.x-actor.Position.x,target.Position.z-actor.Position.z)) continue;
            // Reuse the ordinary simulated combat path (barrier/shields/souls/counter) exactly once.
            // ActionCooldown is an input gate, not a damage-resolver gate.
            double ready=actor.ActionCooldown; actor.ActionCooldown=0;
            ApplyAttack(new SimAction{Type=SimActionType.Attack,UnitId=actor.Id,TargetUnitId=target.Id,ActorTeam=actor.Team,APCost=attack.Cost});
            actor.ActionCooldown=ready;
            ReconcileSimulationReservations();
        }
    }
    bool TeamSeesSimulation(Team team,Vector3Int destination)
    {
        foreach(var observer in Units) if(observer.IsAlive && observer.Team==team && ObserverSees(observer,destination)) return true;
        return false;
    }
    public float PendingDamageAgainst(int targetId,Team attackingTeam)
    {
        float total=0;
        foreach(var attack in PendingAttacks)
            if(attack.Target==targetId && attack.Team==attackingTeam && GetUnit(attack.Actor) is SimUnit actor && GetUnit(targetId) is SimUnit target)
                total+=CalcDamage(actor,target);
        return total;
    }
}
