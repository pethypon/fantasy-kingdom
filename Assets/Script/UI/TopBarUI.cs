using TMPro;
using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.UI;

/// <summary>
/// InfoBar UI：旧モードのターン表示、同時行動の共通ラウンドと進行ゲージ。
/// </summary>
public class TopBarUI : MonoBehaviour
{
    [Header("テキスト")]
    [SerializeField] private TextMeshProUGUI turnText;

    // Historical prefab references; R2 hides the old clock rather than displaying an empty frame.
    [SerializeField] private TextMeshProUGUI timerText;
    [SerializeField] private Image timerFill;

    [Header("参照")]
    [FormerlySerializedAs("turnGenerater")]
    [SerializeField] private TurnGenerator turnGenerator;

    private Button endTurnButton;
    private int lastTurn = -1;
    private Transform roundClock;
    private int lastClockTenth = -1;
    private bool lastSimultaneous;
    private ResourceValueTooltip clockTooltip;
    private int lastTooltipSecond=-1;

    private void Awake()
    {
        if (turnGenerator == null)
            turnGenerator = Object.FindFirstObjectByType<TurnGenerator>();

        if (turnText == null || timerText == null || timerFill == null)
        {
            FindUIElements();
        }
        roundClock = transform.Find("RightArea/TimerArea");
        if (roundClock == null) CreateRoundClock();
        if (roundClock != null) roundClock.gameObject.SetActive(false);
    }

    void CreateRoundClock()
    {
        var right = transform.Find("RightArea");
        if (right == null) return;
        var plate = UIFactory.CreatePanel("TimerArea", right, Vector2.zero, Vector2.one, new Vector2(.5f,.5f), new Vector2(160,56));
        plate.SetAsFirstSibling(); roundClock = plate;
        var image = UIFactory.AddImage(plate.gameObject, new Color(.06f,.09f,.13f,.96f));
        image.raycastTarget = false; GameUITheme.Current?.StylePlate(image, new Color(.36f,.65f,.78f));
        timerText = UIFactory.CreateTMP("TimerText", plate, "30.0s", BrandGuide.FontHeader, UIFactory.LoadDefaultFont());
        timerText.color = BrandGuide.TextPrimary;
        timerText.alignment = TextAlignmentOptions.Center;
        UIFactory.SetAnchors(timerText, .04f,.25f,.96f,.96f);
        var track = UIFactory.CreatePanel("ClockTrack", plate, new Vector2(.08f,.1f), new Vector2(.92f,.2f), Vector2.zero, Vector2.zero);
        track.offsetMin = track.offsetMax = Vector2.zero;
        UIFactory.AddImage(track.gameObject, new Color(.04f,.05f,.07f)).raycastTarget = false;
        var fill = UIFactory.CreatePanel("TimerFill", track, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        fill.offsetMin = fill.offsetMax = Vector2.zero;
        timerFill = UIFactory.AddImage(fill.gameObject, new Color(.2f,.76f,.92f)); timerFill.raycastTarget = false;
    }

    private void FindUIElements()
    {
        foreach (var tmp in GetComponentsInChildren<TextMeshProUGUI>(true))
        {
            if (tmp.gameObject.name == "TurnText")
                turnText = tmp;
            if (tmp.gameObject.name == "TimerText")
                timerText = tmp;
        }

        foreach (var img in GetComponentsInChildren<Image>(true))
        {
            if (img.gameObject.name == "TimerFill")
                timerFill = img;
        }
    }

    private void Update()
    {
        if (endTurnButton == null)
            endTurnButton = transform.Find("RightArea/EndTurnButton")?.GetComponent<Button>();
        bool simultaneous = turnGenerator?.Simultaneous?.Enabled == true;
        if (endTurnButton != null)
        {
            if (endTurnButton.gameObject.activeSelf == simultaneous) endTurnButton.gameObject.SetActive(!simultaneous);
            endTurnButton.interactable = CanEndTurn();
        }
        if (roundClock != null && roundClock.gameObject.activeSelf != simultaneous) roundClock.gameObject.SetActive(simultaneous);
        if(turnGenerator?.Simultaneous?.RealtimeV06==true) {UpdateRealtimeClock();return;}
        if (simultaneous)
        {
            int tenth = Mathf.CeilToInt((float)turnGenerator.Simultaneous.RoundRemaining * 10);
            if (timerText != null && tenth != lastClockTenth)
            {
                lastClockTenth = tenth;
                timerText.SetText("{0:0.0}s", tenth * .1f);
            }
            if (timerFill != null)
            {
                float fraction = Mathf.Clamp01((float)(turnGenerator.Simultaneous.RoundRemaining / turnGenerator.Simultaneous.Settings.roundSeconds));
                if (timerFill.type == Image.Type.Filled) timerFill.fillAmount = fraction;
                else timerFill.rectTransform.anchorMax = new Vector2(fraction,1f);
            }
            if(turnGenerator.Simultaneous.Settings.combatVersion>=3 && timerText!=null)
            {
                if(clockTooltip==null){clockTooltip=timerText.GetComponent<ResourceValueTooltip>() ?? timerText.gameObject.AddComponent<ResourceValueTooltip>();timerText.raycastTarget=true;}
                int second=Mathf.CeilToInt((float)turnGenerator.Simultaneous.RoundRemaining);
                if(second!=lastTooltipSecond)
                {
                    lastTooltipSecond=second;
                    int nextReward=(turnGenerator.Context.Turn/5+1)*5;
                    double reward=(nextReward-turnGenerator.Context.Turn-1)*turnGenerator.Simultaneous.Settings.roundSeconds+turnGenerator.Simultaneous.RoundRemaining;
                    clockTooltip.Value=$"次の境界まで {second}s\n建物攻撃・拠点反撃・維持費は境界で判定\n次の選択報酬まで {Mathf.CeilToInt((float)reward)}s";
                }
            }
        }
        UpdateTurn();
    }

    private bool CanEndTurn() => turnGenerator != null && turnGenerator.Simultaneous?.Enabled != true
        && (turnGenerator.CurrentState is PlayerMove || turnGenerator.CurrentState is PlayerAttack)
        && (GameMenuUI.Instance == null || !GameMenuUI.Instance.IsOpen);

    public void OnEndTurn()
    {
        if (CanEndTurn()) turnGenerator.Context.QueueUICommand(GameContext.UICommand.EndTurn);
    }

    private void UpdateTurn()
    {
        if (turnGenerator == null || turnText == null) return;

        int current = turnGenerator.Context.Turn;
        bool simultaneous = turnGenerator.Simultaneous?.Enabled == true;
        if (current == lastTurn && simultaneous == lastSimultaneous) return;
        lastSimultaneous = simultaneous;

        lastTurn = current;
        turnText.text = (simultaneous ? "ROUND " : "Turn ") + current;
    }
    void UpdateRealtimeClock()
    {
        var runtime=turnGenerator.Simultaneous;
        int second=(int)System.Math.Floor(runtime.Elapsed);
        if(second!=lastTooltipSecond)
        {
            lastTooltipSecond=second;
            if(turnText!=null) turnText.SetText("経過 {0:00}:{1:00}",second/60,second%60);
            int remaining=(int)System.Math.Ceiling(runtime.ChoiceRewardRemaining);
            if(timerText!=null)
            {
                timerText.SetText("報酬 {0:0}:{1:00}",remaining/60,remaining%60);
                if(clockTooltip==null) {clockTooltip=timerText.GetComponent<ResourceValueTooltip>()??timerText.gameObject.AddComponent<ResourceValueTooltip>();timerText.raycastTarget=true;}
                clockTooltip.Value=$"報酬まで {remaining}秒\n魂の供給まで {runtime.Recovery.NextSoulRemaining(runtime.Settings):0}秒";
            }
        }
        if(timerFill!=null)
        {
            float fraction=Mathf.Clamp01((float)(runtime.ChoiceRewardRemaining/150));
            if(timerFill.type==Image.Type.Filled)timerFill.fillAmount=fraction;
            else timerFill.rectTransform.anchorMax=new Vector2(fraction,1);
        }
    }

}
