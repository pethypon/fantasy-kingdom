using System;
using System.Collections.Generic;
using UnityEngine;

public sealed partial class SimultaneousRuntime
{
    [Serializable] public sealed class ActorTiming
    {
        public string actor;
        public double moveRemaining, preparationRemaining;
        public double lastVoluntaryMove, lastDisplacement;
    }
    readonly Dictionary<string,double> moveReady = new Dictionary<string,double>();
    readonly Dictionary<string,double> preparationReady = new Dictionary<string,double>();
    readonly Dictionary<string,double> lastVoluntaryMove = new Dictionary<string,double>();
    readonly Dictionary<string,double> lastDisplacement = new Dictionary<string,double>();
    RealtimeUnitTimingSnapshot unitTimings;
    public RealtimeUnitTimingSnapshot UnitTimings => unitTimings;
    public bool RealtimeV06 => Enabled && Settings.combatVersion >= 6;
    double DeadlineAfter(double seconds) => RealtimeV06
        ? (realtimeClock.Now+Math.Round(seconds*1000,MidpointRounding.AwayFromZero))/1000d : Elapsed+seconds;
    public RealtimeUnitTiming UnitTiming(Status actor) => RealtimeV06
        ? unitTimings?.Get(actor) ?? RealtimeUnitTimings.Resolve(actor)
        : new RealtimeUnitTiming(Settings.unitActionIntervalSeconds,0,Settings.normalAttackCycleSeconds,Settings.normalAttackWindupSeconds);
    public RealtimeUnitTiming UnitTiming(UnitData data) => RealtimeV06
        ? unitTimings?.Get(data!=null?data.definitionId:null,data!=null?data.kind:Kind.None) ?? RealtimeUnitTimings.Resolve(data)
        : new RealtimeUnitTiming(Settings.unitActionIntervalSeconds,0,Settings.normalAttackCycleSeconds,Settings.normalAttackWindupSeconds);
    public double MoveCooldownRemaining(Status actor) => RealtimeV06 && actor != null && moveReady.TryGetValue(actor.ReflectionLifeId,out var at) ? Math.Max(0,at-Elapsed) : 0;
    public double PostMoveAttackDelayRemaining(Status actor) => RealtimeV06 && actor != null && preparationReady.TryGetValue(actor.ReflectionLifeId,out var at) ? Math.Max(0,at-Elapsed) : 0;
    public void RecordVoluntaryMove(Status actor, Vector3 from, Vector3 to)
    {
        if(!RealtimeV06 || actor == null || from == to) return;
        var timing=UnitTiming(actor); string id=actor.ReflectionLifeId;
        moveReady[id]=DeadlineAfter(timing.MoveCooldownSeconds);
        preparationReady[id]=DeadlineAfter(timing.PostMoveAttackDelaySeconds);
        ready[id]=Math.Max(ready.TryGetValue(id,out var until)?until:0,DeadlineAfter(Settings.unitActionIntervalSeconds));
        lastVoluntaryMove[id]=Elapsed;
    }
    /// <summary>Forced movement cannot shorten an already running voluntary movement cooldown.</summary>
    public void RecordDisplacement(Status actor)
    {
        if(!RealtimeV06 || actor == null) return;
        CancelAttack(actor); CancelSkill(actor);
        string id=actor.ReflectionLifeId;
        preparationReady[id]=Math.Max(preparationReady.TryGetValue(id,out var until)?until:0,DeadlineAfter(UnitTiming(actor).PostMoveAttackDelaySeconds));
        ready[id]=Math.Max(ready.TryGetValue(id,out until)?until:0,DeadlineAfter(Settings.unitActionIntervalSeconds));
        lastDisplacement[id]=Elapsed;
        BoardRevision++; ActionRevision++;
    }
    void InitializeUnitTimings(Snapshot saved)
    {
        if(!RealtimeV06) return;
        unitTimings=saved?.hasUnitTimings==true?saved.unitTimings:RealtimeUnitTimingSnapshot.Capture(turn.Systems.UnitSetting?.UnitDataMap,UnitAuthoringCatalog.Load());
        if(saved?.actorTimings == null) return;
        foreach(var item in saved.actorTimings)
        {
            if(item == null) continue;
            moveReady[item.actor]=Elapsed+item.moveRemaining;
            preparationReady[item.actor]=Elapsed+item.preparationRemaining;
            lastVoluntaryMove[item.actor]=item.lastVoluntaryMove;
            lastDisplacement[item.actor]=item.lastDisplacement;
        }
    }
    void CaptureUnitTimings(Snapshot snapshot, HashSet<string> alive)
    {
        snapshot.unitTimings=unitTimings;
        foreach(var id in alive)
        {
            double move=moveReady.TryGetValue(id,out var at)?Math.Max(0,at-Elapsed):0;
            double preparation=preparationReady.TryGetValue(id,out at)?Math.Max(0,at-Elapsed):0;
            bool moved=lastVoluntaryMove.TryGetValue(id,out var voluntary);
            bool displaced=lastDisplacement.TryGetValue(id,out var forced);
            if(move>0 || preparation>0 || moved || displaced)
                snapshot.actorTimings.Add(new ActorTiming {actor=id,moveRemaining=move,preparationRemaining=preparation,
                    lastVoluntaryMove=moved?voluntary:-1,lastDisplacement=displaced?forced:-1});
        }
    }
}
