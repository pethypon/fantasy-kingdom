using System.Collections.Generic;
using UnityEngine;

/// <summary>One bounded, 10Hz layout per existing head canvas; registrations and solve buffers are reused.</summary>
[DefaultExecutionOrder(500)]
public sealed class UnitHeadLayout : MonoBehaviour
{
    public const float MaximumOffsetPixels=72;
    const int MaximumSolvedHeads=128;
    public sealed class Entry
    {
        public string Id;
        public Vector2 Anchor,Size,Offset;
        public bool Selected;
        public Rect RenderedRectangle;
        internal UnitHeadUI Owner;
        public Rect Rectangle=>new Rect(Anchor+Offset-Size*.5f,Size);
    }
    sealed class Order:IComparer<Entry>
    {
        public int Compare(Entry a,Entry b)
        {
            if(a.Selected!=b.Selected)return a.Selected?-1:1;
            int y=b.Anchor.y.CompareTo(a.Anchor.y);if(y!=0)return y;
            int x=a.Anchor.x.CompareTo(b.Anchor.x);return x!=0?x:string.CompareOrdinal(a.Id,b.Id);
        }
    }
    static readonly IComparer<Entry> SortOrder=new Order();
    static readonly Vector2[] Candidates={Vector2.zero,Vector2.up,Vector2.down,Vector2.right,Vector2.left,
        new Vector2(0,2),new Vector2(0,-2),new Vector2(1,1),new Vector2(-1,1),new Vector2(1,-1),new Vector2(-1,-1),
        new Vector2(1,2),new Vector2(-1,2),new Vector2(1,-2),new Vector2(-1,-2),new Vector2(2,0),new Vector2(-2,0)};
    readonly List<Entry> registrations=new List<Entry>(64),visible=new List<Entry>(64);
    readonly Vector3[] hudCorners=new Vector3[4];
    Canvas rootCanvas;
    RectTransform topBar;
    float nextSolve;
    Status previousSelection;
    public int VisibleHeads{get;private set;}
    public int ManagedHeads{get;private set;}
    public int RenderedHeads{get;private set;}
    public int OverlapPairs{get;private set;}
    public int SelectedOverlapPairs{get;private set;}
    public float MaximumAppliedOffset{get;private set;}
    public IReadOnlyList<Entry> VisibleEntries=>visible;
    public void Register(UnitHeadUI owner)
    {
        foreach(var item in registrations)if(item.Owner==owner)return;
        registrations.Add(new Entry{Owner=owner});
        if(rootCanvas==null)rootCanvas=GetComponentInParent<Canvas>();
        if(topBar==null&&rootCanvas!=null)topBar=rootCanvas.transform.Find("TopBar") as RectTransform;
        if(visible.Capacity<registrations.Count)visible.Capacity=registrations.Capacity;
    }
    public void Unregister(UnitHeadUI owner)
    {for(int i=registrations.Count-1;i>=0;i--)if(registrations[i].Owner==owner)registrations.RemoveAt(i);}
    void LateUpdate()
    {
        if(Time.unscaledTime<nextSolve&&previousSelection==UnitPanelUI.SelectedStatus)return;
        RebuildNow();
    }
    public void RebuildNow()
    {
        nextSolve=Time.unscaledTime+.1f;previousSelection=UnitPanelUI.SelectedStatus;visible.Clear();
        Rect viewport=default;
        for(int i=registrations.Count-1;i>=0;i--)
        {
            var item=registrations[i];
            if(item.Owner==null){registrations.RemoveAt(i);continue;}
            if(!item.Owner.TryGetLayout(out var anchor,out var size,out var bounds,out var selected,out var id))
            {item.Owner.ApplyHeadOffset(Vector2.zero);continue;}
            item.Anchor=anchor;item.Size=size;item.Selected=selected;item.Id=id;viewport=bounds;visible.Add(item);
        }
        Solve(visible,SafeViewport(viewport));
        VisibleHeads=visible.Count;ManagedHeads=Mathf.Min(MaximumSolvedHeads,visible.Count);MaximumAppliedOffset=0;
        for(int i=0;i<visible.Count;i++)
        {var item=visible[i];MaximumAppliedOffset=Mathf.Max(MaximumAppliedOffset,item.Offset.magnitude);item.Owner.ApplyHeadOffset(item.Offset);}
        CountOverlaps(visible,ManagedHeads,out var overlaps,out var selectedOverlaps);OverlapPairs=overlaps;SelectedOverlapPairs=selectedOverlaps;
    }
    Rect SafeViewport(Rect viewport)
    {
        if(viewport.width<=0||viewport.height<=0||rootCanvas==null)return viewport;
        float bottom=viewport.yMin+InputHintUI.PanelHeight*rootCanvas.scaleFactor+6,top=viewport.yMax;
        if(topBar!=null&&topBar.gameObject.activeInHierarchy)
        {
            topBar.GetWorldCorners(hudCorners);
            var camera=rootCanvas.renderMode==RenderMode.ScreenSpaceOverlay?null:rootCanvas.worldCamera;
            float lower=float.PositiveInfinity;
            foreach(var corner in hudCorners)lower=Mathf.Min(lower,RectTransformUtility.WorldToScreenPoint(camera,corner).y);
            top=Mathf.Min(top,lower-4);
        }
        return top-bottom>40?Rect.MinMaxRect(viewport.xMin,bottom,viewport.xMax,top):viewport;
    }
    /// <summary>Fixed candidates × at most128² rectangle comparisons, never iterative all-pairs relaxation.</summary>
    public static void Solve(List<Entry> entries,Rect viewport)
    {
        entries.Sort(SortOrder);int count=Mathf.Min(MaximumSolvedHeads,entries.Count);float row=18;
        for(int i=0;i<count;i++)row=Mathf.Max(row,entries[i].Size.y+4);
        for(int i=0;i<count;i++)
        {
            var item=entries[i];Vector2 best=Vector2.zero;float score=float.PositiveInfinity,protectedScore=float.PositiveInfinity;
            for(int c=0;c<Candidates.Length;c++)
            {
                Vector2 offset=Vector2.ClampMagnitude(new Vector2(Candidates[c].x*Mathf.Min(44,item.Size.x*.65f),Candidates[c].y*row),MaximumOffsetPixels);
                // Clip to the viewport only when the originating head is already on-screen.
                Vector2 center=item.Anchor+offset;
                center.x=Mathf.Clamp(center.x,viewport.xMin+item.Size.x*.5f,viewport.xMax-item.Size.x*.5f);
                center.y=Mathf.Clamp(center.y,viewport.yMin+item.Size.y*.5f,viewport.yMax-item.Size.y*.5f);
                offset=Vector2.ClampMagnitude(center-item.Anchor,MaximumOffsetPixels);
                var rect=new Rect(item.Anchor+offset-item.Size*.5f,item.Size);float candidate=offset.sqrMagnitude,protectedOverlap=0;
                for(int j=0;j<i;j++)
                {
                    float overlap=Intersection(rect,Inflate(entries[j].Rectangle,3));
                    if(entries[j].Selected)protectedOverlap+=overlap;else candidate+=overlap*1024;
                }
                if(protectedOverlap<protectedScore||Mathf.Approximately(protectedOverlap,protectedScore)&&candidate<score)
                {score=candidate;protectedScore=protectedOverlap;best=offset;}
            }
            item.Offset=best;
        }
        for(int i=count;i<entries.Count;i++)entries[i].Offset=Vector2.zero;
    }
    static Rect Inflate(Rect value,float gap)=>new Rect(value.xMin-gap,value.yMin-gap,value.width+gap*2,value.height+gap*2);
    public static float Intersection(Rect a,Rect b)=>Mathf.Max(0,Mathf.Min(a.xMax,b.xMax)-Mathf.Max(a.xMin,b.xMin))
        *Mathf.Max(0,Mathf.Min(a.yMax,b.yMax)-Mathf.Max(a.yMin,b.yMin));
    public static void CountOverlaps(IReadOnlyList<Entry> entries,int count,out int overlaps,out int selected)
    {
        overlaps=selected=0;count=Mathf.Min(count,entries.Count);
        for(int i=0;i<count;i++)for(int j=0;j<i;j++)if(Intersection(entries[i].Rectangle,entries[j].Rectangle)>.5f)
        {overlaps++;if(entries[i].Selected||entries[j].Selected)selected++;}
    }
    /// <summary>Actual native RectTransform corner bounds, including both framed gauges and excluding leader lines.</summary>
    public void MeasureRenderedOverlaps(Camera canvasCamera,out int overlaps,out int selected)
    {
        overlaps=selected=0;RenderedHeads=0;
        for(int i=0;i<ManagedHeads;i++)
        {
            var item=visible[i];
            if(item.Owner==null||!item.Owner.TryGetLayout(out _,out _,out _,out _,out _)){item.RenderedRectangle=default;continue;}
            item.RenderedRectangle=item.Owner.RenderedHeadRectangle(canvasCamera);RenderedHeads++;
            for(int j=0;j<i;j++)if(Intersection(item.RenderedRectangle,visible[j].RenderedRectangle)>.5f)
            {overlaps++;if(item.Selected||visible[j].Selected)selected++;}
        }
    }
}
