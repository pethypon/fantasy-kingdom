using System;
using System.Collections.Generic;
using UnityEngine;

public sealed partial class SimultaneousRuntime
{
    /// <summary>A command holds references to the same lives, never a replacement occupant of a tile.</summary>
    public sealed class PendingAttack
    {
        public readonly Status Actor, Target;
        public readonly long CommandId;
        public readonly double ResolveAt;
        public readonly int ReservedCost;
        public readonly Team ActorTeam, TargetTeam;
        public readonly string ActorLifeId, TargetLifeId;
        internal readonly Vector3 origin;
        internal readonly Direction facing;
        internal readonly bool free;
        internal readonly AbilityResetScope freeScope;
        internal readonly Action<bool,int> completed;
        internal PendingAttack(Status actor,Status target,long id,double at,int cost,bool free,Action<bool,int> completed)
        { Actor=actor; Target=target; CommandId=id; ResolveAt=at; ReservedCost=cost; this.free=free; this.completed=completed;
            origin=actor.transform.position; facing=actor.direction; ActorTeam=actor.team;TargetTeam=target.team;
            ActorLifeId=actor.ReflectionLifeId;TargetLifeId=target.ReflectionLifeId;
            freeScope=free ? SpecialSkillRuntime.FreeAttackScope(actor) : AbilityResetScope.Unconfigured; }
    }
    readonly List<PendingAttack> attacks = new List<PendingAttack>();
    readonly Dictionary<string,double> attackReady = new Dictionary<string,double>();
    long nextCommandId;
    bool resolvingAttack;
    public long AttacksStarted { get; private set; }
    public long AttacksResolved { get; private set; }
    public long AttacksCancelled { get; private set; }
    public string LastAttackOutcome { get; private set; }
    public IReadOnlyList<PendingAttack> PendingAttacks => attacks;
    public bool CombatV03 => Enabled && Settings.combatVersion >= 3;
    public double APRecoveryFraction => resources.APRecoveryFraction;
    public double FatigueRecoveryRemaining(Status actor) => resources.FatigueRecoveryRemaining(actor);
    public double ActionCooldownRemaining(Status actor) => actor != null && ready.TryGetValue(actor.ReflectionLifeId,out var at) ? Math.Max(0,at-Elapsed) : 0;
    public double AttackCooldownRemaining(Status actor) => actor != null && attackReady.TryGetValue(actor.ReflectionLifeId,out var at) ? Math.Max(0,at-Elapsed) : 0;
    public double SummonAttackLockRemaining(Status actor) => actor != null && summonAttackReady.TryGetValue(actor.ReflectionLifeId,out var at) ? Math.Max(0,at-Elapsed) : 0;
    public double SummonCooldownRemaining(Team team) => turn.Systems.SummonSystem?.SummonCooldownRemaining(team) ?? 0;
    public bool IsWindingUp(Status actor)
    { if(actor != null) for(int i=0;i<attacks.Count;i++) if(attacks[i].Actor == actor) return true; return false; }
    public int ReservedAP(Team team)
    { int value=0; for(int i=0;i<attacks.Count;i++) if(attacks[i].ActorTeam == team) value+=attacks[i].ReservedCost; return value; }
    public int AvailableAP(Team team) => Math.Max(0,turn.Systems.FactionState.GetAPData(team).Current-ReservedAP(team));
    public IEnumerable<PendingAttack> AttacksVisibleTo(Team observer)
    {
        var vision=turn.Systems.VisionGenerator;
        foreach(var item in attacks)
            if(item.Actor != null && item.Target != null
                && (item.Actor.team == observer || vision != null && vision.IsActorVisibleTo(observer,item.Actor))
                && (item.Target.team == observer || vision != null && vision.IsActorVisibleTo(observer,item.Target))) yield return item;
    }
    public bool TryStartAttack(Status actor,Status target,out string reason,Action<bool> completed=null)
        => TryStartAttackDetailed(actor,target,out reason,completed == null ? (Action<bool,int>)null : (success,loss)=>completed(success));
    public bool TryStartAttackDetailed(Status actor,Status target,out string reason,Action<bool,int> completed)
    {
        string rejected=null;
        bool result=TryCommit(actor,()=>StartAttackCore(actor,target,completed,out rejected),out reason);
        if(!result && rejected != null) reason=rejected;
        return result;
    }
    bool StartAttackCore(Status actor,Status target,Action<bool,int> completed,out string reason)
    {
        reason=null;
        if(!CombatV03 || attacks.Count >= 4096 || IsWindingUp(actor)) { reason="攻撃を開始できません"; return false; }
        if(AttackCooldownRemaining(actor)>1e-8) { reason=$"攻撃待機 {AttackCooldownRemaining(actor):0.0}秒"; return false; }
        if(!LegalNormalAttack(actor,target,out reason)) return false;
        var ap=turn.Systems.APSystem;
        int quote=ap.CalcAttackCostPreview(actor,actor.Fatigue,true);
        if(AvailableAP(actor.team)<quote) { reason="AP不足（予約分を除く）"; return false; }
        var command=new PendingAttack(actor,target,++nextCommandId,Elapsed+Settings.normalAttackWindupSeconds,quote,
            quote == 0 && SpecialSkillRuntime.HasFreeAttackAP(actor),completed);
        attacks.Add(command); attackReady[actor.ReflectionLifeId]=Elapsed+Settings.normalAttackCycleSeconds;
        AttacksStarted++; Recovery.RecordHostile(actor);
        LogCommand(command,"予備動作");
        // Zero windup remains a comparison profile; payment and all battle effects still use the same resolver.
        if(Settings.normalAttackWindupSeconds <= 0) ResolveDueAttacks();
        return true;
    }
    bool LegalNormalAttack(Status actor,Status target,out string reason)
    {
        reason="攻撃対象が変わりました";
        if(actor == null || target == null || !actor.IsAlive || !target.IsAlive || !actor.gameObject.activeInHierarchy || !target.gameObject.activeInHierarchy
            || (actor.team != Team.Player && actor.team != Team.Enemy) || StatusEffectSystem.IsStunned(actor)
            || SpecialSkillRuntime.AttackBlocked(actor) || !SpecialSkillRuntime.CanNormalAttackTarget(actor,target)) return false;
        bool locked=SpecialSkillRuntime.TryGetSniperTarget(actor,out var lockedTarget) && lockedTarget == target;
        if(AISpecialSkillKnowledge.SniperRestrictsTargets(actor) && !locked) return false;
        if(!locked)
        {
            var vision=turn.Systems.VisionGenerator;
            if(target.team != actor.team && (vision == null || !vision.IsActorVisibleTo(actor.team,target))) { reason="対象が視界外です"; return false; }
            var d=target.transform.position-actor.transform.position;
            if(!AttackPatterns.CanAttack(actor,actor.direction,d.x,d.z) || !turn.Systems.MapCreate.CanAttackAcrossTerrain(actor,target.transform.position))
            { reason="対象が射程外です"; return false; }
        }
        reason=null; return true;
    }
    public bool CancelAttack(Status actor)
    {
        for(int i=attacks.Count-1;i>=0;i--) if(attacks[i].Actor == actor) { CancelAt(i,"取消"); return true; }
        return false;
    }
    void CancelAt(int index,string reason)
    {
        var item=attacks[index]; attacks.RemoveAt(index); AttacksCancelled++;
        if(item.Actor != null) ready[item.Actor.ReflectionLifeId]=Elapsed+Settings.unitActionIntervalSeconds;
        BoardRevision++; ActionRevision++; LogCommand(item,reason); item.completed?.Invoke(false,0);
    }
    void CancelAllAttacks(string reason) { while(attacks.Count>0) CancelAt(attacks.Count-1,reason); }
    double NextAttackDeadline()
    {
        double result=double.PositiveInfinity;
        foreach(var item in attacks) result=Math.Min(result,Math.Max(0,item.ResolveAt-Elapsed));
        return result;
    }
    void ReconcileReservations()
    {
        if(attacks.Count==0) return;
        for(int i=attacks.Count-1;i>=0;i--)
        {
            var item=attacks[i];
            if(item.Actor == null || !item.Actor.IsAlive || item.Target == null || !item.Target.IsAlive
                || item.Actor.ReflectionLifeId != item.ActorLifeId || item.Target.ReflectionLifeId != item.TargetLifeId
                || item.Actor.team != item.ActorTeam || item.Target.team != item.TargetTeam
                || item.Actor.transform.position != item.origin || item.Actor.direction != item.facing || StatusEffectSystem.IsStunned(item.Actor))
                CancelAt(i,"中断");
        }
        // Newest reservations yield first if a population penalty lowered the faction cap.
        for(int side=0;side<2;side++)
        {
            Team team=side==0 ? Team.Player : Team.Enemy;
            for(int i=attacks.Count-1;i>=0 && ReservedAP(team)>turn.Systems.FactionState.GetAPData(team).Current;i--)
                if(attacks[i].Actor.team == team) CancelAt(i,"AP予約不足");
        }
    }
    void ResolveDueAttacks()
    {
        while(!turn.IsGameOver)
        {
            int index=-1; double earliest=double.PositiveInfinity;
            Team preferred=priority == 0 ? Team.Player : Team.Enemy;
            for(int i=0;i<attacks.Count;i++)
            {
                var item=attacks[i]; if(item.ResolveAt>Elapsed+1e-8) continue;
                if(index<0 || item.ResolveAt<earliest-1e-8 || Math.Abs(item.ResolveAt-earliest)<1e-8
                    && item.Actor != null && item.Actor.team == preferred && attacks[index].Actor.team != preferred)
                { index=i; earliest=item.ResolveAt; }
            }
            if(index<0) break;
            var command=attacks[index];
            if(!LegalNormalAttack(command.Actor,command.Target,out var reason)) { CancelAt(index,reason ?? "不成立"); continue; }
            attacks.RemoveAt(index);
            var actor=command.Actor; var state=turn.Systems.FactionState;
            int rawAP=state.GetAPData(actor.team).Current, fatigue=actor.Fatigue;
            var special=SpecialSkillRuntime.CopyState(actor.Special);
            bool success=false;
            resolvingAttack=true; depth++; committingActor=actor;
            int hpBefore=command.Target.HP;
            try
            {
                turn.Systems.APSystem.ConsumeReservedAttack(actor,command.ReservedCost,command.freeScope);
                success=turn.Systems.BattleSystem.ProcessDamage(turn,actor,command.Target);
                if(!success) { state.SetAP(actor.team,rawAP); actor.Fatigue=fatigue; actor.Special=special; }
            }
            finally { depth--; committingActor=null; resolvingAttack=false; }
            ready[actor.ReflectionLifeId]=Elapsed+Settings.unitActionIntervalSeconds;
            if(success) { AttacksResolved++; LogCommand(command,"命中");
                if((actor.team == Team.Player || turn.Systems.VisionGenerator.IsActorVisibleTo(Team.Player,actor))
                    && (command.Target.team == Team.Player || turn.Systems.VisionGenerator.IsActorVisibleTo(Team.Player,command.Target)))
                    ActionLogUI.LogAttack(KindNameJP.Get(actor),KindNameJP.Get(command.Target),hpBefore-command.Target.HP,!command.Target.IsAlive); }
            else { AttacksCancelled++; LogCommand(command,"不成立"); }
            BoardRevision++; ActionRevision++; command.completed?.Invoke(success,success ? Math.Max(0,hpBefore-command.Target.HP) : 0);
            priority=1-priority;
            ReconcileReservations();
        }
    }
    void LogCommand(PendingAttack command,string result)
    {
        LastAttackOutcome=result;
        if(command.Actor == null || command.Actor.team != Team.Player && turn.Systems.VisionGenerator?.IsActorVisibleTo(Team.Player,command.Actor) != true) return;
        CombatRuleTelemetry.Record("normal_command",command.Actor,command.Target,result);
        bool targetKnown=command.Target != null && (command.Target.team==Team.Player || turn.Systems.VisionGenerator?.IsActorVisibleTo(Team.Player,command.Target)==true);
        ActionLogUI.Log($"{KindNameJP.Get(command.Actor)}：{(!targetKnown && result=="命中" ? "攻撃確定" : result)}");
    }
}
