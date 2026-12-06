#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Native fixed-skill execution with cloned production data. Free fixture spawns are not balance evidence.</summary>
public static class CombatV03SkillFatigueTests
{
    static int checks;
    static void Check(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException("[CombatV03SkillFatigue] FAIL " + label);
        checks++; Debug.Log("[CombatV03SkillFatigue] PASS " + label);
    }
    public static void Run(TurnGenerator turn)
    {
        checks = 0;
        var runtime = turn.Simultaneous; var game = turn.Systems;
        Check(runtime != null && runtime.CombatV03 && runtime.Settings.individualFatigue, "C07 v0.3 production runtime and individual fatigue active");
        UnitData source = null;
        foreach (var definition in game.UnitSetting.UnitDataMap.Values)
            if (definition != null && definition.specialSkill != null && definition.specialSkill.ability == UnitSpecialSkill.ShieldStance
                && definition.specialSkill.enabledForPlay && definition.specialSkill.ConfigurationError == null
                && definition.AvailableFor(Team.Player) && definition.AvailableFor(Team.Enemy)) { source = definition; break; }
        Check(source != null, "C07 existing production ShieldStance role is enabled for both factions");
        var definitionCopy = UnityEngine.Object.Instantiate(source);
        definitionCopy.hideFlags = HideFlags.HideAndDontSave;
        var objects = new List<GameObject>();
        var resourceClock = runtime.Resources.Capture(); var recoveryClock = runtime.Recovery.Capture();
        int playerAP = game.FactionState.PlayerAP.Current, enemyAP = game.FactionState.EnemyAP.Current;
        var selected = turn.Context.SelectUnit;
        var originalRandom = UnityEngine.Random.state;
        try
        {
            Check(definitionCopy.FixedMaxHP == source.FixedMaxHP && definitionCopy.FixedATK == source.FixedATK
                && definitionCopy.specialSkill == source.specialSkill && definitionCopy.specialSkill.apCost == source.specialSkill.apCost,
                "C07 fixture keeps real HP, ATK, fixed ability and authored skill AP unchanged");
            Check(GameConstants.GetExtraFatiguePerAction(source.kind) == 0, "C07 ShieldStance role has no unrelated extra-fatigue modifier");
            foreach (var team in new[] { Team.Player, Team.Enemy })
            {
                var positions = FreeHomeCells(game, team, 5);
                Check(positions.Count == 5, "C07 " + team + " five real unoccupied home cells available");
                var actors = new List<Status>();
                for (int index = 0; index < positions.Count; index++)
                {
                    var root = game.UnitSetting.SpawnUnit(definitionCopy, positions[index],
                        team == Team.Player ? game.UnitSetting.PlayerUnit : game.UnitSetting.EnemyUnit, initialTeam: team);
                    Check(root != null, "C07 " + team + " production SpawnUnit fixture " + index);
                    objects.Add(root);
                    var actor = root.GetComponentInChildren<Status>();
                    Check(actor != null && actor.IsAlive && actor.HP == source.FixedMaxHP && actor.ATK == source.FixedATK,
                        "C07 " + team + " spawned role uses production combat stats " + index);
                    UnitRegistry.Instance?.Unregister(actor); UnitRegistry.Instance?.Register(actor); CombatRegistry.Register(actor);
                    actors.Add(actor);
                }
                int skillAP = source.specialSkill.apCost;
                Check(skillAP > 0 && skillAP <= game.APSystem.GetMaxAP(team), "C07 " + team + " real authored skill AP is payable");
                for (int index = 0; index < 3; index++)
                {
                    var actor = actors[index];
                    int initialFatigue = index == 0 ? 0 : index == 1 ? 2 : 3;
                    actor.Fatigue = initialFatigue;
                    game.FactionState.SetAP(team, game.APSystem.GetMaxAP(team));
                    int beforeAP = game.FactionState.GetAPData(team).Current;
                    Check(SpecialSkillRuntime.GetAPCost(actor) == skillAP && SpecialSkillRuntime.CanUse(actor, game, out _),
                        "C07 " + team + " fatigue " + initialFatigue + " keeps authored skill AP quote");
                    bool accepted = SpecialSkillRuntime.TryExecute(new SpecialSkillCommand(actor, actor), game, out var reason);
                    Check(accepted, "C07 " + team + " actual ShieldStance accepted at fatigue " + initialFatigue + ": " + reason);
                    Check(actor.Special.shieldStance && actor.Fatigue == Math.Min(3, initialFatigue + 1)
                        && game.FactionState.GetAPData(team).Current == beforeAP - skillAP && runtime.ReservedAP(team) == 0,
                        "C07 " + team + " skill commits one fatigue stage capped3 and only authored AP once");
                    Check(Math.Abs(runtime.Resources.FatigueRecoveryRemaining(actor) - runtime.Settings.fatigueRecoverySeconds) < .0001,
                        "C08 " + team + " fixed skill starts its own five-second fatigue clock");
                    int paidAP = game.FactionState.GetAPData(team).Current, fatigue = actor.Fatigue;
                    double remaining = runtime.Resources.FatigueRecoveryRemaining(actor);
                    Check(!SpecialSkillRuntime.TryExecute(new SpecialSkillCommand(actor, actor), game, out _)
                        && game.FactionState.GetAPData(team).Current == paidAP && actor.Fatigue == fatigue
                        && Math.Abs(runtime.Resources.FatigueRecoveryRemaining(actor) - remaining) < .0001,
                        "C07 " + team + " immediate duplicate failure consumes no AP or fatigue and cannot reset the clock");
                }
                var illegal = actors[3]; illegal.Fatigue = 2;
                game.FactionState.SetAP(team, game.APSystem.GetMaxAP(team));
                int legalAP = game.FactionState.GetAPData(team).Current;
                Check(!SpecialSkillRuntime.TryExecute(new SpecialSkillCommand(illegal, actors[0]), game, out _)
                    && illegal.Fatigue == 2 && !illegal.Special.shieldStance && game.FactionState.GetAPData(team).Current == legalAP
                    && runtime.Resources.FatigueRecoveryRemaining(illegal) == 0,
                    "C07 " + team + " illegal target leaves AP, fatigue, ability and recovery clock untouched");
                var unfunded = actors[4]; unfunded.Fatigue = 2;
                game.FactionState.SetAP(team, skillAP - 1);
                int insufficientAP = game.FactionState.GetAPData(team).Current;
                Check(!SpecialSkillRuntime.TryExecute(new SpecialSkillCommand(unfunded, unfunded), game, out _)
                    && unfunded.Fatigue == 2 && !unfunded.Special.shieldStance && game.FactionState.GetAPData(team).Current == insufficientAP
                    && runtime.Resources.FatigueRecoveryRemaining(unfunded) == 0,
                    "C07 " + team + " insufficient AP leaves every skill cost and effect uncommitted");
                int version = runtime.Settings.combatVersion; bool enabled = runtime.Settings.enabled;
                try
                {
                    runtime.Settings.combatVersion = 2;
                    game.FactionState.SetAP(team, game.APSystem.GetMaxAP(team));
                    int compareAP = game.FactionState.GetAPData(team).Current;
                    Check(SpecialSkillRuntime.TryExecute(new SpecialSkillCommand(unfunded, unfunded), game, out _)
                        && unfunded.Fatigue == 2 && game.FactionState.GetAPData(team).Current == compareAP - skillAP
                        && runtime.Resources.FatigueRecoveryRemaining(unfunded) == 0,
                        "C07 " + team + " v0.2 comparison retains original fixed-skill fatigue behavior");
                    runtime.Settings.combatVersion = version; runtime.Settings.enabled = false;
                    game.FactionState.SetAP(team, game.APSystem.GetMaxAP(team)); compareAP = game.FactionState.GetAPData(team).Current;
                    Check(SpecialSkillRuntime.TryExecute(new SpecialSkillCommand(illegal, illegal), game, out _)
                        && illegal.Fatigue == 2 && game.FactionState.GetAPData(team).Current == compareAP - skillAP
                        && runtime.Resources.FatigueRecoveryRemaining(illegal) == 0,
                        "C07 " + team + " legacy fixed-skill path retains original fatigue behavior");
                }
                finally { runtime.Settings.combatVersion = version; runtime.Settings.enabled = enabled; }
            }
            Check(turn.Context.SelectUnit == selected, "C18 fixed-skill execution preserves current player selection");
        }
        finally
        {
            foreach (var root in objects) if (root != null) UnityEngine.Object.DestroyImmediate(root);
            runtime.Resources.Restore(resourceClock); runtime.Recovery.Restore(recoveryClock);
            game.FactionState.SetAP(Team.Player, playerAP); game.FactionState.SetAP(Team.Enemy, enemyAP);
            turn.Context.SelectUnit = selected; UnityEngine.Random.state = originalRandom;
            UnityEngine.Object.DestroyImmediate(definitionCopy);
            game.MoveGenerator.UnitPointCore(); game.RefreshVision();
        }
        Debug.Log("[CombatV03SkillFatigue] COMPLETE checks=" + checks);
    }
    static List<Vector3> FreeHomeCells(GameSystems game, Team team, int count)
    {
        var occupied = new HashSet<Vector3Int>();
        var iterator = CombatRegistry.Enumerate();
        while (iterator.MoveNext())
        {
            var actor = iterator.Current;
            if (actor != null && actor.IsAlive) occupied.Add(actor.GridPosition);
        }
        var result = new List<Vector3>(count);
        foreach (var position in game.MapCreate.SetPos)
        {
            if (!game.MapCreate.InHomeRows(Mathf.RoundToInt(position.z), team) || occupied.Contains(GridHelper.ToGridXZ(position))
                || game.MapCreate.Environment.BlocksMovement(Mathf.RoundToInt(position.x), Mathf.RoundToInt(position.z))) continue;
            result.Add(position); if (result.Count == count) break;
        }
        return result;
    }
}
#endif
