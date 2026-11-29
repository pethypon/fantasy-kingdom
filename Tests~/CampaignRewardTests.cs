#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

public static class CampaignRewardTests
{
    static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException("[CampaignV2] FAIL " + message);
        Debug.Log("[CampaignV2] PASS " + message);
    }

    public static IEnumerator Run(TurnGenerator turn, string output)
    {
        var s = turn.Systems;
        var rewards = s.FactionState.Rewards;
        int size = GameAuthoringRules.Active.tacticalMapSize;
        int area = size * MapCreate.HomelandDepth;
        Check(s.MapCreate.FixedHomelands && s.MapCreate.maxX == size && s.MapCreate.maxZ == size, size + " by " + size);
        Check(Enumerable.Range(0, size).All(x => Enumerable.Range(0, size).All(z => !s.MapCreate.IsRiver(x, z))), "no river tiles");
        Check(s.CrystalSystem.PCP.x == size / 2 && s.CrystalSystem.PCP.z == 1 &&
            s.CrystalSystem.ECP.x == size / 2 && s.CrystalSystem.ECP.z == size - 2 &&
            s.CrystalSystem.PCP.y == s.CrystalSystem.ECP.y, "main crystals centered and mirrored at equal height");
        foreach (var team in new[] {Team.Player, Team.Enemy})
        {
            var owned = s.TerritorySystem.GetTerritory(team);
            var parent = team == Team.Player ? s.UnitSetting.PlayerUnit : s.UnitSetting.EnemyUnit;
            var crystal = team == Team.Player ? s.CrystalSystem.PCP : s.CrystalSystem.ECP;
            Check(owned.Distinct().Count() == area && owned.All(p => s.MapCreate.InHomeRows((int)p.z, team)) &&
                s.MapCreate.InHomeRows((int)crystal.z,team) && parent.GetComponentsInChildren<Status>()
                .All(actor => s.MapCreate.InHomeRows(actor.GridPosition.z, team)), team + " home, crystal and entire opening roster");
            var data = s.UnitSetting.UnitDataMap[Kind.Scout];
            var side = rewards.Account(team);
            int original = side.souls;
            side.souls = 0;
            Check(!s.SummonSystem.CanSummon(team, data), team + " cannot summon with zero souls");
            side.souls = original;
            int ap = s.FactionState.GetAP(team);
            Check(!s.SummonSystem.AISummonUnit(new Vector3Int(-1,0,-1), data, team) &&
                side.souls == original && s.FactionState.GetAP(team) == ap, team + " rejected tile spends nothing");
            var cells = s.SummonSystem.AIGetSummonablePositions(team);
            Check(cells.Count > 0 && cells.All(p => s.MapCreate.InHomeRows(p.z, team)), team + " legal recruitment strip");
            Check(s.SummonSystem.AISummonUnit(cells[0], data, team) && side.souls == original - rewards.Cost(data)
                && s.SummonSystem.RemainingSummons(team) == 0 && s.FactionState.GetAP(team) == ap - data.costAP,
                team + " pays once, shares single recruitment slot");
        }
        CheckOutpost(s, area);
        CheckSimulatedOutpost();

        while (turn.Context.Turn < 5 && !turn.IsGameOver)
        {
            if (turn.CurrentState is PlayerMove move) move.ExecuteTurnEnd();
            yield return null;
        }
        Check(turn.Context.Turn == 5 && turn.CurrentState is CampaignRewardTurn, "round five waits for human choice");
        var buttons = UIBuilder.ScreenCanvas.transform.Find("CampaignRewards").GetComponentsInChildren<Button>();
        Check(buttons.Length == 3 && rewards.player.pending.Distinct().Count() == 3, "three distinct clickable choices");
        var report = new UIQualityAudit.Report();
        yield return UIQualityAudit.Capture(UIBuilder.ScreenCanvas,"reward",new Vector2Int(1280,800),output,report);
        yield return UIQualityAudit.Capture(UIBuilder.ScreenCanvas,"reward",new Vector2Int(960,540),output,report);
        Check(SaveCheckpoint.CanCapture(turn,out _), "choice is a valid checkpoint");
        foreach (var team in new[] { Team.Player, Team.Enemy })
        {
            var explored = team == Team.Player ? s.VisionGenerator.PlayerExplored : s.VisionGenerator.EnemyExplored;
            var cell = explored.First();
            int beforeCount = explored.Count;
            s.VisionGenerator.AddExplored(team, cell + Vector3Int.up);
            s.VisionGenerator.AddExploredRange(team, new[] { cell + Vector3Int.down });
            Check(explored.Count == beforeCount && explored.All(tile => tile.y == 0) &&
                s.VisionGenerator.IsExplored(team, cell + Vector3Int.up * 2), team + " elevation does not duplicate explored tiles");
        }
        var save = SaveSystem.CollectGameState(turn,s.FactionState,s.TimerSystem,s.VisionGenerator,s.AICommander);
        Check(SaveSystem.TrySaveGame(0,save,out string reason), "pending offer saved: " + reason);
        Check(SaveSystem.TryLoadGame(0,out var restored,out reason) && restored.FixedHomelands && restored.Campaign.Valid(5)
            && restored.MapWidth == size && restored.MapDepth == size
            && restored.CenteredHomelands && restored.MapRiverHalfWidth == 0f
            && restored.PCPx == size / 2 && restored.PCPz == 1 && restored.ECPx == size / 2 && restored.ECPz == size - 2
            && restored.Campaign.player.pending.SequenceEqual(rewards.player.pending), "disk roundtrip preserves board size and exact offer: " + reason);
        int before = rewards.player.souls;
        buttons[0].onClick.Invoke();
        buttons[0].onClick.Invoke();
        Check(turn.CurrentState is PlayerMove && rewards.player.souls == Mathf.Min(rewards.settings.soulCap,before + rewards.settings.soulReward)
            && !rewards.Prepare(Team.Player,5,991), "double click / resumed round cannot collect twice");
        Check(save.Campaign.player.pending.Length == 3, "checkpoint detached from later actions");
        var r = CampaignRewards.Start();
        for (int round = 5; round <= 20; round += 5)
        {
            r.Prepare(Team.Player,round,99); r.player.pending[1] = CampaignRewardKind.Attack;
            Check(r.Claim(s.FactionState,Team.Player,round,1), "claim strength round " + round);
        }
        Check(r.player.attackStacks == r.settings.stacks && r.enemy.attackStacks == 0, "bounded faction-local stacking");
        r.Prepare(Team.Player,20 + r.settings.duration,77);
        Check(r.player.attackStacks == 0, "buff expires on its owner turn");
        ((PlayerMove)turn.CurrentState).ExecuteTurnEnd();
        while (!turn.IsGameOver && turn.Context.Turn < 6) yield return null;
        Check(rewards.enemy.lastOfferRound == 5 && rewards.enemy.pending.Length == 0, "enemy chooses before acting");
        SaveCompatibilityTests.RunAll();
    }
    static void CheckSimulatedOutpost()
    {
        foreach (var actor in new[] { Team.Player, Team.Enemy })
        foreach (var team in new[] { Team.Player, Team.Enemy })
        foreach (int soulCost in new[] { 0, 1 })
        {
            var center = new Vector3Int(6, 0, 6);
            var next = center + Vector3Int.right;
            var board = new SimBoardState {
                RealActorTeam = actor, EnemyAP = 60, PlayerAP = 60,
                MapTiles = new HashSet<Vector3Int> { center, next },
                Units = new List<SimUnit> { new SimUnit { Id = 0, Kind = Kind.SubCrystal,
                    Type = Type.Building, Team = team, HP = 500, MaxHP = 500, Position = center } }
            };
            const System.Reflection.BindingFlags fields = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            typeof(SimBoardState).GetField("standardSoulCost", fields).SetValue(board, soulCost);
            typeof(SimBoardState).GetField("ownSouls", fields).SetValue(board, 10);
            typeof(SimBoardState).GetField("possibleOpponentSouls", fields).SetValue(board, 10);
            board.RebuildOccupied();
            var summon = new SimAction { Type = SimActionType.Summon, ActorTeam = team,
                SummonKind = Kind.Scout, TargetPos = center, APCost = 3 };
            Check(!board.ApplyAction(summon) && board.EnemyAP == 60 && board.PlayerAP == 60 && board.Units.Count == 1,
                "simulation reserves outpost footprint: " + actor + "/" + team + "/" + soulCost);
            summon.TargetPos = next;
            Check(board.ApplyAction(summon) && board.Units.Count == 2,
                "simulation recruits beside outpost: " + actor + "/" + team + "/" + soulCost);
        }
    }

    static void CheckOutpost(GameSystems s, int homelandArea)
    {
        const Team team = Team.Player;
        var map = s.MapCreate;
        var visible = (HashSet<Vector3Int>)s.VisionGenerator.PlayerVisionBox;
        foreach (var tile in map.SetPos) visible.Add(GridHelper.ToGridXZ(tile));

        var sites = map.SetPos.Select(GridHelper.ToGrid)
            .Where(cell => s.SubCrystalSystem.CanPlaceSubCrystal(cell, team))
            .OrderByDescending(cell => cell.z)
            .ToList();
        Check(sites.Count > 0, "legal neutral outpost site");
        var site = sites[0];
        var factions = s.FactionState;
        int originalStock = factions.GetSubCrystals(team);
        factions.SetAP(team, APSystem.MaximumAP);
        Check(s.BuildSystem.AIPlaceBuilding(site, FacilityKind.SubCrystal, team), "live outpost placement");
        var outpost = s.BuildSystem.GetLastPlacedBuilding().GetComponent<Status>();
        Check(outpost.HP == 500 && factions.GetSubCrystals(team) == originalStock - 1, "outpost has 500 HP and spends one crystal");
        var claimed = s.TerritorySystem.GetTerritory(team).Where(p => !map.InHomeRows((int)p.z, team)).ToList();
        Check(claimed.Count > 1 && claimed.All(p => GridHelper.ChebyshevDistance(p, site) <= 1 &&
            !s.TerritorySystem.IsInTerritory(GridHelper.ToGrid(p), Team.Enemy)), "outpost claims nearby neutral terrain");

        s.SummonSystem.BeginOwnerTurn(team);
        var summonSites = s.SummonSystem.AIGetSummonablePositions(team);
        var buildSites = s.BuildSystem.AIGetBuildablePositions(team);
        Check(!summonSites.Any(p => GridHelper.MatchXZ(p, site)), "outpost footprint reserved from summoning");
        var supportSites = buildSites.Where(p => !map.InHomeRows(p.z, team) && summonSites.Contains(p)).ToList();
        Check(supportSites.Count > 0, "building and recruitment both use claimed land");
        factions.SetAP(team, APSystem.MaximumAP);
        var home = s.BuildSystem.PlaceBuildingForLoad(supportSites[0], FacilityKind.House, team);
        Check(home != null && home.IsAlive, "outpost supports a building");
        s.SubCrystalSystem.DestroyBuilding(outpost);
        Check(!home.IsAlive && s.TerritorySystem.GetTerritory(team).Count == homelandArea &&
            factions.GetPendingReturnCount(team) == 1, "loss removes outpost territory and dependent structure once");

        factions.PlayerPendingReturns.Clear();
        var restored = s.BuildSystem.PlaceBuildingForLoad(site, FacilityKind.SubCrystal, team);
        Check(restored != null && s.TerritorySystem.IsInTerritory(site, team) &&
            factions.GetSubCrystals(team) == originalStock - 1, "save restoration rebuilds territory without consuming stock");
    }

}
#endif
