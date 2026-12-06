#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

public static class UnitHeadLayoutTests
{
    static int checks;
    static void Check(bool ok,string label)
    {if(!ok)throw new InvalidOperationException("[UnitHeadLayout] FAIL "+label);checks++;Debug.Log("[UnitHeadLayout] PASS "+label);}
    public static void Core()
    {
        checks=0;
        var selected=new UnitHeadLayout.Entry{Id="selected-king",Anchor=new Vector2(707,294),Size=new Vector2(98,20),Selected=true};
        var other=new UnitHeadLayout.Entry{Id="adjacent-swordsman",Anchor=new Vector2(763,290),Size=new Vector2(98,38)};
        var pair=new List<UnitHeadLayout.Entry>{other,selected};
        Check(UnitHeadLayout.Intersection(selected.Rectangle,other.Rectangle)>0,"controlled adjacent HP/HP+barrier plates initially intersect");
        UnitHeadLayout.Solve(pair,new Rect(0,0,1280,800));
        UnitHeadLayout.CountOverlaps(pair,pair.Count,out int overlaps,out int selectedOverlaps);
        Check(overlaps==0&&selectedOverlaps==0,"adjacent HP and barrier stacks receive separate rectangles");
        Check(selected.Offset==Vector2.zero,"selected actor retains its original readable head position");
        Check(other.Offset.magnitude>0&&other.Offset.magnitude<=UnitHeadLayout.MaximumOffsetPixels+.001f,"displaced label stays within the leader-line bound");
        var cluster=new List<UnitHeadLayout.Entry>();
        for(int i=0;i<35;i++)cluster.Add(new UnitHeadLayout.Entry{Id=i.ToString("D2"),Anchor=new Vector2(350+i%5*52,200+i/5*40),Size=new Vector2(88,34),Selected=i==17});
        UnitHeadLayout.Solve(cluster,new Rect(0,0,1280,800));
        var first=new Dictionary<string,Vector2>();bool bounded=true,unchanged=true;
        foreach(var entry in cluster){bounded&=entry.Offset.magnitude<=UnitHeadLayout.MaximumOffsetPixels+.001f;unchanged&=entry.Size==new Vector2(88,34);first[entry.Id]=entry.Offset;}
        Check(bounded&&cluster.Count==35&&unchanged,"35-label cluster preserves every gauge size and bounded offsets");
        UnitHeadLayout.CountOverlaps(cluster,cluster.Count,out _,out selectedOverlaps);
        Check(selectedOverlaps==0,"dense-cluster placement protects the selected label first");
        UnitHeadLayout.Solve(cluster,new Rect(0,0,1280,800));bool stable=true;
        foreach(var entry in cluster)stable&=entry.Offset==first[entry.Id];
        Check(stable,"unchanged screen anchors produce stable, non-jittering offsets");
        Debug.Log("[UnitHeadLayout] CORE COMPLETE checks="+checks);
    }
    public static void Run(TurnGenerator turn,string output)
    {
        Core();Directory.CreateDirectory(output);
        var canvas=UIBuilder.ScreenCanvas;
        var layout=canvas?.transform.Find("UnitHeads")?.GetComponent<UnitHeadLayout>();
        if(layout==null){File.WriteAllText(Path.Combine(output,"unit-head-layout.txt"),"SKIP: no native head-label layer.\n");Debug.Log("[UnitHeadLayout] NATIVE SKIP no head-label layer");return;}
        Canvas.ForceUpdateCanvases();layout.RebuildNow();Canvas.ForceUpdateCanvases();
        layout.MeasureRenderedOverlaps(canvas.renderMode==RenderMode.ScreenSpaceOverlay?null:canvas.worldCamera,out int overlaps,out int selected);
        var csv=new StringBuilder("life_id,selected,x_px,y_px,width_px,height_px,offset_x_px,offset_y_px\n");
        for(int i=0;i<layout.ManagedHeads;i++)
        {
            var entry=layout.VisibleEntries[i];var rect=entry.RenderedRectangle;
            if(rect.width<=0||rect.height<=0)continue;
            csv.Append(entry.Id).Append(',').Append(entry.Selected).Append(',').Append(F(rect.x)).Append(',').Append(F(rect.y)).Append(',')
                .Append(F(rect.width)).Append(',').Append(F(rect.height)).Append(',').Append(F(entry.Offset.x)).Append(',').Append(F(entry.Offset.y)).AppendLine();
        }
        File.WriteAllText(Path.Combine(output,"unit-head-layout.csv"),csv.ToString(),new UTF8Encoding(true));
        File.WriteAllText(Path.Combine(output,"unit-head-layout.txt"),$"Native RectTransform corner union of HPFrame and active BarrierFrame; leader lines excluded.\nvisibleHeads={layout.RenderedHeads}\nmanagedHeads={layout.ManagedHeads}\nactualPixelOverlapPairs={overlaps}\nselectedPixelOverlapPairs={selected}\nmaximumOffsetPixels={F(layout.MaximumAppliedOffset)}\nSolver10Hz,17fixedcandidates,128headcap,72pixeloffsetcap. Additional heads retain original labels.\n");
        if(layout.RenderedHeads==0){Debug.Log("[UnitHeadLayout] NATIVE SKIP no on-screen visible actors");return;}
        Check(layout.MaximumAppliedOffset<=UnitHeadLayout.MaximumOffsetPixels+.001f,"native offsets retain their 72-pixel actor association bound");
        if(layout.RenderedHeads<=8)Check(overlaps==0,"native small opening cluster has no framed HP/barrier rectangle intersections");
        Check(selected==0,"native selected HP/barrier plates are unobscured");
        Debug.Log("[UnitHeadLayout] NATIVE COMPLETE checks="+checks+" visible="+layout.VisibleHeads+" overlaps="+overlaps);
    }
    static string F(float value)=>value.ToString("F3",CultureInfo.InvariantCulture);
}
#endif
