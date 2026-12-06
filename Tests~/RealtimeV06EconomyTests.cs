#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

/// <summary>Controlled v0.6 economy contracts. These fixtures are not ordinary AI balance matches.</summary>
public static class RealtimeV06EconomyTests
{
    static int checks;
    static void Check(bool ok,string label)
    {if(!ok)throw new InvalidOperationException("[RealtimeV06Economy] FAIL "+label);checks++;Debug.Log("[RealtimeV06Economy] PASS "+label);}
    public static void Core()
    {
        checks=0;
        var stock=new FactionState.ResourceData();
        var output=new FacilityData.ProductionBundle{Wood=10,Stone=7,Iron=1,MagicOre=2,Wheat=3,Bread=4,Water=5};
        int[] wood={1,3,5,6,8,10},stone={1,2,3,4,5,7};
        for(int i=0;i<6;i++)
        {
            stock.AddScaled(RealtimeResourceBundle.From(output,5000));
            Check(stock.Wood==wood[i] && stock.Stone==stone[i],"T09 exact Q10/Q7 cumulative slice "+(i+1));
        }
        var full=stock.CaptureScaled();
        Check(full.Wood==300000 && full.Stone==210000 && full.Iron==30000 && full.MagicOre==60000
            && full.Wheat==90000 && full.Bread==120000 && full.Water==150000,"T09 all seven materials conserve legacy thirty-second totals");
        stock.RestoreScaled(new RealtimeResourceBundle{Wood=45000,Water=15000});
        stock.Wood-=1;Check(stock.Wood==0 && stock.CaptureScaled().Wood==15000,"T09 integer cost preserves half-unit balance");
        stock.Wood+=2;Check(stock.CaptureScaled().Wood==75000,"T09 integer reward preserves previous fraction");
        var before=stock.CaptureScaled();
        Check(!stock.TrySpendScaled(new RealtimeResourceBundle{Wood=30000,Water=30000}) && stock.CaptureScaled().Wood==before.Wood
            && stock.CaptureScaled().Water==before.Water,"T09 multi-resource failure charges nothing");
        Check(stock.TrySpendScaled(new RealtimeResourceBundle{Wood=15000,Water=15000})
            && stock.CaptureScaled().Wood==60000 && stock.CaptureScaled().Water==0,"T09 fractional recipe inputs are actually charged");
        var clone=JsonUtility.FromJson<FactionState.ResourceData>(JsonUtility.ToJson(stock));
        Check(clone.CaptureScaled().Wood==60000,"T33 serialized scaled stock survives clone");
        stock.SetWhole(new FacilityData.ProductionBundle{Wood=2});stock.AddScaled(new RealtimeResourceBundle{Wood=15000});stock.ClampScaled(2);
        Check(stock.CaptureScaled().Wood==60000 && stock.CaptureOverflowScaled().Wood==15000,"T09 capacity discards and counts fractional overflow");
        stock.SetWhole(new FacilityData.ProductionBundle{Wood=int.MaxValue});stock.AddScaled(new RealtimeResourceBundle{Wood=long.MaxValue});
        Check(stock.CaptureScaled().Wood==FactionState.ResourceData.MaximumScaled,"T09 saturated reward cannot overflow long stock");
        stock.SetWhole(new FacilityData.ProductionBundle{Wood=0});
        Check(stock.CaptureScaled().Wood==0 && stock.CaptureOverflowScaled().Wood==0,"T33 absolute migration resets old account fractions and overflow");
        Debug.Log("[RealtimeV06Economy] CORE COMPLETE checks="+checks);
    }
    public static void Run(TurnGenerator live)
    {
        Core();var settings=live.Simultaneous.Settings;int oldVersion=settings.combatVersion;settings.combatVersion=6;
        try
        {
            using(var f=new Fixture(live))
            {
                var a=f.Build("gather",new FacilityData.FacilityLevelData{HP=100,Output=new FacilityData.ProductionBundle{Wood=10}});
                f.Economy.SynchronizeRealtime(0);Check(f.Stock.Wood==0,"T09 no instant newly-built income");
                for(int i=1;i<=6;i++)f.Economy.AdvanceRealtime(i*5);
                Check(f.Stock.Wood==10,"T09 real facility adapter earns Q once in thirty seconds");
                f.Economy.FlushRealtimeActor(a,32.5);
                Check(f.Stock.CaptureScaled().Wood==325000,"T74 destruction flush retains exactly 2.5s earned production");
                a.HP=0;f.Economy.SynchronizeRealtime(32.5);f.Economy.AdvanceRealtime(60);
                Check(f.Stock.CaptureScaled().Wood==325000,"T74 destroyed actor emits no future output");
            }
            using(var f=new Fixture(live))
            {
                f.Stock.SetWhole(new FacilityData.ProductionBundle{Water=2});
                f.Build("farm",new FacilityData.FacilityLevelData{HP=100,Input=new FacilityData.ProductionBundle{Water=2},Output=new FacilityData.ProductionBundle{Wheat=5}});
                f.Economy.SynchronizeRealtime(0);for(int i=1;i<=6;i++)f.Economy.AdvanceRealtime(i*5);
                Check(f.Stock.CaptureScaled().Water==0 && f.Stock.Wheat==5,"T10 fractional water input and wheat output total exact recipe");
                f.Economy.AdvanceRealtime(35);Check(f.Stock.Wheat==5,"T10 no free output after source material exhausted");
                f.Stock.Water+=1;f.Economy.AdvanceRealtime(40);
                Check(f.Stock.CaptureScaled().Wheat==175000,"T10 recovery produces only current slice, never previous failed production debt");
            }
            using(var f=new Fixture(live))
            {
                f.Build("field",new FacilityData.FacilityLevelData{HP=100,Output=new FacilityData.ProductionBundle{Wheat=6}});
                f.Build("bakery",new FacilityData.FacilityLevelData{HP=100,Input=new FacilityData.ProductionBundle{Wheat=6},Output=new FacilityData.ProductionBundle{Bread=6}});
                f.Economy.SynchronizeRealtime(0);f.Economy.AdvanceRealtime(5);
                Check(f.Stock.Wheat==1 && f.Stock.Bread==0,"T10 same-time field output cannot supply bakery until next slice");
                f.Economy.AdvanceRealtime(10);Check(f.Stock.Wheat==1 && f.Stock.Bread==1,"T10 next slice consumes previous output once");
            }
            using(var f=new Fixture(live))
            {
                f.Build("chance",new FacilityData.FacilityLevelData{HP=100,Output=new FacilityData.ProductionBundle{Wood=6},BonusChance1=1,
                    BonusOutput1=new FacilityData.ProductionBundle{MagicOre=2}});
                f.Economy.SynchronizeRealtime(0);for(int i=1;i<=5;i++)f.Economy.AdvanceRealtime(i*5);
                Check(f.Stock.MagicOre==0,"T10 chance output is not rolled every five seconds");
                f.Economy.AdvanceRealtime(30);Check(f.Stock.MagicOre==2,"T10 one chance roll per successful thirty seconds");
            }
            using(var f=new Fixture(live))
            {
                f.Stock.SetWhole(new FacilityData.ProductionBundle{Water=4});
                f.Build("long",new FacilityData.FacilityLevelData{HP=100,ProductionIntervalTurns=2,Input=new FacilityData.ProductionBundle{Water=4},Output=new FacilityData.ProductionBundle{Iron=8}});
                f.Economy.SynchronizeRealtime(0);for(int i=1;i<=11;i++)f.Economy.AdvanceRealtime(i*5);
                Check(f.Stock.Iron==0 && f.Stock.Water==4,"T10 long recipe waits sixty active seconds");
                f.Economy.AdvanceRealtime(60);Check(f.Stock.Iron==8 && f.Stock.Water==0,"T10 long recipe input and output settle once at completion");
            }
            using(var f=new Fixture(live))
            {
                var actor=f.Unit();f.Economy.SynchronizeRealtime(0);for(int i=1;i<=5;i++)f.Economy.AdvanceRealtime(i*5);
                Check(actor.HP==100,"T11 five unpaid slices have not reached thirty-second damage threshold");
                f.Economy.AdvanceRealtime(30);Check(actor.HP==80,"T11 sixth unpaid slice applies existing direct HP20% once");
                var snapshot=f.Economy.CaptureRealtime();Check(snapshot.Valid,"T33 complete economics snapshot validates");
                string saved=JsonUtility.ToJson(snapshot);f.Economy.AdvanceRealtime(35);
                f.Economy.RestoreRealtime(JsonUtility.FromJson<EconomySystem.RealtimeEconomySnapshot>(saved));
                Check(Math.Abs(f.Economy.NextRealtimeDeadline-35)<.0001,"T33 loading keeps next unpaid deadline and does not advance time");
            }
        }
        finally{settings.combatVersion=oldVersion;}
        Debug.Log("[RealtimeV06Economy] NATIVE COMPLETE checks="+checks);
    }
    sealed class Fixture:IDisposable
    {
        public readonly R2ConstructionEconomyTests.Fixture Inner;
        public EconomySystem Economy=>Inner.Economy;
        public FactionState.ResourceData Stock=>Inner.Resources;
        readonly List<UnityEngine.Object> assets=new List<UnityEngine.Object>();
        public Fixture(TurnGenerator live)
        {
            Inner=new R2ConstructionEconomyTests.Fixture(live.Systems,Team.Player);
            typeof(FactionState).GetProperty("Simultaneous",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(Inner.State,live.Simultaneous);
            UnityEngine.Object.DestroyImmediate(Inner.Engineer.gameObject);
            Inner.State.PlayerResources.SetWhole(default);Inner.State.EnemyResources.SetWhole(default);
        }
        public Status Build(string id,FacilityData.FacilityLevelData recipe)
        {
            var definition=ScriptableObject.CreateInstance<FacilityDefinitionData>();assets.Add(definition);
            definition.definitionId="v06.economy."+id;definition.behaviourKind=FacilityKind.LoggingCamp;definition.levels=new[]{recipe};
            var go=new GameObject("v06 controlled economy "+id);go.transform.SetParent(Inner.Builder.PlayerBuildingParent);
            var actor=go.AddComponent<Status>();actor.team=Team.Player;actor.type=Type.Building;actor.facilityKind=definition.behaviourKind;
            actor.AuthoredFacility=definition;actor.Level=1;actor.MaxHP=actor.HP=100;return actor;
        }
        public Status Unit()
        {
            var data=ScriptableObject.CreateInstance<UnitData>();assets.Add(data);data.kind=Kind.Swordsman;data.useAuthoredUpkeep=true;data.upkeepIron=1;data.upkeepBread=1;
            var go=new GameObject("v06 controlled upkeep unit");go.transform.SetParent(Inner.Units.PlayerUnit);
            var actor=go.AddComponent<Status>();actor.team=Team.Player;actor.type=Type.Unit;actor.kind=Kind.Swordsman;actor.GrowthData=data;actor.MaxHP=actor.HP=100;return actor;
        }
        public void Dispose(){Inner.Dispose();foreach(var asset in assets)UnityEngine.Object.DestroyImmediate(asset);}
    }
}
#endif
