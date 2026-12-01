#if UNITY_EDITOR
using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

/// <summary>Live physical marker click, followed by a conflicting real enemy executor command.</summary>
public static class SimultaneousConflictTests
{
    static void Check(bool ok, string label)
    {
        if (!ok) throw new InvalidOperationException("[SimultaneousConflict] FAIL " + label);
        Debug.Log("[SimultaneousConflict] PASS " + label);
    }
    public static void Run(TurnGenerator turn)
    {
        Check(turn.Simultaneous?.Enabled == true && turn.CurrentState is PlayerMove, "simultaneous live input state");
        var game = turn.Systems;
        var move = (PlayerMove)turn.CurrentState;
        var map = game.MapCreate;
        var moves = game.MoveGenerator;
        var camera = Camera.main;
        Check(camera != null, "camera for actual pointer ray");
        moves.UnitPointCore();
        Vector3 target = default, west = default, east = default;
        bool found = false;
        foreach (var point in map.SetPos)
        {
            if (!map.TryGetHeight((int)point.x-1,(int)point.z,out float leftHeight)
                || !map.TryGetHeight((int)point.x+1,(int)point.z,out float rightHeight)) continue;
            var left = new Vector3(point.x-1,leftHeight,point.z);
            var right = new Vector3(point.x+1,rightHeight,point.z);
            if (!map.CanTraverse(left,point) || !map.CanTraverse(right,point)
                || moves.IsOccupied(moves.Cell(left)) || moves.IsOccupied(moves.Cell(point)) || moves.IsOccupied(moves.Cell(right))
                || map.Environment.BlocksMovement((int)point.x,(int)point.z)
                || map.Environment.BlocksMovement((int)left.x,(int)left.z)
                || map.Environment.BlocksMovement((int)right.x,(int)right.z)) continue;
            target=point;west=left;east=right;found=true;break;
        }
        Check(found, "three legal unoccupied map cells for contested destination");
        var profile = ScriptableObject.CreateInstance<BoardActionProfile>();
        profile.actionType = ActorActionType.All;
        profile.movement.useCustom = true;
        profile.movement.directionIndependent = true;
        profile.movement.SetCell(4,3,true); profile.movement.SetCell(2,3,true);
        var data = ScriptableObject.CreateInstance<UnitData>(); data.kind=Kind.Knight;data.actionProfile=profile;
        GameObject playerObject = null, enemyObject = null;
        Mouse addedMouse = null;
        var savedMouse = Mouse.current;
        Vector2 savedPointer = savedMouse != null ? savedMouse.position.ReadValue() : default;
        Vector3 savedCamera = camera.transform.position; Quaternion savedRotation = camera.transform.rotation;
        Status savedSelected = turn.Context.SelectUnit, savedMoveSelected = move.SelectedUnit;
        Vector3 savedOldCell = turn.Context.OldCell, savedSelectedPosition = move.SelectedUnitPosition;
        bool savedMenu = move.MenuSwitch;
        int playerAP = game.FactionState.GetAP(Team.Player), enemyAP = game.FactionState.GetAP(Team.Enemy);
        try
        {
            var player = Actor("Contested destination player",Team.Player,west,game.UnitSetting.PlayerUnit,data,out playerObject);
            var enemy = Actor("Contested destination enemy",Team.Enemy,east,game.UnitSetting.EnemyUnit,data,out enemyObject);
            game.FactionState.SetAP(Team.Player,APSystem.MaximumAP); game.FactionState.SetAP(Team.Enemy,APSystem.MaximumAP);
            game.RefreshVision(); moves.UnitPointCore();
            turn.Context.SelectUnit = player; turn.Context.OldCell = player.transform.position;
            move.SelectedUnit = player; move.SelectedUnitPosition = player.transform.position; move.MenuSwitch=true;
            game.UnitClick.UC(move,turn,game.AttackGenerator); game.UnitPanelUI?.Show(player);
            moves.MoveReset(); moves.MoveCore(player,player.transform.position);
            Check(map.IsLegalMove(player,player.transform.position,target) && map.IsLegalMove(enemy,enemy.transform.position,target),
                "both authored movement masks authorize the same destination");
            camera.transform.position = target + new Vector3(0,7,-5);
            camera.transform.LookAt(target - Vector3.up*GameConstants.MovePointYOffset);
            Physics.SyncTransforms();
            Vector2 pointer = camera.WorldToScreenPoint(target-Vector3.up*GameConstants.MovePointYOffset);
            var ray = camera.ScreenPointToRay(pointer);
            Check(moves.TryGetMoveDestination(ray,out _,out var clicked) && (clicked-target).sqrMagnitude < .001f,
                "pointer ray resolves a real visible move marker");
            if (Mouse.current == null) addedMouse=InputSystem.AddDevice<Mouse>();
            InputState.Change(Mouse.current.position,pointer);
            int beforePlayerAP=game.FactionState.GetAP(Team.Player), beforeEnemyAP=game.FactionState.GetAP(Team.Enemy);
            int enemyFatigue=enemy.Fatigue;
            long revision=turn.Simultaneous.BoardRevision;
            game.UnitClick.Click2();
            Check(player.transform.position == target && game.FactionState.GetAP(Team.Player) < beforePlayerAP,
                "actual move-marker click commits the player move and charges once");
            var board = new AIBoardState(moves,game.AttackGenerator,game.APSystem,game.UnitSetting,game.CrystalSystem,
                game.VisionGenerator,game.BuildSystem,game.SummonSystem,game.FactionState,game.SubCrystalSystem,turn.Context.Turn);
            var executor = new AIActionExecutor(turn,moves,game.AttackGenerator,game.BattleSystem,game.APSystem,
                game.SkillSystem,game.SubCrystalSystem,game.BuildSystem,game.SummonSystem,new AILearning(false));
            bool enemyMoved = executor.Execute(new AIAction { ActionType=AIActionType.Move,Unit=enemy,TargetPos=target },board);
            Check(!enemyMoved && enemy.transform.position == east && game.FactionState.GetAP(Team.Enemy) == beforeEnemyAP && enemy.Fatigue == enemyFatigue,
                "later real AI command revalidates occupancy and spends nothing");
            Check(turn.Simultaneous.BoardRevision == revision+1 && turn.Context.SelectUnit == player && move.SelectedUnit == player,
                "only the winning command updates revision and player selection survives enemy execution");
            Check(!game.MoveUndoSystem.Undo(turn,move,game.VisionGenerator,map,game.CrystalSystem) && player.transform.position == target,
                "the committed move cannot be undone during concurrent play");
        }
        finally
        {
            if (addedMouse != null) InputSystem.RemoveDevice(addedMouse);
            else if (savedMouse != null) InputState.Change(savedMouse.position,savedPointer);
            camera.transform.SetPositionAndRotation(savedCamera,savedRotation);
            if (playerObject != null) UnityEngine.Object.DestroyImmediate(playerObject);
            if (enemyObject != null) UnityEngine.Object.DestroyImmediate(enemyObject);
            UnityEngine.Object.DestroyImmediate(data); UnityEngine.Object.DestroyImmediate(profile);
            game.FactionState.SetAP(Team.Player,playerAP); game.FactionState.SetAP(Team.Enemy,enemyAP);
            turn.Context.SelectUnit=savedSelected;turn.Context.OldCell=savedOldCell;
            move.SelectedUnit=savedMoveSelected;move.SelectedUnitPosition=savedSelectedPosition;move.MenuSwitch=savedMenu;
            moves.MoveReset();moves.UnitPointCore();game.RefreshVision();
            if (savedMoveSelected != null && savedMoveSelected.IsAlive && savedMenu) moves.MoveCore(savedMoveSelected,savedMoveSelected.transform.position);
            if (savedSelected != null && savedSelected.IsAlive) game.UnitPanelUI?.Show(savedSelected);else game.UnitPanelUI?.Hide();
        }
    }
    static Status Actor(string name, Team team, Vector3 position, Transform parent, UnitData data, out GameObject root)
    {
        root=GameObject.CreatePrimitive(PrimitiveType.Sphere);root.name=name;root.transform.SetParent(parent,false);root.transform.position=position;
        var actor=root.AddComponent<Status>();UnitRegistry.Instance?.Unregister(actor);
        actor.team=team;actor.kind=Kind.Knight;actor.type=Type.Unit;actor.direction=team==Team.Player?Direction.N:Direction.S;
        actor.HP=actor.MaxHP=1000;actor.GrowthData=data;
        UnitRegistry.Instance?.Register(actor);return actor;
    }
}
#endif
