using System;
using System.Collections.Generic;

public enum RealtimeCommandKind { Action, Move, NormalAttack, Skill, Summon, Construction, Upgrade, Facing, QueuedMove }
public enum RealtimeCommandFailure { None, InvalidIntent, StaleCommandId, ActorUnavailable, Paused, UnsettledTime, FormalRuleRejected }
[Serializable] public sealed class RealtimeCommandIntent
{
    public long commandId,issuedAtMilliseconds,acceptedAtMilliseconds,expectedRevision,reservationId;
    public Team owner;
    public string actorLifeId,targetLifeId;
    public RealtimeCommandKind kind;
    public int groupId,generation;
}
[Serializable] public sealed class RealtimeCommandReceipt
{
    public long commandId,settledAtMilliseconds;
    public bool success;
    public RealtimeCommandFailure failure;
    public string reason;
}

/// <summary>Bounded duplicate suppression. Retired IDs are rejected, never executed for a second payment.</summary>
public sealed class RealtimeCommandJournal
{
    public const int Capacity=4096;
    [Serializable] public sealed class Snapshot
    {
        public long highWater;
        public List<RealtimeCommandReceipt> receipts=new List<RealtimeCommandReceipt>();
        public bool Valid
        {
            get
            {
                if(highWater<0 || receipts==null || receipts.Count>Capacity) return false;
                var ids=new HashSet<long>();
                foreach(var item in receipts)
                    if(item==null || item.commandId<=0 || item.commandId>highWater || !ids.Add(item.commandId)
                        || item.settledAtMilliseconds<0 || !Enum.IsDefined(typeof(RealtimeCommandFailure),item.failure)
                        || item.success && item.failure!=RealtimeCommandFailure.None || item.reason!=null && item.reason.Length>1024) return false;
                return true;
            }
        }
    }
    readonly Queue<RealtimeCommandReceipt> order=new Queue<RealtimeCommandReceipt>();
    readonly Dictionary<long,RealtimeCommandReceipt> receipts=new Dictionary<long,RealtimeCommandReceipt>();
    public long HighWater {get;private set;}
    public bool TryReplay(long id,out RealtimeCommandReceipt receipt)
    {
        if(receipts.TryGetValue(id,out receipt)) {receipt=Copy(receipt);return true;}
        if(id>HighWater) return false;
        receipt=new RealtimeCommandReceipt{commandId=id,success=false,failure=RealtimeCommandFailure.StaleCommandId,reason="古い命令です"};
        return true;
    }
    public void Record(RealtimeCommandReceipt receipt)
    {
        if(receipt==null || receipt.commandId<=HighWater) throw new ArgumentException("A command ID can only be settled once.");
        HighWater=receipt.commandId;var copy=Copy(receipt);receipts.Add(copy.commandId,copy);order.Enqueue(copy);
        while(order.Count>Capacity) receipts.Remove(order.Dequeue().commandId);
    }
    public Snapshot Capture()
    {var snapshot=new Snapshot{highWater=HighWater};foreach(var item in order)snapshot.receipts.Add(Copy(item));return snapshot;}
    public void Restore(Snapshot snapshot)
    {
        if(snapshot==null || !snapshot.Valid)throw new ArgumentException("Invalid command receipts.");
        order.Clear();receipts.Clear();HighWater=snapshot.highWater;
        foreach(var item in snapshot.receipts){var copy=Copy(item);order.Enqueue(copy);receipts.Add(copy.commandId,copy);}
    }
    static RealtimeCommandReceipt Copy(RealtimeCommandReceipt item)=>new RealtimeCommandReceipt {
        commandId=item.commandId,settledAtMilliseconds=item.settledAtMilliseconds,success=item.success,failure=item.failure,reason=item.reason};
}
