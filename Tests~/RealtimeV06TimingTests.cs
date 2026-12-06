#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>v0.6 formal timing and bounded search contracts; no match-balance claims.</summary>
public static class RealtimeV06TimingTests
{
    static int checks;
    static void Check(bool ok,string label)
    {if(!ok) throw new InvalidOperationException("[RealtimeV06Timing] FAIL "+label); checks++; Debug.Log("[RealtimeV06Timing] PASS "+label);}
    static bool Near(double a,double b)=>Math.Abs(a-b)<.00001;
    static SimBoardState Board(Kind kind)
    {
        BoardActionProfile profile=null;
        var catalog=UnitAuthoringCatalog.Load();
        if(catalog!=null) foreach(var entry in catalog.units) if(entry!=null && entry.kind==kind && entry.data!=null) {profile=entry.data.actionProfile;break;}
        var actor=new SimUnit{Id=1,Team=Team.Enemy,Kind=kind,Type=Type.Unit,HP=100,MaxHP=100,ATK=18,ActionProfile=profile,
            AssignedSkillId=-1,Position=new Vector3Int(2,0,2),Direction=Direction.N,Timing=RealtimeUnitTimings.Defaults(kind)};
        var target=new SimUnit{Id=2,Team=Team.Player,Kind=Kind.Knight,Type=Type.Unit,HP=100,MaxHP=100,
            AssignedSkillId=-1,Position=new Vector3Int(2,0,4),Direction=Direction.S};
        var board=new SimBoardState{Simultaneous=true,CompleteRealtime=true,EnemyAP=60,PlayerAP=10,EnemyAPReset=60,PlayerAPReset=60,
            NormalAttackBaseAP=3,ReactionSeconds=0,Units=new List<SimUnit>{actor,target},
            EnemyBuildingCounts=new Dictionary<FacilityKind,int>(),PlayerBuildingCounts=new Dictionary<FacilityKind,int>(),
            EnemyCrystalPos=new Vector3Int(-10,0,-10),PlayerCrystalPos=new Vector3Int(10,0,10),MapTiles=new HashSet<Vector3Int>()};
        for(int x=0;x<8;x++)for(int z=0;z<8;z++)board.MapTiles.Add(new Vector3Int(x,0,z));
        board.RebuildOccupied(); return board;
    }
    static SimAction Attack(SimBoardState board)=>new SimAction{Type=SimActionType.Attack,ActorTeam=Team.Enemy,
        UnitId=1,TargetUnitId=2,APCost=board.CalcAttackCost(board.GetUnit(1))};
    static SimAction Move(SimBoardState board,Vector3Int to)=>new SimAction{Type=SimActionType.Move,ActorTeam=Team.Enemy,
        UnitId=1,TargetPos=to,APCost=board.CalcMoveCost(board.GetUnit(1))};
    public static void Core()
    {
        checks=0;
        int rosterCount=0;
        foreach(var kind in UnitRoster.SummonableKinds)
        {
            Check(RealtimeUnitTimings.TryDefaults(kind,out var timing) && timing.IsValid,"T49 explicit valid M/P/C/W "+kind); rosterCount++;
        }
        Check(rosterCount==35,"T49 all35 summonable kinds mapped");
        Check(!new RealtimeUnitTiming(double.NaN,.4,1.2,.6).IsValid && !new RealtimeUnitTiming(1,.4,.6,.3).IsValid,
            "T49 invalid finite/cycle rules rejected");
        var b=Board(Kind.Swordsman);var actor=b.GetUnit(1);var target=b.GetUnit(2);
        Check(b.ApplyAction(Move(b,new Vector3Int(2,0,3))),"T50 t0 move succeeds");
        Check(Near(actor.MoveCooldown,1) && Near(actor.PostMoveAttackDelay,.4),"T50 accepted move starts independent M/P");
        Check(!b.ApplyAction(Attack(b)) && actor.Fatigue==1 && b.EnemyReservedAP==0,"T50 P blocks early attack without reservation or fatigue");
        b.AdvanceSimulationTime(.4);Check(b.ApplyAction(Attack(b)),"T50 t0.4 attack accepted");
        b.AdvanceSimulationTime(.599);Check(target.HP==100,"T50 no hit before t1");
        b.AdvanceSimulationTime(.001);Check(target.HP<100 && actor.Fatigue==2,"T50 t1 hit and one fatigue");
        b.AdvanceSimulationTime(.399);Check(!b.CanMoveNow(actor),"T50 common delay remains until t1.4");
        b.AdvanceSimulationTime(.001);Check(b.CanMoveNow(actor) && actor.AttackCooldown>0,"T50 t1.4 move ready with attack cooldown independent");
        b.AdvanceSimulationTime(.2);Check(b.ApplyAction(Attack(b)),"T50 next attack starts t1.6");
        b=Board(Kind.Magicsniper);actor=b.GetUnit(1);target=b.GetUnit(2);
        target.Position=new Vector3Int(7,0,3);b.RebuildOccupied();
        Check(b.ApplyAction(Move(b,new Vector3Int(3,0,3))),"T51 sniper move");
        b.AdvanceSimulationTime(1.199);Check(!b.ApplyAction(Attack(b)),"T51 sniper preparation not early");
        b.AdvanceSimulationTime(.001);Check(b.ApplyAction(Attack(b)),"T51 t1.2 sniper attack accepted");
        b.AdvanceSimulationTime(1.199);Check(target.HP==100,"T51 sniper windup not early");
        b.AdvanceSimulationTime(.001);Check(target.HP<100 && Near(actor.AttackCooldown,2.8),"T51 t2.4 hit and next attack deadline t5.2");
        b.AdvanceSimulationTime(.4);Check(b.CanMoveNow(actor) && Near(actor.AttackCooldown,2.4),"T51 t2.8 move ready independently");
        var clone=b.Clone();try
        {
            var cloned=clone.GetUnit(1);cloned.MoveCooldown=2;cloned.PostMoveAttackDelay=1;
            Check(Near(actor.MoveCooldown,0) && Near(actor.PostMoveAttackDelay,0),"T52 clone M/P clocks independent");
            Check(Near(cloned.Timing.AttackCooldownSeconds,4),"T52 clone retains perdefinition attack timing");
        }finally{SimBoardPool.ReturnBoard(clone);}
        b=Board(Kind.Swordsman);actor=b.GetUnit(1);b.RoundSecondsRemaining=.01;b.EnemyAP=1;
        actor.Fatigue=3;actor.FatigueRecovery=5;b.AdvanceSimulationTime(2);
        Check(Near(b.SimulationSeconds,2) && !b.ReachedCommonBoundary && b.EnemyAP==5 && actor.Fatigue==3,
            "T35 v06 passes old thirtysecond boundary without AP/fatigue reset");
        b.AdvanceSimulationTime(100);Check(Near(b.SimulationSeconds,3),"T35 realtime search remains bounded to3seconds");
        b=Board(Kind.Swordsman);actor=b.GetUnit(1);actor.ATK=0;target=b.GetUnit(2);target.Position=new Vector3Int(2,0,3);b.RebuildOccupied();
        Check(!b.ApplyAction(Attack(b)) && b.PendingAttacks.Count==0,"T49 zeroATK does not gain normal attack from minimum damage");
        b=Board(Kind.Swordsman);var hash=typeof(AIMinimaxEngine).GetMethod("BoardHash",BindingFlags.Static|BindingFlags.NonPublic);
        long baseline=(long)hash.Invoke(null,new object[]{b});b.GetUnit(1).PostMoveAttackDelay=.2;
        Check(baseline!=(long)hash.Invoke(null,new object[]{b}),"T52 search hash includes P");
        b.GetUnit(1).PostMoveAttackDelay=0;b.GetUnit(1).MoveCooldown=.3;
        Check(baseline!=(long)hash.Invoke(null,new object[]{b}),"T52 search hash includes M");
        Debug.Log("[RealtimeV06Timing] COMPLETE checks="+checks);
    }
    public static void SnapshotCore()
    {
        checks=0;var data=ScriptableObject.CreateInstance<UnitData>();
        try
        {
            data.kind=Kind.Swordsman;data.definitionId="fixture.swordsman";
            var map=new Dictionary<Kind,UnitData>{{data.kind,data}};
            var snapshot=RealtimeUnitTimingSnapshot.Capture(map);
            Check(snapshot.configurationErrors.Count==0 && Near(snapshot.Get(data.definitionId,data.kind).MoveCooldownSeconds,1),"T49 standard definition assigned by explicit table");
            data.useAuthoredRealtimeTiming=true;data.moveCooldownSeconds=2;
            Check(Near(snapshot.Get(data.definitionId,data.kind).MoveCooldownSeconds,1),"T49 match timing immutable after asset edit");
            var restored=JsonUtility.FromJson<RealtimeUnitTimingSnapshot>(JsonUtility.ToJson(snapshot));
            Check(Near(restored.Get(data.definitionId,data.kind).AttackCooldownSeconds,1.2),"T86 definition timing roundtrip");
            data.attackCooldownSeconds=.4f;data.attackWindupSeconds=1;
            Check(RealtimeUnitTimingSnapshot.Capture(map).configurationErrors.Count==1,"T49 invalid authored timing reported instead of completed silently");
        }finally{UnityEngine.Object.DestroyImmediate(data);}
        Debug.Log("[RealtimeV06Snapshot] COMPLETE checks="+checks);
    }
    public static void Catalog(GameSystems game,string outputDirectory)
    {
        checks=0;
        var snapshot=RealtimeUnitTimingSnapshot.Capture(game.UnitSetting.UnitDataMap,UnitAuthoringCatalog.Load());
        Check(snapshot.configurationErrors.Count==0,"T49 effective catalog timing configuration valid");
        var rows=new StringBuilder("kind,definitionId,assetGuid,hp,atk,barrier,authoredBarrier,moveSeconds,preparationSeconds,attackSeconds,windupSeconds,moveOffsetCount,attackOffsetCountWithin13,canNormalAttack,timingSource\n");
        foreach(var kind in UnitRoster.SummonableKinds)
        {
            Check(game.UnitSetting.UnitDataMap.TryGetValue(kind,out var data) && data!=null,"T49 production definition present "+kind);
            var timing=snapshot.Get(data.definitionId,kind);
            Check(timing.IsValid,"T49 effective timing valid "+kind);
            var path=AssetDatabase.GetAssetPath(data);
            int attacks=0;
            for(int dx=-12;dx<=12;dx++)for(int dz=-12;dz<=12;dz++)
                if((dx!=0 || dz!=0) && AttackPatterns.CanAttack(kind,Direction.N,dx,dz,data.actionProfile))attacks++;
            int barrier=BarrierSystem.UsesBarrier(data,Type.Unit)?BarrierSystem.Maximum(data.baseBarrier>=0?data.baseBarrier:BarrierSystem.Initial(kind),1):0;
            rows.Append(kind).Append(',').Append(data.definitionId).Append(',').Append(AssetDatabase.AssetPathToGUID(path)).Append(',')
                .Append(data.FixedMaxHP).Append(',').Append(data.FixedATK).Append(',').Append(barrier).Append(',').Append(data.baseBarrier).Append(',')
                .Append(timing.MoveCooldownSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append(',')
                .Append(timing.PostMoveAttackDelaySeconds.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append(',')
                .Append(timing.AttackCooldownSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append(',')
                .Append(timing.AttackWindupSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append(',')
                .Append(MovePatterns.Offsets(kind,data.actionProfile).Count).Append(',')
                .Append(attacks).Append(',').Append(data.FixedATK>0 && attacks>0).Append(',')
                .Append(data.useAuthoredRealtimeTiming?"authored":"v06-kind-table").Append('\n');
        }
        Directory.CreateDirectory(outputDirectory);File.WriteAllText(Path.Combine(outputDirectory,"v06-unit-timings.csv"),rows.ToString());
        Debug.Log("[RealtimeV06Catalog] COMPLETE checks="+checks);
    }
}
#endif
