using System;
using System.Collections.Generic;
using UnityEngine;

public sealed partial class SimultaneousRuntime
{
    [Serializable] public sealed class SkillReservation
    {
        public long commandId;
        public string actorLifeId, targetLifeId;
        public Team owner, targetOwner;
        public UnitSpecialSkill ability;
        public List<string> sacrifices = new List<string>();
        public int stage, cost, generation;
        public double acceptedAt, resolveAt;
        public Vector3 origin;
        public Direction facing;
    }
    readonly List<SkillReservation> skills = new List<SkillReservation>();
    bool resolvingSkill;
    int resolvingSkillCost = -1;
    public bool IsResolvingSkill => resolvingSkill;
    public int ResolvingSkillCost => resolvingSkillCost;
    public AbilityResetScope ResolvingSkillFreeScope => AbilityResetScope.Unconfigured;
    public IReadOnlyList<SkillReservation> PendingSkills => skills;
    bool SkillWindingUp(Status actor)
    {
        if(actor == null) return false;
        for(int i=0;i<skills.Count;i++) if(skills[i].actorLifeId==actor.ReflectionLifeId) return true;
        return false;
    }
    int ReservedSkillAP(Team owner)
    {
        int value=0; foreach(var item in skills) if(item.owner==owner) value=checked(value+item.cost); return value;
    }
    public bool TryStartSkill(SpecialSkillCommand command, out string reason)
    {
        string rejection=null;
        bool accepted=TryCommit(command?.Caster,()=>StartSkillCore(command,out rejection),out reason);
        if(!accepted && rejection!=null) reason=rejection;
        return accepted;
    }
    bool StartSkillCore(SpecialSkillCommand command, out string reason)
    {
        reason=null; var actor=command?.Caster;
        if(!RealtimeV06 || actor==null || skills.Count>=4096) { reason="能力を開始できません"; return false; }
        if(!SpecialSkillRuntime.CanUse(actor,turn.Systems,command.BerserkerStage,out reason)
            || !SpecialSkillRuntime.IsLegalTarget(actor,command.Target,out reason)) return false;
        var definition=SpecialSkillRuntime.Definition(actor);
        if(definition.ability==UnitSpecialSkill.MagicRitual && (command.Sacrifices==null || command.Sacrifices.Count==0 || command.Sacrifices.Count>definition.sacrificeLimit))
        {reason="供儀対象の人数を確認してください";return false;}
        var timing=SpecialSkillRuntime.AbilityTiming(actor);
        if(timing.Hostile && (PostMoveAttackDelayRemaining(actor)>1e-8 || IsSummonAttackLocked(actor)))
        { reason="攻撃準備中です"; return false; }
        if(timing.VoluntaryMovement && MoveCooldownRemaining(actor)>1e-8) { reason="移動待機中です"; return false; }
        if(timing.ReplacesNormalAttack && AttackCooldownRemaining(actor)>1e-8) { reason="攻撃待機中です"; return false; }
        int quote=SpecialSkillRuntime.GetAPCost(actor,command.BerserkerStage);
        if(quote<0 || AvailableAP(actor.team)<quote) { reason="AP不足（予約分を除く）"; return false; }
        var reservation=new SkillReservation {commandId=committingCommandId>0?committingCommandId:++nextCommandId,actorLifeId=actor.ReflectionLifeId,
            targetLifeId=command.Target!=null?command.Target.ReflectionLifeId:null,owner=actor.team,
            targetOwner=command.Target!=null?command.Target.team:Team.None,ability=definition.ability,
            stage=command.BerserkerStage,cost=quote,acceptedAt=Elapsed,resolveAt=DeadlineAfter(timing.WindupSeconds),
            origin=actor.transform.position,facing=actor.direction};
        if(command.Sacrifices!=null) foreach(var ally in command.Sacrifices)
        {
            if(ally==null || reservation.sacrifices.Contains(ally.ReflectionLifeId)
                || !SpecialSkillRuntime.IsLegalSacrifice(actor,ally,out reason)) return false;
            reservation.sacrifices.Add(ally.ReflectionLifeId);
        }
        skills.Add(reservation); SpecialSkillRuntime.MarkRealtimeSkillAccepted(actor);
        if(timing.ReplacesNormalAttack) attackReady[actor.ReflectionLifeId]=DeadlineAfter(UnitTiming(actor).AttackCooldownSeconds);
        if(timing.Hostile) Recovery.RecordHostile(actor);
        if(timing.WindupSeconds<=0) ResolveSkill(reservation);
        else Schedule(RealtimeEventKind.Skill,RealtimeEventPhase.Resolution,actor.team,actor.ReflectionLifeId,reservation.targetLifeId,
            reservation.commandId,reservation.generation,reservation.resolveAt);
        return true;
    }
    public bool CancelSkill(Status actor)
    {
        if(actor==null) return false;
        for(int i=skills.Count-1;i>=0;i--) if(skills[i].actorLifeId==actor.ReflectionLifeId) { CancelSkillAt(i); return true; }
        return false;
    }
    void CancelSkillAt(int index)
    {
        var item=skills[index]; skills.RemoveAt(index); var actor=SpecialSkillRuntime.FindActor(item.actorLifeId);
        if(actor!=null)
        {
            ready[item.actorLifeId]=DeadlineAfter(Settings.unitActionIntervalSeconds);
            SpecialSkillRuntime.MarkRealtimeSkillCancelled(actor);
        }
        BoardRevision++; ActionRevision++;
    }
    void ReconcileSkills()
    {
        for(int i=skills.Count-1;i>=0;i--) if(!LegalSkillReservation(skills[i],out _,out _)) CancelSkillAt(i);
        for(int side=0;side<2;side++)
        {
            Team owner=side==0?Team.Player:Team.Enemy;
            for(int i=skills.Count-1;i>=0 && ReservedAP(owner)>turn.Systems.FactionState.GetAPData(owner).Current;i--)
                if(skills[i].owner==owner) CancelSkillAt(i);
        }
    }
    bool LegalSkillReservation(SkillReservation item,out Status actor,out Status target)
    {
        actor=SpecialSkillRuntime.FindActor(item.actorLifeId); target=SpecialSkillRuntime.FindActor(item.targetLifeId);
        if(actor==null || !actor.IsAlive || actor.team!=item.owner || actor.transform.position!=item.origin
            || actor.direction!=item.facing || StatusEffectSystem.IsStunned(actor)
            || SpecialSkillRuntime.Definition(actor)?.ability!=item.ability) return false;
        if(!string.IsNullOrEmpty(item.targetLifeId) && (target==null || !target.IsAlive || target.team!=item.targetOwner)) return false;
        return true;
    }
    void ResolveSkill(SkillReservation item)
    {
        int index=skills.IndexOf(item); if(index<0) return;
        if(!LegalSkillReservation(item,out var actor,out var target)) { CancelSkillAt(index); return; }
        var sacrifices=new List<Status>();
        foreach(var id in item.sacrifices)
        {
            var ally=SpecialSkillRuntime.FindActor(id);
            if(ally==null || !SpecialSkillRuntime.IsLegalSacrifice(actor,ally,out _)) { CancelSkillAt(index); return; }
            sacrifices.Add(ally);
        }
        // Remove only this reservation before the formal resolver checks available AP.
        skills.RemoveAt(index); resolvingSkill=true; resolvingSkillCost=item.cost;
        depth++; committingActor=actor;
        bool success=false; Vector3 before=actor.transform.position;
        try { success=SpecialSkillRuntime.TryExecuteResolved(new SpecialSkillCommand(actor,target,sacrifices,item.stage),turn.Systems,out _); }
        finally { depth--; committingActor=null; resolvingSkill=false; resolvingSkillCost=-1; }
        ready[actor.ReflectionLifeId]=DeadlineAfter(Settings.unitActionIntervalSeconds);
        if(!success) SpecialSkillRuntime.MarkRealtimeSkillCancelled(actor);
        else if(SpecialSkillRuntime.AbilityTiming(actor).VoluntaryMovement)
            RecordVoluntaryMove(actor,before,actor.transform.position);
        BoardRevision++; ActionRevision++;
    }
}
