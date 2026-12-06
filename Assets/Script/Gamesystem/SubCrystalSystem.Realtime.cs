using System;
using System.Collections.Generic;

public partial class SubCrystalSystem
{
    [Serializable] public sealed class RealtimeReturn
    {public Team owner;public double dueAt;public string reservationId;}
    [Serializable] public sealed class RealtimeReturnSnapshot
    {
        public List<RealtimeReturn> pending=new List<RealtimeReturn>();
        public bool Valid
        {
            get
            {
                if(pending==null || pending.Count>4096)return false;
                foreach(var entry in pending)if(entry==null || entry.owner!=Team.Player && entry.owner!=Team.Enemy
                    || double.IsNaN(entry.dueAt) || double.IsInfinity(entry.dueAt) || entry.dueAt<0)return false;
                return true;
            }
        }
    }
    readonly List<RealtimeReturn> realtimeReturns=new List<RealtimeReturn>();
    bool realtimeReturnsInitialized;
    void InitializeRealtimeReturns()
    {
        if(realtimeReturnsInitialized || factionState==null)return;
        realtimeReturnsInitialized=true;double now=turnGenerator?.Simultaneous?.Elapsed??0;
        foreach(int turns in factionState.PlayerPendingReturns)realtimeReturns.Add(new RealtimeReturn{owner=Team.Player,dueAt=now+Math.Max(0,turns)*30d});
        foreach(int turns in factionState.EnemyPendingReturns)realtimeReturns.Add(new RealtimeReturn{owner=Team.Enemy,dueAt=now+Math.Max(0,turns)*30d});
        factionState.PlayerPendingReturns.Clear();factionState.EnemyPendingReturns.Clear();
    }
    public void ScheduleRealtimeReturn(Team owner,string reservationId=null)
    {
        if(turnGenerator?.Simultaneous?.RealtimeV06!=true || owner!=Team.Player && owner!=Team.Enemy)return;
        InitializeRealtimeReturns();
        if(!string.IsNullOrEmpty(reservationId))foreach(var entry in realtimeReturns)if(entry.reservationId==reservationId)return;
        realtimeReturns.Add(new RealtimeReturn{owner=owner,reservationId=reservationId,dueAt=turnGenerator.Simultaneous.Elapsed+150});
    }
    public double NextRealtimeReturnDeadline
    {
        get
        {
            if(turnGenerator?.Simultaneous?.RealtimeV06!=true)return double.PositiveInfinity;
            InitializeRealtimeReturns();double next=double.PositiveInfinity;
            foreach(var entry in realtimeReturns)next=Math.Min(next,entry.dueAt);return next;
        }
    }
    public bool AdvanceRealtimeReturns(double now)
    {
        if(turnGenerator?.Simultaneous?.RealtimeV06!=true)return false;
        InitializeRealtimeReturns();bool changed=false;
        for(int i=realtimeReturns.Count-1;i>=0;i--)if(now+1e-7>=realtimeReturns[i].dueAt)
        {factionState.ModifySubCrystals(realtimeReturns[i].owner,1);realtimeReturns.RemoveAt(i);changed=true;}
        return changed;
    }
    public RealtimeReturnSnapshot CaptureRealtimeReturns()
    {
        InitializeRealtimeReturns();var snapshot=new RealtimeReturnSnapshot();
        foreach(var entry in realtimeReturns)snapshot.pending.Add(new RealtimeReturn{owner=entry.owner,dueAt=entry.dueAt,reservationId=entry.reservationId});
        return snapshot;
    }
    public void RestoreRealtimeReturns(RealtimeReturnSnapshot saved)
    {
        realtimeReturns.Clear();realtimeReturnsInitialized=saved!=null;
        if(saved==null){InitializeRealtimeReturns();return;}
        if(!saved.Valid)throw new ArgumentException("副晶返却の保存データが無効です");
        foreach(var entry in saved.pending)realtimeReturns.Add(new RealtimeReturn{owner=entry.owner,dueAt=entry.dueAt,reservationId=entry.reservationId});
    }
}
