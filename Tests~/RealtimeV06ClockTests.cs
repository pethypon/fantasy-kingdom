#if UNITY_EDITOR
using System;
using UnityEngine;

public static class RealtimeV06ClockTests
{
    static int checks;
    static void Check(bool ok,string label)
    {if(!ok)throw new InvalidOperationException("[RealtimeV06Clock] FAIL "+label);checks++;Debug.Log("[RealtimeV06Clock] PASS "+label);}
    public static void Core()
    {
        checks=0;
        foreach(double delta in new[]{.016,.2,1d})
        {
            var clock=new RealtimeClock();double supplied=0;
            while(supplied<10-1e-8){double step=Math.Min(delta,10-supplied);clock.Add(step);supplied+=step;clock.Advance(clock.Backlog);}
            Check(clock.Now==10000 && clock.Backlog==0,"T85 exact 10 seconds delta="+delta);
        }
        var c=new RealtimeClock();c.Add(.0004);Check(c.Now==0 && c.Backlog==0,"submillisecond frame retained");
        var saved=c.Capture();var restored=new RealtimeClock();restored.Restore(saved);restored.Add(.0006);restored.Advance(restored.Backlog);
        Check(restored.Now==1,"T86 fractional frame survives save without time advance");
        foreach(double bad in new[]{-1,double.NaN,double.PositiveInfinity})
        {bool rejected=false;try{c.Add(bad);}catch(ArgumentOutOfRangeException){rejected=true;}Check(rejected,"T28 invalid delta rejected "+bad);}
        c.Add(10);c.Advance(128);Check(c.Now==128 && c.Backlog==9872,"T28 bounded pump retains all unprocessed game time");
        var q=new RealtimeDeadlineQueue();
        q.Enqueue(new RealtimeDeadline{dueMilliseconds=1000,kind=RealtimeEventKind.Reward,phase=RealtimeEventPhase.Rewards},0);
        q.Enqueue(new RealtimeDeadline{dueMilliseconds=1000,kind=RealtimeEventKind.NormalAttack,phase=RealtimeEventPhase.Resolution},0);
        q.Enqueue(new RealtimeDeadline{dueMilliseconds=1000,kind=RealtimeEventKind.Construction,phase=RealtimeEventPhase.Completion},0);
        q.Enqueue(new RealtimeDeadline{dueMilliseconds=999,kind=RealtimeEventKind.NormalAttack,phase=RealtimeEventPhase.Resolution},0);
        var persisted=q.Capture();var restoredQueue=new RealtimeDeadlineQueue();restoredQueue.Restore(persisted);
        Check(restoredQueue.Dequeue().dueMilliseconds==999,"T83 time precedes phase");
        Check(restoredQueue.Dequeue().phase==RealtimeEventPhase.Resolution,"T83 accepted hit before completion/healing");
        Check(restoredQueue.Dequeue().phase==RealtimeEventPhase.Completion,"T83 completion before reward");
        Check(restoredQueue.Dequeue().phase==RealtimeEventPhase.Rewards && restoredQueue.Count==0,"T86 saved events resolve once");
        q=new RealtimeDeadlineQueue();
        q.Enqueue(new RealtimeDeadline{dueMilliseconds=20,kind=RealtimeEventKind.Recovery,phase=RealtimeEventPhase.Completion},100,RealtimeEventPhase.Commands);
        Check(q.Peek.dueMilliseconds==100 && q.Peek.phase==RealtimeEventPhase.Commands,"T83 cannot insert into past time/processed phase");
        var invalid=q.Capture();invalid.events.Add(invalid.events[0]);Check(!invalid.Valid,"T86 duplicate saved event sequence rejected");
        var journal=new RealtimeCommandJournal();journal.Record(new RealtimeCommandReceipt{commandId=1,success=true});
        Check(journal.TryReplay(1,out var duplicate) && duplicate.success,"T83 duplicate accepted command returns original result");
        for(int id=2;id<4100;id++)journal.Record(new RealtimeCommandReceipt{commandId=id,success=false,failure=RealtimeCommandFailure.FormalRuleRejected});
        Check(journal.Capture().receipts.Count==RealtimeCommandJournal.Capacity && journal.TryReplay(1,out var stale)
            && !stale.success && stale.failure==RealtimeCommandFailure.StaleCommandId,"T83 retired command cannot be paid again after bounded eviction");
        var loadedJournal=new RealtimeCommandJournal();loadedJournal.Restore(journal.Capture());
        Check(loadedJournal.TryReplay(4099,out var repeated) && !repeated.success,"T86 duplicate rejection persists across load");
        Debug.Log("[RealtimeV06Clock] COMPLETE checks="+checks);
    }
}
#endif
