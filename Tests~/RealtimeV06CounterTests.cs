#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

public static class RealtimeV06CounterTests
{
    static int checks;
    static void Check(bool ok,string label)
    {if(!ok)throw new InvalidOperationException("[RealtimeV06Counter] FAIL "+label);checks++;Debug.Log("[RealtimeV06Counter] PASS "+label);}
    static void Advance(SimultaneousRuntime runtime,double seconds)
    {runtime.Tick(seconds,null);while(runtime.PendingTimeMilliseconds>0)runtime.Tick(0,null);}
    public static void Run(TurnGenerator turn)
    {
        checks=0;var r=turn.Simultaneous;var s=turn.Systems;
        Status crystal=null;foreach(var actor in s.CrystalSystem.Enemycrystal.GetComponentsInChildren<Status>())if(actor.kind==Kind.Crystal){crystal=actor;break;}
        Check(crystal!=null && crystal.IsAlive,"fixture uses production enemy main crystal");
        var old=crystal.CrystalCounter?.Copy();var objects=new List<GameObject>();var targets=new List<Status>();
        try
        {
            var cells=new List<Vector3>(s.TerritorySystem.ETSetPos);
            cells.Sort((a,b)=>(a-crystal.transform.position).sqrMagnitude.CompareTo((b-crystal.transform.position).sqrMagnitude));
            foreach(var pos in cells)
            {
                if(GridHelper.MatchXZ(pos,crystal.GridPosition))continue;
                var obj=new GameObject("v06 counter fixture");objects.Add(obj);obj.transform.SetParent(s.UnitSetting.PlayerUnit);obj.transform.position=pos;
                var actor=obj.AddComponent<Status>();UnitRegistry.Instance?.Unregister(actor);actor.team=Team.Player;actor.type=Type.Unit;actor.kind=Kind.Knight;
                actor.MaxHP=1000;actor.HP=1000;actor.Barrier=0;UnitRegistry.Instance?.Register(actor);CombatRegistry.Register(actor);targets.Add(actor);
                if(targets.Count==4)break;
            }
            Check(targets.Count==4,"fixture has four actual counter-area positions");
            crystal.CrystalCounter=new MainCrystalCounterState();double began=r.Elapsed;
            MainCrystalRules.RegisterAttack(crystal,Team.Player,turn.Context.Turn);
            MainCrystalRules.RegisterAttack(crystal,Team.Player,turn.Context.Turn);
            MainCrystalRules.RegisterAttack(crystal,Team.Player,turn.Context.Turn);
            var clock=crystal.CrystalCounter.Realtime;
            Check(clock.winding && clock.pending && Math.Abs(r.CrystalCounterWindupRemaining(crystal)-2)<1e-8,"T20 initial hit starts2second tell; extra hits coalesce");
            Advance(r,1.999);Check(targets.TrueForAll(a=>a.HP==1000),"T20 no early counter hit");
            Advance(r,.001);int hits=targets.FindAll(a=>a.HP==850).Count;
            Check(hits==3 && targets.FindAll(a=>a.HP==1000).Count==1,"T20 at most3 targets receive15percent through regular HP path");
            Check(!clock.winding && clock.scheduled && clock.nextStartAtMs==RealtimeClock.Milliseconds(began+30),"T20 pending counter waits start-to-start30seconds");
            Advance(r,27.999);Check(!clock.winding,"T20 no next warning before30seconds");
            Advance(r,.001);Check(clock.winding && Math.Abs(r.CrystalCounterWindupRemaining(crystal)-2)<1e-8,"T20 pending hit starts another2second warning at30seconds");
            int hp=0;foreach(var actor in targets)hp+=actor.HP+actor.Barrier;
            Advance(r,2);int after=0;foreach(var actor in targets)after+=actor.HP+actor.Barrier;
            Check(hp-after==450 && !clock.winding && !clock.pending,$"T20 one second volley through restored barriers, no growing pending queue (loss={hp-after},winding={clock.winding},pending={clock.pending})");
            var copied=crystal.CrystalCounter.Copy();copied.Realtime.nextStartAtMs+=1000;
            Check(copied.Realtime.nextStartAtMs!=clock.nextStartAtMs,"T29 counter state clone owns its clock");
        }
        finally
        {crystal.CrystalCounter=old;foreach(var obj in objects)if(obj!=null)UnityEngine.Object.DestroyImmediate(obj);s.RefreshVision();}
        Debug.Log("[RealtimeV06Counter] COMPLETE checks="+checks);
    }
}
#endif
