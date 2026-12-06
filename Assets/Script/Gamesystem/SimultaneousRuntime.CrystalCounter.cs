using System;
using System.Collections.Generic;

[Serializable]
public sealed class RealtimeCrystalCounterClock
{
    public long nextStartAtMs,resolveAtMs;
    public bool pending,winding,scheduled;
    public int generation;
    public bool Valid=>nextStartAtMs>=0 && resolveAtMs>=0 && generation>=0 && (!winding || scheduled);
    public RealtimeCrystalCounterClock Copy()=>(RealtimeCrystalCounterClock)MemberwiseClone();
}

public sealed partial class SimultaneousRuntime
{
    readonly List<Status> realtimeCounterTargets=new List<Status>();
    public void RegisterCrystalHit(Status crystal)
    {
        if(!RealtimeV06 || turn.IsGameOver || crystal==null || !crystal.IsAlive || crystal.kind!=Kind.Crystal)return;
        var state=crystal.CrystalCounter??(crystal.CrystalCounter=new MainCrystalCounterState());
        var clock=state.Realtime??(state.Realtime=new RealtimeCrystalCounterClock());
        clock.pending=true;
        if(clock.scheduled)return;
        if(realtimeClock.Now>=clock.nextStartAtMs) StartCrystalCounter(crystal,clock);
        else ScheduleCrystalCounter(crystal,clock,clock.nextStartAtMs);
    }
    void ScheduleCrystalCounter(Status crystal,RealtimeCrystalCounterClock clock,long at)
    {
        clock.scheduled=true;clock.generation++;
        Schedule(RealtimeEventKind.MainCrystalCounter,RealtimeEventPhase.Resolution,crystal.team,crystal.ReflectionLifeId,null,
            ++nextCommandId,clock.generation,at/1000d);
    }
    void StartCrystalCounter(Status crystal,RealtimeCrystalCounterClock clock)
    {
        clock.pending=false;clock.winding=true;clock.resolveAtMs=realtimeClock.Now+2000;
        clock.nextStartAtMs=realtimeClock.Now+30000;
        ScheduleCrystalCounter(crystal,clock,clock.resolveAtMs);
        BoardRevision++;ActionRevision++;
    }
    void ResolveCrystalCounter(RealtimeDeadline item)
    {
        var crystal=SpecialSkillRuntime.FindActor(item.actorLifeId);var clock=crystal?.CrystalCounter?.Realtime;
        if(crystal==null || !crystal.IsAlive || crystal.team!=item.owner || clock==null || clock.generation!=item.generation)return;
        clock.scheduled=false;
        if(!clock.winding)
        {if(clock.pending)StartCrystalCounter(crystal,clock);return;}
        clock.winding=false;clock.resolveAtMs=0;
        realtimeCounterTargets.Clear();
        var actors=CombatRegistry.Enumerate();
        while(actors.MoveNext())
        {
            var target=actors.Current;
            if(target==null || !target.IsAlive || target.type!=Type.Unit || target.team==crystal.team
                || !MainCrystalCounterState.SupportedTeam(target.team) || target.kind==Kind.Crystal
                || !MainCrystalRules.InCounterArea(turn.Systems.TerritorySystem,target.transform.position,crystal.team))continue;
            realtimeCounterTargets.Add(target);
        }
        realtimeCounterTargets.Sort((a,b)=>MainCrystalRules.CompareTargets(crystal.transform.position,a.transform.position,a.ReflectionLifeId,b.transform.position,b.ReflectionLifeId));
        int count=Math.Min(MainCrystalRules.MaximumCounterTargets,realtimeCounterTargets.Count);
        for(int i=0;i<count && !turn.IsGameOver && crystal.IsAlive;i++)
        {
            var target=realtimeCounterTargets[i];if(target==null || !target.IsAlive)continue;
            SpecialSkillRuntime.ApplyHpChange(null,target,MainCrystalRules.CounterDamage(target.MaxHP),HpChangeKind.NormalDamage,cause:HpChangeCause.Counter);
            target.HandleDeathIfDead();
        }
        realtimeCounterTargets.Clear();BoardRevision++;ActionRevision++;
        if(clock.pending && !turn.IsGameOver && crystal.IsAlive)ScheduleCrystalCounter(crystal,clock,clock.nextStartAtMs);
    }
    public double CrystalCounterWindupRemaining(Status crystal)
    {var clock=crystal?.CrystalCounter?.Realtime;return clock?.winding==true?Math.Max(0,clock.resolveAtMs/1000d-Elapsed):0;}
}
