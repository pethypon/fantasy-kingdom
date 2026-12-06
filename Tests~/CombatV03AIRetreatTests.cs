#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

/// <summary>
/// C19 controlled native candidate judgment, not a measurement of full-match retreat frequency.
/// Uses actual roster definitions, a real terrain patch and formal movement/attack candidates.
/// Only current HP/barrier are injured; maxHP/maxBarrier/ATK/masks/skills retain the real roster values.
/// </summary>
public static class CombatV03AIRetreatTests
{
    const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
    static readonly FieldInfo BoardField=typeof(AICommander).GetField("_board",Hidden);
    static readonly MethodInfo Safety=typeof(AICommander).GetMethod("ApplySimultaneousTacticalSafety",Hidden);
    static readonly MethodInfo Reserve=typeof(AICommander).GetMethod("ApplySimultaneousCombinedReservation",Hidden);
    static readonly MethodInfo Choose=typeof(AICommander).GetMethod("SelectBestAction",Hidden);
    static readonly MethodInfo Risk=typeof(AICommander).GetMethod("SimultaneousObservedRisk",Hidden);
    static int checks;
    public static bool Executed {get;private set;}
    public static string SkipReason {get;private set;}
    static void Check(bool ok,string message)
    {if(!ok)throw new InvalidOperationException("[CombatV03AIRetreat] FAIL "+message);checks++;Debug.Log("[CombatV03AIRetreat] PASS "+message);}
    static AIAction Select(AICommander commander,List<AIAction> actions)
        => (AIAction)Choose.Invoke(commander,new object[]{actions,new HashSet<string>(),null});
    static float Damage(AICommander commander,Status actor,Vector3 point)
        => (float)Risk.Invoke(commander,new object[]{actor,point});
    static bool Skip(string reason)
    {SkipReason=reason;Debug.Log("[CombatV03AIRetreat] SKIP "+reason);return false;}
    public static bool Run(TurnGenerator turn)
    {
        checks=0;Executed=false;SkipReason=null;
        if(turn?.Simultaneous?.CombatV03!=true || !turn.Simultaneous.Settings.nonCombatRecovery)
            return Skip("C19 requires the P1 recovery/tactical comparison profile.");
        var game=turn.Systems;
        if(!game.UnitSetting.UnitDataMap.ContainsKey(Kind.Knight) || !game.UnitSetting.UnitDataMap.ContainsKey(Kind.Scout)
            || !game.UnitSetting.UnitDataMap.ContainsKey(Kind.BladeSpirit)) return Skip("Native Knight/Scout/BladeSpirit definitions unavailable.");
        Vector3 center=default;bool found=false;
        var occupied=new HashSet<Vector3Int>();var originalActors=new List<Status>();CombatRegistry.Collect(originalActors);
        foreach(var actor in originalActors) if(actor!=null && actor.IsAlive) occupied.Add(GridHelper.ToGridXZ(actor.transform.position));
        foreach(var p in game.MapCreate.SetPos)
        {
            if(p.x<1 || p.z<1 || p.x>=game.MapCreate.maxX-1 || p.z>=game.MapCreate.maxZ-1)continue;
            bool clear=true;
            for(int dx=-1;dx<=1 && clear;dx++) for(int dz=-1;dz<=1;dz++)
            {
                int x=Mathf.RoundToInt(p.x)+dx,z=Mathf.RoundToInt(p.z)+dz;
                if(!game.MapCreate.TryGetHeight(x,z,out float y) || Mathf.Abs(y-p.y)>.001f
                    ||occupied.Contains(new Vector3Int(x,0,z)) || !game.MapCreate.CanTraverse(p,new Vector3(x,y,z))) {clear=false;break;}
            }
            if(clear) {center=p;found=true;break;}
        }
        if(!found)return Skip("No free flat native3x3 patch; this is not a C19 pass.");
        int previousAP=game.FactionState.GetAPData(Team.Enemy).Current;
        var objects=new List<GameObject>();AICommander commander=null;
        Status previousSelection=turn.Context.SelectUnit;
        try
        {
            var ordinary=Actor(game,Kind.Knight,Team.Enemy,center,Direction.N,objects);
            int nativeBarrierMaximum=ordinary.MaxBarrier;
            ordinary.HP=1;ordinary.Barrier=0;
            // This genuine Scout supplies the known retreat tile without revealing unexplored cells by hand.
            Actor(game,Kind.Scout,Team.Enemy,center+Vector3.left+Vector3.back,Direction.N,objects);
            // One real Knight on a front diagonal leaves a legal flank/back escape for ordinary masks.
            // It threatens HP1 after the injured barrier is depleted, without raising its real ATK.
            var opponent=Actor(game,Kind.Knight,Team.Player,center+Vector3.right+Vector3.forward,Direction.S,objects);
            Refresh(game);game.FactionState.SetAP(Team.Enemy,30);
            commander=Commander(turn);
            var board=Board(game,turn);board.Governor=commander.StrategicGovernor;board.ReconThreatLevel=100;BoardField.SetValue(commander,board);
            var actions=Candidates(ordinary,board);
            bool opportunity=false;
            // Use actual visibility and masks to establish the fixture, rather than assuming a backward move.
            foreach(int lateral in new[]{1,-1,0})
            {
                opponent.transform.position=center+new Vector3(lateral,0,1);Refresh(game);board.Refresh();
                actions=Candidates(ordinary,board);foreach(var action in actions)action.Score=0;
                Safety.Invoke(commander,new object[]{actions}); // clears per-decision risk caches after this setup relocation
                bool attack=false,escape=false;
                foreach(var action in actions)
                {
                    if(action.ActionType==AIActionType.Attack && action.TargetUnit==opponent)attack=true;
                    if(action.ActionType==AIActionType.Move && board.IsTerrainKnown(action.TargetPos)
                        && game.MapCreate.IsLegalMove(ordinary,ordinary.transform.position,action.TargetPos)
                        && Damage(commander,ordinary,action.TargetPos)<ordinary.HP)escape=true;
                }
                if(attack && escape && Damage(commander,ordinary,ordinary.transform.position)>=ordinary.HP) {opportunity=true;break;}
            }
            if(!opportunity)return Skip("Actual Knight masks/visibility on this patch supplied no simultaneously lethal threat and known safe one-step escape; no C19 pass.");
            int attacks=0,moves=0;foreach(var action in actions){if(action.ActionType==AIActionType.Attack)attacks++;if(action.ActionType==AIActionType.Move)moves++;action.Score=10;}
            Check(ordinary.HP<ordinary.MaxHP*.4f && ordinary.MaxHP==game.UnitSetting.UnitDataMap[Kind.Knight].FixedMaxHP
                && ordinary.ATK==game.UnitSetting.UnitDataMap[Kind.Knight].FixedATK,
                "ordinary injured Knight retains the actual roster ATK and maxHP");
            Check(ordinary.Barrier==0 && ordinary.MaxBarrier==nativeBarrierMaximum,"injured current barrier is0 while the actual maximum barrier remains unchanged");
            Check(attacks>0 && moves>0,"formal observed attack and one-step movement candidates both exist");
            float current=Damage(commander,ordinary,ordinary.transform.position);
            Check(current>=ordinary.HP,"visible native enemy attacks predict lethal incoming HP loss after protections");
            bool safe=false;
            foreach(var action in actions) if(action.ActionType==AIActionType.Move && board.IsTerrainKnown(action.TargetPos)
                && game.MapCreate.IsLegalMove(ordinary,ordinary.transform.position,action.TargetPos) && Damage(commander,ordinary,action.TargetPos)<ordinary.HP) safe=true;
            Check(safe,"a known legal one-step escape exists without relaxing the movement mask");
            Safety.Invoke(commander,new object[]{actions});Reserve.Invoke(commander,new object[]{actions});
            var chosen=Select(commander,actions);
            Check(chosen!=null && chosen.ActionType==AIActionType.Move && chosen.Unit==ordinary
                && game.MapCreate.IsLegalMove(ordinary,ordinary.transform.position,chosen.TargetPos) && Damage(commander,ordinary,chosen.TargetPos)<ordinary.HP,
                "actual tactical safety/reservation/selector choose a safe legal move from controlled equal-base-score candidates");
            Check(turn.Context.SelectUnit==previousSelection,"AI candidate judgment does not take the player's selection");
            // The AP-shortage fixture has already used any legitimate Scout free-action rights.
            SpecialSkillRuntime.ConsumeFreeAP(ordinary,true);SpecialSkillRuntime.ConsumeFreeAP(ordinary,false);
            game.FactionState.SetAP(Team.Enemy,0);board.Refresh();
            var unfunded=Candidates(ordinary,board);bool empty=true;
            for(int attempt=0;attempt<5;attempt++) empty &= Select(commander,unfunded)==null;
            Check(unfunded.Count==0 && empty && game.FactionState.GetAPData(Team.Enemy).Current==0,
                "zero AP yields no funded normal move/attack choice and repeated selection spends nothing (not a full-runtime retry test)");
            UnityEngine.Object.DestroyImmediate(ordinary.gameObject);
            var sacrifice=Actor(game,Kind.BladeSpirit,Team.Enemy,center,Direction.N,objects);
            Refresh(game);game.FactionState.SetAP(Team.Enemy,30);
            board=Board(game,turn);board.Governor=commander.StrategicGovernor;board.ReconThreatLevel=100;BoardField.SetValue(commander,board);
            actions=Candidates(sacrifice,board);attacks=0;
            foreach(var offset in new[]{new Vector3(0,0,1),new Vector3(1,0,1),new Vector3(-1,0,1),Vector3.left,Vector3.right,Vector3.back,new Vector3(1,0,-1)})
            {
                opponent.transform.position=center+offset;Refresh(game);board.Refresh();
                actions=Candidates(sacrifice,board);attacks=0;
                foreach(var action in actions){action.Score=action.ActionType==AIActionType.Attack?10:0;if(action.ActionType==AIActionType.Attack)attacks++;}
                if(attacks>0)break;
            }
            if(attacks==0)return Skip("Native BladeSpirit has no legal attack in this terrain/facing; ordinary retreat was tested but disposable-role selection remains partial.");
            var baseline=new List<float>();foreach(var action in actions)baseline.Add(action.Score);
            Safety.Invoke(commander,new object[]{actions});Reserve.Invoke(commander,new object[]{actions});
            bool unchanged=true;for(int i=0;i<actions.Count;i++)unchanged &= actions[i].Score==baseline[i];
            Check(unchanged,"disposable BladeSpirit does not receive the ordinary wounded-retreat bonus or AP hold penalty");
            chosen=Select(commander,actions);
            Check(chosen!=null && chosen.ActionType==AIActionType.Attack && chosen.Unit==sacrifice,
                "actual selector retains the disposable unit's useful legal attack");
            Executed=true;
            Debug.Log("[CombatV03AIRetreat] COMPLETE checks="+checks+" scope=controlled native candidate judgment; threat100/no mistake; controlled base scores; not whole-match retreat/formation proof");
            return true;
        }
        finally
        {
            commander?.StopSimultaneous(false);commander?.ReleaseRuntimeReferences();
            foreach(var obj in objects)if(obj!=null)UnityEngine.Object.DestroyImmediate(obj);
            game.FactionState.SetAP(Team.Enemy,previousAP);turn.Context.SelectUnit=previousSelection;
            Refresh(game);
        }
    }
    static AICommander Commander(TurnGenerator turn)
    {
        var s=turn.Systems;
        return new AICommander(turn,s.MoveGenerator,s.AttackGenerator,s.BattleSystem,s.VisionGenerator,s.APSystem,s.UnitSetting,
            s.CrystalSystem,s.MapCreate,MajorPersonality.Intellect,s.BuildSystem,s.SummonSystem,s.FactionState,
            s.SkillSystem,s.SubCrystalSystem,100,12345,Team.Enemy);
    }
    static AIBoardState Board(GameSystems s,TurnGenerator turn)
    {
        var b=new AIBoardState(s.MoveGenerator,s.AttackGenerator,s.APSystem,s.UnitSetting,s.CrystalSystem,s.VisionGenerator,
            s.BuildSystem,s.SummonSystem,s.FactionState,s.SubCrystalSystem,turn.Context.Turn,null,Team.Enemy);
        b.SpecialSystems=s;b.MapCreate=s.MapCreate;b.DungeonSystem=s.DungeonSystem;return b;
    }
    static List<AIAction> Candidates(Status actor,AIBoardState board)
    {
        var result=new List<AIAction>();AIActionGenerator.GenerateMoveCandidates(actor,board,result);AIActionGenerator.GenerateAttackCandidates(actor,board,result);return result;
    }
    static Status Actor(GameSystems game,Kind kind,Team team,Vector3 point,Direction direction,List<GameObject> created)
    {
        var obj=new GameObject("C19 native "+team+" "+kind);created.Add(obj);
        obj.transform.SetParent(team==Team.Enemy?game.UnitSetting.EnemyUnit:game.UnitSetting.PlayerUnit);obj.transform.position=point;
        var actor=obj.AddComponent<Status>();UnitRegistry.Instance?.Unregister(actor);actor.kind=kind;actor.team=team;actor.type=Type.Unit;actor.direction=direction;
        var definition=game.UnitSetting.UnitDataMap[kind];definition.ApplyToStatus(actor,1);definition.InitializeAbilities(actor);
        UnitRegistry.Instance?.Register(actor);CombatRegistry.Register(actor);return actor;
    }
    static void Refresh(GameSystems game){game.MoveGenerator.UnitPointCore();game.VisionGenerator.MarkVisionDirty();game.RefreshVision();}
}
#endif
