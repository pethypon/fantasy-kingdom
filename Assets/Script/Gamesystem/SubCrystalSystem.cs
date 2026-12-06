using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// サブクリスタルシステム: サブクリスタルの設置・領地拡張・破壊時の処理を管理する。
/// </summary>
public partial class SubCrystalSystem : MonoBehaviour
{
    // ---- サブクリスタル破壊報酬（ランダム） ----
    public enum RewardType { Bread, Wood, Stone, Iron }
    public const int RewardAmount = 50;
    // ---- 外部参照（Init で注入） ----
    private TurnGenerator turnGenerator;
    private TerritorySystem territorysystem;
    private FactionState factionState;
    private MapCreate mapcreate;
    private BuildSystem buildsystem;
    private VisionGenerator visionGenerator;
    private MoveGenerator moveGenerator;
    private CrystalSystem crystalsystem;

    // ---- サブクリスタル領地データ ----
    // 各サブクリスタルが所有する領地位置のマッピング
    private readonly Dictionary<GameObject, (Team team, List<Vector3> cells)> subCrystalTerritories =
        new Dictionary<GameObject, (Team team, List<Vector3> cells)>();
    private readonly HashSet<Vector3Int> playerHomeland = new HashSet<Vector3Int>();
    private readonly HashSet<Vector3Int> enemyHomeland = new HashSet<Vector3Int>();


    // ---- 定数 ----
    public const int SubCrystalTerritoryRadius = 1;
    public const int SubCrystalCooldownTurns = 5;

    /// <summary>毎ターン開始時に呼ばれ、返却待ちタイマーを進める</summary>
    public void TickPendingReturns(Team team)
    {
        if(turnGenerator?.Simultaneous?.RealtimeV06==true)return;
        if (factionState == null)
        {
            Debug.LogWarning("[SubCrystalSystem] TickPendingReturns: factionState が null です");
            return;
        }
        var list = team == Team.Player ? factionState.PlayerPendingReturns : factionState.EnemyPendingReturns;
        if (list.Count > 0)
            { if (DevelopmentLog.IsEnabled(AILogLevel.Verbose)) DevelopmentLog.Log($"[SubCrystalSystem] TickPendingReturns({team}): 返却待ち{list.Count}件, 値=[{string.Join(",", list)}]"); }
        factionState.TickPendingReturns(team);
    }

    // ==================================================================
    //  初期化
    // ==================================================================
    public void Init(TurnGenerator turnGenerator, TerritorySystem territorysystem,
                     FactionState factionState, MapCreate mapcreate,
                     BuildSystem buildsystem, VisionGenerator visionGenerator,
                     MoveGenerator moveGenerator, CrystalSystem crystalsystem)
    {
        this.turnGenerator = turnGenerator;
        this.territorysystem = territorysystem;
        this.factionState = factionState;
        this.mapcreate = mapcreate;
        this.buildsystem = buildsystem;
        this.visionGenerator = visionGenerator;
        this.moveGenerator = moveGenerator;
        this.crystalsystem = crystalsystem;
        subCrystalTerritories.Clear();
        CaptureHomeland(playerHomeland, territorysystem?.GetTerritory(Team.Player));
        CaptureHomeland(enemyHomeland, territorysystem?.GetTerritory(Team.Enemy));
    }

    private static void CaptureHomeland(HashSet<Vector3Int> homeland, List<Vector3> positions)
    {
        homeland.Clear();
        if (positions == null) return;
        foreach (var position in positions) homeland.Add(GridHelper.ToGridXZ(position));
    }

    public bool HasCrystalAt(Vector3Int cell)
    {
        foreach (var crystal in subCrystalTerritories.Keys)
            if (crystal != null && crystal.activeInHierarchy && GridHelper.MatchXZ(crystal.transform.position, cell))
                return true;
        return false;
    }

    // ==================================================================
    //  サブクリスタル設置時の領地拡張
    // ==================================================================
    public void ExpandTerritory(GameObject subCrystal, Team team)
    {
        if (subCrystal == null || subCrystalTerritories.ContainsKey(subCrystal)) return;

        var ownTerritory = territorysystem.GetTerritory(team);
        var homeland = team == Team.Player ? playerHomeland : enemyHomeland;
        var opponent = team == Team.Player ? Team.Enemy : Team.Player;
        var center = GridHelper.ToGridXZ(subCrystal.transform.position);
        var cells = new List<Vector3>();
        for (int dx = -SubCrystalTerritoryRadius; dx <= SubCrystalTerritoryRadius; dx++)
        for (int dz = -SubCrystalTerritoryRadius; dz <= SubCrystalTerritoryRadius; dz++)
        {
            var cell = center + new Vector3Int(dx, 0, dz);
            if (homeland.Contains(cell) || territorysystem.IsInTerritory(cell, opponent)
                || !mapcreate.TryGetHeight(cell.x, cell.z, out float height)) continue;

            var position = new Vector3(cell.x, height, cell.z);
            cells.Add(position);
            if (!GridHelper.ContainsXZ(ownTerritory, cell)) ownTerritory.Add(position);
        }

        // Existing saves can contain neighboring outposts. Record shared support from each one.
        subCrystalTerritories.Add(subCrystal, (team, cells));
        territorysystem.RefreshVisuals();
    }

    // ==================================================================
    //  サブクリスタル破壊時のロジック
    // ==================================================================
    public void OnSubCrystalDestroyed(GameObject subCrystal, Team ownerTeam, Team destroyerTeam = Team.None)
    {
        if (subCrystal == null || !subCrystalTerritories.TryGetValue(subCrystal, out var claim)) return;
        subCrystalTerritories.Remove(subCrystal);

        var territory = territorysystem.GetTerritory(ownerTeam);
        var lostCells = new HashSet<Vector3Int>();
        foreach (var position in claim.cells)
        {
            var cell = GridHelper.ToGridXZ(position);
            if (!IsSupportedByAnotherCrystal(ownerTeam, cell)) lostCells.Add(cell);
        }
        if (lostCells.Count > 0)
        {
            territory.RemoveAll(position => lostCells.Contains(GridHelper.ToGridXZ(position)));
            var parent = buildsystem.GetBuildingParent(ownerTeam);
            if (parent != null)
                foreach (var building in parent.GetComponentsInChildren<Status>())
                    if (building.IsAlive && !FacilityData.IsSubCrystal(building.facilityKind) &&
                        lostCells.Contains(GridHelper.ToGridXZ(building.transform.position)))
                        DestroyBuilding(building);
        }

        territorysystem.RefreshVisuals();

        // 5ターン後にサブクリスタル資源を返却（即時回復ではない）
        if (factionState != null)
        {
            if(turnGenerator?.Simultaneous?.RealtimeV06==true)
                ScheduleRealtimeReturn(ownerTeam,subCrystal.GetComponent<Status>()?.ReflectionLifeId);
            else factionState.AddPendingReturn(ownerTeam, SubCrystalCooldownTurns);
            { if (DevelopmentLog.IsEnabled(AILogLevel.Verbose)) DevelopmentLog.Log($"[SubCrystalSystem] サブクリスタル破壊: {ownerTeam} 領地縮小、{SubCrystalCooldownTurns}ターン後に返却 (PendingReturns={factionState.GetPendingReturnCount(ownerTeam)}, 現在の副晶={factionState.GetSubCrystals(ownerTeam)})"); }
        }
        else
        {
            Debug.LogError("[SubCrystalSystem] サブクリスタル破壊: factionState が null のため返却待ちを追加できません");
        }

        // 破壊報酬: 自陣以外の駒が壊した場合、破壊側にランダム報酬
        if (destroyerTeam != ownerTeam && (destroyerTeam == Team.Player || destroyerTeam == Team.Enemy))
            GrantDestructionReward(destroyerTeam);
    }

    private bool IsSupportedByAnotherCrystal(Team team, Vector3Int cell)
    {
        foreach (var pair in subCrystalTerritories)
            if (pair.Key != null && pair.Key.activeInHierarchy && pair.Value.team == team &&
                GridHelper.ContainsXZ(pair.Value.cells, cell)) return true;
        return false;
    }

    /// <summary>
    /// サブクリスタルを自陣以外の駒が破壊した時のランダム報酬
    /// パン+50 / 木材+50 / 石+50 / 鉄+50 のいずれか
    /// </summary>
    private void GrantDestructionReward(Team rewardTeam)
    {
        if (factionState == null) return;

        var res = rewardTeam == Team.Player
            ? factionState.PlayerResources
            : factionState.EnemyResources;

        RewardType reward = (RewardType)Random.Range(0, 4);
        switch (reward)
        {
            case RewardType.Bread:
                res.Bread += RewardAmount;
                { if (DevelopmentLog.IsEnabled(AILogLevel.Verbose)) DevelopmentLog.Log($"[SubCrystalSystem] {rewardTeam} 破壊報酬: パン +{RewardAmount}"); }
                break;
            case RewardType.Wood:
                res.Wood += RewardAmount;
                { if (DevelopmentLog.IsEnabled(AILogLevel.Verbose)) DevelopmentLog.Log($"[SubCrystalSystem] {rewardTeam} 破壊報酬: 木材 +{RewardAmount}"); }
                break;
            case RewardType.Stone:
                res.Stone += RewardAmount;
                { if (DevelopmentLog.IsEnabled(AILogLevel.Verbose)) DevelopmentLog.Log($"[SubCrystalSystem] {rewardTeam} 破壊報酬: 石 +{RewardAmount}"); }
                break;
            case RewardType.Iron:
                res.Iron += RewardAmount;
                { if (DevelopmentLog.IsEnabled(AILogLevel.Verbose)) DevelopmentLog.Log($"[SubCrystalSystem] {rewardTeam} 破壊報酬: 鉄 +{RewardAmount}"); }
                break;
        }
    }

    // ==================================================================
    //  建築物破壊（汎用）— サブクリスタル・通常建築物共用
    // ==================================================================
    public void DestroyBuilding(Status target)
    {
        if (target == null || !target.gameObject.activeSelf) return;
        if(target.TryGetComponent<ConstructionSite>(out var site) && site.Progress!=null && !site.Progress.completed)
            buildsystem?.NotifyConstructionRemoved(site);
        if(turnGenerator?.Simultaneous?.RealtimeV06==true)
            turnGenerator.Systems.EconomySystem?.FlushRealtimeActor(target,turnGenerator.Simultaneous.Elapsed);

        Vector3Int posInt = GridHelper.ToGrid(target.transform.position);

        // サブクリスタルの場合は領地も削除
        if (target.facilityKind == FacilityKind.SubCrystal)
        {
            OnSubCrystalDestroyed(target.gameObject, target.team, target.HP <= 0 ? target.LastDamageTeam : Team.None);
        }

        // 壁の場合は UnitPointData から除去
        if (FacilityData.IsWall(target.facilityKind))
        {
            moveGenerator.RemoveOccupiedWhere(p => GridHelper.MatchXZ(p, posInt));
        }

        // BuildSystem の設置済み位置から除去
        buildsystem.RemoveBuildingPosition(posInt);

        // Each placement instantiates a building; demolished objects have no reuse path.
        // Deactivate immediately, then release scene-owned renderers and UI to prevent retention.
        UnitRegistry.Instance?.Unregister(target);
        target.gameObject.SetActive(false);
        EconomySystem.RecalculateCapacity(buildsystem, factionState, target.team);
        Destroy(target.gameObject);

        // SubCrystal は視界を提供するため、破壊後は確実に視界を再計算する。
        // BuildingAttackSystem からの呼び出しは後段で再計算するが、
        // UnitPanelUI の破壊ボタンなど他経路からの呼び出しでも漏れないよう
        // ここで一括して dirty 化＋再計算する。
        if (visionGenerator != null && mapcreate != null)
        {
            visionGenerator.MarkVisionDirty();
            visionGenerator.VisionPoint(mapcreate, moveGenerator, crystalsystem);
        }

        { if (DevelopmentLog.IsEnabled(AILogLevel.Verbose)) DevelopmentLog.Log($"[SubCrystalSystem] 建築物破壊: {target.facilityKind} at ({posInt.x}, {posInt.y}, {posInt.z})"); }
    }

    // ==================================================================
    //  サブクリスタル設置可否チェック
    // ==================================================================
    public bool CanPlaceSubCrystal(Vector3Int pos, Team team)
    {
        if (factionState == null || factionState.GetSubCrystals(team) <= 0) return false;
        if (territorysystem == null || territorysystem.IsInAnyTerritory(pos.x, pos.z)) return false;
        if (HasTerritoryInRadius1(pos)) return false;
        if (mapcreate == null || !mapcreate.HasTileAt(pos.x, pos.z)) return false;
        if (pos.x < SubCrystalTerritoryRadius || pos.z < SubCrystalTerritoryRadius
            || pos.x >= mapcreate.maxX - SubCrystalTerritoryRadius
            || pos.z >= mapcreate.maxZ - SubCrystalTerritoryRadius) return false;
        if (!IsInTeamVision(pos, team) || mapcreate.Environment.BlocksMovement(pos.x, pos.z)) return false;
        if (buildsystem.HasBuildingAt(pos) || moveGenerator.IsOccupied(GridHelper.ToUnitPoint(pos))) return false;
        if (IsCrystalPosition(pos)) return false;

        return true;
    }

    // ==================================================================
    //  半径1マス以内に領地があるかチェック
    // ==================================================================
    private bool HasTerritoryInRadius1(Vector3Int pos)
    {
        for (int dx = -1; dx <= 1; dx++)
        {
            for (int dz = -1; dz <= 1; dz++)
            {
                if (territorysystem.IsInAnyTerritory(pos.x + dx, pos.z + dz))
                    return true;
            }
        }
        return false;
    }

    /// <summary>指定座標がチームの視界内にあるかを判定する</summary>
    private bool IsInTeamVision(Vector3Int pos, Team team)
    {
        if (visionGenerator == null) return false;
        return visionGenerator.IsInVisionXZ(team, pos);
    }

    /// <summary>指定座標がクリスタル位置かどうかを判定する</summary>
    private bool IsCrystalPosition(Vector3Int pos)
    {
        return GridHelper.ToGrid(crystalsystem.PCP) == pos
            || GridHelper.ToGrid(crystalsystem.ECP) == pos;
    }

}
