using System;
using System.Collections.Generic;

/// <summary>Integer exposure ledger for optional five-second guaranteed production. No expenses or recipes.</summary>
public sealed class SimultaneousProductionLedger
{
    public const long MicrosPerSecond = 1000000, PayoutMicros = 5 * MicrosPerSecond, RoundMicros = 30 * MicrosPerSecond;
    public const int ResourceCount = 7;
    public struct Producer
    {
        public string actor;
        public Team team;
        public FacilityData.ProductionBundle output;
    }
    [Serializable] public sealed class Entry
    {
        public string actor;
        public Team team;
        public bool retired;
        public long[] numerator = new long[ResourceCount];
    }
    [Serializable] public sealed class Snapshot
    {
        public long untilPayoutMicros = PayoutMicros;
        public double microFraction;
        public List<Entry> entries = new List<Entry>();
        public bool Valid
        {
            get
            {
                if (untilPayoutMicros <= 0 || untilPayoutMicros > PayoutMicros || !Finite(microFraction)
                    || microFraction < 0 || microFraction >= 1 || entries == null || entries.Count > 65536) return false;
                var identities = new HashSet<string>();
                foreach (var entry in entries)
                {
                    if (entry == null || string.IsNullOrEmpty(entry.actor) || entry.actor.Length > 128 || !identities.Add(entry.actor)
                        || entry.team != Team.Player && entry.team != Team.Enemy || entry.numerator == null || entry.numerator.Length != ResourceCount) return false;
                    foreach (long value in entry.numerator)
                        if (value < 0 || value > (long)int.MaxValue * PayoutMicros + RoundMicros) return false;
                }
                return true;
            }
        }
    }
    readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>();
    readonly HashSet<string> active = new HashSet<string>();
    readonly List<string> remove = new List<string>();
    long untilPayoutMicros = PayoutMicros;
    double microFraction;
    public long Revision { get; private set; }
    public double NextDeadline => Math.Max(0, (untilPayoutMicros - microFraction) / MicrosPerSecond);
    public static bool EligibleRecipe(FacilityData.FacilityLevelData recipe)
        => FacilityData.ProductionInterval(recipe) == 1 && recipe.Input.IsEmpty && recipe.Maintenance.IsEmpty
            && recipe.Output.Citizen == 0 && !recipe.Output.IsEmpty && NonNegative(recipe.Output);
    static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
    static bool NonNegative(FacilityData.ProductionBundle value)
        => value.Wood >= 0 && value.Stone >= 0 && value.Iron >= 0 && value.MagicOre >= 0
            && value.Wheat >= 0 && value.Bread >= 0 && value.Water >= 0 && value.Citizen >= 0;
    public Snapshot Capture()
    {
        var saved = new Snapshot { untilPayoutMicros = untilPayoutMicros, microFraction = microFraction };
        foreach (var entry in entries.Values) saved.entries.Add(Copy(entry));
        saved.entries.Sort((left, right) => string.CompareOrdinal(left.actor, right.actor));
        return saved;
    }
    public void Restore(Snapshot saved)
    {
        entries.Clear(); untilPayoutMicros = PayoutMicros; microFraction = 0;
        if (saved == null) return;
        if (!saved.Valid) throw new ArgumentException("Invalid simultaneous production ledger", nameof(saved));
        untilPayoutMicros = saved.untilPayoutMicros; microFraction = saved.microFraction;
        foreach (var entry in saved.entries) entries.Add(entry.actor, Copy(entry));
    }
    static Entry Copy(Entry source) => new Entry { actor = source.actor, team = source.team,
        retired = source.retired, numerator = (long[])source.numerator.Clone() };
    /// <summary>Caller supplies alive, eligible producers and the canonical resource/cap commit. Bounded to at most12 payouts per call.</summary>
    public bool Tick(double delta, IReadOnlyList<Producer> producers, Action<Team, FacilityData.ProductionBundle> apply)
    {
        if (!Finite(delta) || delta < 0 || delta > 60 || producers == null || apply == null) return false;
        active.Clear();
        for (int i = 0; i < producers.Count; i++)
        {
            var producer = producers[i];
            if (!ValidProducer(producer) || !active.Add(producer.actor)) continue;
            if (entries.TryGetValue(producer.actor, out var old) && old.team != producer.team)
            {
                // A captured producer never transfers its former owner's earned fraction to the new owner.
                Pay(old, apply); entries.Remove(producer.actor); old = null;
            }
            if (old == null) entries.Add(producer.actor, new Entry { actor = producer.actor, team = producer.team });
            else old.retired = false;
        }
        foreach (var entry in entries.Values) if (!active.Contains(entry.actor)) entry.retired = true;
        double micros = delta * MicrosPerSecond + microFraction;
        long remaining = (long)Math.Floor(micros + 1e-7);
        microFraction = Math.Max(0, micros - remaining);
        while (remaining > 0)
        {
            long elapsed = Math.Min(remaining, untilPayoutMicros);
            active.Clear();
            for (int i = 0; i < producers.Count; i++)
            {
                var producer = producers[i];
                if (!ValidProducer(producer) || !active.Add(producer.actor)) continue;
                var entry = entries[producer.actor];
                for (int resource = 0; resource < ResourceCount; resource++)
                    entry.numerator[resource] += (long)Get(producer.output, resource) * elapsed;
            }
            untilPayoutMicros -= elapsed; remaining -= elapsed;
            if (untilPayoutMicros > 0) continue;
            remove.Clear();
            foreach (var entry in entries.Values)
            {
                Pay(entry, apply);
                if (entry.retired) remove.Add(entry.actor);
            }
            foreach (var id in remove) entries.Remove(id);
            untilPayoutMicros = PayoutMicros;
            Revision++;
        }
        return true;
    }
    static bool ValidProducer(Producer value) => !string.IsNullOrEmpty(value.actor) && value.actor.Length <= 128
        && (value.team == Team.Player || value.team == Team.Enemy) && NonNegative(value.output) && value.output.Citizen == 0;
    static void Pay(Entry entry, Action<Team, FacilityData.ProductionBundle> apply)
    {
        var bundle = default(FacilityData.ProductionBundle);
        for (int i = 0; i < ResourceCount; i++)
        {
            long amount = entry.numerator[i] / RoundMicros;
            Set(ref bundle, i, (int)Math.Min(int.MaxValue, amount));
            entry.numerator[i] %= RoundMicros;
        }
        if (!bundle.IsEmpty) apply(entry.team, bundle);
    }
    /// <summary>Own-side forecast only; includes earned, unpaid numerator, and only deadlines inside the horizon.</summary>
    public FacilityData.ProductionBundle Preview(string actor, Team team, FacilityData.ProductionBundle output, double seconds)
    {
        var result = default(FacilityData.ProductionBundle);
        if (!Finite(seconds) || seconds < 0 || seconds > 3600 || !NonNegative(output)
            || team != Team.Player && team != Team.Enemy) return result;
        double duration = seconds * MicrosPerSecond + microFraction;
        if (duration < untilPayoutMicros) return result;
        long paidExposure = untilPayoutMicros + (long)Math.Floor((duration - untilPayoutMicros) / PayoutMicros) * PayoutMicros;
        entries.TryGetValue(actor ?? string.Empty, out var entry);
        if (entry != null && entry.team != team) return result;
        for (int i = 0; i < ResourceCount; i++)
        {
            long rate = entry?.retired == true ? 0 : Get(output, i);
            long pending = entry?.numerator[i] ?? 0;
            // 3600 seconds * maximum authored int stays within a signed64 numerator.
            Set(ref result, i, (int)Math.Min(int.MaxValue, (pending + rate * paidExposure) / RoundMicros));
        }
        return result;
    }
    public FacilityData.ProductionBundle PreviewRetired(Team owner, double seconds)
    {
        var result = default(FacilityData.ProductionBundle);
        foreach (var entry in entries.Values)
        {
            if (!entry.retired || entry.team != owner) continue;
            var amount = Preview(entry.actor, owner, default, seconds);
            for (int i = 0; i < ResourceCount; i++)
                Set(ref result, i, (int)Math.Min(int.MaxValue, (long)Get(result, i) + Get(amount, i)));
        }
        return result;
    }
    static int Get(FacilityData.ProductionBundle value, int resource)
    {
        switch (resource)
        {
            case 0: return value.Wood; case 1: return value.Stone; case 2: return value.Iron;
            case 3: return value.MagicOre; case 4: return value.Wheat; case 5: return value.Bread; default: return value.Water;
        }
    }
    static void Set(ref FacilityData.ProductionBundle value, int resource, int amount)
    {
        switch (resource)
        {
            case 0: value.Wood = amount; break; case 1: value.Stone = amount; break; case 2: value.Iron = amount; break;
            case 3: value.MagicOre = amount; break; case 4: value.Wheat = amount; break; case 5: value.Bread = amount; break; default: value.Water = amount; break;
        }
    }
}
