using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>Exact resource counts remain available when HUD numbers use 万/億.</summary>
public sealed class ResourceValueTooltip : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    string value;
    public System.Func<string> DetailProvider { get; set; }
    public string Value
    {
        get => value;
        set
        {
            this.value=value;
            if(label!=null)
            {
                if(popup!=null&&popup.gameObject.activeSelf)UpdateText();
                else label.text=value;
            }
        }
    }
    RectTransform popup;
    TextMeshProUGUI label;
    public void OnPointerEnter(PointerEventData data)
    {
        var canvas=GetComponentInParent<Canvas>();
        if (canvas==null) return;
        if (popup==null)
        {
            var go=new GameObject("Resource exact value",typeof(RectTransform),typeof(Image));
            popup=go.GetComponent<RectTransform>(); popup.SetParent(canvas.transform,false);
            popup.sizeDelta=new Vector2(580,58);popup.pivot=new Vector2(0,1);
            var image=go.GetComponent<Image>();image.color=new Color(.04f,.06f,.09f,.98f);image.raycastTarget=false;
            GameUITheme.Current?.StylePlate(image,new Color(.75f,.83f,.92f));
            label=UIFactory.CreateTMP("Value",popup,"",24,UIFactory.LoadDefaultFont());
            UIFactory.StretchFill(label.rectTransform);label.rectTransform.offsetMin=new Vector2(16,4);label.rectTransform.offsetMax=new Vector2(-16,-4);
            label.raycastTarget=false;label.enableAutoSizing=true;label.fontSizeMin=18;label.fontSizeMax=24;
        }
        UpdateText();
        var root=(RectTransform)canvas.transform;
        var corners=new Vector3[4];((RectTransform)transform).GetWorldCorners(corners);
        var point=(Vector2)root.InverseTransformPoint(corners[0]);
        popup.anchoredPosition=new Vector2(Mathf.Clamp(point.x,root.rect.xMin,root.rect.xMax-popup.rect.width),
            Mathf.Clamp(point.y-4,root.rect.yMin+popup.rect.height,root.rect.yMax));
        popup.SetAsLastSibling();popup.gameObject.SetActive(true);
    }
    void UpdateText()
    {
        string displayed=Value;
        string details=DetailProvider?.Invoke();
        if(!string.IsNullOrEmpty(details))displayed+="\n"+details;
        label.text=displayed;
        popup.sizeDelta=new Vector2(460,Mathf.Clamp(label.GetPreferredValues(displayed,428,0).y+20,58,250));
    }
    public void OnPointerExit(PointerEventData data) { if(popup!=null) popup.gameObject.SetActive(false); }
    void OnDisable() { if(popup!=null) popup.gameObject.SetActive(false); }
    void OnDestroy() { if(popup!=null) Destroy(popup.gameObject); }
}
