using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;

public class VisionGenerator : MonoBehaviour
{
    private List<Vector3> _setpos;

    // SetRendererVisibility 用の再利用バッファ（アロケーション削減）
    private static readonly List<Renderer> _visRenderers = new List<Renderer>();
    private static readonly List<Collider> _visColliders = new List<Collider>();
    private static readonly List<Canvas>   _visCanvases  = new List<Canvas>();

    // Player が現在見えるマス
    private HashSet<Vector3Int> _playerVisionBox;
    // Player が一度見たマス
    private HashSet<Vector3Int> _playerExplored;

    private List<Status> _playerUnitBox;

    // Enemy が現在見えるマス
    private HashSet<Vector3Int> _enemyVisionBox;
    // Enemy が一度見たマス
    private HashSet<Vector3Int> _enemyExplored;

    private List<Status> _enemyUnitBox;

    // ---- 読み取り専用プロパティ ----
    public IReadOnlyCollection<Vector3Int> PlayerVisionBox => _playerVisionBox;
    public IReadOnlyCollection<Vector3Int> PlayerExplored => _playerExplored;
    public IReadOnlyCollection<Vector3Int> EnemyVisionBox => _enemyVisionBox;
    public IReadOnlyCollection<Vector3Int> EnemyExplored => _enemyExplored;

    // ---- 探索済みデータ操作メソッド ----
    /// <summary>探索済みセルを追加する（セーブデータ復元・駒死亡時用）</summary>
    public void AddExplored(Team team, Vector3Int cell)
    {
        cell.y = 0;
        if (team == Team.Player) _playerExplored?.Add(cell);
        else if (team == Team.Enemy) _enemyExplored?.Add(cell);
    }

    /// <summary>探索済みセルを一括追加する</summary>
    public void AddExploredRange(Team team, IEnumerable<Vector3Int> cells)
    {
        if (team != Team.Player && team != Team.Enemy) return;
        var set = team == Team.Player ? _playerExplored : _enemyExplored;
        if (set != null && cells != null)
            foreach (var cell in cells) set.Add(new Vector3Int(cell.x, 0, cell.z));
    }

    /// <summary>探索済みデータをクリアする（セーブデータ復元用）</summary>
    public void ClearExplored(Team team)
    {
        if (team != Team.Player && team != Team.Enemy) return;
        if (team == Team.Player)
        {
            if (_playerExplored == null) _playerExplored = new HashSet<Vector3Int>();
            else _playerExplored.Clear();
        }
        else
        {
            if (_enemyExplored == null) _enemyExplored = new HashSet<Vector3Int>();
            else _enemyExplored.Clear();
        }
    }

    /// <summary>視界セットが指定セルを含むか</summary>
    public Transform NeutralParent;

    public bool IsInVisionXZ(Team team, Vector3 position)
    {
        if (team != Team.Player && team != Team.Enemy) return false;
        var set = team == Team.Player ? _playerVisionBox : _enemyVisionBox;
        if (set == null) return false;
        var cell = GridHelper.ToGridXZ(position);
        foreach (var seen in set) if (seen.x == cell.x && seen.z == cell.z) return true;
        return false;
    }

    /// <summary>Presentation-only fog mask (includes visible territory). Never use this for AI knowledge or targeting.</summary>
    public bool IsPresentationCellVisible(Vector3 position) => _reusableVisionXZ.Contains(GridHelper.ToGridXZ(position));

    /// <summary>Entity visibility respects per-observer stealth without hiding the shared terrain tile.</summary>
    public bool IsActorVisibleTo(Team team, Status actor)
    {
        if (actor == null || !actor.IsAlive) return false;
        if (actor.team == team) return true;
        return IsInVisionXZ(team, actor.transform.position) && HasUnblockedObserver(team, actor);
    }

    bool HasUnblockedObserver(Team team, Status actor)
    {
        if (actor == null) return true;
        var state = SpecialSkillRuntime.State(actor);
        if (state.archerEscapeTurns <= 0 || state.archerSnapshotIds.Count == 0) return true;
        // Only friendly observers are read. Unseen hostile positions never participate in knowledge evaluation.
        var iterator = CombatRegistry.Enumerate();
        try
        {
            while (iterator.MoveNext())
            {
                var observer = iterator.Current;
                if (observer != null && observer.IsAlive && observer.team == team && SpecialSkillRuntime.InVision(observer, actor)) return true;
            }
        }
        finally { iterator.Dispose(); }
        return false;
    }

    public bool IsInVision(Team team, Vector3Int cell)
    {
        var set = team == Team.Player ? _playerVisionBox : _enemyVisionBox;
        return set != null && set.Contains(cell);
    }

    /// <summary>探索済みセットが指定セルを含むか</summary>
    public bool IsExplored(Team team, Vector3Int cell)
    {
        var set = team == Team.Player ? _playerExplored : _enemyExplored;
        cell.y = 0;
        return set != null && set.Contains(cell);
    }

    [Header("マップクリエイト")]
    [SerializeField] MapCreate mapcreate;

    [Header("ムーブジェネレーター")]
    [FormerlySerializedAs("movegenerater")]
    [SerializeField] MoveGenerator moveGenerator;

    [Header("プレイヤームーブ")]
    [SerializeField] PlayerMove playermove;

    [Header("クリスタルシステム")]
    [SerializeField] CrystalSystem crystalsystem;

    [Header("テリトリーシステム")]
    [SerializeField] TerritorySystem territorysystem;

    [Header("ユニットボックス")]
    [SerializeField] Transform PlayerUnit;
    [SerializeField] Transform EnemyUnit;

    [Header("建築物の親（チーム別）")]
    private Transform _playerBuildingParent;
    private Transform _enemyBuildingParent;

    [Header("強敵関連の親")]
    private Transform _wildBossParent;
    private Transform _wildBossTerritoryParent;

    [Header("ダンジョン関連の親")]
    private Transform _dungeonMarkerParent;

    public void SetBuildingParents(Transform playerParent, Transform enemyParent)
    {
        _playerBuildingParent = playerParent;
        _enemyBuildingParent = enemyParent;
    }

    public void SetWildBossParents(Transform bossParent, Transform territoryParent)
    {
        _wildBossParent = bossParent;
        _wildBossTerritoryParent = territoryParent;
    }

    public void SetDungeonMarkerParent(Transform markerParent)
    {
        _dungeonMarkerParent = markerParent;
    }

    int blockLayerMask;

    // ================================================================
    //  視界キャッシュ（dirty flag パターン）
    //  同一フレーム内の重複再計算を防止し、パフォーマンスを向上させる。
    // ================================================================
    private int _lastVisionFrame = -1;
    private bool _visionDirty = true;

    /// <summary>視界データを無効化する（次回VisionPoint呼び出しで再計算される）</summary>
    public void MarkVisionDirty()
    {
        _visionDirty = true;
    }

    // VisionSetting で使い回す HashSet（GC圧削減）
    private readonly HashSet<Vector3Int> _reusableVisionXZ = new HashSet<Vector3Int>();
    private readonly HashSet<Vector3Int> _reusableExploardXZ = new HashSet<Vector3Int>();

    // 駒の種類ごとの視界データ（Dictionaryで一元管理）
    static readonly Dictionary<Kind, Vector3Int[]> VisionDataMap = new Dictionary<Kind, Vector3Int[]>
    {
        { Kind.Crystal,     RangeVisionBox(-3, 3, -1, 0, -3, 3, true) },
        { Kind.King,        VisionBox(-1, 1, -1, 0, 0, 2, true) },
        { Kind.Knight,      VisionBox(-1, 1, -1, 0, 0, 2, true) },
        { Kind.Archer,      VisionBox(-1, 1, -1, 0, 0, 3, true) },
        { Kind.Magic,       RangeVisionBox(-2, 2, -1, 0, -2, 2, true) },
        { Kind.Assassin,    VisionBox(-1, 1, -1, 0, -1, 2, true) },
        { Kind.Scout,       RangeVisionBox(-2, 2, -1, 0, -2, 2, true) },
        { Kind.Priest,      RangeVisionBox(-1, 1, -1, 0, -1, 1, true) },
        { Kind.Guardian,    RangeVisionBox(-1, 1, -1, 0, 0, 2, true) },
        { Kind.Crossbow,    RangeVisionBox(-1, 1, -1, 0, 0, 2, true) },
        { Kind.Magicsniper, RangeVisionBox(-4, 4, -1, 0, -1, 1, true) },
        { Kind.Bomber,      VisionBox(-1, 1, -1, 0, 0, 3, true) },
        { Kind.SubCrystal,  RangeVisionBox(-2, 2, -1, 0, -2, 2, true) },

        // BOSS: 広めの視界（指揮官として周囲を広く把握）
        { Kind.Boss,        RangeVisionBox(-3, 3, -1, 0, -3, 3, true) },
    };

    public static System.Collections.Generic.IReadOnlyList<Vector3Int> BaseVisionOffsets(Kind kind)
        => VisionDataMap.TryGetValue(LegacyVisionRole(kind), out var offsets) ? offsets : System.Array.Empty<Vector3Int>();
    static Kind LegacyVisionRole(Kind kind) => kind == Kind.HolyKnight || kind == Kind.HeavyWarrior || kind == Kind.DragonKnight
        ? Kind.Knight : kind == Kind.Ninja ? Kind.Assassin : kind;

    // Custom masks are weakly cached by definition, never by Kind: several authored pieces can share one AI role.
    sealed class MaskVisionCache
    {
        public MaskVisionCache() { }
        public long Cells;
        public int X, Z;
        public bool Independent;
        public Vector3Int[] North, South;
    }
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<BoardTilePattern, MaskVisionCache> customVision
        = new System.Runtime.CompilerServices.ConditionalWeakTable<BoardTilePattern, MaskVisionCache>();
    static readonly Dictionary<Kind, Vector3Int[]> southVision = CreateSouthVision();
    static Dictionary<Kind, Vector3Int[]> CreateSouthVision()
    {
        var result = new Dictionary<Kind, Vector3Int[]>();
        foreach (var pair in VisionDataMap)
        {
            var copy = new Vector3Int[pair.Value.Length];
            for (int i = 0; i < copy.Length; i++) copy[i] = ApplyDirection(pair.Value[i], Direction.S);
            result.Add(pair.Key, copy);
        }
        return result;
    }
    /// <summary>World-facing offsets for this exact authored actor. Legacy vision keeps its historical N/S rotation.</summary>
    public static IReadOnlyList<Vector3Int> BaseVisionOffsets(Status actor)
        => actor == null ? System.Array.Empty<Vector3Int>() : BaseVisionOffsets(actor.kind, actor.direction, BoardActionProfile.For(actor));
    public static IReadOnlyList<Vector3Int> BaseVisionOffsets(Kind kind, Direction direction, BoardActionProfile profile)
    {
        var mask = profile != null ? profile.vision : null;
        kind = LegacyVisionRole(kind);
        if (mask == null || !mask.useCustom)
            return direction == Direction.S && southVision.TryGetValue(kind, out var south) ? south : BaseVisionOffsets(kind);
        var cache = customVision.GetOrCreateValue(mask);
        if (cache.North == null || cache.Cells != mask.cells || cache.X != mask.originX || cache.Z != mask.originZ
            || cache.Independent != mask.directionIndependent)
        {
            var offsets = mask.Offsets;
            cache.North = new Vector3Int[offsets.Count]; cache.South = new Vector3Int[offsets.Count];
            for (int i = 0; i < offsets.Count; i++)
            {
                var o = offsets[i];
                cache.North[i] = new Vector3Int(o.x, 0, o.y);
                cache.South[i] = new Vector3Int(o.x, 0, mask.directionIndependent ? o.y : -o.y);
            }
            cache.Cells = mask.cells; cache.X = mask.originX; cache.Z = mask.originZ; cache.Independent = mask.directionIndependent;
        }
        return direction == Direction.S ? cache.South : cache.North;
    }

    static Vector3Int[] VisionBox
        (
            int minx, int maxx,
            int miny, int maxy,
            int minz, int maxz,
            bool PiecePosition
        )
    {
        var list = new List<Vector3Int>();
        for (int visionpointx = minx; visionpointx <= maxx; visionpointx++)
            for (int visionpointy = miny; visionpointy <= maxy; visionpointy++)
                for (int visionpointz = minz; visionpointz <= maxz; visionpointz++)
                {
                    if (!PiecePosition && visionpointx == 0 && visionpointy == 0 && visionpointz == 0) continue;
                    if (visionpointz == 0 && (visionpointx == -1 || visionpointx == 1)) continue;
                    list.Add(new Vector3Int(visionpointx, visionpointy, visionpointz));
                }
        return list.ToArray();
    }

    static Vector3Int[] RangeVisionBox
        (
            int minx, int maxx,
            int miny, int maxy,
            int minz, int maxz,
            bool PiecePosition
        )
    {
        var list = new List<Vector3Int>();
        for (int visionpointx = minx; visionpointx <= maxx; visionpointx++)
            for (int visionpointy = miny; visionpointy <= maxy; visionpointy++)
                for (int visionpointz = minz; visionpointz <= maxz; visionpointz++)
                {
                    if (!PiecePosition && visionpointx == 0 && visionpointy == 0 && visionpointz == 0) continue;
                    list.Add(new Vector3Int(visionpointx, visionpointy, visionpointz));
                }
        return list.ToArray();
    }

    public void Awake()
    {
        blockLayerMask = LayerMask.GetMask("Block");

        if (_playerVisionBox == null) _playerVisionBox = new HashSet<Vector3Int>();
        if (_playerExplored == null) _playerExplored = new HashSet<Vector3Int>();
        if (_enemyVisionBox == null) _enemyVisionBox = new HashSet<Vector3Int>();
        if (_enemyExplored == null) _enemyExplored = new HashSet<Vector3Int>();
    }

    // ==== ヘルパーメソッド ====

    /// <summary>
    /// Transformの子からStatusコンポーネントを収集してリストに入れる
    /// </summary>
    void CollectStatuses(Transform parent, List<Status> result)
    {
        result.Clear();
        if (parent == null) return;
        foreach (Transform child in parent)
        {
            if (child == null) continue;
            // 死亡駒 (SetActive(false)) は視界に寄与させない。
            // foreach は inactive 子も列挙するため明示的にスキップする。
            if (!child.gameObject.activeInHierarchy) continue;
            Status status = child.GetComponentInChildren<Status>();
            if (status != null && status.HP > 0)
            {
                result.Add(status);
            }
        }
    }

    /// <summary>
    /// StatusのVisionCellを初期化→視界計算し、結果をtargetSetにマージする
    /// </summary>
    void CalculateAndMergeVision(Status status, MapCreate mapcreate, CrystalSystem crystalsystem, HashSet<Vector3Int> targetSet)
    {
        if (status == null) return;
        if(!RealtimeConstructionRules.IsComplete(status)) {status.VisionCell?.Clear();return;}

        if (status.VisionCell == null)
        {
            status.VisionCell = new HashSet<Vector3Int>();
        }

        status.VisionCell.Clear();
        VisionCreate(status, mapcreate, crystalsystem);
        targetSet.UnionWith(status.VisionCell);
    }

    /// <summary>
    /// 駒の向きに応じてオフセットを変換する
    /// </summary>
    static Vector3Int ApplyDirection(Vector3Int offset, Direction direction)
    {
        switch (direction)
        {
            case Direction.S:
                return new Vector3Int(-offset.x, offset.y, -offset.z);
            case Direction.N:
            default:
                return offset;
        }
    }

    /// <summary>
    /// Crystal用：上方向からRaycastで地表の高さを取得し視界セルに追加する
    /// </summary>
    void RaycastCrystalVision(Status status, MapCreate mapcreate, int px, int py, int pz)
    {
        if (!mapcreate.HasClearTerrainLine(status.transform.position, new Vector3(px, py, pz), true)
            || !mapcreate.Environment.HasClearVision(status.transform.position, new Vector3(px, py, pz))) return;
        Vector3 goal = new Vector3(px, py, pz) + Vector3.up * GameConstants.VisionRayHeightOffset;
        float startHigh = mapcreate.maxY + 10f;
        Vector3 visionstart = goal + Vector3.up * startHigh;
        float distance = startHigh + 20f;

        if (Physics.Raycast(visionstart, Vector3.down, out var hit, distance, blockLayerMask))
        {
            var hitCell = GridHelper.ToGrid(hit.collider.transform.position);
            if (hitCell.x == px && hitCell.z == pz)
                status.VisionCell.Add(new Vector3Int(px, hitCell.y, pz));
            else
                status.VisionCell.Add(new Vector3Int(px, 0, pz));
        }
        else
        {
            status.VisionCell.Add(new Vector3Int(px, 0, pz));
        }
    }

    /// <summary>
    /// Crystal以外：駒位置から目標へ直線Raycastし障害物がなければ視界セルに追加する
    /// </summary>
    void RaycastDirectVision(Status status, int statusX, int statusY, int statusZ, int px, int py, int pz)
    {
        if (mapcreate != null && (!mapcreate.HasClearTerrainLine(status.transform.position, new Vector3(px, py, pz), true)
            || !mapcreate.Environment.HasClearVision(status.transform.position, new Vector3(px, py, pz)))) return;
        Vector3 start = new Vector3(statusX, statusY, statusZ) + Vector3.up * GameConstants.VisionRayHeightOffset;
        Vector3 goal = new Vector3(px, py, pz) + Vector3.up * GameConstants.VisionRayHeightOffset;
        Vector3 direction = goal - start;
        float distance = direction.magnitude;

        if (distance <= 0.001f)
        {
            status.VisionCell.Add(new Vector3Int(px, py, pz));
            return;
        }

        if (Physics.Raycast(start, direction.normalized, out var hit, distance, blockLayerMask))
        {
            var hitCell = GridHelper.ToGrid(hit.collider.transform.position);
            if (px == hitCell.x && py == hitCell.y && pz == hitCell.z)
                status.VisionCell.Add(new Vector3Int(px, py, pz));
        }
        else
        {
            status.VisionCell.Add(new Vector3Int(px, py, pz));
        }
    }

    /// <summary>
    /// Fogオブジェクトの表示/非表示を制御する
    /// showOnExploard=false: 視界外かつ未探索のとき表示（完全な霧）
    /// showOnExploard=true:  視界外かつ探索済みのとき表示（探索済み霧）
    /// </summary>
    void SetFogVisibility(Transform parent, HashSet<Vector3Int> visionXZ, HashSet<Vector3Int> exploardXZ, bool showOnExploard)
    {
        if (parent == null) return;

        foreach (Transform Temporary in parent)
        {
            var data = GridHelper.ToGridXZ(Temporary.position);
            bool nowVision = visionXZ.Contains(data);
            bool nowExploard = exploardXZ.Contains(data);

            if (showOnExploard)
            {
                Temporary.gameObject.SetActive(!nowVision && nowExploard);
            }
            else
            {
                Temporary.gameObject.SetActive(!nowVision && !nowExploard);
            }
        }
    }

    /// <summary>
    /// 視界内かどうかでRenderer/Collider/Canvasの有効/無効を切り替える
    /// 視界外では Collider も無効化しクリックできないようにする
    /// </summary>
    void SetRendererVisibility(IEnumerable targets, HashSet<Vector3Int> visionXZ)
    {
        if (targets == null) return;

        foreach (Transform Temporary in targets)
        {
            // 非アクティブな子（死亡駒など）は Renderer 状態を触らない。
            // 再スポーン時に古い可視状態が残るのを防ぐ。
            if (!Temporary.gameObject.activeInHierarchy) continue;

            var data = GridHelper.ToGridXZ(Temporary.position);
            var actor = Temporary.GetComponentInChildren<Status>(true);
            bool visible = visionXZ.Contains(data) && HasUnblockedObserver(Team.Player, actor);
            Temporary.GetComponentsInChildren(true, _visRenderers);
            foreach (var r in _visRenderers) r.enabled = visible;
            BoardActorAnimation.SetVisible(actor, visible);

            Temporary.GetComponentsInChildren(true, _visColliders);
            foreach (var c in _visColliders) c.enabled = visible;

            // WorldSpace Canvas（HeadUI等）も連動して表示/非表示にする
            Temporary.GetComponentsInChildren(true, _visCanvases);
            foreach (var cv in _visCanvases) cv.gameObject.SetActive(visible);
        }
    }

    // ==== メインメソッド ====

    public void VisionPoint(MapCreate mapcreate, MoveGenerator moveGenerator, CrystalSystem crystalsystem)
    {
        if (mapcreate == null || moveGenerator == null || crystalsystem == null)
        {
            Debug.LogWarning("[VisionGenerator] VisionPoint に null 引数が渡されました");
            return;
        }

        // 同一フレーム内での重複再計算を防止
        int currentFrame = Time.frameCount;
        if (!_visionDirty && _lastVisionFrame == currentFrame)
            return;

        _lastVisionFrame = currentFrame;
        _visionDirty = false;
        Physics.SyncTransforms();

        this.mapcreate = mapcreate;
        this.moveGenerator = moveGenerator;
        this.crystalsystem = crystalsystem;

        if (_playerVisionBox != null) _playerVisionBox.Clear();
        if (_enemyVisionBox != null) _enemyVisionBox.Clear();

        _setpos = mapcreate.SetPos;

        // Player、Enemyの駒のStatusを収集する
        if (_playerUnitBox == null) _playerUnitBox = new List<Status>();
        CollectStatuses(PlayerUnit, _playerUnitBox);

        if (_enemyUnitBox == null) _enemyUnitBox = new List<Status>();
        CollectStatuses(EnemyUnit, _enemyUnitBox);

        // Player駒の視界計算
        foreach (Status status in _playerUnitBox)
        {
            CalculateAndMergeVision(status, mapcreate, crystalsystem, _playerVisionBox);
        }

        // Playerクリスタル駒の視界計算
        if (crystalsystem.Playercrystal != null)
        foreach (Transform Temporary in crystalsystem.Playercrystal)
        {
            Status status = Temporary.GetComponentInChildren<Status>();
            CalculateAndMergeVision(status, mapcreate, crystalsystem, _playerVisionBox);
        }

        // Player建築物（サブクリスタル）の視界計算
        if (_playerBuildingParent != null)
        {
            foreach (Transform child in _playerBuildingParent)
            {
                if (child == null || !child.gameObject.activeInHierarchy) continue;
                Status bStatus = child.GetComponent<Status>();
                if (bStatus != null && bStatus.IsAlive && (bStatus.kind == Kind.SubCrystal
                    || BoardActionProfile.For(bStatus)?.vision?.useCustom == true))
                {
                    CalculateAndMergeVision(bStatus, mapcreate, crystalsystem, _playerVisionBox);
                }
            }
        }

        // Enemy駒の視界計算（AI視界制限に使用）
        foreach (Status status in _enemyUnitBox)
        {
            CalculateAndMergeVision(status, mapcreate, crystalsystem, _enemyVisionBox);
        }

        // Enemyクリスタル駒の視界計算
        if (crystalsystem.Enemycrystal != null)
        foreach (Transform Temporary in crystalsystem.Enemycrystal)
        {
            Status status = Temporary.GetComponentInChildren<Status>();
            CalculateAndMergeVision(status, mapcreate, crystalsystem, _enemyVisionBox);
        }

        // Enemy建築物（サブクリスタル）の視界計算
        if (_enemyBuildingParent != null)
        {
            foreach (Transform child in _enemyBuildingParent)
            {
                if (child == null || !child.gameObject.activeInHierarchy) continue;
                Status bStatus = child.GetComponent<Status>();
                if (bStatus != null && bStatus.IsAlive && (bStatus.kind == Kind.SubCrystal
                    || BoardActionProfile.For(bStatus)?.vision?.useCustom == true))
                {
                    CalculateAndMergeVision(bStatus, mapcreate, crystalsystem, _enemyVisionBox);
                }
            }
        }

        // Sight rays retain their height. Exploration memory, the fog and the save
        // format count each board tile once regardless of the observer's elevation.
        AddExploredRange(Team.Player, _playerVisionBox);
        AddExploredRange(Team.Enemy, _enemyVisionBox);
        VisionSetting(mapcreate);
    }

    /// <summary>Rebuild one observer's rules mask without updating fog, territory or renderers.</summary>
    public void RefreshActorVision(Status status, MapCreate map, CrystalSystem crystals)
    {
        if (status == null || map == null) return;
        this.mapcreate = map;
        this.crystalsystem = crystals;
        if (status.VisionCell == null) status.VisionCell = new HashSet<Vector3Int>();
        else status.VisionCell.Clear();
        if (status.IsAlive) VisionCreate(status, map, crystals);
    }

    public void VisionCreate(Status status, MapCreate mapcreate, CrystalSystem crystalsystem)
    {
        var visionData = BaseVisionOffsets(status);
        var customMask = BoardActionProfile.For(status)?.vision;
        bool custom = customMask != null && customMask.useCustom;
        if (!custom && visionData.Count == 0) return;
        if (status.VisionCell == null) status.VisionCell = new HashSet<Vector3Int>();

        Vector3Int statusGrid = GridHelper.ToGrid(status.transform.position);
        if (statusGrid.x < 0 || statusGrid.x >= mapcreate.maxX || statusGrid.z < 0 || statusGrid.z >= mapcreate.maxZ) return;
        status.VisionCell.Add(statusGrid);
        if (SpecialSkillRuntime.State(status).visionZeroTurns > 0) return;
        int statusX = statusGrid.x;
        int statusY = statusGrid.y;
        int statusZ = statusGrid.z;

        // 視界封じ（Blind/NarrowVision）: 前方1マスのみに制限して即リターン
        if (StatusEffectSystem.HasDebuff(status, StatusEffectType.Blind) ||
            StatusEffectSystem.HasDebuff(status, StatusEffectType.NarrowVision))
        {
            int fz = status.direction == Direction.S ? -1 : 1;
            int bx = statusX, bz = statusZ + fz;
            if (bx >= 0 && bx < mapcreate.maxX && bz >= 0 && bz < mapcreate.maxZ)
                RaycastDirectVision(status, statusX, statusY, statusZ, bx, statusY, bz);
            return;
        }

        // Special Ability: 監視眼（視界+1）+ StatusEffect の視界修飾
        int visionBonus = SpecialAbilitySystem.GetVisionBonus(status)
                        + StatusEffectSystem.GetVisionModifier(status)
                        + mapcreate.Environment.VisionModifier(status.transform.position);
        if (SpecialSkillRuntime.State(status).scoutVisionPenaltyTurns > 0) visionBonus -= 2;

        // 高台ボーナス: 周囲1マス平均より高ければ視界+1
        if (IsOnHighGround(status, mapcreate))
            visionBonus += 1;

        int baseRadius = 0;
        foreach (var offset in visionData) baseRadius = Mathf.Max(baseRadius,
            Mathf.Max(Mathf.Abs(offset.x), Mathf.Max(Mathf.Abs(offset.y), Mathf.Abs(offset.z))));
        int reducedRadius = Mathf.Max(0, baseRadius + Mathf.Min(0, visionBonus));

        foreach (Vector3Int p in visionData)
        {
            if (visionBonus < 0 && Mathf.Max(Mathf.Abs(p.x), Mathf.Max(Mathf.Abs(p.y), Mathf.Abs(p.z))) > reducedRadius) continue;
            Vector3Int directionP = p;

            int px = statusX + directionP.x;
            int py = statusY + directionP.y;
            int pz = statusZ + directionP.z;
            if (custom && mapcreate.TryGetHeight(px, pz, out float terrainY)) py = Mathf.RoundToInt(terrainY);

            if (px < 0 || px >= mapcreate.maxX) continue;
            if (pz < 0 || pz >= mapcreate.maxZ) continue;
            if (py < mapcreate.minY || py > mapcreate.maxY) continue;

            if (status.kind == Kind.Crystal || status.kind == Kind.SubCrystal)
            {
                RaycastCrystalVision(status, mapcreate, px, py, pz);
            }
            else
            {
                RaycastDirectVision(status, statusX, statusY, statusZ, px, py, pz);
            }
        }

        // Special Ability: 監視眼 — 視界ボーナス分の追加マスを計算
        if (visionBonus > 0)
        {
            ApplyVisionBonus(status, mapcreate, statusX, statusY, statusZ, visionBonus);
        }
    }

    /// <summary>
    /// 高台判定: 仕様3.10「unitY - baseTileY >= 1」準拠。
    /// baseTileY = 隣接8マスの最小Y。隣接タイルのいずれかより1段以上高ければ高台扱い。
    /// 「全方位が同高度のプラトー」も、わずかでも一方が低ければ高台と判定される。
    /// </summary>
    private static bool IsOnHighGround(Status status, MapCreate mapcreate)
    {
        if (status == null || mapcreate == null) return false;
        Vector3Int g = GridHelper.ToGridXZ(status.transform.position);
        if (!mapcreate.TryGetHeight(g.x, g.z, out float selfY)) return false;
        int sx = g.x, sz = g.z;

        float minAdjacentY = float.MaxValue;
        for (int dx = -1; dx <= 1; dx++)
        {
            for (int dz = -1; dz <= 1; dz++)
            {
                if (dx == 0 && dz == 0) continue;
                if (mapcreate.TryGetHeight(sx + dx, sz + dz, out float nY))
                {
                    if (nY < minAdjacentY) minAdjacentY = nY;
                }
            }
        }
        if (minAdjacentY == float.MaxValue) return false;
        return selfY >= minAdjacentY + 1f;
    }

    /// <summary>
    /// 視界ボーナス分の追加マスを既存視界の外周に拡張する
    /// </summary>
    // ApplyVisionBonus 用の再利用バッファ（毎駒・毎ターン呼ばれるため GC圧削減）
    private readonly HashSet<Vector3Int> _reusableCurrentVision = new HashSet<Vector3Int>();
    private readonly List<Vector3Int> _reusableExpansion = new List<Vector3Int>();

    private void ApplyVisionBonus(Status status, MapCreate mapcreate,
                                   int statusX, int statusY, int statusZ, int bonus)
    {
        // 既存視界セルの外周1マスを追加（bonus回繰り返し）
        _reusableCurrentVision.Clear();
        _reusableCurrentVision.UnionWith(status.VisionCell);
        for (int b = 0; b < bonus; b++)
        {
            _reusableExpansion.Clear();
            foreach (var cell in _reusableCurrentVision)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    for (int dz = -1; dz <= 1; dz++)
                    {
                        if (dx == 0 && dz == 0) continue;
                        int nx = cell.x + dx;
                        int nz = cell.z + dz;
                        if (nx < 0 || nx >= mapcreate.maxX) continue;
                        if (nz < 0 || nz >= mapcreate.maxZ) continue;

                        var newCell = new Vector3Int(nx, cell.y, nz);
                        if (!status.VisionCell.Contains(newCell))
                        {
                            // Raycast で遮蔽チェック
                            RaycastDirectVision(status, statusX, statusY, statusZ, nx, cell.y, nz);
                            if (status.VisionCell.Contains(newCell))
                                _reusableExpansion.Add(newCell);
                        }
                    }
                }
            }
            for (int i = 0; i < _reusableExpansion.Count; i++)
                _reusableCurrentVision.Add(_reusableExpansion[i]);
        }
    }

    public void VisionSetting(MapCreate mapcreate)
    {
        if (mapcreate == null) return;

        // 再利用可能な HashSet でGC圧を削減
        _reusableVisionXZ.Clear();
        _reusableExploardXZ.Clear();

        foreach (var cell in _playerVisionBox)
        {
            _reusableVisionXZ.Add(new Vector3Int(cell.x, 0, cell.z));
        }
        foreach (var cell in _playerExplored)
        {
            _reusableExploardXZ.Add(new Vector3Int(cell.x, 0, cell.z));
        }

        // 自陣領土は常に「視界内」扱いにして霧オーバーレイを被せない。
        // （Crystal の視界半径(3)より Territory 半径(5)の方が広く、領土の外周が
        //   常に霧で隠れて自陣が暗く見えてしまう問題への対処）
        if (territorysystem != null && territorysystem.PTSetPos != null)
        {
            foreach (var p in territorysystem.PTSetPos)
            {
                var cell = new Vector3Int(Mathf.RoundToInt(p.x), 0, Mathf.RoundToInt(p.z));
                // Owning territory is not permission to see an opponent hiding in environmental cover.
                if (mapcreate.Environment.IsConcealing(cell) && !_reusableVisionXZ.Contains(cell)) continue;
                _reusableVisionXZ.Add(cell);
                _reusableExploardXZ.Add(cell);
            }
        }

        var playervisionXZ = _reusableVisionXZ;
        var playerexploardXZ = _reusableExploardXZ;

        mapcreate.FogChunks?.Refresh(playervisionXZ, playerexploardXZ);
        mapcreate.Environment.RefreshVisibility(playervisionXZ);

        // 視界外で非表示化する対象は「敵側のみ」: 駒・クリスタル・領土・建物
        SetRendererVisibility(EnemyUnit, playervisionXZ);
        if (NeutralParent != null) SetRendererVisibility(NeutralParent, playervisionXZ);
        SetRendererVisibility(crystalsystem.Enemycrystal, playervisionXZ);
        territorysystem.RefreshEnemyVisibility(playervisionXZ);

        // 敵建築物をプレイヤー視界外で非表示にする
        if (_enemyBuildingParent != null)
        {
            SetRendererVisibility(_enemyBuildingParent, playervisionXZ);
        }

        // 自陣（Player）の駒・クリスタル・サブクリスタル・領土・建物は常に表示する
        // （プレイヤー所有の情報は霧の中でも常に把握できる前提。Crystal の視界半径より
        //   Territory 半径の方が広いため、視界カリングで自分の領土が隠れて見えない問題を防ぐ）

        // 強敵(WildBoss)本体と縄張りタイルも視界外で非表示にする
        if (_wildBossParent != null)
            SetRendererVisibility(_wildBossParent, playervisionXZ);
        // 本体と縄張りが同一 Transform を共有している場合は二重処理しない
        if (_wildBossTerritoryParent != null && _wildBossTerritoryParent != _wildBossParent)
            SetRendererVisibility(_wildBossTerritoryParent, playervisionXZ);

        // ダンジョンマーカーも視界外で非表示にする
        if (_dungeonMarkerParent != null)
            SetRendererVisibility(_dungeonMarkerParent, playervisionXZ);
    }
}
