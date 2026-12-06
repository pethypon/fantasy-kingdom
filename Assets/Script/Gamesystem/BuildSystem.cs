using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 建築システム: カーソル追従・設置可否判定・建築物の設置を管理する。
/// </summary>
public partial class BuildSystem : MonoBehaviour
{
    private void OnDestroy() { cursor?.Destroy(); DestroyEngineerRange(); }
    // ---- 外部参照（Init で注入） ----
    private TurnGenerator turnGenerator;
    private TerritorySystem territorysystem;
    private APSystem apsystem;
    private FactionState factionState;
    private MoveGenerator moveGenerator;
    private MapCreate mapcreate;

    // ---- サブクリスタルシステム（後から注入） ----
    public SubCrystalSystem subCrystalSystem;

    // ---- プレハブ（Inspector で割り当て。未割当時は Cube フォールバック） ----
    [Header("建築物プレハブ（Inspector割当）")]
    [SerializeField] private SerializableFacilityPrefab[] facilityPrefabs;

    [System.Serializable]
    public struct SerializableFacilityPrefab
    {
        public FacilityKind kind;
        public GameObject prefab;
    }

    private Dictionary<FacilityKind, GameObject> prefabMap;

    // ---- 建築モード状態 ----
    public bool IsActive { get; private set; }
    public FacilityKind SelectedFacility { get; private set; }

    // ---- カーソル（BuildCursorController に委譲） ----
    private BuildCursorController cursor;
    private bool canPlace;

    // ---- 建築物の親（チーム別） ----
    [Header("建築物の親Transform（チーム別）")]
    public Transform PlayerBuildingParent;
    public Transform EnemyBuildingParent;

    /// <summary>指定チームの建築物親を返す</summary>
    public Transform GetBuildingParent(Team team)
        => team == Team.Player ? PlayerBuildingParent : EnemyBuildingParent;

    /// <summary>指定チーム・施設種別の設置済み数を返す</summary>
    public int GetBuildingCount(Team team, FacilityKind kind)
    {
        var parent = GetBuildingParent(team);
        if (parent == null) return 0;
        int count = 0;
        for (int i = 0; i < parent.childCount; i++)
        {
            var s = parent.GetChild(i).GetComponent<Status>();
            if (s != null && s.facilityKind == kind) count++;
        }
        return count;
    }

    // ---- 設置済み建築物の位置管理 ----
    private HashSet<Vector3Int> buildingPositions = new HashSet<Vector3Int>();

    // ---- 検証ロジック（BuildValidatorに委譲） ----
    private BuildValidator validator;

    // ==================================================================
    //  初期化
    // ==================================================================
    public void Init(TurnGenerator turnGenerator, TerritorySystem territorysystem,
                     APSystem apsystem, FactionState factionState,
                     MoveGenerator moveGenerator, MapCreate mapcreate)
    {
        this.turnGenerator = turnGenerator;
        this.territorysystem = territorysystem;
        this.apsystem = apsystem;
        this.factionState = factionState;
        this.moveGenerator = moveGenerator;
        this.mapcreate = mapcreate;

        // MoveGenerator が占有セル再計算時に壁を再収集できるよう自身を注入
        if (moveGenerator != null)
            moveGenerator.BuildSystemRef = this;

        // プレハブマップ構築
        prefabMap = new Dictionary<FacilityKind, GameObject>();
        if (facilityPrefabs != null)
        {
            foreach (var entry in facilityPrefabs)
            {
                if (entry.prefab != null)
                    prefabMap[entry.kind] = entry.prefab;
            }
        }

        // BuildValidator初期化
        validator = new BuildValidator(territorysystem, mapcreate, moveGenerator, buildingPositions);

        // カーソルコントローラー初期化
        cursor = new BuildCursorController();

        // 建築物の親が無ければ作成（チーム別）
        if (PlayerBuildingParent == null)
        {
            var go = new GameObject("PlayerBuildings");
            PlayerBuildingParent = go.transform;
        }
        if (EnemyBuildingParent == null)
        {
            var go = new GameObject("EnemyBuildings");
            EnemyBuildingParent = go.transform;
        }
    }

    // ==================================================================
    //  建築モード開始 / 解除
    // ==================================================================
    public void StartBuildMode(FacilityKind facility)
    {
        if (turnGenerator != null && turnGenerator.DeveloperPlayerAIEnabled) return;
        if (IsActive) CancelBuildMode();

        SelectedFacility = facility;
        SelectedDefinition = null;
        EngineerBuilder = null;
        HideEngineerRange();
        hasPlacementFeedback = false;
        IsActive = true;
        canPlace = false;

        cursor.Create();
        { if (DevelopmentLog.IsEnabled(AILogLevel.Verbose)) DevelopmentLog.Log($"[BuildSystem] 建築モード開始: {facility}"); }
    }

    public void CancelBuildMode()
    {
        IsActive = false;
        EngineerBuilder = null;
        HideEngineerRange();
        PlacementFailureReason = null;
        turnGenerator?.Systems.InputHintUI?.SetHints(InputHintUI.Hints.PlayerMove);
        cursor.Destroy();
        { if (DevelopmentLog.IsEnabled(AILogLevel.Verbose)) DevelopmentLog.Log("[BuildSystem] 建築モード解除"); }
    }

    // ==================================================================
    //  カーソル更新（PlayerMove.Update から毎フレーム呼ばれる）
    // ==================================================================
    public void UpdateCursor()
    {
        if (!IsActive) return;
        if (IsEngineerBuild) RefreshEngineerRange();

        if (!cursor.TryGetGridPosition(out Vector3Int gridPos))
        {
            cursor.SetVisible(false);
            SetPlacementFeedback("配置不可：マップ上のマスを選択してください");
            return;
        }
        // Keep the pointed cell; silently clamping to another cell hides the reason.
        var snapped = gridPos;
        if (mapcreate.TryGetHeight(gridPos.x,gridPos.z,out float y)) snapped.y=Mathf.RoundToInt(y);
        string reason=GetPlacementFailure(snapped);
        canPlace=reason==null;
        cursor.UpdatePosition(snapped,canPlace);
        SetPlacementFeedback(reason);
    }

    public string PlacementFailureReason { get; private set; }
    bool hasPlacementFeedback;
    public string GetPlacementFailure(Vector3Int position)
    {
        return (SelectedDefinition != null ? GetCostFailure(SelectedDefinition, Team.Player) : BuildValidator.CostFailure(SelectedFacility,factionState))
            ?? validator.PlacementFailure(position,SelectedFacility,subCrystalSystem,turnGenerator.Systems.CrystalSystem);
    }

    void SetPlacementFeedback(string reason)
    {
        if (hasPlacementFeedback && PlacementFailureReason==reason) return;
        hasPlacementFeedback=true;
        PlacementFailureReason=reason;
        turnGenerator?.Systems.InputHintUI?.SetHints((IsEngineerBuild ? "工兵建築：資源費2倍　[右クリック]取消" : InputHintUI.Hints.BuildMode) + "\n" +
            (reason==null ? "<color=#A9E5B1>建築可能</color>" : "<color=#FFB7A3>"+reason+"</color>"));
    }

    // ==================================================================
    //  設置試行（左クリック時に呼ばれる）
    // ==================================================================
    public bool TryPlace()
    {
        var simultaneous = turnGenerator?.Simultaneous;
        if (simultaneous?.Enabled == true && !simultaneous.IsCommitting)
            return simultaneous.TryCommit(null, TryPlaceCore, out _);
        return TryPlaceCore();
    }

    bool TryPlaceCore()
    {
        if (turnGenerator?.Simultaneous?.Enabled == true && turnGenerator.Simultaneous.Paused) return false;
        if (!IsActive) return false;
        string reason=cursor.IsVisible ? GetPlacementFailure(cursor.LastPosition) : "配置不可：マップ上のマスを選択してください";
        if (reason!=null) {SetPlacementFeedback(reason);ToastMessageUI.Show(reason,ToastMessageUI.MessageType.Warning);return false;}

        if (IsEngineerBuild)
        {
            bool placed = SelectedDefinition != null ? TryEngineerPlace(EngineerBuilder, cursor.LastPosition, SelectedDefinition)
                : TryEngineerPlace(EngineerBuilder, cursor.LastPosition, SelectedFacility);
            if (!placed) return false;
            NotifyMLObservation(cursor.LastPosition);
            CancelBuildMode();
            return true;
        }

        if (SelectedDefinition != null)
        {
            if (!TryPlaceDefinition(cursor.LastPosition, SelectedDefinition, Team.Player)) return false;
            NotifyMLObservation(cursor.LastPosition);
            CancelBuildMode();
            return true;
        }

        if(RealtimeConstructionEnabled)
        {
            if(!TryStartRealtimeConstruction(cursor.LastPosition,SelectedFacility,Team.Player))return false;
            NotifyMLObservation(cursor.LastPosition);CancelBuildMode();return true;
        }

        bool isSubCrystal = FacilityData.IsSubCrystal(SelectedFacility);
        GameObject placedBuilding;

        if (isSubCrystal)
        {
            if (factionState.GetSubCrystals(Team.Player) <= 0)
            {
                { if (DevelopmentLog.IsEnabled(AILogLevel.Verbose)) DevelopmentLog.Log("[BuildSystem] サブクリスタル不足: 設置不可"); }
                return false;
            }
            if (!apsystem.CanBuild(Team.Player, SelectedFacility, factionState)) return false;
            placedBuilding = InstantiateBuilding(cursor.LastPosition, SelectedFacility, Team.Player);
            if (placedBuilding == null) return false;
            apsystem.ConsumeBuild(Team.Player, SelectedFacility, factionState);
            factionState.ModifySubCrystals(Team.Player, -1);

            if (subCrystalSystem != null && PlayerBuildingParent.childCount > 0)
            {
                var lastBuilding = PlayerBuildingParent.GetChild(PlayerBuildingParent.childCount - 1).gameObject;
                subCrystalSystem.ExpandTerritory(lastBuilding, Team.Player);
                turnGenerator.Systems.DungeonSystem?.ActivateFromSubCrystal(
                    GridHelper.ToGrid(lastBuilding.transform.position), Team.Player);
            }
        }
        else
        {
            if (!apsystem.CanBuild(Team.Player, SelectedFacility, factionState))
            {
                { if (DevelopmentLog.IsEnabled(AILogLevel.Verbose)) DevelopmentLog.Log("[BuildSystem] AP/リソース不足: 設置不可"); }
                return false;
            }

            placedBuilding = InstantiateBuilding(cursor.LastPosition, SelectedFacility, Team.Player);
            if (placedBuilding == null) return false;
            apsystem.ConsumeBuild(Team.Player, SelectedFacility, factionState);
        }

        // ML観測: プレイヤーの建築をMLシステムに記録
        NotifyMLObservation(cursor.LastPosition);

        CancelBuildMode();

        // 建物配置後に視界を即時更新して配置オブジェクトの表示状態を正しくする
        turnGenerator.Systems.VisionGenerator?.MarkVisionDirty();
        turnGenerator.Systems.RefreshVision();
        BoardActionFeedback.Build(placedBuilding.GetComponent<Status>());

        return true;
    }

    // 設置可否チェック → BuildValidator に委譲
    private bool CheckCanPlace(Vector3Int pos)
        => validator.CheckCanPlace(pos, SelectedFacility, subCrystalSystem, turnGenerator.Systems.CrystalSystem);

    // ==================================================================
    //  建築物のインスタンス生成（共通処理）
    // ==================================================================

    /// <summary>
    /// 建築物を指定位置に生成する。プレイヤー・AI共通のコアロジック。
    /// SetPos から正しい Y 座標を取得して配置する。
    /// </summary>
    private GameObject InstantiateBuilding(Vector3Int pos, FacilityKind facility, Team team, FacilityDefinitionData definition = null,
        ConstructionSite.State construction = null)
    {
        if (!FacilityData.Table.TryGetValue(facility, out var info)) return null;
        if (definition != null) info = definition.GetInfo();

        // SetPos から正しい Y 座標を取得
        float placeY = pos.y;
        if (mapcreate.TryGetHeight(pos.x, pos.z, out float height))
            placeY = height;

        Vector3 worldPos = new Vector3(pos.x, placeY, pos.z);
        Transform parent = GetBuildingParent(team);

        // プレハブ or フォールバック生成
        GameObject building;
        try
        {
            var visualDefinition = definition ?? FacilityAuthoringCatalog.Loaded?.FindStandard(facility);
            if (visualDefinition != null && visualDefinition.prefab != null)
            {
                building = Instantiate(visualDefinition.prefab, worldPos, Quaternion.identity, parent);
            }
            else if (prefabMap != null && prefabMap.TryGetValue(facility, out GameObject prefab) && prefab != null)
            {
                building = Instantiate(prefab, worldPos, Quaternion.identity, parent);
            }
            else
            {
                building = CreateFallbackBuilding(worldPos, facility, parent);
            }
        }
        catch (System.Exception error)
        {
            // A damaged prefab or a component destroying its own clone in Awake
            // can make Unity's Instantiate fail. All paid paths commit only after
            // a valid instance exists, so this boundary leaves AP/materials intact.
            Debug.LogWarning("[BuildSystem] 建物を生成できませんでした。Prefabを確認してください: " + error.Message);
            return null;
        }
        // Unity can also return a destroyed object wrapper without throwing.
        if (building == null) return null;

        // Status コンポーネントを設定
        var status = ConfigureBuildingStatus(building, facility, team, info);
        if (status != null)
        {
            status.AuthoredFacility = definition;
            status.authoredFacilityId = definition != null ? definition.definitionId : null;
            if(construction!=null)InitializeConstructionSite(status,construction);
            StatusBalanceRefresh.RecordDefinitionBaseline(status);
            BoardActorPresentation.Apply(status, building);
        }
        if (definition != null) building.name = definition.displayName;

        // UnitRegistry へ登録（壁遮蔽判定・ボスAI等が参照する）
        if (status != null)
            UnitRegistry.Instance?.Register(status);

        // Block レイヤーに設定
        building.layer = LayerMask.NameToLayer("Block");

        // 建築物位置を記録
        buildingPositions.Add(GridHelper.ToGrid(worldPos));

        // 壁の場合は UnitPointData に追加（全駒通過不可）
        if (FacilityData.IsWall(facility) && construction==null)
        {
            moveGenerator.AddOccupied(GridHelper.ToUnitPoint(pos));
        }

        { if (DevelopmentLog.IsEnabled(AILogLevel.Verbose)) DevelopmentLog.Log($"[BuildSystem] {info.DisplayName} を ({pos.x}, {Mathf.RoundToInt(placeY)}, {pos.z}) に設置 ({team})"); }
        EconomySystem.RecalculateCapacity(this, factionState, team);
        return building;
    }

    /// <summary>プレハブ未割当時のフォールバック建築物を生成する</summary>
    private static GameObject CreateFallbackBuilding(Vector3 worldPos, FacilityKind facility, Transform parent)
    {
        var building = GameObject.CreatePrimitive(PrimitiveType.Cube);
        building.transform.position = worldPos;
        building.transform.SetParent(parent);
        building.name = facility.ToString();

        var renderer = building.GetComponent<Renderer>();
        if (renderer != null)
        {
            PrimitiveMaterialBinding.Apply(renderer, BrandGuide.GetFacilityFallbackColor(facility));
        }
        return building;
    }

    /// <summary>建築物の Status コンポーネントを設定する</summary>
    private static Status ConfigureBuildingStatus(GameObject building, FacilityKind facility,
                                                   Team team, FacilityData.FacilityInfo info)
    {
        var status = building.GetComponent<Status>();
        if (status == null) status = building.AddComponent<Status>();

        status.kind = FacilityData.ToUnitKind(facility);
        status.team = team;
        status.type = FacilityData.IsWall(facility) ? Type.Wall : Type.Building;
        status.direction = team == Team.Player ? Direction.N : Direction.S;
        status.HP = info.HP;
        status.MaxHP = info.HP;
        status.DEF = info.DEF;
        status.ATK = info.ATK;
        status.Level = 1;
        status.facilityKind = facility;
        return status;
    }

    // ==================================================================
    //  建築物の強化
    // ==================================================================
    public bool TryUpgrade(Status target)
    {
        if(RealtimeConstructionEnabled)return TryStartRealtimeUpgrade(target);
        if (target == null) return false;
        if (target.type != Type.Building && target.type != Type.Wall) return false;

        Team team = target.team;
        if (team != Team.Player && team != Team.Enemy) return false;

        var facility = target.facilityKind;
        int currentLevel = Mathf.Max(1, target.Level);
        int maxLevel = FacilityData.GetMaxLevel(target);
        if (currentLevel >= maxLevel) return false;

        var res = team == Team.Player ? factionState.PlayerResources : factionState.EnemyResources;
        int currentAP = factionState.GetAP(team);
        if (!FacilityData.CanUpgrade(res, currentAP, target, currentLevel))
        {
            { if (DevelopmentLog.IsEnabled(AILogLevel.Verbose)) DevelopmentLog.Log($"[BuildSystem] 強化不可: {facility} Lv{currentLevel} → Lv{currentLevel + 1}"); }
            return false;
        }

        // コスト消費
        var apData = team == Team.Player ? factionState.PlayerAP : factionState.EnemyAP;
        var upgradeData = FacilityData.GetLevel(target, currentLevel + 1);
        FacilityData.Consume(res, upgradeData.UpgradeCost);
        apData.Current = Mathf.Max(0, apData.Current - upgradeData.UpgradeAP);

        // レベルアップ & ステータス更新
        target.Level = currentLevel + 1;
        var newData = FacilityData.GetLevel(target, target.Level);
        target.HP = newData.HP;
        target.MaxHP = newData.HP;
        target.DEF = newData.DEF;
        target.ATK = newData.ATK;
        StatusBalanceRefresh.RecordDefinitionBaseline(target);
        EconomySystem.RecalculateCapacity(this, factionState, team);

        { if (DevelopmentLog.IsEnabled(AILogLevel.Verbose)) DevelopmentLog.Log($"[BuildSystem] 強化完了: {facility} Lv{currentLevel} → Lv{target.Level}"); }
        return true;
    }

    // ==================================================================
    //  建築物位置管理
    // ==================================================================
    public void RemoveBuildingPosition(Vector3Int pos) => buildingPositions.RemoveWhere(p => p.x == pos.x && p.z == pos.z);
    public bool HasBuildingAt(Vector3Int pos)
    {
        foreach (var cell in buildingPositions)
            if (cell.x == pos.x && cell.z == pos.z) return true;
        return false;
    }

    // ==================================================================
    //  ロード復元用: コスト消費なしの建築物生成
    // ==================================================================

    /// <summary>
    /// セーブデータ復元用に建築物を生成する。
    /// AP/資源/サブクリスタル数を消費しない（資源状態はセーブデータから別途復元される）。
    /// サブクリスタルの場合は領地拡張も再実行する。
    /// </summary>
    public Status PlaceBuildingForLoad(Vector3Int pos, FacilityKind facility, Team team, string definitionId = null, ConstructionSite.State construction = null)
    {
        var definition = FacilityAuthoringCatalog.Loaded?.Find(definitionId);
        if (!string.IsNullOrEmpty(definitionId) && definition == null)
        {
            Debug.LogWarning("[建物設定] 保存した建物 ID が見つかりません。互換建物で復元します: " + definitionId);
        }
        if (definition != null) facility = definition.behaviourKind;
        var building = InstantiateBuilding(pos, facility, team, definition, construction);
        if (building == null) return null;

        if (construction==null && FacilityData.IsSubCrystal(facility) && subCrystalSystem != null)
            subCrystalSystem.ExpandTerritory(building, team);

        var status = building.GetComponent<Status>();
        if (status != null && !string.IsNullOrEmpty(definitionId)) status.authoredFacilityId = definitionId;
        return status;
    }

    // ==================================================================
    //  AI用: カーソル不要の直接建築
    // ==================================================================

    /// <summary>AI用: 指定位置に建築物を設置する（カーソル・UI不要）</summary>
    public bool AIPlaceBuilding(Vector3Int pos, FacilityKind facility, Team team)
    {
        if(RealtimeConstructionEnabled)return TryStartRealtimeConstruction(pos,facility,team);
        if (!FacilityData.Table.TryGetValue(facility, out var info))
        {
            Debug.LogWarning($"[BuildSystem] AIPlaceBuilding失敗: {facility} FacilityDataに未登録");
            return false;
        }

        if (!apsystem.CanBuild(team, facility, factionState))
        {
            { if (DevelopmentLog.IsEnabled(AILogLevel.Verbose)) DevelopmentLog.Log($"[BuildSystem] AIPlaceBuilding失敗: {facility} CanBuild=false (AP={apsystem.GetAP(team)} 必要={info.APCost})"); }
            return false;
        }

        bool isSubCrystal = FacilityData.IsSubCrystal(facility);
        if (isSubCrystal)
        {
            if (subCrystalSystem == null) return false;
            if (!subCrystalSystem.CanPlaceSubCrystal(pos, team)) return false;
        }
        else
        {
            if (!AICheckCanPlace(pos, team, facility)) return false;
        }

        // 建築物を配置（共通処理）
        var building = InstantiateBuilding(pos, facility, team);
        if (building == null) return false;
        // Match player/authored transactions: no payment, action event, or
        // sub-crystal consumption occurs for a failed prefab instance.
        apsystem.ConsumeBuild(team, facility, factionState);
        _lastPlacedBuilding = building;

        // サブクリスタルの場合は領地拡張
        if (isSubCrystal && subCrystalSystem != null)
        {
            factionState.ModifySubCrystals(team, -1);
            if (building != null)
            {
                subCrystalSystem.ExpandTerritory(building, team);
                turnGenerator.Systems.DungeonSystem?.ActivateFromSubCrystal(
                    GridHelper.ToGrid(building.transform.position), team);
            }
        }

        { if (DevelopmentLog.IsEnabled(AILogLevel.Verbose)) DevelopmentLog.Log($"[BuildSystem] AI({team}) {info.DisplayName} を ({pos.x},{pos.y},{pos.z}) に設置"); }

        // 建物配置後に視界を即時更新して配置オブジェクトの表示状態を正しくする
        turnGenerator.Systems.VisionGenerator?.MarkVisionDirty();
        turnGenerator.Systems.RefreshVision();
        BoardActionFeedback.Build(building.GetComponent<Status>());

        return true;
    }

    /// <summary>AI用: 設置可否チェック（任意チーム対応）</summary>
    private bool AICheckCanPlace(Vector3Int pos, Team team, FacilityKind? facility = null)
    {
        if (mapcreate == null || !mapcreate.HasTileAt(pos.x, pos.z)) return false;
        if (mapcreate.Environment.BlocksMovement(pos.x, pos.z)) return false;
        // 領地チェック
        if (!territorysystem.IsInTerritory(pos, team))
        {
            { if (DevelopmentLog.IsEnabled(AILogLevel.Verbose)) DevelopmentLog.Log($"[BuildSystem] AICheckCanPlace: ({pos.x},{pos.z}) は領地外"); }
            return false;
        }
        if (facility == FacilityKind.Mine && R2EconomyRules.DisallowNewHomeMines) return false; // Provisional R2 home-mine prevention.

        // クリスタル位置チェック
        if (IsCrystalPosition(pos))
        {
            { if (DevelopmentLog.IsEnabled(AILogLevel.Verbose)) DevelopmentLog.Log($"[BuildSystem] AICheckCanPlace: ({pos.x},{pos.z}) はクリスタル位置"); }
            return false;
        }

        // 建物位置チェック
        if (HasBuildingAtXZ(pos))
        {
            { if (DevelopmentLog.IsEnabled(AILogLevel.Verbose)) DevelopmentLog.Log($"[BuildSystem] AICheckCanPlace: ({pos.x},{pos.z}) に既存建物あり"); }
            return false;
        }

        return true;
    }

    // 最後にAIが配置した建物（SubCrystal領地拡張用）
    private GameObject _lastPlacedBuilding;
    public GameObject GetLastPlacedBuilding() => _lastPlacedBuilding;

    /// <summary>AI用: 指定チームの領地内で建築可能な位置一覧を返す</summary>
    public List<Vector3Int> AIGetBuildablePositions(Team team)
    {
        var result = new List<Vector3Int>();
        CollectAIBuildablePositions(team, result);
        return result;
    }

    /// <summary>Reuses caller-owned storage; terrain heights come from the map's existing index.</summary>
    public void CollectAIBuildablePositions(Team team, List<Vector3Int> result)
    {
        if (result == null) throw new System.ArgumentNullException(nameof(result));
        result.Clear();
        var territory = territorysystem.GetTerritory(team);
        if (territory == null) return;

        foreach (var p in territory)
        {
            var pGrid = GridHelper.ToGridXZ(p);
            if (!mapcreate.TryGetHeight(pGrid.x, pGrid.z, out float height)) continue;
            var pos = new Vector3Int(pGrid.x, Mathf.RoundToInt(height), pGrid.z);
            if (AICheckCanPlace(pos, team))
                result.Add(pos);
        }
    }

    // ==================================================================
    //  内部ヘルパー
    // ==================================================================

    /// <summary>指定座標がクリスタル位置かどうかを判定する</summary>
    private bool IsCrystalPosition(Vector3Int pos)
    {
        var crystalSystem = turnGenerator.Systems.CrystalSystem;
        return GridHelper.MatchXZ(crystalSystem.PCP, pos)
            || GridHelper.MatchXZ(crystalSystem.ECP, pos);
    }

    /// <summary>指定座標に既存建築物があるかを判定する（XZ比較）</summary>
    private bool HasBuildingAtXZ(Vector3Int pos)
    {
        foreach (var bp in buildingPositions)
        {
            if (bp.x == pos.x && bp.z == pos.z) return true;
        }
        return false;
    }

    /// <summary>ML観測: プレイヤーの建築をMLシステムに記録</summary>
    private void NotifyMLObservation(Vector3Int pos)
    {
        if (turnGenerator != null && turnGenerator.Systems.AICommander != null)
        {
            Vector3 buildPos = new Vector3(pos.x, 0, pos.z);
            turnGenerator.Systems.AICommander.MLIntegration.ObservePlayerBuild(buildPos, turnGenerator.Context.Turn);
        }
    }
}
