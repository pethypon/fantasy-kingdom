using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;

/// <summary>
/// ゲーム起動のオーケストレーター。
/// 各初期化ステップを専用クラスに委譲し、起動シーケンスの制御のみを担当する。
/// </summary>
public class GameGenerator : MonoBehaviour
{
    // ================================================================
    //  SerializeField（Inspector設定）
    // ================================================================
    [Header("マップ・ユニット")]
    [SerializeField] MapCreate _MapCreate;
    [SerializeField] CrystalSystem _CrystalSystem;
    [SerializeField] TerritorySystem _TerritorySystem;
    [SerializeField] UnitSetting _UnitSetting;
    [FormerlySerializedAs("_MoveGenerater")]
    [SerializeField] MoveGenerator _MoveGenerator;
    [FormerlySerializedAs("_VisionGenerater")]
    [SerializeField] VisionGenerator _VisionGenerator;

    [Header("ゲームシステム")]
    [SerializeField] APSystem _APSystem;
    [SerializeField] BuildSystem _BuildSystem;
    [SerializeField] SummonSystem _SummonSystem;
    [SerializeField] EconomySystem _EconomySystem;
    [SerializeField] BuildingAttackSystem _BuildingAttackSystem;
    [SerializeField] SubCrystalSystem _SubCrystalSystem;
    [SerializeField] DungeonSystem _DungeonSystem;
    [SerializeField] WildBossSystem _WildBossSystem;
    [SerializeField] TurnGenerator _TurnGenerator;
    [SerializeField] SkillSystem _SkillSystem;

    // ★ 追加: PlayerMove / PlayerStart が直参照する系
    [SerializeField] AttackGenerator _AttackPoint;
    [SerializeField] UnitClick _UnitClick;
    [SerializeField] BattleSystem _BattleSystem;
    [SerializeField] TimerSystem _TimerSystem;
    [SerializeField] Transform _CameraTransform;

    [Header("UI")]
    [SerializeField] APPanelUI _APPanelUI;
    [SerializeField] ResourceBarUI _ResourceBarUI;
    private UIBuilder _uiBuilder;

    [Header("Crystal 親オブジェクト")]
    [SerializeField] Transform _PlayerCrystal;
    [SerializeField] Transform _EnemyCrystal;

    [HideInInspector] public List<GameObject> PlayerCrystalChildren = new();
    [HideInInspector] public List<GameObject> EnemyCrystalChildren = new();

    private bool _waitingForTitle = true;
    private FactionState _cachedFactionState;

    void Awake()
    {
        InitSingletons();

        if (ShouldShowTitle())
        {
            InitTitleScreen();
            return;
        }

        _waitingForTitle = false;
        StartGameInit();
    }

    void Update()
    {
        if (!_waitingForTitle) return;

        var title = TitleScreenUI.Instance;
        if (title != null && !title.IsActive)
        {
            _waitingForTitle = false;
            int loadSlot = title.SelectedLoadSlot;
            Destroy(title.gameObject);
            StartGameInit(loadSlot);
        }
    }

    private bool ShouldShowTitle()
    {
        if (GameMenuUI.PendingLoadSlot >= 0) return false;
        if (GameMenuUI.ReturnToTitle)
        {
            GameMenuUI.ReturnToTitle = false;
            return true;
        }
        return true;
    }

    private void InitTitleScreen()
    {
        var titleGo = new GameObject("TitleScreenUI");
        titleGo.AddComponent<TitleScreenUI>();
    }

    private void StartGameInit(int loadSlot = -1)
    {
        SpecialSkillRuntime.ResetForMatch();
        UniqueRewardSystem.Records.Clear();
        var content = R1ContentCatalog.Load();
        SkillData.FixedSkillIds.Clear();
        if (content != null) content.ApplyFixedSkills();

        // 統計をリセット
        MatchStats.GetOrCreate().Reset();

        // ロード要求解決
        int pendingLoad = GameMenuUI.PendingLoadSlot;
        GameMenuUI.PendingLoadSlot = -1;
        if (loadSlot < 0 && pendingLoad >= 0) loadSlot = pendingLoad;

        // セーブデータ読み込み
        SaveSystem.GameSaveData loadData = null;
        if (loadSlot >= 0)
        {
            loadData = SaveSystem.LoadGame(loadSlot);
            if (loadData == null)
            {
                Debug.LogWarning("[GameGenerator] ロードできませんでした。セーブを確認してください。");
                _waitingForTitle = true;
                InitTitleScreen();
                ToastMessageUI.Show("ロードできませんでした。セーブを確認してください", ToastMessageUI.MessageType.Error, 5f);
                return;
            }
        }

        // Step 1: マップ・ユニット生成
        MapInitializer.Initialize(
            _MapCreate, _CrystalSystem, _UnitSetting, _TerritorySystem,
            _MoveGenerator, _VisionGenerator, loadData);

        // ★ TurnGenerator へ参照注入（最重要）
        WireTurnGeneratorReferences();

        MapInitializer.CollectChildren(_PlayerCrystal, PlayerCrystalChildren);
        MapInitializer.CollectChildren(_EnemyCrystal, EnemyCrystalChildren);

        // Step 2: FactionState 生成
        FactionState factionState = InitFactionState();
        if (loadData == null && _MapCreate.FixedHomelands) factionState.Rewards = CampaignRewards.Start();
        _cachedFactionState = factionState;

        // Step 3: ゲームシステム初期化
        SystemInitializer.InitGameSystems(
            this, _TurnGenerator, factionState,
            _MapCreate, _TerritorySystem, _APSystem,
            _MoveGenerator, _VisionGenerator, _CrystalSystem, _UnitSetting,
            ref _BuildSystem, ref _SummonSystem, ref _EconomySystem,
            ref _BuildingAttackSystem, ref _SubCrystalSystem,
            ref _DungeonSystem, ref _WildBossSystem, _uiBuilder);

        SystemInitializer.InitSkillsAndTimer(
            this, _TurnGenerator, factionState,
            _MoveGenerator, _UnitSetting, ref _SkillSystem);

        // SystemInitializer で生成されるものを再注入（上書き）
        if (_TurnGenerator != null)
        {
            var sys = _TurnGenerator.Systems;
            sys.BuildSystem = _BuildSystem;
            sys.SummonSystem = _SummonSystem;
            sys.EconomySystem = _EconomySystem;
            sys.BuildingAttackSystem = _BuildingAttackSystem;
            sys.SubCrystalSystem = _SubCrystalSystem;
            sys.DungeonSystem = _DungeonSystem;
            sys.WildBossSystem = _WildBossSystem;
            sys.SkillSystem = _SkillSystem;
            sys.TimerSystem = sys.TimerSystem ?? _TimerSystem;
            sys.FactionState = factionState;
            sys.TerritorySystem = _TerritorySystem;
        }

        var neutral = gameObject.AddComponent<NeutralFactionSystem>();
        neutral.Init(_TurnGenerator.Systems);
        _TurnGenerator.Systems.NeutralFactionSystem = neutral;
        _MoveGenerator.NeutralParent = neutral.UnitParent;
        _VisionGenerator.NeutralParent = neutral.UnitParent;

        // Step 4: 経済・資源・UnitRegistry
        if (loadData != null)
            EconomyInitializer.InitializeForLoad(factionState, _APPanelUI, _ResourceBarUI, _UnitSetting, _BuildSystem);
        else
            EconomyInitializer.InitializeNewGame(factionState, _APPanelUI, _ResourceBarUI, _UnitSetting, _BuildSystem);

        // Step 5: UX系UI
        UIInitializer.Initialize(_TurnGenerator, _APSystem);

        // Step 6: ObjectPool プレウォーム
        PrewarmObjectPools();

        // Step 7: AI
        SystemInitializer.InitAI(
            _TurnGenerator, _MoveGenerator, _VisionGenerator,
            _APSystem, _UnitSetting, _CrystalSystem, _MapCreate,
            _BuildSystem, _SummonSystem, _cachedFactionState,
            _SkillSystem, _SubCrystalSystem, loadData);

        // Step 8: ゲームメニュー
        InitGameMenu(factionState);

        _TurnGenerator.ConfigureSimultaneous(loadData?.HasSimultaneousMode == true ? loadData.Simultaneous : null, loadData != null && !loadData.HasSimultaneousMode);

        // Step 9: ロードデータ適用
        if (loadData != null)
        {
            SaveGameApplier.Apply(
                loadData, factionState, _TurnGenerator,
                _UnitSetting, _CrystalSystem, _BuildSystem,
                _MoveGenerator, _VisionGenerator, _MapCreate,
                _SummonSystem);
        }

        // ★ 最終チェック
        ValidateTurnGeneratorWiring();

        // 初期化完了後の視界再計算: MapInitializer.Initialize 時点では
        // WildBoss/Dungeon マーカーがまだ生成されていないため、
        // ここで明示的に VisionPoint を呼んで Turn1 開始前に正しい視界状態にする。
        // MapInitializer 内の VisionPoint と同一フレームになるため、
        // 必ず MarkVisionDirty で同フレームキャッシュを無効化してから再計算する
        // （これを怠ると視界外の強敵・ダンジョン・頭上UIが初期表示されたまま残る）。
        if (_VisionGenerator != null && _MapCreate != null && _MoveGenerator != null && _CrystalSystem != null)
        {
            _VisionGenerator.MarkVisionDirty();
            _VisionGenerator.VisionPoint(_MapCreate, _MoveGenerator, _CrystalSystem);
        }

        // Step 10: 最初のターン開始
        if (_TurnGenerator != null)
            _TurnGenerator.StartFirstTurn(loadData == null);
        else
            Debug.LogError("[GameGenerator] TurnGenerator が null のためゲームを開始できません");
    }

    private void WireTurnGeneratorReferences()
    {
        if (_TurnGenerator == null)
        {
            Debug.LogError("[GameGenerator] TurnGenerator が未設定です");
            return;
        }

        // フォールバック取得
        _AttackPoint ??= Object.FindFirstObjectByType<AttackGenerator>();
        _UnitClick ??= Object.FindFirstObjectByType<UnitClick>();
        _BattleSystem ??= Object.FindFirstObjectByType<BattleSystem>();
        _TimerSystem ??= Object.FindFirstObjectByType<TimerSystem>();

        if (_CameraTransform == null && Camera.main != null)
            _CameraTransform = Camera.main.transform;

        var sys = _TurnGenerator.Systems;

        // 基盤
        sys.MapCreate = _MapCreate;
        sys.CrystalSystem = _CrystalSystem;
        sys.UnitSetting = _UnitSetting;
        sys.MoveGenerator = _MoveGenerator;
        sys.VisionGenerator = _VisionGenerator;
        sys.APSystem = _APSystem;

        // コア
        sys.AttackGenerator = _AttackPoint;
        sys.UnitClick = _UnitClick;
        sys.BattleSystem = _BattleSystem;
        sys.TimerSystem = _TimerSystem;

        // カメラ
        _TurnGenerator.Context.CameraObject = _CameraTransform;
    }

    private void ValidateTurnGeneratorWiring()
    {
        if (_TurnGenerator == null) return;
        var sys = _TurnGenerator.Systems;

        if (sys.CrystalSystem == null) Debug.LogError("[WireCheck] CrystalSystem is null");
        if (sys.UnitSetting == null) Debug.LogError("[WireCheck] UnitSetting is null");
        if (sys.APSystem == null) Debug.LogError("[WireCheck] APSystem is null");
        if (sys.MoveGenerator == null) Debug.LogError("[WireCheck] MoveGenerator is null");
        if (sys.VisionGenerator == null) Debug.LogError("[WireCheck] VisionGenerator is null");
        if (sys.UnitClick == null) Debug.LogError("[WireCheck] UnitClick is null");
        if (sys.AttackGenerator == null) Debug.LogError("[WireCheck] AttackGenerator is null");
    }

    private void InitSingletons()
    {
        if (ObjectPool.Instance == null)
        {
            var poolGo = new GameObject("ObjectPool");
            poolGo.AddComponent<ObjectPool>();
        }

        if (UnitRegistry.Instance == null)
        {
            var regGo = new GameObject("UnitRegistry");
            regGo.AddComponent<UnitRegistry>();
        }

        _uiBuilder = Object.FindFirstObjectByType<UIBuilder>();
        if (_uiBuilder == null)
        {
            var uiGo = new GameObject("UIBuilder");
            _uiBuilder = uiGo.AddComponent<UIBuilder>();
        }

        if (_APPanelUI == null && _uiBuilder.APPanel != null)
            _APPanelUI = _uiBuilder.APPanel;
        if (_ResourceBarUI == null && _uiBuilder.ResourceBar != null)
            _ResourceBarUI = _uiBuilder.ResourceBar;
    }

    private FactionState InitFactionState()
    {
        var playerNationGo = new GameObject("PlayerNation");
        playerNationGo.transform.SetParent(_PlayerCrystal);
        var playerNation = playerNationGo.AddComponent<NationState>();

        var enemyNationGo = new GameObject("EnemyNation");
        enemyNationGo.transform.SetParent(_EnemyCrystal);
        var enemyNation = enemyNationGo.AddComponent<NationState>();

        var factionGo = new GameObject("FactionState");
        FactionState factionState = factionGo.AddComponent<FactionState>();
        factionState.PlayerNation = playerNation;
        factionState.EnemyNation = enemyNation;
        _APSystem.Init(factionState, _MapCreate);

        return factionState;
    }

    private void InitGameMenu(FactionState factionState)
    {
        var menuGo = new GameObject("GameMenuUI");
        var menu = menuGo.AddComponent<GameMenuUI>();
        menu.Init(_TurnGenerator, factionState);
    }

    private void PrewarmObjectPools()
    {
        if (ObjectPool.Instance == null) return;

        if (_MoveGenerator != null && _MoveGenerator.MovePoint != null)
            ObjectPool.Instance.Prewarm(_MoveGenerator.MovePoint, 30, _MoveGenerator.Move);

        if (_TurnGenerator != null && _TurnGenerator.Systems.AttackGenerator != null && _TurnGenerator.Systems.AttackGenerator.AttackPoint != null)
            ObjectPool.Instance.Prewarm(_TurnGenerator.Systems.AttackGenerator.AttackPoint, 15, _TurnGenerator.Systems.AttackGenerator.APparent);
    }
}
