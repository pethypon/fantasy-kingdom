#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Native state changes and independent search snapshots, without waiting on wall-clock time.</summary>
public static class SimultaneousResourceTests
{
    static int checks;
    static void Check(string label,bool ok)
    { if (!ok) throw new InvalidOperationException("[SimResources] FAIL " + label); checks++; Debug.Log("[SimResources] PASS " + label); }
    public static void Core()
    {
        checks=0;
        var settings = ScriptableObject.CreateInstance<SimultaneousSettings>();
        var root = new GameObject("Simultaneous resource fixture");
        try
        {
            Check("authored defaults",settings.enabled && settings.roundSeconds == 30 && settings.apPerSecond == 2 && settings.fatigueMaximum == 3
                && settings.fatigueRecoverySeconds == 5 && settings.summonCooldownSeconds == 15 && settings.summonAttackLockSeconds == 15 && settings.Valid);
            var copy=settings.Copy(); settings.apPerSecond=9;
            Check("match captures tuning independently",copy.apPerSecond == 2); UnityEngine.Object.DestroyImmediate(copy);
            settings.apPerSecond=2; settings.roundSeconds=float.NaN;settings.summonCooldownSeconds=float.PositiveInfinity;
            Check("nonfinite tuning rejected",!settings.Valid);settings.Sanitize();Check("nonfinite tuning corrected",settings.Valid && settings.roundSeconds==30 && settings.summonCooldownSeconds==15);
            var factions=root.AddComponent<FactionState>();
            factions.PlayerNation = new GameObject("player").AddComponent<NationState>(); factions.PlayerNation.transform.SetParent(root.transform);
            factions.EnemyNation = new GameObject("enemy").AddComponent<NationState>(); factions.EnemyNation.transform.SetParent(root.transform);
            factions.PlayerAP.Reset=factions.EnemyAP.Reset=30; factions.SetAP(Team.Player,0);factions.SetAP(Team.Enemy,29);
            var game=new GameSystems { FactionState=factions };
            var clock=new SimultaneousResourceRules();
            clock.Tick(game,settings,.75);Check("fractional second grants nothing",factions.GetAP(Team.Player)==0 && factions.GetAP(Team.Enemy)==29);
            var halfway=clock.Capture();var restored=new SimultaneousResourceRules();restored.Restore(halfway);
            restored.Tick(game,settings,.25);
            Check("saved fractional clock grants exactly once and caps AP",factions.GetAP(Team.Player)==2 && factions.GetAP(Team.Enemy)==30);
            restored.Tick(game,settings,0);restored.Tick(game,settings,double.NaN);
            Check("invalid or paused delta grants nothing",factions.GetAP(Team.Player)==2);
            var unitGO=new GameObject("fatigue actor");unitGO.transform.SetParent(root.transform);
            var unit=unitGO.AddComponent<Status>(); unit.type=Type.Unit;unit.kind=Kind.Knight;unit.team=Team.Player;unit.HP=unit.MaxHP=100;unit.Fatigue=3;
            CombatRegistry.Register(unit);
            restored.Tick(game,settings,3.99);Check("fatigue not early",unit.Fatigue==3);
            restored.Tick(game,settings,.01);Check("five seconds recovers exactly one stage",unit.Fatigue==2);
            restored.Tick(game,settings,20);Check("long frame consumes finite recovery without negative fatigue",unit.Fatigue==0 && factions.GetAP(Team.Player)==30);
            Check("bad clock save rejected",!new SimultaneousResourceRules.Snapshot {apFraction=double.NaN}.Valid);
            bool rejected=false;try { clock.Restore(new SimultaneousResourceRules.Snapshot {apFraction=2}); }catch(ArgumentException) {rejected=true;}
            Check("corrupt restore cannot mint AP",rejected);
            var rules=new SummonTurnRules();
            Check("legacy faction quota retained",rules.TryReserve(Team.Player) && rules.Remaining(Team.Player)==0 && rules.Remaining(Team.Enemy)>0);
            Check("nonfinite summon cooldown rejected",!SummonTurnRules.Valid(new SummonTurnRules.Snapshot { PlayerCooldownRemaining=double.NaN }));
            Check("old zero-cooldown saves valid",SummonTurnRules.Valid(new SummonTurnRules.Snapshot()));
            Search();
        }
        finally { UnityEngine.Object.DestroyImmediate(root);UnityEngine.Object.DestroyImmediate(settings); }
        Debug.Log("[SimResources] COMPLETE checks="+checks);
    }
    static void Search()
    {
        var attacker=new SimUnit {Id=1,Team=Team.Enemy,Kind=Kind.Knight,Type=Type.Unit,HP=100,MaxHP=100,ATK=10,Fatigue=3,FatigueRecovery=5,NormalAttacksThisTurn=16,Position=new Vector3Int(2,0,2)};
        var target=new SimUnit {Id=2,Team=Team.Player,Kind=Kind.Knight,Type=Type.Unit,HP=1000,MaxHP=1000,Position=new Vector3Int(2,0,3)};
        var board=new SimBoardState {Simultaneous=true,FatigueMaximum=3,EnemyAP=60,PlayerAP=60,EnemyAPReset=60,PlayerAPReset=60,Units=new List<SimUnit>{attacker,target},
            MapTiles=new HashSet<Vector3Int>(),EnemyCrystalPos=Vector3Int.zero,PlayerCrystalPos=new Vector3Int(7,0,7),
            EnemyBuildingCounts=new Dictionary<FacilityKind,int>(),PlayerBuildingCounts=new Dictionary<FacilityKind,int>()};
        for(int x=0;x<8;x++)for(int z=0;z<8;z++)board.MapTiles.Add(new Vector3Int(x,0,z));board.RebuildOccupied();
        var attack=new SimAction {Type=SimActionType.Attack,ActorTeam=Team.Enemy,UnitId=1,TargetUnitId=2,APCost=board.CalcAttackCost(attacker)};
        bool first=board.ApplyAction(attack);
        Check("search rejects zero-time repeated attack",first && !board.ApplyAction(attack));
        board.AdvanceSimulationTime(.75);
        Check("search allows subsequent ordinary attack after real interval",board.ApplyAction(attack) && target.HP<1000);
        Check("search fatigue stays capped",attacker.Fatigue==3);
        board.Simultaneous=false;int before=target.HP;
        Check("legacy search still enforces attack quota",!board.ApplyAction(attack) && target.HP==before);
    }
}
#endif
