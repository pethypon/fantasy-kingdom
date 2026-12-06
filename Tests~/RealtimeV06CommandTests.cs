#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Controlled native production queue/HP/AP/save tests; not ordinary-match balance evidence.</summary>
public static class RealtimeV06CommandTests
{
    static int checks;
    static void Check(bool ok,string label)
    {if(!ok)throw new InvalidOperationException("[RealtimeV06Command] FAIL "+label);checks++;Debug.Log("[RealtimeV06Command] PASS "+label);}
    public static void Run(TurnGenerator turn)
    {
        checks=0;var r=turn.Simultaneous;var s=turn.Systems;
        Check(r.RealtimeV06,"P0 realtime snapshot active");
        r.Settings.aiReactionDelaySeconds=60;r.Settings.aiActionIntervalSeconds=60;
        s.AICommander?.StopSimultaneous();
        var profile=ScriptableObject.CreateInstance<BoardActionProfile>();profile.actionType=ActorActionType.All;
        profile.attack.useCustom=profile.movement.useCustom=profile.vision.useCustom=true;
        profile.attack.directionIndependent=profile.movement.directionIndependent=profile.vision.directionIndependent=true;
        for(int x=0;x<8;x++)for(int z=0;z<8;z++)if(x!=3||z!=3){profile.attack.SetCell(x,z,true);profile.movement.SetCell(x,z,true);profile.vision.SetCell(x,z,true);}
        var data=ScriptableObject.CreateInstance<UnitData>();data.kind=Kind.Swordsman;data.actionProfile=profile;
        var objects=new List<GameObject>();int ap=s.FactionState.PlayerAP.Current;
        try
        {
            Vector3 a=default,b=default;bool found=false;
            foreach(var p in s.MapCreate.SetPos)
                if(s.MapCreate.TryGetHeight((int)p.x+1,(int)p.z,out float y) && y==p.y && s.MapCreate.CanTraverse(p,new Vector3(p.x+1,y,p.z)))
                {a=p;b=new Vector3(p.x+1,y,p.z);found=true;break;}
            Check(found,"fixture uses actual traversable map cells");
            var actor=Actor("v06 command actor",Team.Player,a,s.UnitSetting.PlayerUnit,data,objects);
            var target=Actor("v06 command target",Team.Enemy,b,s.UnitSetting.EnemyUnit,data,objects);
            s.RefreshVision();s.FactionState.SetAP(Team.Player,30);r.Resources.Restore(new SimultaneousResourceRules.Snapshot());
            Check(r.UnitTiming(actor).AttackCooldownSeconds==1.2 && r.UnitTiming(actor).AttackWindupSeconds==.6,"T49 production timing frozen per kind");
            int hp=target.HP;double acceptedAt=r.Elapsed;
            Check(r.TryStartAttack(actor,target,out var reason),"T05 normal command accepted "+reason);
            Check(r.ReservedAP(Team.Player)==3 && actor.Fatigue==0 && target.HP==hp,"T07 acceptance reserves without early effects");
            Check(r.CanSave,"T41 windup is a supported save checkpoint");
            var snapshot=r.Capture();
            Check(snapshot.Valid(turn.Context.Turn) && snapshot.pendingAttacks.Count==1 && snapshot.deadlines.events.Count==1,"T41 typed windup snapshot validates");
            string json=JsonUtility.ToJson(snapshot);
            Check(!json.Contains("InstanceID") && !json.Contains("completed"),"T41 payload stores life IDs, no delegates or Unity references");
            turn.ConfigureSimultaneous(JsonUtility.FromJson<SimultaneousRuntime.Snapshot>(json));r=turn.Simultaneous;r.Start();
            Check(r.Elapsed==acceptedAt && r.PendingAttacks.Count==1 && r.ReservedAP(Team.Player)==3,"T41 load does not advance or repay command");
            r.Tick(.599,null);Check(target.HP==hp && actor.Fatigue==0,"T05 no hit before deadline after load");
            r.Tick(.001,null);Check(target.HP<hp && actor.Fatigue==1 && r.ReservedAP(Team.Player)==0,"T05/T41 exactly one hit and payment at deadline");
            Check(Math.Abs(r.AttackCooldownRemaining(actor)-.6)<1e-6,"T36 attack cycle starts at acceptance, not hit");
            r.Tick(.4,null);Check(r.CanAct(actor,out _) && r.AttackCooldownRemaining(actor)>.1,"T36 movement/common readiness independent of attack C");
            r.Tick(.2,null);Check(r.TryStartAttack(actor,target,out _),"T05 no perturn attack quota");
            int fatigue=actor.Fatigue;hp=target.HP;
            r.RecordDisplacement(actor);
            Check(r.PendingAttacks.Count==0 && r.ReservedAP(Team.Player)==0 && actor.Fatigue==fatigue,"T53 forced displacement cancels without payment");
            Check(r.PostMoveAttackDelayRemaining(actor)>=.399 && r.AttackCooldownRemaining(actor)>.9,"T53 forced P and retained attack C");
            r.Tick(1.2,null);Check(target.HP==hp,"T06 cancelled event cannot hit later");
            var ready=(Dictionary<string,double>)typeof(SimultaneousRuntime).GetField("ready",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(r);
            for(int i=0;i<1024;i++)ready["retired-test-life-"+i]=r.Elapsed+1000;
            int oldTurn=turn.Context.Turn;r.Tick(31,null);
            while(r.PendingTimeMilliseconds>0)r.Tick(0,null);
            Check(turn.Context.Turn==oldTurn && !r.InBoundary,"T02 no common30second owner boundary");
            bool retired=false;foreach(var id in ready.Keys)if(id.StartsWith("retired-test-life-",StringComparison.Ordinal))retired=true;
            Check(!retired,"T48 dead life clocks are retired without owner-boundary resets");
            double clock=r.Elapsed;Time.timeScale=0;r.Tick(3,null);Time.timeScale=1;
            Check(r.Elapsed==clock && r.PendingTimeMilliseconds==0,"T23 paused wall time never enters game backlog");
            Check(r.Capture().Valid(turn.Context.Turn),"T29 settled postboundary save remains valid");
        }
        finally
        {
            foreach(var obj in objects)if(obj!=null){r.CancelAttack(obj.GetComponent<Status>());r.CancelSkill(obj.GetComponent<Status>());UnityEngine.Object.DestroyImmediate(obj);}
            s.FactionState.SetAP(Team.Player,ap);UnityEngine.Object.DestroyImmediate(data);UnityEngine.Object.DestroyImmediate(profile);s.RefreshVision();
        }
        Debug.Log("[RealtimeV06Command] COMPLETE checks="+checks);
    }
    static Status Actor(string name,Team team,Vector3 pos,Transform parent,UnitData data,List<GameObject> objects)
    {
        var obj=new GameObject(name);objects.Add(obj);obj.transform.SetParent(parent);obj.transform.position=pos;
        var actor=obj.AddComponent<Status>();UnitRegistry.Instance?.Unregister(actor);
        actor.team=team;actor.kind=Kind.Swordsman;actor.type=Type.Unit;actor.direction=Direction.N;
        actor.MaxHP=10000;actor.HP=10000;actor.ATK=20;actor.Barrier=0;actor.GrowthData=data;
        UnitRegistry.Instance?.Register(actor);CombatRegistry.Register(actor);return actor;
    }
}
#endif
