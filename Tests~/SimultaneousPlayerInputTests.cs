#if UNITY_EDITOR
using System;
using UnityEngine;

public static class SimultaneousPlayerInputTests
{
    static void Check(bool ok, string label)
    {
        if (!ok) throw new InvalidOperationException("[SimultaneousInput] FAIL " + label);
        Debug.Log("[SimultaneousInput] PASS " + label);
    }

    // Invoke once from an isolated live simultaneous fixture after the opening PlayerMove.
    public static void Run(TurnGenerator turn)
    {
        Check(turn.Simultaneous?.Enabled == true && turn.CurrentState is PlayerMove, "live simultaneous player state");
        var move = (PlayerMove)turn.CurrentState;
        var systems = turn.Systems;
        var beforeState = turn.CurrentState;
        int round = turn.Context.Turn;
        move.ExecuteTurnEnd();
        Check(turn.CurrentState == beforeState && turn.Context.Turn == round, "manual turn completion does not cross the common round");
        Check(!systems.MoveUndoSystem.Undo(turn, move, systems.VisionGenerator, systems.MapCreate, systems.CrystalSystem),
            "Undo cannot roll back another faction's committed actions");

        Status actor = null;
        foreach (var candidate in systems.UnitSetting.PlayerUnit.GetComponentsInChildren<Status>())
            if (candidate.IsAlive && candidate.type == Type.Unit) { actor = candidate; break; }
        Check(actor != null, "opening has a selectable unit");
        var previous = turn.Context.SelectUnit;
        var selected = move.SelectedUnit;
        var oldCell = turn.Context.OldCell;
        bool menu = move.MenuSwitch;
        try
        {
            move.SelectedUnit = actor;
            turn.Context.SelectUnit = actor;
            systems.UnitClick.UC(move, turn, systems.AttackGenerator);
            int ap = systems.APSystem.GetAP(Team.Player), fatigue = actor.Fatigue;
            Vector3 position = actor.transform.position;
            turn.Context.OldCell = new Vector3(-100, 0, -100);
            Check(!(bool)typeof(UnitClick).GetMethod("CommitMoveDestination", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(systems.UnitClick, new object[] { new Vector3(-1, 0, -1) })
                && systems.APSystem.GetAP(Team.Player) == ap && actor.Fatigue == fatigue && actor.transform.position == position,
                "stale or invalid move marker spends no AP and cannot relocate a unit");
            Check(!systems.UnitClick.TryPlayerNormalAttack(null) && systems.APSystem.GetAP(Team.Player) == ap,
                "missing or defeated attack target spends no AP");
        }
        finally
        {
            turn.Context.SelectUnit = previous;
            turn.Context.OldCell = oldCell;
            move.SelectedUnit = selected;
            move.MenuSwitch = menu;
        }
    }
}
#endif
