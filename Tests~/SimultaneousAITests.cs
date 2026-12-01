#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Controlled live contracts. These fixtures are not ordinary-match balance measurements.</summary>
public static class SimultaneousAITests
{
    static void Check(bool ok,string label)
    { if(!ok) throw new InvalidOperationException("[SimultaneousAI] FAIL "+label); Debug.Log("[SimultaneousAI] PASS "+label); }
    public static void Run(GameSystems game, TurnGenerator turn)
    {
        Check(turn.Simultaneous?.Enabled == true,"simultaneous runtime enabled");
        Vector3 first=default,second=default; bool found=false;
        foreach(var a in game.MapCreate.SetPos)
        {
            foreach(var b in game.MapCreate.SetPos)
                if (a.x == b.x && a.z-b.z == 1 && a.y == b.y
                    && game.MapCreate.CanTraverse(a,b)) { first=a;second=b;found=true;break; }
            if(found) break;
        }
        Check(found,"fixture uses adjacent passable terrain");
        var sourceObject = new GameObject("simultaneous enemy attack fixture");
        var targetObject = new GameObject("simultaneous player attack fixture");
        var previousSelection=turn.Context.SelectUnit;
        var previousBattleTarget=game.BattleSystem.Target;
        int previousAP=game.FactionState.GetAP(Team.Enemy);
        try
        {
            sourceObject.transform.SetParent(game.UnitSetting.EnemyUnit); sourceObject.transform.position=first;
            targetObject.transform.SetParent(game.UnitSetting.PlayerUnit); targetObject.transform.position=second;
            var actor=sourceObject.AddComponent<Status>();
            actor.team=Team.Enemy;actor.kind=Kind.Knight;actor.type=Type.Unit;actor.direction=Direction.S;
            actor.HP=actor.MaxHP=10000;actor.ATK=20;actor.Barrier=0;actor.SummonAttackLocked=false;
            var target=targetObject.AddComponent<Status>();
            target.team=Team.Player;target.kind=Kind.Scout;target.type=Type.Unit;target.direction=Direction.N;
            target.HP=target.MaxHP=10000;target.ATK=1;target.Barrier=0;target.SummonAttackLocked=false;
            turn.Context.SelectUnit=target;game.BattleSystem.SetTarget(actor);
            game.FactionState.SetAP(Team.Enemy,60);
            game.MoveGenerator.UnitPointCore();game.VisionGenerator.MarkVisionDirty();
            game.VisionGenerator.VisionPoint(game.MapCreate,game.MoveGenerator,game.CrystalSystem);
            int hp=target.HP;
            Check(game.BattleSystem.ProcessDamage(turn,actor,target) && target.HP < hp,"explicit AI attack resolves real logical damage");
            Check(turn.Context.SelectUnit==target && game.BattleSystem.Target==actor,"AI attack preserves the player's live selection and target");
            Check(!game.BattleSystem.ProcessDamage(turn,null,target),"missing actor is rejected by explicit battle entry");
            var board = new AIBoardState(game.MoveGenerator,game.AttackGenerator,game.APSystem,game.UnitSetting,
                game.CrystalSystem,game.VisionGenerator,game.BuildSystem,game.SummonSystem,game.FactionState,
                game.SubCrystalSystem,turn.Context.Turn,null,Team.Enemy);
            var executor = new AIActionExecutor(turn,game.MoveGenerator,game.AttackGenerator,game.BattleSystem,
                game.APSystem,game.SkillSystem,game.SubCrystalSystem,game.BuildSystem,game.SummonSystem,new AILearning(false));
            var attack = new AIAction {ActionType=AIActionType.Attack,Unit=actor,TargetUnit=target};
            Check(!game.BattleSystem.ProcessDamage(turn,actor,null),"explicit attack rejects a missing target");
            target.HP=0;
            Check(!game.BattleSystem.ProcessDamage(turn,actor,target),"explicit attack rejects a target killed before resolution");
            int ap=game.FactionState.GetAP(Team.Enemy),fatigue=actor.Fatigue;
            Check(!executor.Execute(attack,board) && game.FactionState.GetAP(Team.Enemy)==ap && actor.Fatigue==fatigue,
                "a target killed before AI commit spends no AP or fatigue");
            target.HP=10000; targetObject.transform.position=new Vector3(first.x+5,first.y,first.z+5);
            Check(!executor.Execute(attack,board) && game.FactionState.GetAP(Team.Enemy)==ap && actor.Fatigue==fatigue,
                "a target moving outside the attack mask spends no AP or fatigue");
            targetObject.transform.position=second;
            game.VisionGenerator.MarkVisionDirty();
            game.VisionGenerator.VisionPoint(game.MapCreate,game.MoveGenerator,game.CrystalSystem);
            int apBefore=game.FactionState.GetAP(Team.Enemy), hpBefore=target.HP;
            Check(executor.Execute(attack,board) && game.FactionState.GetAP(Team.Enemy) < apBefore && target.HP < hpBefore,
                "AI shared transaction commits legal attack once");
            int paid=game.FactionState.GetAP(Team.Enemy), afterHit=target.HP;
            Check(!executor.Execute(attack,board) && game.FactionState.GetAP(Team.Enemy)==paid && target.HP==afterHit,
                "AI same-unit interval rejects a repeated attack without double payment");
            Check(turn.Context.SelectUnit==target && game.BattleSystem.Target==actor,"rejected AI commands do not replace player interaction");
        }
        finally
        {
            turn.Context.SelectUnit=previousSelection;game.BattleSystem.SetTarget(previousBattleTarget);
            game.FactionState.SetAP(Team.Enemy,previousAP);
            UnityEngine.Object.DestroyImmediate(sourceObject);UnityEngine.Object.DestroyImmediate(targetObject);
            game.MoveGenerator.UnitPointCore();game.VisionGenerator.MarkVisionDirty();
            game.VisionGenerator.VisionPoint(game.MapCreate,game.MoveGenerator,game.CrystalSystem);
        }
    }
}
#endif
