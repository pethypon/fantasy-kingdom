using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Read-only, visibility-filtered command tells. Pooled UI never intercepts gameplay input.</summary>
[DisallowMultipleComponent]
public sealed class SimultaneousCombatPresentation : MonoBehaviour
{
    sealed class Tell
    {
        public RectTransform Root, Line;
        public TextMeshProUGUI Actor, Target;
        public Image LineImage;
    }
    const int MaximumTells=32;
    readonly List<Tell> tells=new List<Tell>();
    readonly List<TextMeshProUGUI> selections=new List<TextMeshProUGUI>();
    TurnGenerator turn;
    Canvas canvas;
    RectTransform canvasRect;
    Camera view;
    float nextRefresh;
    public static void Ensure(TurnGenerator owner)
    {
        if(owner==null) return;
        var ui=owner.GetComponent<SimultaneousCombatPresentation>() ?? owner.gameObject.AddComponent<SimultaneousCombatPresentation>();
        ui.turn=owner;
    }
    void Build()
    {
        var go=new GameObject("CombatCommandTells",typeof(RectTransform),typeof(Canvas),typeof(CanvasScaler));
        go.transform.SetParent(transform,false);
        canvas=go.GetComponent<Canvas>(); canvas.renderMode=RenderMode.ScreenSpaceOverlay; canvas.sortingOrder=110;
        var scale=go.GetComponent<CanvasScaler>();scale.uiScaleMode=CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scale.referenceResolution=new Vector2(1920,1080);scale.matchWidthOrHeight=.5f;
        canvasRect=go.GetComponent<RectTransform>();
        var group=go.AddComponent<CanvasGroup>();group.blocksRaycasts=false;group.interactable=false;
    }
    TextMeshProUGUI Label(string name,Transform parent,Vector2 size)
    {
        var background=new GameObject(name,typeof(RectTransform),typeof(Image));
        background.transform.SetParent(parent,false);
        var rect=background.GetComponent<RectTransform>();rect.anchorMin=rect.anchorMax=new Vector2(.5f,.5f);rect.sizeDelta=size;
        var image=background.GetComponent<Image>();image.color=new Color(.035f,.05f,.075f,.94f);image.raycastTarget=false;
        var label=UIFactory.CreateTMP("Text",rect,"",BrandGuide.FontHudCaption,UIFactory.LoadDefaultFont());
        UIFactory.StretchFill(label.rectTransform);label.rectTransform.offsetMin=new Vector2(6,2);label.rectTransform.offsetMax=new Vector2(-6,-2);
        label.alignment=TextAlignmentOptions.Center;label.raycastTarget=false;label.textWrappingMode=TextWrappingModes.NoWrap;
        return label;
    }
    Tell GetTell(int index)
    {
        if(index<tells.Count)return tells[index];
        var root=new GameObject("AttackTell",typeof(RectTransform));root.transform.SetParent(canvasRect,false);
        var r=root.GetComponent<RectTransform>();r.anchorMin=Vector2.zero;r.anchorMax=Vector2.one;r.offsetMin=r.offsetMax=Vector2.zero;
        var line=new GameObject("AimLine",typeof(RectTransform),typeof(Image));line.transform.SetParent(r,false);
        var lr=line.GetComponent<RectTransform>();lr.anchorMin=lr.anchorMax=new Vector2(.5f,.5f);lr.pivot=new Vector2(0,.5f);
        var image=line.GetComponent<Image>();image.raycastTarget=false;
        var result=new Tell{Root=r,Line=lr,LineImage=image,Actor=Label("Windup",r,new Vector2(138,32)),Target=Label("Target",r,new Vector2(72,28))};
        tells.Add(result);return result;
    }
    bool Project(Status actor,out Vector2 local)
    {
        local=default;
        if(actor==null||!actor.IsAlive||view==null)return false;
        var screen=view.WorldToScreenPoint(actor.transform.position+Vector3.up*.65f);
        if(screen.z<=0||screen.x<0||screen.x>view.pixelWidth||screen.y<0||screen.y>view.pixelHeight)return false;
        return RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect,screen,canvas.renderMode==RenderMode.ScreenSpaceOverlay?null:canvas.worldCamera,out local);
    }
    public static bool CanShowActor(Status actor,VisionGenerator vision)
        => actor!=null && actor.IsAlive && (actor.team==Team.Player || vision!=null && vision.IsActorVisibleTo(Team.Player,actor));
    void LateUpdate()
    {
        if(turn==null)return;
        var runtime=turn.Simultaneous;
        bool active=runtime?.Enabled==true && runtime.Settings.combatVersion>=3 && !turn.IsGameOver;
        if(!active){if(canvas!=null)canvas.gameObject.SetActive(false);return;}
        if(canvas==null)Build();
        if(!canvas.gameObject.activeSelf)canvas.gameObject.SetActive(true);
        if(Time.unscaledTime<nextRefresh)return;
        nextRefresh=Time.unscaledTime+.05f;
        if(view==null)view=Camera.main;
        int count=0;
        foreach(var attack in runtime.AttacksVisibleTo(Team.Player))
        {
            if(count>=MaximumTells)break;
            if(!CanShowActor(attack.Actor,turn.Systems.VisionGenerator)||!CanShowActor(attack.Target,turn.Systems.VisionGenerator))continue;
            if(!Project(attack.Actor,out var from)||!Project(attack.Target,out var to))continue;
            var tell=GetTell(count++);tell.Root.gameObject.SetActive(true);
            Color color=attack.Actor.team==Team.Player ? BrandGuide.TeamPlayer : BrandGuide.TeamEnemy;
            tell.Actor.color=color;tell.Target.color=color;tell.LineImage.color=new Color(color.r,color.g,color.b,.8f);
            tell.Actor.SetText("攻撃準備 {0:0.0}s",(float)Math.Max(0,attack.ResolveAt-runtime.Elapsed));
            tell.Target.text="標的";
            ((RectTransform)tell.Actor.transform.parent).anchoredPosition=from+new Vector2(0,32);
            ((RectTransform)tell.Target.transform.parent).anchoredPosition=to+new Vector2(0,-22);
            Vector2 difference=to-from;tell.Line.anchoredPosition=from;tell.Line.sizeDelta=new Vector2(difference.magnitude,3);
            tell.Line.localRotation=Quaternion.Euler(0,0,Mathf.Atan2(difference.y,difference.x)*Mathf.Rad2Deg);
        }
        for(int i=count;i<tells.Count;i++)tells[i].Root.gameObject.SetActive(false);
        var group=turn.Systems.UnitClick?.GetComponent<SimultaneousSelectionGroups>();
        int selectedCount=0;
        if(group!=null&&group.Count>1)foreach(var actor in group.Selection.Selected)
        {
            if(selectedCount>=35)break;
            if(!Project(actor,out var at))continue;
            if(selectedCount>=selections.Count)selections.Add(Label("GroupSelection",canvasRect,new Vector2(60,26)));
            var label=selections[selectedCount++];label.transform.parent.gameObject.SetActive(true);
            ((RectTransform)label.transform.parent).anchoredPosition=at+new Vector2(0,-44);label.text="選択";label.color=BrandGuide.TeamPlayer;
        }
        for(int i=selectedCount;i<selections.Count;i++)selections[i].transform.parent.gameObject.SetActive(false);
    }
}
