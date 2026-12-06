using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Seconds from the v0.6 rules. Timing never grants movement or attack masks.</summary>
public readonly struct RealtimeUnitTiming
{
    public readonly double MoveCooldownSeconds, PostMoveAttackDelaySeconds, AttackCooldownSeconds, AttackWindupSeconds;
    public RealtimeUnitTiming(double move, double preparation, double attack, double windup)
    { MoveCooldownSeconds=move; PostMoveAttackDelaySeconds=preparation; AttackCooldownSeconds=attack; AttackWindupSeconds=windup; }
    static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
    public bool IsValid => Finite(MoveCooldownSeconds) && MoveCooldownSeconds>=.4
        && Finite(PostMoveAttackDelaySeconds) && PostMoveAttackDelaySeconds>=0
        && Finite(AttackCooldownSeconds) && AttackCooldownSeconds>=.4
        && Finite(AttackWindupSeconds) && AttackWindupSeconds>=0
        && AttackCooldownSeconds+1e-6>=AttackWindupSeconds+.4;
}

public static class RealtimeUnitTimings
{
    // No-active/zero-ATK actors retain a fallback C/W for authored attack profiles.
    // Whether an actor can attack is exclusively decided by the existing formal masks.
    public static bool TryDefaults(Kind kind, out RealtimeUnitTiming timing)
    {
        switch(kind)
        {
            case Kind.Knight: timing=new RealtimeUnitTiming(1,.4,2,.6); return true;
            case Kind.Archer: timing=new RealtimeUnitTiming(1.2,.5,1.8,.8); return true;
            case Kind.Magic: timing=new RealtimeUnitTiming(1.2,.7,2.5,1); return true;
            case Kind.Assassin: timing=new RealtimeUnitTiming(.6,.4,.8,.3); return true;
            case Kind.Scout: timing=new RealtimeUnitTiming(.6,.4,1.2,.4); return true;
            case Kind.Priest: timing=new RealtimeUnitTiming(1,.6,2,.6); return true;
            case Kind.Guardian: timing=new RealtimeUnitTiming(1.5,.4,2.4,.8); return true;
            case Kind.Crossbow: timing=new RealtimeUnitTiming(1.2,1,3,1); return true;
            case Kind.Magicsniper: timing=new RealtimeUnitTiming(1.5,1.2,4,1.2); return true;
            case Kind.Bomber: timing=new RealtimeUnitTiming(1.2,.8,2.5,1); return true;
            case Kind.WhiteMage: timing=new RealtimeUnitTiming(1,.6,2,.6); return true;
            case Kind.HolyKnight: timing=new RealtimeUnitTiming(1.2,.4,2,.8); return true;
            case Kind.Samurai: timing=new RealtimeUnitTiming(.8,.4,1.5,.5); return true;
            case Kind.Ninja: timing=new RealtimeUnitTiming(.6,.4,.8,.3); return true;
            case Kind.Berserker: timing=new RealtimeUnitTiming(.9,.4,1.5,.5); return true;
            case Kind.Navigator: timing=new RealtimeUnitTiming(1,.4,2,.8); return true;
            case Kind.HeavyWarrior: timing=new RealtimeUnitTiming(1.8,.6,3,1); return true;
            case Kind.DragonKnight: timing=new RealtimeUnitTiming(.7,.4,2.5,1); return true;
            case Kind.WindSpirit: timing=new RealtimeUnitTiming(.4,.4,1.2,.6); return true;
            case Kind.LightSpirit: timing=new RealtimeUnitTiming(.6,.4,1.2,.6); return true;
            case Kind.PurifyingSpirit: timing=new RealtimeUnitTiming(.8,.4,1.2,.6); return true;
            case Kind.Martyr: timing=new RealtimeUnitTiming(1,.4,1.2,.6); return true;
            case Kind.BladeSpirit: timing=new RealtimeUnitTiming(.8,.4,5,1.5); return true;
            case Kind.RockGolem: timing=new RealtimeUnitTiming(2,.4,1.2,.6); return true;
            case Kind.CrystalSpirit: timing=new RealtimeUnitTiming(1,.4,1.2,.6); return true;
            case Kind.Thunderbird: timing=new RealtimeUnitTiming(.5,.4,1.2,.4); return true;
            case Kind.CurseSpirit: timing=new RealtimeUnitTiming(.8,.4,1.2,.6); return true;
            case Kind.ThunderSpirit: timing=new RealtimeUnitTiming(.8,.4,1.2,.6); return true;
            case Kind.LifeSpirit: timing=new RealtimeUnitTiming(.8,.4,1.2,.6); return true;
            case Kind.IceSpirit: timing=new RealtimeUnitTiming(.8,.4,1.2,.6); return true;
            case Kind.Swordsman: timing=new RealtimeUnitTiming(1,.4,1.2,.6); return true;
            case Kind.Spearman: timing=new RealtimeUnitTiming(1,.4,1.5,.6); return true;
            case Kind.Javelineer: timing=new RealtimeUnitTiming(1,.6,2,.8); return true;
            case Kind.Shieldbearer: timing=new RealtimeUnitTiming(1.5,.4,2,.6); return true;
            case Kind.Cavalry: timing=new RealtimeUnitTiming(.7,.4,2,.6); return true;
            case Kind.King: case Kind.Boss: timing=new RealtimeUnitTiming(1.2,.6,2,.8); return true;
            default: timing=new RealtimeUnitTiming(1,.4,1.2,.6); return false;
        }
    }
    public static RealtimeUnitTiming Defaults(Kind kind) { TryDefaults(kind,out var value); return value; }
    public static RealtimeUnitTiming Resolve(UnitData data)
        => data != null && data.useAuthoredRealtimeTiming
            ? new RealtimeUnitTiming(data.moveCooldownSeconds,data.postMoveAttackDelaySeconds,data.attackCooldownSeconds,data.attackWindupSeconds)
            : Defaults(data != null ? data.kind : default);
    public static RealtimeUnitTiming Resolve(Status actor)
        => actor != null && actor.GrowthData != null ? Resolve(actor.GrowthData) : Defaults(actor != null ? actor.kind : default);
}

/// <summary>Serializable, definition-ID based match rules. No mutable asset is retained.</summary>
[Serializable]
public sealed class RealtimeUnitTimingSnapshot
{
    [Serializable] public sealed class Entry
    {
        public string definitionId;
        public Kind kind;
        public double move, preparation, attack, windup;
        public bool authored;
        public RealtimeUnitTiming Value => new RealtimeUnitTiming(move,preparation,attack,windup);
    }
    public List<Entry> definitions = new List<Entry>();
    public List<string> configurationErrors = new List<string>();
    [NonSerialized] Dictionary<string,RealtimeUnitTiming> byId;
    [NonSerialized] Dictionary<Kind,RealtimeUnitTiming> byKind;
    public static RealtimeUnitTimingSnapshot Capture(IReadOnlyDictionary<Kind,UnitData> effective, UnitAuthoringCatalog catalog = null)
    {
        var result=new RealtimeUnitTimingSnapshot();
        if(effective!=null) foreach(var pair in effective) result.Add(pair.Value,false);
        if(catalog!=null) foreach(var data in catalog.EnumerateStandaloneDefinitions()) result.Add(data,true);
        result.BuildIndex(); return result;
    }
    void Add(UnitData data,bool standalone)
    {
        if(data==null) return;
        string id=string.IsNullOrWhiteSpace(data.definitionId)?"kind:"+data.kind:data.definitionId;
        foreach(var entry in definitions) if(entry.definitionId==id) return;
        var value=RealtimeUnitTimings.Resolve(data);
        if(!value.IsValid) configurationErrors.Add(id+": 行動時間が無効です（M>=0.4、P>=0、C>=W+0.4）");
        if(standalone && !data.useAuthoredRealtimeTiming)
            configurationErrors.Add(id+": 独立した駒の行動時間が未登録です");
        if(!data.useAuthoredRealtimeTiming && !RealtimeUnitTimings.TryDefaults(data.kind,out _))
            configurationErrors.Add(id+": 兵種別の行動時間が未登録です");
        definitions.Add(new Entry{definitionId=id,kind=data.kind,move=value.MoveCooldownSeconds,
            preparation=value.PostMoveAttackDelaySeconds,attack=value.AttackCooldownSeconds,windup=value.AttackWindupSeconds,authored=data.useAuthoredRealtimeTiming});
    }
    void BuildIndex()
    {
        byId=new Dictionary<string,RealtimeUnitTiming>(StringComparer.Ordinal); byKind=new Dictionary<Kind,RealtimeUnitTiming>();
        if(definitions==null) return;
        foreach(var entry in definitions)
        {
            if(entry==null || string.IsNullOrWhiteSpace(entry.definitionId) || !entry.Value.IsValid) continue;
            byId[entry.definitionId]=entry.Value;
            if(!byKind.ContainsKey(entry.kind)) byKind.Add(entry.kind,entry.Value);
        }
    }
    public RealtimeUnitTiming Get(Status actor)
        => Get(actor != null ? actor.unitDefinitionId : null,actor != null ? actor.kind : default);
    public RealtimeUnitTiming Get(string definitionId,Kind kind)
    {
        if(byId==null) BuildIndex();
        if(!string.IsNullOrEmpty(definitionId) && byId.TryGetValue(definitionId,out var named)) return named;
        return byKind.TryGetValue(kind,out var standard)?standard:RealtimeUnitTimings.Defaults(kind);
    }
}
