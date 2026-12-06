#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

/// <summary>Controlled P2 native commands; supplied test actors use actual unit stats and different authored movement masks.</summary>
public static class CombatV03GroupMovementTests
{
    const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
    static int checks;
    sealed class FixtureUnavailable:Exception{public FixtureUnavailable(string reason):base(reason){}}
    static void Check(bool ok,string label)
    {if(!ok)throw new InvalidOperationException("[CombatV03Groups] FAIL "+label);checks++;Debug.Log("[CombatV03Groups] PASS "+label);}
    public static void Run(TurnGenerator turn)
    {
        checks=0;Check(turn?.Simultaneous?.CombatV03==true&&turn.CurrentState is PlayerMove,"P2 uses the live P0/P1 single-unit movement engine");
        Fixture prepared;
        try{prepared=new Fixture(turn);}
        catch(FixtureUnavailable failure){Debug.Log("[CombatV03Groups] SKIP "+failure.Message);return;}
        using(var f=prepared)
        {
            var game=turn.Systems;var clock=turn.Simultaneous;var selected=f.Groups.Selection.Selected;
            Vector3 firstFrom=f.First.transform.position,secondFrom=f.Second.transform.position;
            var plan=SimultaneousSelectionGroups.PlanMovement(game,selected,f.First,f.Goal,clock.AvailableAP(Team.Player));
            Check(plan.Count==2&&plan[0].Actor==f.First&&GridHelper.MatchXZ(plan[0].Destination,GridHelper.ToGridXZ(f.Goal)),"C24 primary receives the requested legal cell first");
            Check(!GridHelper.MatchXZ(plan[0].Destination,GridHelper.ToGridXZ(plan[1].Destination)),"C24 no duplicate cell allocation");
            int total=0;foreach(var order in plan)
            {
                Check(game.MapCreate.IsLegalMove(order.Actor,order.From,order.Destination)
                    &&order.QuotedCost==game.APSystem.CalcCost(APSystem.ActionType.Move,order.Actor,order.From,order.Destination),
                    "C24 each distinct movement mask and official AP quote are preserved "+order.Actor.kind);
                total+=order.QuotedCost;
            }
            var limited=SimultaneousSelectionGroups.PlanMovement(game,selected,f.First,f.Goal,plan[0].QuotedCost);
            Check(limited.Count==1&&limited[0].Actor==f.First,"C24 insufficient AP stops unfunded actors without free moves");
            var blocker=f.Block(f.Goal);
            var occupiedPlan=SimultaneousSelectionGroups.PlanMovement(game,selected,f.First,f.Goal,30);
            bool entersOccupied=false;foreach(var order in occupiedPlan)entersOccupied|=GridHelper.MatchXZ(order.Destination,GridHelper.ToGridXZ(f.Goal));
            Check(!entersOccupied,"C24 current occupancy prevents assigning the blocked destination");
            int rawAP=game.FactionState.PlayerAP.Current;
            bool stale=(bool)typeof(UnitClick).GetMethod("TryGroupSingleMove",Hidden).Invoke(game.UnitClick,new object[]{f.First,f.Goal});
            Check(!stale&&game.FactionState.PlayerAP.Current==rawAP&&f.First.transform.position==firstFrom,
                "C24 enemy arrival after planning fails final validation without payment");
            Check(turn.Context.SelectUnit==f.First&&((PlayerMove)turn.CurrentState).SelectedUnit==f.First,"C24 rejected member move preserves primary selection");
            var sight=(HashSet<Vector3Int>)game.VisionGenerator.PlayerVisionBox;
            var savedSight=new HashSet<Vector3Int>(sight);
            try
            {
                sight.RemoveWhere(cell=>cell.x==Mathf.RoundToInt(f.Goal.x)&&cell.z==Mathf.RoundToInt(f.Goal.z));
                Check(!game.VisionGenerator.IsActorVisibleTo(Team.Player,blocker),"C24 fixture hides the hostile occupant from logical player vision");
                var blindPlan=SimultaneousSelectionGroups.PlanMovement(game,selected,f.First,f.Goal,30);
                Check(blindPlan.Count>0&&blindPlan[0].Actor==f.First&&GridHelper.MatchXZ(blindPlan[0].Destination,GridHelper.ToGridXZ(f.Goal)),
                    "C24 unseen hostile occupancy cannot secretly redirect the planned primary destination");
                bool blind=(bool)typeof(UnitClick).GetMethod("TryGroupSingleMove",Hidden).Invoke(game.UnitClick,new object[]{f.First,f.Goal});
                Check(!blind&&game.FactionState.PlayerAP.Current==rawAP&&f.First.transform.position==firstFrom,
                    "C24 blind occupied-cell attempt is rejected by the ordinary final commit without payment");
            }
            finally{sight.Clear();sight.UnionWith(savedSight);game.VisionGenerator.MarkVisionDirty();game.RefreshVision();}
            UnityEngine.Object.DestroyImmediate(blocker.gameObject);game.MoveGenerator.UnitPointCore();game.RefreshVision();
            int moved=f.Groups.ExecuteGroupMove(f.Goal);
            Check(moved==2&&game.FactionState.PlayerAP.Current==rawAP-total,"C24 native group command settles each legal move once");
            Check(game.MapCreate.IsLegalMove(f.First,firstFrom,f.First.transform.position)
                &&game.MapCreate.IsLegalMove(f.Second,secondFrom,f.Second.transform.position)
                &&!GridHelper.MatchXZ(f.First.transform.position,GridHelper.ToGridXZ(f.Second.transform.position)),"C24 real actor positions obey both movement patterns with unique occupancy");
            Check(f.First.Fatigue==1+GameConstants.GetExtraFatiguePerAction(f.First.kind)
                &&f.Second.Fatigue==1+GameConstants.GetExtraFatiguePerAction(f.Second.kind),"C24 each successful member receives normal fatigue");
            Check(turn.Context.SelectUnit==f.First&&((PlayerMove)turn.CurrentState).SelectedUnit==f.First&&UnitPanelUI.SelectedStatus==f.First,
                "C24 secondary execution cannot steal selected actor or status panel");
            clock.Settings.groupMovement=false;rawAP=game.FactionState.PlayerAP.Current;var location=f.First.transform.position;
            Check(f.Groups.ExecuteGroupMove(f.Goal)==0&&game.FactionState.PlayerAP.Current==rawAP&&f.First.transform.position==location,
                "C24 disabled comparison option issues no commands");
        }
        Debug.Log("[CombatV03Groups] COMPLETE checks="+checks);
    }
    sealed class Fixture:IDisposable
    {
        readonly TurnGenerator turn;readonly PlayerMove move;readonly string settings;readonly int ap;
        readonly Status contextSelection,moveSelection,panelSelection;readonly Vector3 selectedPosition;readonly bool menu;
        readonly List<GameObject> objects=new List<GameObject>();readonly List<UnityEngine.Object> definitions=new List<UnityEngine.Object>();
        public readonly Status First,Second;public readonly Vector3 Goal;public readonly SimultaneousSelectionGroups Groups;
        public Fixture(TurnGenerator owner)
        {
            turn=owner;move=(PlayerMove)owner.CurrentState;settings=JsonUtility.ToJson(turn.Simultaneous.Settings);ap=turn.Systems.FactionState.PlayerAP.Current;
            contextSelection=turn.Context.SelectUnit;moveSelection=move.SelectedUnit;panelSelection=UnitPanelUI.SelectedStatus;selectedPosition=move.SelectedUnitPosition;menu=move.MenuSwitch;
            turn.Simultaneous.Settings.groupsEnabled=true;turn.Simultaneous.Settings.groupMovement=true;
            turn.Systems.MoveGenerator.UnitPointCore();
            var occupiedFixtureCells=new HashSet<Vector3Int>();
            var existingActors=new List<Status>();CombatRegistry.Collect(existingActors);
            foreach(var actor in existingActors)occupiedFixtureCells.Add(GridHelper.ToGridXZ(actor.transform.position));
            Vector3 first=default,second=default,goal=default;bool found=false;
            foreach(var p in turn.Systems.MapCreate.SetPos)
            {
                bool clear=true;
                for(int x=0;x<4&&clear;x++)for(int z=0;z<3&&clear;z++)
                {
                    if(!turn.Systems.MapCreate.TryGetHeight((int)p.x+x,(int)p.z+z,out float y)||y!=p.y
                        ||occupiedFixtureCells.Contains(new Vector3Int((int)p.x+x,0,(int)p.z+z))
                        ||turn.Systems.MoveGenerator.IsOccupied(turn.Systems.MoveGenerator.Cell(new Vector3(p.x+x,y,p.z+z))))clear=false;
                }
                if(!clear)continue;
                var q=p+new Vector3(2,0,1);var destination=p+Vector3.right;
                if(!turn.Systems.MapCreate.CanTraverse(p,destination)||!turn.Systems.MapCreate.CanTraverse(q,p+new Vector3(1,0,2)))continue;
                first=p;second=q;goal=destination;found=true;break;
            }
            if(!found)
            {
                JsonUtility.FromJsonOverwrite(settings,turn.Simultaneous.Settings);
                throw new FixtureUnavailable("No free flat4x3 native terrain patch for the controlled distinct-mask fixture; C24 was not executed.");
            }
            Check(found,"native fixture has a free flat patch for distinct one-step masks");Goal=goal;
            First=Create(Kind.Knight,first,false);Second=Create(Kind.Scout,second,true);
            turn.Systems.FactionState.SetAP(Team.Player,30);turn.Systems.VisionGenerator.MarkVisionDirty();turn.Systems.MoveGenerator.UnitPointCore();turn.Systems.RefreshVision();
            move.SelectedUnit=First;move.SelectedUnitPosition=First.transform.position;move.MenuSwitch=true;turn.Context.SelectUnit=First;
            turn.Systems.UnitClick.UC(move,turn,turn.Systems.AttackGenerator);
            Groups=turn.Systems.UnitClick.GetComponent<SimultaneousSelectionGroups>();Groups.Selection.Select(First,false);Groups.Selection.Select(Second,true);
        }
        Status Create(Kind kind,Vector3 point,bool diagonal)
        {
            var pattern=ScriptableObject.CreateInstance<BoardActionProfile>();definitions.Add(pattern);pattern.actionType=ActorActionType.All;
            pattern.movement.useCustom=pattern.vision.useCustom=true;pattern.movement.directionIndependent=pattern.vision.directionIndependent=true;
            for(int x=-1;x<=1;x++)for(int z=-1;z<=1;z++)if(diagonal?x!=0&&z!=0:Math.Abs(x)+Math.Abs(z)==1)pattern.movement.SetCell(x+3,z+3,true);
            for(int x=0;x<8;x++)for(int z=0;z<8;z++)pattern.vision.SetCell(x,z,true);
            var data=UnityEngine.Object.Instantiate(turn.Systems.UnitSetting.UnitDataMap[kind]);definitions.Add(data);data.actionProfile=pattern;data.specialSkill=null;
            data.useAuthoredAbilities=true;data.authoredPassive=PassiveSkill.None;data.authoredSpecialAbility=SpecialAbility.None;data.authoredSkillId=-1;
            var go=new GameObject("P2 movement "+kind);objects.Add(go);go.transform.SetParent(turn.Systems.UnitSetting.PlayerUnit);go.transform.position=point;
            var actor=go.AddComponent<Status>();UnitRegistry.Instance?.Unregister(actor);actor.kind=kind;actor.team=Team.Player;actor.type=Type.Unit;actor.direction=Direction.N;
            data.ApplyToStatus(actor,1);data.InitializeAbilities(actor);
            actor.Special.scoutFreeMoveUsed=true;actor.Special.scoutMoveUsedScope=AbilityResetScope.Lifetime;
            UnitRegistry.Instance?.Register(actor);CombatRegistry.Register(actor);return actor;
        }
        public Status Block(Vector3 point)
        {
            var go=new GameObject("P2 enemy occupancy fixture");objects.Add(go);go.transform.SetParent(turn.Systems.UnitSetting.EnemyUnit);go.transform.position=point;
            var actor=go.AddComponent<Status>();UnitRegistry.Instance?.Unregister(actor);actor.kind=Kind.Knight;actor.team=Team.Enemy;actor.type=Type.Unit;
            var native=turn.Systems.UnitSetting.UnitDataMap[Kind.Knight];native.ApplyToStatus(actor,1);native.InitializeAbilities(actor);UnitRegistry.Instance?.Register(actor);CombatRegistry.Register(actor);
            turn.Systems.MoveGenerator.UnitPointCore();return actor;
        }
        public void Dispose()
        {
            Groups?.Selection.Clear();
            foreach(var go in objects)if(go!=null)UnityEngine.Object.DestroyImmediate(go);
            foreach(var item in definitions)if(item!=null)UnityEngine.Object.DestroyImmediate(item);
            JsonUtility.FromJsonOverwrite(settings,turn.Simultaneous.Settings);turn.Systems.FactionState.SetAP(Team.Player,ap);
            turn.Context.SelectUnit=contextSelection!=null&&contextSelection.IsAlive?contextSelection:null;
            move.SelectedUnit=moveSelection!=null&&moveSelection.IsAlive?moveSelection:null;move.SelectedUnitPosition=move.SelectedUnit!=null?move.SelectedUnit.transform.position:selectedPosition;
            move.MenuSwitch=menu&&move.SelectedUnit!=null;
            turn.Systems.MoveGenerator.UnitPointCore();turn.Systems.RefreshVision();turn.Systems.MoveGenerator.MoveReset();
            if(move.MenuSwitch)turn.Systems.MoveGenerator.MoveCore(move.SelectedUnit,move.SelectedUnitPosition);
            if(panelSelection!=null&&panelSelection.IsAlive)turn.Systems.UnitPanelUI?.Show(panelSelection);else turn.Systems.UnitPanelUI?.Hide();
        }
    }
}
#endif
