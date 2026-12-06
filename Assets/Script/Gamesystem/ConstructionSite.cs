using System;
using UnityEngine;

/// <summary>One paid construction/upgrade. No frame polling; BuildSystem owns its deadlines.</summary>
public sealed class ConstructionSite : MonoBehaviour
{
    [Serializable] public sealed class State
    {
        public string actorLifeId,definitionId;
        public Team owner;
        public FacilityKind facility;
        public Vector3Int cell;
        public int targetLevel,fullHP,initialSiteHP,damageTaken,paidAP;
        public FacilityData.ResourceCost paidCost;
        public double startedAt,completeAt;
        public Type completedType;
        public bool upgrade,completed,subCrystalReserved;
        public int generation;
        public State Copy()=>(State)MemberwiseClone();
    }
    [NonSerialized] public State Progress;
    [NonSerialized] public BuildSystem Owner;
    public bool IsBuilding=>Progress!=null && !Progress.completed && !Progress.upgrade;
    public bool IsUpgrading=>Progress!=null && !Progress.completed && Progress.upgrade;
    public double CompletedAt {get;internal set;}
    public string StopReason {get;internal set;}
    void OnDestroy(){if(Progress!=null && !Progress.completed)Owner?.NotifyConstructionRemoved(this);}
}

public static class RealtimeConstructionRules
{
    public static bool IsComplete(Status actor)
        => actor!=null && (!actor.TryGetComponent<ConstructionSite>(out var site) || !site.IsBuilding);
    public static bool IsOperational(Status actor)=>actor!=null && actor.IsAlive && IsComplete(actor) && actor.BuildingOperationAvailable;
    /// <summary>All HP writers share the same no-healing and damage-carry contract for unfinished sites.</summary>
    public static int ClampHpChange(Status actor,int previous,int value)
    {
        if(actor==null || !actor.TryGetComponent<ConstructionSite>(out var site) || !site.IsBuilding)return value;
        if(value>previous)return previous;
        if(value<previous)site.Progress.damageTaken=(int)Math.Min(int.MaxValue,(long)site.Progress.damageTaken+previous-value);
        return value;
    }
    public static bool AllowsUnitCoexistence(FacilityKind kind)
        => !FacilityData.IsWall(kind) && kind!=FacilityKind.SubCrystal;
    public static double DefaultConstructionSeconds(FacilityKind kind)
    {
        switch(kind)
        {
            case FacilityKind.Field:case FacilityKind.SpikeTrap:return 8;
            case FacilityKind.Bakery:case FacilityKind.Mine:case FacilityKind.Warehouse:
            case FacilityKind.RestraintTrap:case FacilityKind.StoneWall:return 10;
            case FacilityKind.Barracks:return 15;
            case FacilityKind.LuxuryHouse:return 12;
            case FacilityKind.Mortar:case FacilityKind.Cannon:return 20;
            case FacilityKind.HeroSword:case FacilityKind.SubCrystal:return 25;
            default:return 5;
        }
    }
    public static double DefaultUpgradeSeconds(FacilityKind kind)
    {
        switch(kind)
        {
            case FacilityKind.Field:case FacilityKind.SpikeTrap:return 6;
            case FacilityKind.Bakery:case FacilityKind.Mine:case FacilityKind.Warehouse:
            case FacilityKind.RestraintTrap:case FacilityKind.StoneWall:return 8;
            case FacilityKind.Barracks:case FacilityKind.LuxuryHouse:return 10;
            case FacilityKind.Mortar:case FacilityKind.Cannon:return 15;
            case FacilityKind.HeroSword:case FacilityKind.SubCrystal:return 0;
            default:return 5;
        }
    }
}
