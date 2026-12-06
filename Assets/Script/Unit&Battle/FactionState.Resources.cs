using System;
using UnityEngine;
using UnityEngine.Serialization;

/// <summary>Seven material accounts; citizens remain discrete and are never fractional.</summary>
[Serializable]
public struct RealtimeResourceBundle
{
    public long Wood, Stone, Iron, MagicOre, Wheat, Bread, Water;
    public bool IsEmpty => Wood == 0 && Stone == 0 && Iron == 0 && MagicOre == 0 && Wheat == 0 && Bread == 0 && Water == 0;
    public static RealtimeResourceBundle From(FacilityData.ProductionBundle value, long factor)
        => new RealtimeResourceBundle { Wood = Multiply(value.Wood, factor), Stone = Multiply(value.Stone, factor),
            Iron = Multiply(value.Iron, factor), MagicOre = Multiply(value.MagicOre, factor), Wheat = Multiply(value.Wheat, factor),
            Bread = Multiply(value.Bread, factor), Water = Multiply(value.Water, factor) };
    public static RealtimeResourceBundle From(FacilityData.ResourceCost value)
        => From(new FacilityData.ProductionBundle { Wood = value.Wood, Stone = value.Stone, Iron = value.Iron,
            MagicOre = value.MagicOre, Water = value.Water }, FactionState.ResourceData.Scale);
    public static RealtimeResourceBundle operator +(RealtimeResourceBundle a, RealtimeResourceBundle b)
        => new RealtimeResourceBundle { Wood = Add(a.Wood,b.Wood), Stone = Add(a.Stone,b.Stone), Iron = Add(a.Iron,b.Iron),
            MagicOre = Add(a.MagicOre,b.MagicOre), Wheat = Add(a.Wheat,b.Wheat), Bread = Add(a.Bread,b.Bread), Water = Add(a.Water,b.Water) };
    internal static long Multiply(int quantity, long factor)
    {
        if (quantity <= 0 || factor <= 0) return 0;
        return factor > FactionState.ResourceData.MaximumScaled / quantity ? FactionState.ResourceData.MaximumScaled : quantity * factor;
    }
    internal static long Add(long a, long b) => a > FactionState.ResourceData.MaximumScaled - b ? FactionState.ResourceData.MaximumScaled : a + b;
}

public partial class FactionState
{
    public partial class ResourceData : ISerializationCallbackReceiver
    {
        public const long Scale = 30000;
        public const long MaximumScaled = (long)int.MaxValue * Scale + Scale - 1;
        // These are migration/display adapters, never a second runtime account. Legacy prefab fields keep their names.
        [SerializeField, HideInInspector, FormerlySerializedAs("Wood")] int legacyWood;
        [SerializeField, HideInInspector, FormerlySerializedAs("Stone")] int legacyStone;
        [SerializeField, HideInInspector, FormerlySerializedAs("Iron")] int legacyIron;
        [SerializeField, HideInInspector, FormerlySerializedAs("MagicOre")] int legacyMagicOre;
        [SerializeField, HideInInspector, FormerlySerializedAs("Wheat")] int legacyWheat;
        [SerializeField, HideInInspector, FormerlySerializedAs("Bread")] int legacyBread;
        [SerializeField, HideInInspector, FormerlySerializedAs("Water")] int legacyWater;
        [SerializeField, HideInInspector] bool scaledInitialized;
        [SerializeField, HideInInspector] RealtimeResourceBundle stockScaled;
        [SerializeField, HideInInspector] RealtimeResourceBundle overflowScaled;

        // Legacy integer changes are integer deltas: +=/-= do not destroy fractional production.
        // For an absolute reset/load use SetWhole or RestoreScaled, not an integer read/modify assignment.
        public int Wood { get { EnsureScaled(); return Whole(stockScaled.Wood); } set { EnsureScaled(); Adjust(ref stockScaled.Wood, value); } }
        public int Stone { get { EnsureScaled(); return Whole(stockScaled.Stone); } set { EnsureScaled(); Adjust(ref stockScaled.Stone, value); } }
        public int Iron { get { EnsureScaled(); return Whole(stockScaled.Iron); } set { EnsureScaled(); Adjust(ref stockScaled.Iron, value); } }
        public int MagicOre { get { EnsureScaled(); return Whole(stockScaled.MagicOre); } set { EnsureScaled(); Adjust(ref stockScaled.MagicOre, value); } }
        public int Wheat { get { EnsureScaled(); return Whole(stockScaled.Wheat); } set { EnsureScaled(); Adjust(ref stockScaled.Wheat, value); } }
        public int Bread { get { EnsureScaled(); return Whole(stockScaled.Bread); } set { EnsureScaled(); Adjust(ref stockScaled.Bread, value); } }
        public int Water { get { EnsureScaled(); return Whole(stockScaled.Water); } set { EnsureScaled(); Adjust(ref stockScaled.Water, value); } }
        public RealtimeResourceBundle CaptureScaled() { EnsureScaled(); return stockScaled; }
        public RealtimeResourceBundle CaptureOverflowScaled() => overflowScaled;
        public void RestoreScaled(RealtimeResourceBundle value, RealtimeResourceBundle overflow = default)
        { stockScaled = Sanitize(value); overflowScaled = Sanitize(overflow); scaledInitialized = true; }
        public void SetWhole(FacilityData.ProductionBundle value)
        { RestoreScaled(RealtimeResourceBundle.From(value, Scale)); Citizen = Math.Max(0, value.Citizen); }
        public bool CanSpendScaled(RealtimeResourceBundle cost)
        {
            EnsureScaled(); return stockScaled.Wood >= cost.Wood && stockScaled.Stone >= cost.Stone && stockScaled.Iron >= cost.Iron
                && stockScaled.MagicOre >= cost.MagicOre && stockScaled.Wheat >= cost.Wheat && stockScaled.Bread >= cost.Bread && stockScaled.Water >= cost.Water;
        }
        public bool TrySpendScaled(RealtimeResourceBundle cost)
        {
            cost = Sanitize(cost); if (!CanSpendScaled(cost)) return false;
            stockScaled.Wood -= cost.Wood; stockScaled.Stone -= cost.Stone; stockScaled.Iron -= cost.Iron;
            stockScaled.MagicOre -= cost.MagicOre; stockScaled.Wheat -= cost.Wheat; stockScaled.Bread -= cost.Bread; stockScaled.Water -= cost.Water; return true;
        }
        public void AddScaled(RealtimeResourceBundle value) { EnsureScaled(); stockScaled += Sanitize(value); }
        public void ClearBread() { EnsureScaled(); stockScaled.Bread = 0; }
        public void ClampScaled(int capacity)
        {
            EnsureScaled(); long cap = (long)Math.Max(0,capacity) * Scale;
            Clamp(ref stockScaled.Wood, ref overflowScaled.Wood,cap); Clamp(ref stockScaled.Stone,ref overflowScaled.Stone,cap);
            Clamp(ref stockScaled.Iron,ref overflowScaled.Iron,cap); Clamp(ref stockScaled.MagicOre,ref overflowScaled.MagicOre,cap);
            Clamp(ref stockScaled.Wheat,ref overflowScaled.Wheat,cap); Clamp(ref stockScaled.Bread,ref overflowScaled.Bread,cap); Clamp(ref stockScaled.Water,ref overflowScaled.Water,cap);
        }
        void EnsureScaled()
        {
            if (scaledInitialized) return;
            stockScaled = RealtimeResourceBundle.From(new FacilityData.ProductionBundle { Wood=legacyWood, Stone=legacyStone, Iron=legacyIron,
                MagicOre=legacyMagicOre,Wheat=legacyWheat,Bread=legacyBread,Water=legacyWater },Scale); scaledInitialized=true;
        }
        public void OnBeforeSerialize()
        {
            EnsureScaled(); legacyWood=Wood;legacyStone=Stone;legacyIron=Iron;legacyMagicOre=MagicOre;legacyWheat=Wheat;legacyBread=Bread;legacyWater=Water;
        }
        public void OnAfterDeserialize() { EnsureScaled(); stockScaled=Sanitize(stockScaled); overflowScaled=Sanitize(overflowScaled); }
        static RealtimeResourceBundle Sanitize(RealtimeResourceBundle v)
            => new RealtimeResourceBundle { Wood=Limit(v.Wood), Stone=Limit(v.Stone), Iron=Limit(v.Iron), MagicOre=Limit(v.MagicOre), Wheat=Limit(v.Wheat), Bread=Limit(v.Bread), Water=Limit(v.Water) };
        static long Limit(long value) => Math.Max(0,Math.Min(MaximumScaled,value));
        static int Whole(long value) => (int)(value/Scale);
        static void Adjust(ref long value,int whole) { long delta=((long)whole-Whole(value))*Scale; value=Limit(value+delta); }
        static void Clamp(ref long value,ref long overflow,long cap) { if(value<=cap)return; overflow=RealtimeResourceBundle.Add(overflow,value-cap);value=cap; }
    }
}
