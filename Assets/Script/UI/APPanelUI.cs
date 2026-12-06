using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 右下AP表示UI：円形背景 + 数字
/// Canvas > SafeAreaRoot > APPanel に付ける
///
/// 構成:
///   APPanel
///     ├─ BackCircle  (Image: 丸背景)
///     ├─ FillCircle  (Image: Filled で残量表示)
///     └─ APText      (TextMeshProUGUI: "12 / 15")
/// </summary>
public class APPanelUI : MonoBehaviour
{
    [Header("テキスト")]
    [SerializeField] private TextMeshProUGUI apText;

    [Header("ゲージ (任意)")]
    [SerializeField] private Image fillImage;

    [Header("参照")]
    [SerializeField] private FactionState factionState;

    public void Init(FactionState fs) => factionState = fs;

    [Header("設定")]
    [SerializeField] private Team displayTeam = Team.Player;

    [Header("右下配置")]
    [SerializeField] private float marginRight = 20f;
    // 操作説明バーより上に配置する。
    [SerializeField] private float marginBottom = InputHintUI.ContentBottom;
    [SerializeField] private float panelWidth = 200f;
    [SerializeField] private float panelHeight = 96f;

    private int lastAP = -1;
    private int lastMax = -1;
    private int lastReserved = -1;
    private TurnGenerator turn;
    private TextMeshProUGUI apLabel;
    private ResourceValueTooltip apTooltip;

    private void Awake()
    {
        // テキスト自動検索（"APText" を名前で探す。先頭の TMP は "AP" ラベルのため、
        // 単純な GetComponentInChildren ではラベル側に数値が書き込まれ、
        // 本来の APText が初期値 "0 / 0" のまま残って二重表示になる）
        if (apText == null)
        {
            foreach (var tmp in GetComponentsInChildren<TextMeshProUGUI>(true))
            {
                if (tmp.gameObject.name == "APText")
                {
                    apText = tmp;
                    break;
                }
            }
            if (apText == null)
                apText = GetComponentInChildren<TextMeshProUGUI>(true);
        }

        // RectTransform を右下にアンカー
        RectTransform rt = GetComponent<RectTransform>();
        if (rt != null)
        {
            rt.anchorMin = new Vector2(1f, 0f);
            rt.anchorMax = new Vector2(1f, 0f);
            rt.pivot = new Vector2(1f, 0f);
            rt.sizeDelta = new Vector2(panelWidth, panelHeight);
            rt.anchoredPosition = new Vector2(-marginRight, Mathf.Max(marginBottom, InputHintUI.ContentBottom));
        }

        // APテキストを大きめに
        if (apText != null)
        {
            apText.fontSize = 30f;
            apText.alignment = TextAlignmentOptions.Center;
            apText.fontStyle = TMPro.FontStyles.Bold;
        }
        apLabel=transform.Find("APLabel")?.GetComponent<TextMeshProUGUI>();
        apTooltip=GetComponent<ResourceValueTooltip>() ?? gameObject.AddComponent<ResourceValueTooltip>();
    }

    private void Update()
    {
        if (factionState == null) return;
        if(turn==null) turn=factionState.GetComponent<TurnGenerator>();
        var runtime=turn?.Simultaneous;
        int reserved=runtime?.Enabled==true ? runtime.ReservedAP(displayTeam) : 0;
        int current = runtime?.Enabled==true ? runtime.AvailableAP(displayTeam) : factionState.GetAP(displayTeam);
        int max = GetMaxAP();

        if (current == lastAP && max == lastMax && reserved==lastReserved) return;

        lastAP = current;
        lastMax = max;
        lastReserved=reserved;
        if(apLabel!=null)apLabel.text=reserved>0 ? $"AP  予約 {reserved}" : "行動ポイント";
        if(apTooltip!=null)apTooltip.Value=$"使用可能AP {current} / {max}"+(reserved>0 ? $"\n攻撃の予約AP {reserved}（不成立なら解除）" : "")
            +(runtime?.Enabled==true ? $"\n毎秒 +{runtime.Settings.apPerSecond} AP\n市民はAP上限を増加（回復速度は一定）" : "");

        if (apText != null)
            apText.text = current + " / " + max;

        if (fillImage != null && max > 0)
            fillImage.fillAmount = (float)current / max;
    }

    private int GetMaxAP()
    {
        if (factionState == null) return 0;
        var ap = displayTeam == Team.Player ? factionState.PlayerAP : factionState.EnemyAP;
        if (ap == null) return 0;
        return ap.Maximum;
    }
}
