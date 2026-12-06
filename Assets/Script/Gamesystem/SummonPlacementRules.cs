using System.Collections.Generic;
using UnityEngine;

/// <summary>Formal normal recruitment placement. UI/AI previews do not authorize the later commit.</summary>
public sealed class SummonPlacementRules
{
    public readonly struct Origin
    {
        public readonly Status Actor;
        public readonly Vector3Int Cell;
        public readonly int Radius;
        public Origin(Status actor,int radius) {Actor=actor;Cell=actor.GridPosition;Radius=radius;}
    }
    readonly GameSystems systems;
    readonly List<Origin> player=new List<Origin>(),enemy=new List<Origin>();
    long cachedRevision=-1;
    public SummonPlacementRules(GameSystems game) {systems=game;}
    public static bool WithinRange(Vector3Int from,Vector3Int to,int radius)
    {int distance=Mathf.Abs(from.x-to.x)+Mathf.Abs(from.z-to.z);return distance>0 && distance<=radius;}
    public void Invalidate()=>cachedRevision=-1;
    void Refresh()
    {
        long revision=systems.TurnGenerator?.Simultaneous?.BoardRevision??-1;
        if(cachedRevision==revision && cachedRevision>=0)return;
        player.Clear();enemy.Clear();cachedRevision=revision;
        var actors=CombatRegistry.Enumerate();
        while(actors.MoveNext())
        {
            var actor=actors.Current;
            if(actor==null || !actor.IsAlive || !actor.gameObject.activeInHierarchy || actor.team!=Team.Player && actor.team!=Team.Enemy)continue;
            int radius=actor.kind==Kind.Crystal?2:actor.facilityKind==FacilityKind.SubCrystal && actor.type!=Type.Unit?1:
                actor.facilityKind==FacilityKind.Barracks && actor.type!=Type.Unit?1:0;
            if(radius==0 || !RealtimeConstructionRules.IsComplete(actor))continue;
            if(actor.kind!=Kind.Crystal && !RealtimeConstructionRules.IsOperational(actor))continue;
            if(actor.facilityKind==FacilityKind.Barracks && !systems.TerritorySystem.IsInTerritory(actor.GridPosition,actor.team))continue;
            (actor.team==Team.Player?player:enemy).Add(new Origin(actor,radius));
        }
    }
    public bool Check(Vector3Int cell,Team team,out string reason,out Status origin)
    {
        origin=null;reason="配置できません";
        if(team!=Team.Player && team!=Team.Enemy)return false;
        if(!systems.TerritorySystem.IsInTerritory(cell,team)){reason="領地外です";return false;}
        if(!systems.MapCreate.HasTileAt(cell.x,cell.z) || systems.MapCreate.Environment.BlocksMovement(cell.x,cell.z)
            || systems.MoveGenerator.IsOccupied(GridHelper.ToUnitPoint(cell)))return false;
        Refresh();var sources=team==Team.Player?player:enemy;
        // An origin's own cell is never a recruitment destination, even in an overlapping source range.
        foreach(var source in sources)if(source.Cell.x==cell.x && source.Cell.z==cell.z)return false;
        var buildings=systems.BuildSystem?.GetBuildingParent(team);
        if(buildings!=null)foreach(Transform child in buildings)
        {
            var site=child.GetComponent<ConstructionSite>();
            if(site!=null && site.IsBuilding && site.Progress.cell.x==cell.x && site.Progress.cell.z==cell.z)return false;
        }
        foreach(var source in sources)if(WithinRange(source.Cell,cell,source.Radius))
        {origin=source.Actor;reason=null;return true;}
        reason="召喚拠点の範囲外です";return false;
    }
}
