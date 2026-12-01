#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

/// <summary>Controlled native recruitment transactions with explicitly granted stock, not balance evidence.</summary>
public static class SimultaneousSummonTests
{
    const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    static int checks;
    static void Check(bool ok,string label)
    { if(!ok) throw new InvalidOperationException("[SimSummon] FAIL "+label); checks++;Debug.Log("[SimSummon] PASS "+label); }
    public static void Run(TurnGenerator turn)
    {
        checks=0;
        Check(turn?.Simultaneous?.Enabled == true && !turn.Simultaneous.Paused,"native simultaneous fixture is active");
        using(var fixture=new Fixture(turn))
        foreach(var team in new[] {Team.Player,Team.Enemy})
        {
            fixture.Prepare(team);
            Cooldown(fixture,team);
            fixture.Prepare(team);
            Unlimited(fixture,team);
        }
        Debug.Log("[SimSummon] COMPLETE artificial-stock native checks="+checks);
    }
    static void Cooldown(Fixture f,Team team)
    {
        var runtime=f.Turn.Simultaneous;
        runtime.Settings.summonPolicy=SimultaneousSummonPolicy.Cooldown;
        f.Summon.RestoreTurnRules(new SummonTurnRules.Snapshot());
        var cells=f.Cells(team);
        var main=cells.First(c=>f.Game.MapCreate.InHomeRows(c.z,team));
        var forward=cells.First(c=>!f.Game.MapCreate.InHomeRows(c.z,team));
        int ap=f.Game.FactionState.GetAP(team),souls=f.Souls(team);
        string resources=f.Resources(team);
        var rules=f.Summon.CaptureTurnRules();
        Check(!f.Summon.AISummonUnit(new Vector3Int(-1,0,-1),f.Data,team) && f.Resources(team)==resources
            && f.Game.FactionState.GetAP(team)==ap && f.Souls(team)==souls && Equal(rules,f.Summon.CaptureTurnRules()),
            team+" failed destination consumes neither costs nor cooldown");
        Check(f.Summon.AISummonUnit(main,f.Data,team),team+" main-homeland summon succeeds");
        Check(f.Game.FactionState.GetAP(team)==ap-f.Data.costAP && f.Souls(team)==souls-f.Summon.Rewards.Cost(f.Data),
            team+" cooldown mode charges normal AP and souls once");
        var actor=f.Actors(team).First(a=>!f.InitialActors.Contains(a) && GridHelper.MatchXZ(a.transform.position,main));
        var opponent=f.Actors(team==Team.Player?Team.Enemy:Team.Player).First();
        Check(actor.SummonAttackLocked && SummonTurnRules.ModeBlocked(actor,false)
            && SummonTurnRules.DamageBlocked(actor,opponent,HpChangeCause.Skill)
            && SummonTurnRules.DamageBlocked(actor,opponent,HpChangeCause.Counter),team+" newborn cannot normally attack or emit offensive skill/counter damage");
        ap=f.Game.FactionState.GetAP(team);resources=f.Resources(team);souls=f.Souls(team);
        Check(!f.Summon.AISummonUnit(forward,f.Data,team) && f.Game.FactionState.GetAP(team)==ap && f.Resources(team)==resources && f.Souls(team)==souls,
            team+" forward-outpost summon shares the main-origin cooldown");
        var saved=JsonUtility.FromJson<SummonTurnRules.Snapshot>(JsonUtility.ToJson(f.Summon.CaptureTurnRules()));
        double remaining=team==Team.Player?saved.PlayerCooldownRemaining:saved.EnemyCooldownRemaining;
        Check(Math.Abs(remaining-runtime.Settings.summonCooldownSeconds)<.0001,team+" success starts exactly one faction cooldown");
        actor.ResetTurnFlags();
        Check(SummonTurnRules.AttackLocked(actor),team+" native owner-turn flag reset cannot release the 15-second attack lock");
        f.Summon.BeginOwnerTurn(team);
        Check(f.Summon.RemainingSummons(team)==0,team+" common-round quota reset does not bypass real-time cooldown");
        f.Elapsed(runtime.Elapsed+7);
        var intermediate=JsonUtility.FromJson<SummonTurnRules.Snapshot>(JsonUtility.ToJson(f.Summon.CaptureTurnRules()));
        double shortWait=team==Team.Player?intermediate.PlayerCooldownRemaining:intermediate.EnemyCooldownRemaining;
        Check(Math.Abs(shortWait-(remaining-7))<.0001,team+" cooldown advances only by game elapsed time");
        Check(SummonTurnRules.AttackLocked(actor) && SummonTurnRules.DamageBlocked(actor,opponent,HpChangeCause.Skill),
            team+" seven seconds still prohibits offensive skill damage");
        f.Summon.RestoreTurnRules(intermediate);
        Check(f.Summon.RemainingSummons(team)==0,team+" saved remaining cooldown restores without granting a slot");
        f.Elapsed(runtime.Elapsed+shortWait-.001);
        Check(SummonTurnRules.AttackLocked(actor),team+" 15-second attack wait is not released early");
        f.Elapsed(runtime.Elapsed+.001);
        Check(!SummonTurnRules.AttackLocked(actor) && !SummonTurnRules.DamageBlocked(actor,opponent,HpChangeCause.Skill)
            && !SummonTurnRules.DamageBlocked(actor,opponent,HpChangeCause.Counter),team+" exactly 15 seconds releases normal skill and counter restrictions");
        Check(f.Summon.RemainingSummons(team)>0 && f.Summon.AISummonUnit(forward,f.Data,team),team+" cooldown expiry permits an outpost-origin summon");
        Check(SummonTurnRules.Valid(intermediate),team+" cooldown snapshot is accepted by save validation");
    }
    static void Unlimited(Fixture f,Team team)
    {
        f.Turn.Simultaneous.Settings.summonPolicy=SimultaneousSummonPolicy.DoubleAPUnlimited;
        f.Summon.RestoreTurnRules(new SummonTurnRules.Snapshot());
        var cells=f.Cells(team);
        var selected=new List<Vector3Int> {cells.First(c=>f.Game.MapCreate.InHomeRows(c.z,team)),cells.First(c=>!f.Game.MapCreate.InHomeRows(c.z,team))};
        selected.Add(cells.First(c=>!selected.Contains(c)));
        Check(f.Summon.SummonAPCost(f.Data)==2*f.Data.costAP,team+" unlimited mode quotes exactly doubled AP");
        for(int i=0;i<selected.Count;i++)
        {
            int ap=f.Game.FactionState.GetAP(team),souls=f.Souls(team);
            Check(f.Summon.AISummonUnit(selected[i],f.Data,team) && f.Game.FactionState.GetAP(team)==ap-2*f.Data.costAP
                && f.Souls(team)==souls-f.Summon.Rewards.Cost(f.Data),team+" unlimited native summon "+(i+1)+" charges once without round quota");
        }
        var newborns=f.Actors(team).Where(a=>!f.InitialActors.Contains(a)).ToArray();
        Check(newborns.Length==3 && newborns.All(SummonTurnRules.AttackLocked),team+" AP-double recruits share the same newborn attack lock");
        foreach(var newborn in newborns)newborn.ResetTurnFlags();
        Check(newborns.All(SummonTurnRules.AttackLocked),team+" AP-double lock survives owner-turn flag resets");
        double start=f.Turn.Simultaneous.Elapsed;
        f.Elapsed(start+f.Turn.Simultaneous.Settings.summonAttackLockSeconds-.001);
        Check(newborns.All(SummonTurnRules.AttackLocked),team+" AP-double attack lock does not release early");
        f.Elapsed(start+f.Turn.Simultaneous.Settings.summonAttackLockSeconds);
        Check(newborns.All(a=>!SummonTurnRules.AttackLocked(a)),team+" AP-double recruits can attack after15seconds in the same round");
        var after=f.Summon.CaptureTurnRules();
        Check(f.Summon.RemainingSummons(team)>0 && after.PlayerCooldownRemaining==0 && after.EnemyCooldownRemaining==0,
            team+" repeated summons impose no time cooldown");
        int before=f.Game.FactionState.GetAP(team);string resources=f.Resources(team);int soulStock=f.Souls(team);
        Check(!f.Summon.AISummonUnit(selected[0],f.Data,team) && before==f.Game.FactionState.GetAP(team)
            && resources==f.Resources(team) && soulStock==f.Souls(team),team+" occupied target fails without partial payment");
        var empty=f.Cells(team).First();f.Game.FactionState.SetAP(team,0);
        resources=f.Resources(team);soulStock=f.Souls(team);after=f.Summon.CaptureTurnRules();
        Check(!f.Summon.AISummonUnit(empty,f.Data,team) && f.Game.FactionState.GetAP(team)==0 && resources==f.Resources(team)
            && soulStock==f.Souls(team) && Equal(after,f.Summon.CaptureTurnRules()),team+" insufficient doubled AP consumes nothing");
    }
    static bool Equal(SummonTurnRules.Snapshot a,SummonTurnRules.Snapshot b) => JsonUtility.ToJson(a)==JsonUtility.ToJson(b);
    sealed class Fixture : IDisposable
    {
        public readonly TurnGenerator Turn;
        public GameSystems Game=>Turn.Systems;
        public SummonSystem Summon=>Game.SummonSystem;
        public readonly HashSet<Status> InitialActors;
        public readonly UnitData Data;
        readonly string playerNation,enemyNation;
        readonly int playerSouls,enemySouls;
        readonly double elapsed;
        readonly SimultaneousSummonPolicy policy;
        readonly SummonTurnRules.Snapshot summonState;
        readonly UnityEngine.Random.State random;
        readonly HashSet<Vector3Int> playerExplored,enemyExplored;
        readonly List<Status> outposts=new List<Status>();
        public Fixture(TurnGenerator turn)
        {
            Turn=turn; elapsed=turn.Simultaneous.Elapsed;policy=turn.Simultaneous.Settings.summonPolicy;
            random=UnityEngine.Random.state;summonState=Summon.CaptureTurnRules();
            playerNation=JsonUtility.ToJson(Game.FactionState.PlayerNation);enemyNation=JsonUtility.ToJson(Game.FactionState.EnemyNation);
            playerSouls=Souls(Team.Player);enemySouls=Souls(Team.Enemy);
            InitialActors=new HashSet<Status>(Actors(Team.Player).Concat(Actors(Team.Enemy)));
            playerExplored=new HashSet<Vector3Int>(Game.VisionGenerator.PlayerExplored);enemyExplored=new HashSet<Vector3Int>(Game.VisionGenerator.EnemyExplored);
            Data=Game.UnitSetting.UnitDataMap[Kind.Scout];
        }
        public int Souls(Team team)=>Summon.Rewards.Account(team).souls;
        public string Resources(Team team)=>JsonUtility.ToJson(Game.FactionState.GetResources(team));
        public Status[] Actors(Team team)=>(team==Team.Player?Game.UnitSetting.PlayerUnit:Game.UnitSetting.EnemyUnit).GetComponentsInChildren<Status>();
        public List<Vector3Int> Cells(Team team)=>Summon.AIGetSummonablePositions(team);
        public void Elapsed(double value)=>typeof(SimultaneousRuntime).GetProperty("Elapsed").SetValue(Turn.Simultaneous,value);
        public void Prepare(Team team)
        {
            RemoveSpawned();
            Elapsed(elapsed);
            Summon.RestoreTurnRules(new SummonTurnRules.Snapshot());
            Game.FactionState.SetAP(team,APSystem.MaximumAP);
            var r=Game.FactionState.GetResources(team);
            r.Wood=r.Stone=r.Iron=r.MagicOre=r.Water=r.Bread=10000;r.Citizen=100;
            Summon.Rewards.Account(team).souls=Summon.Rewards.settings.soulCap;
            var visible=(HashSet<Vector3Int>)(team==Team.Player?Game.VisionGenerator.PlayerVisionBox:Game.VisionGenerator.EnemyVisionBox);
            foreach(var tile in Game.MapCreate.SetPos)visible.Add(GridHelper.ToGridXZ(tile));
            if (!outposts.Any(o=>o!=null && o.IsAlive && o.team==team))
            {
                var candidates=Game.MapCreate.SetPos.Select(GridHelper.ToGrid).Where(c=>Game.SubCrystalSystem.CanPlaceSubCrystal(c,team)).ToList();
                Check(candidates.Count>0,team+" controlled fixture has a legal visible neutral outpost site");
                var outpost=Game.BuildSystem.PlaceBuildingForLoad(candidates[0],FacilityKind.SubCrystal,team);
                Check(outpost!=null && outpost.IsAlive,team+" controlled fixture restores an actual outpost");outposts.Add(outpost);
            }
            Game.MoveGenerator.UnitPointCore();Game.RefreshVision();
            Check(Cells(team).Count>=4 && Cells(team).Any(c=>!Game.MapCreate.InHomeRows(c.z,team)),team+" native summon candidates include home and forward territory");
        }
        void RemoveSpawned()
        {
            foreach(var actor in Actors(Team.Player).Concat(Actors(Team.Enemy)).Where(a=>!InitialActors.Contains(a)).ToArray())
            {
                UnitRegistry.Instance?.Unregister(actor);
                var root=(GameObject)typeof(Status).GetField("runtimeSpawnRoot",Hidden).GetValue(actor);
                UnityEngine.Object.DestroyImmediate(root!=null?root:actor.gameObject);
            }
            Game.MoveGenerator.UnitPointCore();
        }
        public void Dispose()
        {
            RemoveSpawned();
            foreach(var outpost in outposts) if(outpost!=null && outpost.gameObject.activeSelf)Game.SubCrystalSystem.DestroyBuilding(outpost);
            Elapsed(elapsed);Turn.Simultaneous.Settings.summonPolicy=policy;Summon.RestoreTurnRules(summonState);
            JsonUtility.FromJsonOverwrite(playerNation,Game.FactionState.PlayerNation);JsonUtility.FromJsonOverwrite(enemyNation,Game.FactionState.EnemyNation);
            Summon.Rewards.player.souls=playerSouls;Summon.Rewards.enemy.souls=enemySouls;
            Game.MoveGenerator.UnitPointCore();Game.RefreshVision();
            var pe=(HashSet<Vector3Int>)Game.VisionGenerator.PlayerExplored;pe.Clear();pe.UnionWith(playerExplored);
            var ee=(HashSet<Vector3Int>)Game.VisionGenerator.EnemyExplored;ee.Clear();ee.UnionWith(enemyExplored);
            UnityEngine.Random.state=random;
        }
    }
}
#endif
