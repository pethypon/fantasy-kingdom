#if UNITY_EDITOR
using System;
using UnityEngine;

public static class CombatV03UITests
{
    static int checks;
    static void Check(bool ok,string label)
    {
        if(!ok)throw new InvalidOperationException("[CombatV03UI] FAIL "+label);
        checks++;Debug.Log("[CombatV03UI] PASS "+label);
    }
    static Status Actor(Transform parent,string name,Team team)
    {
        var go=new GameObject(name);go.transform.SetParent(parent);
        var actor=go.AddComponent<Status>();actor.team=team;actor.type=Type.Unit;actor.kind=Kind.Knight;actor.HP=actor.MaxHP=30;
        return actor;
    }
    public static void Run()
    {
        checks=0;
        var root=new GameObject("Combat v0.3 UI selection fixture");
        try
        {
            var first=Actor(root.transform,"first",Team.Player);
            var second=Actor(root.transform,"second",Team.Player);
            var enemy=Actor(root.transform,"hidden enemy",Team.Enemy);
            var selection=new SimultaneousSelectionGroups.SelectionSet();
            selection.Select(first,false);selection.Select(second,true);selection.Select(first,true);
            Check(selection.Selected.Count==2,"Shift-add uses each friendly unit once");
            Check(selection.Store(0)&&selection.Store(8)&&!selection.Store(9)&&!selection.Store(-1),"exactly nine group slots");
            selection.Select(first,false);Check(selection.Selected.Count==1,"ordinary click replaces the selection");
            Check(selection.Recall(0)&&selection.Selected.Count==2,"stored group owns an independent member list");
            selection.Select(enemy,true);Check(selection.Selected.Count==2,"hostile unit cannot join a player group");
            second.HP=0;
            Check(selection.Recall(8)&&selection.Selected.Count==1&&selection.Selected[0]==first,"dead units are removed from saved groups");
            Check(SimultaneousCombatPresentation.CanShowActor(first,null)&&!SimultaneousCombatPresentation.CanShowActor(enemy,null),"absent vision never exposes a hostile attack tell");
            first.RestoreReflectionLifeId("restored-life");
            Check(!selection.Recall(0),"load or pooled new life cannot inherit an old life group");
            selection.Select(first,false);selection.Store(0);
            first.gameObject.SetActive(false);
            Check(!selection.Recall(0)&&selection.Selected.Count==0,"disabled or removed actors cannot remain as ghost group selections");
            selection.Clear();Check(!selection.Recall(8),"scene reset removes group references");
        }
        finally{UnityEngine.Object.DestroyImmediate(root);}
        Debug.Log("[CombatV03UI] COMPLETE checks="+checks);
    }
}
#endif
