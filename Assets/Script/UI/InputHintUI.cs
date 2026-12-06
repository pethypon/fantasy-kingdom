using UnityEngine;
using TMPro;
using UnityEngine.UI;
using UnityEngine.InputSystem;

/// <summary>
/// 画面下部にキーバインドのヒントを表示するUI。
/// 現在のゲームステートに応じて表示内容が変化する。
/// </summary>
public class InputHintUI : MonoBehaviour
{
    public const float PanelHeight = 76f;
    public const float ContentBottom = PanelHeight + 12f;
    private Canvas _canvas;
    private RectTransform _panelRect;
    private TextMeshProUGUI _hintText;
    private CanvasGroup _group;

    private string _currentHints = "";
    TurnGenerator turnGenerator;
    private bool expanded;
    private float _fadeTarget = 1f;
    private const float FadeSpeed = 4f;

    // ---- ステート別ヒント定義 ----
    public static class Hints
    {
        public const string PlayerMove =
            "<color=#AAD4FF>[左クリック]</color> 選択/移動（同じ位置で奥の駒へ）  " +
            "<color=#AAD4FF>[右クリック]</color> キャンセル  " +
            "<color=#AAD4FF>[1]</color> 攻撃  " +
            "<color=#AAD4FF>[2]</color> スキル  " +
            "\n<color=#AAD4FF>[Q/E]</color> 向き  " +
            "<color=#AAD4FF>[Z]</color> 移動取消  " +
            "<color=#AAD4FF>[Tab / Shift+Tab]</color> 次 / 前ユニット  " +
            "<color=#AAD4FF>[中ドラッグ]</color> カメラ  " +
            "<color=#AAD4FF>[Enter]</color> ターン終了";

        public const string PlayerAttack =
            "<color=#FFD4AA>[左クリック]</color> 攻撃対象選択  " +
            "<color=#FFD4AA>[右クリック]</color> キャンセル  " +
            "<color=#FFD4AA>[1]</color> 通常攻撃  " +
            "<color=#FFD4AA>[2]</color> スキル";

        public const string EnemyTurn =
            "<color=#AACCDD>敵ターン：確認のみ  [左クリック] ステータス・範囲  [右クリック] 閉じる  [中ボタンドラッグ] カメラ移動</color>";

        public const string BuildMode =
            "<color=#AAFFAA>[左クリック]</color> 設置  " +
            "<color=#AAFFAA>[右クリック]</color> キャンセル  " +
            "<color=#AAFFAA>[Enter]</color> ターン終了";

        public const string SummonMode =
            "<color=#DDAAFF>[左クリック]</color> 召喚  " +
            "<color=#DDAAFF>[右クリック]</color> キャンセル  " +
            "<color=#DDAAFF>[Enter]</color> ターン終了";

        public const string GameEnd =
            "";
    }

    private void Awake()
    {
        turnGenerator = GetComponent<TurnGenerator>() ?? Object.FindFirstObjectByType<TurnGenerator>();
        BuildUI();
    }

    private void BuildUI()
    {
        // Canvas
        var canvasGo = new GameObject("InputHintCanvas");
        canvasGo.transform.SetParent(transform);
        _canvas = canvasGo.AddComponent<Canvas>();
        _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        _canvas.sortingOrder = 150;

        var scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;

        canvasGo.AddComponent<GraphicRaycaster>();

        // Panel（画面最下部・横幅いっぱい）
        var panelGo = new GameObject("HintPanel");
        panelGo.transform.SetParent(canvasGo.transform, false);
        _panelRect = panelGo.AddComponent<RectTransform>();
        // 画面の一番下に張り付ける（端から端まで、下端ぴったり）
        _panelRect.anchorMin = new Vector2(0, 0);
        _panelRect.anchorMax = new Vector2(1, 0);
        _panelRect.pivot = new Vector2(0.5f, 0);
        _panelRect.anchoredPosition = new Vector2(0, 0);
        _panelRect.sizeDelta = new Vector2(0, PanelHeight);

        var bg = panelGo.AddComponent<Image>();
        bg.color = new Color(0.04f, 0.04f, 0.06f, 0.95f);

        _group = panelGo.AddComponent<CanvasGroup>();
        _group.alpha = 0f;
        _group.blocksRaycasts = false;
        _group.interactable = false;

        // テキスト
        var textGo = new GameObject("HintText");
        textGo.transform.SetParent(panelGo.transform, false);
        _hintText = textGo.AddComponent<TextMeshProUGUI>();
        _hintText.fontSize = 24;
        _hintText.enableAutoSizing = true;
        _hintText.fontSizeMin = 20; _hintText.fontSizeMax = 24;
        _hintText.raycastTarget = false;
        _hintText.lineSpacing = 5;
        _hintText.color = BrandGuide.TextPrimary;
        _hintText.alignment = TextAlignmentOptions.Center;
        _hintText.richText = true;
        _hintText.font = UIFactory.LoadDefaultFont();

        var textRect = _hintText.GetComponent<RectTransform>();
        textRect.anchorMin = Vector2.zero;
        textRect.anchorMax = Vector2.one;
        textRect.offsetMin = new Vector2(16, 2);
        textRect.offsetMax = new Vector2(-16, -2);
    }

    /// <summary>ヒントテキストを更新する</summary>
    public void SetHints(string hints)
    {
        if (hints == _currentHints) return;
        _currentHints = hints;

        if (string.IsNullOrEmpty(hints))
        {
            _fadeTarget = 0f;
        }
        else
        {
            RefreshHints();
            _fadeTarget = 1f;
        }
    }

    public void ToggleDetails()
    {
        expanded = !expanded;
        RefreshHints();
    }

    private void RefreshHints()
    {
        string text = _currentHints;
        if (text == Hints.PlayerMove)
            text = expanded ? text + "  [H] 閉じる"
                : "[左クリック] 選択・移動　[1] 攻撃　[2] スキル　[Enter] ターン終了\n[中ドラッグ] カメラ　[H] 操作一覧";
        if (turnGenerator?.Simultaneous?.Enabled == true)
        {
            text = text.Replace("<color=#AAD4FF>[Z]</color> 移動取消  ", "")
                .Replace("<color=#AAD4FF>[Enter]</color> ターン終了", "")
                .Replace("<color=#AAFFAA>[Enter]</color> ターン終了", "")
                .Replace("<color=#DDAAFF>[Enter]</color> ターン終了", "")
                .Replace("[Enter] ターン終了", "");
            if(expanded && turnGenerator.Simultaneous.Settings.groupsEnabled)
                text+="\n[Shift+味方クリック] 追加選択　[Ctrl+1～9] 部隊登録　["+(turnGenerator.Simultaneous.Settings.groupRecallWithAlt ? "Alt+" : "")+"1～9] 部隊呼出";
            if(expanded && turnGenerator.Simultaneous.Settings.groupMovement)
                text+="　[移動先クリック] 部隊を1手ずつ移動";
        }
        _hintText.text = text;
    }

    /// <summary>非表示にする</summary>
    public void Hide()
    {
        _fadeTarget = 0f;
    }

    private void Update()
    {
        if (_group == null) return;
        if (_fadeTarget > 0 && _currentHints == Hints.PlayerMove && Keyboard.current?.hKey.wasPressedThisFrame == true)
        {
            var selected = UnityEngine.EventSystems.EventSystem.current?.currentSelectedGameObject;
            if (selected == null || selected.GetComponent<TMP_InputField>() == null) ToggleDetails();
        }

        // スムーズフェード
        if (!Mathf.Approximately(_group.alpha, _fadeTarget))
        {
            _group.alpha = Mathf.MoveTowards(_group.alpha, _fadeTarget, FadeSpeed * Time.deltaTime);
        }
    }
}
