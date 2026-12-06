using System;
using System.Collections.Generic;

/// <summary>Game-time milliseconds. Rendering time never advances a partially settled timestamp.</summary>
public sealed class RealtimeClock
{
    [Serializable] public sealed class Snapshot
    {
        public long nowMilliseconds, backlogMilliseconds;
        public double fractionalMilliseconds;
        public bool Valid => nowMilliseconds >= 0 && backlogMilliseconds >= 0
            && !double.IsNaN(fractionalMilliseconds) && !double.IsInfinity(fractionalMilliseconds)
            && fractionalMilliseconds >= 0 && fractionalMilliseconds < 1;
    }
    public long Now { get; private set; }
    public long Backlog { get; private set; }
    double fraction;
    public void Add(double seconds)
    {
        if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0)
            throw new ArgumentOutOfRangeException(nameof(seconds));
        double milliseconds = seconds * 1000 + fraction;
        if (milliseconds > long.MaxValue - Backlog) throw new OverflowException("Game-time backlog overflow.");
        // Roundoff at an exact millisecond must not defer an otherwise due event to the next frame.
        long whole = (long)Math.Floor(milliseconds + 1e-9);
        fraction = Math.Max(0, milliseconds - whole);
        Backlog = checked(Backlog + whole);
    }
    public void Advance(long milliseconds)
    {
        if (milliseconds < 0 || milliseconds > Backlog) throw new ArgumentOutOfRangeException(nameof(milliseconds));
        Now = checked(Now + milliseconds); Backlog -= milliseconds;
    }
    public Snapshot Capture() => new Snapshot { nowMilliseconds = Now, backlogMilliseconds = Backlog, fractionalMilliseconds = fraction };
    public void Restore(Snapshot value)
    {
        if (value == null || !value.Valid) throw new ArgumentException("Invalid game clock.", nameof(value));
        Now = value.nowMilliseconds; Backlog = value.backlogMilliseconds; fraction = value.fractionalMilliseconds;
    }
    public static long Milliseconds(double seconds)
    {
        if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0 || seconds > long.MaxValue / 1000d)
            throw new ArgumentOutOfRangeException(nameof(seconds));
        return checked((long)Math.Ceiling(seconds * 1000 - 1e-8));
    }
}

public enum RealtimeEventKind { NormalAttack = 1, Skill, BuildingShot, Intercept, DelayedEffect, Construction, Upgrade, Return, Recovery, Dungeon, Reward, QueuedMove, ThirdFaction, MainCrystalCounter }
public enum RealtimeEventPhase { Accrual = 1, Resolution = 2, Completion = 3, Rewards = 4, Commands = 5 }

/// <summary>Serializable event data only; dispatchers resolve life IDs against the live registry.</summary>
[Serializable]
public sealed class RealtimeDeadline
{
    public long dueMilliseconds, sequence, commandId;
    public RealtimeEventKind kind;
    public RealtimeEventPhase phase;
    public Team owner;
    public string actorLifeId, targetLifeId;
    public int generation;
    public bool Valid => dueMilliseconds >= 0 && sequence > 0 && commandId >= 0 && generation >= 0
        && Enum.IsDefined(typeof(RealtimeEventKind), kind) && Enum.IsDefined(typeof(RealtimeEventPhase), phase)
        && Enum.IsDefined(typeof(Team), owner) && (actorLifeId == null || actorLifeId.Length <= 128)
        && (targetLifeId == null || targetLifeId.Length <= 128);
}

/// <summary>Stable binary deadline heap, bounded independently from frame rate. No delegates are persisted.</summary>
public sealed class RealtimeDeadlineQueue
{
    public const int MaximumEvents = 65536;
    [Serializable] public sealed class Snapshot
    {
        public long sequence;
        public List<RealtimeDeadline> events = new List<RealtimeDeadline>();
        public bool Valid
        {
            get
            {
                if (sequence < 0 || events == null || events.Count > MaximumEvents) return false;
                var seen = new HashSet<long>();
                foreach (var item in events) if (item == null || !item.Valid || item.sequence > sequence || !seen.Add(item.sequence)) return false;
                return true;
            }
        }
    }
    readonly List<RealtimeDeadline> heap = new List<RealtimeDeadline>();
    long sequence;
    public int Count => heap.Count;
    public long NextDue => heap.Count == 0 ? long.MaxValue : heap[0].dueMilliseconds;
    public RealtimeDeadline Peek => heap.Count == 0 ? null : heap[0];
    public void Enqueue(RealtimeDeadline item, long now, RealtimeEventPhase currentPhase = RealtimeEventPhase.Accrual)
    {
        if (item == null || heap.Count >= MaximumEvents) throw new InvalidOperationException("Deadline queue limit reached.");
        // An event created during settlement cannot travel back into an already completed phase.
        item.dueMilliseconds = Math.Max(now, item.dueMilliseconds);
        if (item.dueMilliseconds == now && item.phase < currentPhase) item.phase = currentPhase;
        item.sequence = checked(++sequence);
        if (!item.Valid) throw new ArgumentException("Invalid deadline.", nameof(item));
        Push(Clone(item));
    }
    public RealtimeDeadline Dequeue()
    {
        if (heap.Count == 0) return null;
        var first = heap[0]; int last = heap.Count - 1;
        heap[0] = heap[last]; heap.RemoveAt(last);
        for (int parent = 0; parent < heap.Count;)
        {
            int child = parent * 2 + 1;
            if (child >= heap.Count) break;
            if (child + 1 < heap.Count && Compare(heap[child + 1], heap[child]) < 0) child++;
            if (Compare(heap[parent], heap[child]) <= 0) break;
            var swap = heap[parent]; heap[parent] = heap[child]; heap[child] = swap; parent = child;
        }
        return first;
    }
    public Snapshot Capture()
    {
        var result = new Snapshot { sequence = sequence };
        foreach (var item in heap) result.events.Add(Clone(item));
        result.events.Sort(Compare); return result;
    }
    public void Restore(Snapshot value)
    {
        if (value == null || !value.Valid) throw new ArgumentException("Invalid deadline queue.", nameof(value));
        heap.Clear(); sequence = value.sequence;
        foreach (var item in value.events) Push(Clone(item));
    }
    public void Clear() => heap.Clear();
    void Push(RealtimeDeadline item)
    {
        int at = heap.Count; heap.Add(item);
        while (at > 0)
        {
            int parent = (at - 1) / 2;
            if (Compare(heap[parent], item) <= 0) break;
            heap[at] = heap[parent]; at = parent;
        }
        heap[at] = item;
    }
    static int Compare(RealtimeDeadline a, RealtimeDeadline b)
    {
        int order = a.dueMilliseconds.CompareTo(b.dueMilliseconds);
        if (order == 0) order = a.phase.CompareTo(b.phase);
        if (order == 0) order = a.sequence.CompareTo(b.sequence);
        return order;
    }
    static RealtimeDeadline Clone(RealtimeDeadline item) => new RealtimeDeadline
    {
        dueMilliseconds = item.dueMilliseconds, sequence = item.sequence, commandId = item.commandId,
        kind = item.kind, phase = item.phase, owner = item.owner, actorLifeId = item.actorLifeId,
        targetLifeId = item.targetLifeId, generation = item.generation
    };
}
