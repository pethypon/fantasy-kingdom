using System;
using System.Collections.Generic;
using UnityEngine;

public sealed partial class SimultaneousRuntime
{
    readonly RealtimeClock realtimeClock = new RealtimeClock();
    readonly RealtimeDeadlineQueue deadlines = new RealtimeDeadlineQueue();
    readonly List<RealtimeDeadline> sameDeadline = new List<RealtimeDeadline>();
    RealtimeEventPhase settlingPhase = RealtimeEventPhase.Commands;
    double nextRewardAt = 150;
    double nextClockPruneAt;
    readonly HashSet<string> liveClockOwners=new HashSet<string>();
    List<RealtimeAbilityDefinitionTiming> abilityTimings;
    public long PendingTimeMilliseconds => realtimeClock.Backlog;
    public int ScheduledEventCount => deadlines.Count;
    public double ChoiceRewardRemaining => Math.Max(0,nextRewardAt-Elapsed);
    void StartRealtime()
    {
        if(restored?.clock!=null) realtimeClock.Restore(restored.clock);
        else realtimeClock.Restore(new RealtimeClock.Snapshot {nowMilliseconds=RealtimeClock.Milliseconds(Elapsed)});
        Elapsed=realtimeClock.Now/1000d;
        nextClockPruneAt=Elapsed+30;
        nextRewardAt=restored?.nextRewardAt>Elapsed?restored.nextRewardAt:(Math.Floor(Elapsed/150)+1)*150;
        InitializeUnitTimings(restored);
        if(restored!=null)
        {
            nextCommandId=restored.commandHighWater;
            if(restored.commandJournal!=null) commandJournal.Restore(restored.commandJournal);
            if(restored.deadlines!=null) deadlines.Restore(restored.deadlines);
            RestoreReservations(restored);
        }
        else
        {
            // This is the only initial AP grant. Existing population penalties/caps remain authoritative.
            turn.Context.Turn=1;
            turn.Systems.FactionState.UpdateCitizenAPBonus(Team.Player);
            turn.Systems.FactionState.UpdateCitizenAPBonus(Team.Enemy);
            turn.Systems.FactionState.SetAP(Team.Player,30);
            turn.Systems.FactionState.SetAP(Team.Enemy,30);
        }
        turn.Systems.BuildSystem?.RestoreRealtimeConstruction(restored?.hasConstruction==true?restored.construction:null);
        turn.Systems.SubCrystalSystem?.RestoreRealtimeReturns(restored?.hasSubCrystalReturns==true?restored.subCrystalReturns:null);
        if(turn.Systems.EconomySystem!=null) turn.Systems.EconomySystem.RealtimeCompletionQuery=RealtimeConstructionRules.IsComplete;
        turn.Systems.EconomySystem?.SynchronizeRealtime(Elapsed);
        if(restored?.hasEconomy==true) turn.Systems.EconomySystem?.RestoreRealtime(restored.economy);
        turn.Context.ResumeSavedPlayerTurn=false;
        initialized=true;
        Recovery.Accrue(turn.Systems,Settings,0);
        var actors=CombatRegistry.Enumerate();
        while(actors.MoveNext()) if(actors.Current!=null && actors.Current.Fatigue>0)
            resources.NotifyFatigueAdded(actors.Current,actors.Current.Fatigue,Elapsed,Settings);
        abilityTimings=restored?.hasAbilityDefinitions==true?restored.abilityDefinitions:SpecialSkillRuntime.CaptureRealtimeDefinitions(turn.Systems);
        if(!SpecialSkillRuntime.RestoreRealtimeDefinitions(abilityTimings)) throw new InvalidOperationException("能力の時間設定を復元できません。");
        SpecialSkillRuntime.InitializeRealtime(turn.Systems);
        turn.Systems.DungeonSystem?.InitializeRealtime(Elapsed);
        if(turn.Systems.FactionState.Rewards!=null) turn.Systems.FactionState.Rewards.realtime=true;
        turn.Systems.MoveGenerator?.UnitPointCore();
        turn.Systems.MoveUndoSystem?.Clear();
        turn.Systems.TimerSystem?.StopTurn();
        turn.ChangeState(new PlayerMove(turn));
    }
    void Schedule(RealtimeEventKind kind,RealtimeEventPhase phase,Team owner,string actor,string target,long command,int generation,double at)
        => deadlines.Enqueue(new RealtimeDeadline {kind=kind,phase=phase,owner=owner,actorLifeId=actor,targetLifeId=target,
            commandId=command,generation=generation,dueMilliseconds=RealtimeClock.Milliseconds(at)},realtimeClock.Now,settlingPhase);
    void TickRealtime(double delta,Action playerInput)
    {
        if(turn.IsGameOver) { CancelRealtimeCommands(); StopAI(); return; }
        if(Paused) return;
        if(!Finite(delta) || delta<0) return;
        long began=System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            realtimeClock.Add(delta);
            int slices=0;
            while((realtimeClock.Backlog>0 || deadlines.NextDue<=realtimeClock.Now) && slices++<128 && !Paused)
            {
                long next=Math.Min(realtimeClock.Backlog,100);
                next=Math.Min(next,Math.Max(0,deadlines.NextDue-realtimeClock.Now));
                next=Math.Min(next,RealtimeClock.Milliseconds(resources.NextDeadline(Settings)));
                next=Math.Min(next,RealtimeClock.Milliseconds(Recovery.NextDeadline(Settings)));
                next=Math.Min(next,MillisecondsUntil(turn.Systems.EconomySystem?.NextRealtimeDeadline??double.PositiveInfinity));
                next=Math.Min(next,MillisecondsUntil(turn.Systems.BuildSystem?.NextRealtimeConstructionDeadline??double.PositiveInfinity));
                next=Math.Min(next,MillisecondsUntil(turn.Systems.SubCrystalSystem?.NextRealtimeReturnDeadline??double.PositiveInfinity));
                next=Math.Min(next,MillisecondsUntil(SpecialSkillRuntime.NextRealtimeDeadline(turn.Systems,Elapsed)));
                next=Math.Min(next,MillisecondsUntil(turn.Systems.DungeonSystem?.NextRealtimeDeadline(Elapsed)??double.PositiveInfinity));
                next=Math.Min(next,MillisecondsUntil(nextRewardAt));
                next=Math.Min(next,MillisecondsUntil(nextClockPruneAt));
                realtimeClock.Advance(next); Elapsed=realtimeClock.Now/1000d;
                double step=next/1000d;
                settlingPhase=RealtimeEventPhase.Accrual;
                long resourceRevision=resources.Revision, recoveryRevision=Recovery.Revision, combatRevision=Recovery.CombatRevision;
                resources.Tick(turn.Systems,Settings,step);
                Recovery.Accrue(turn.Systems,Settings,step);
                turn.Systems.DungeonSystem?.SettleRealtime(Elapsed);
                turn.Systems.EconomySystem?.AdvanceRealtime(Elapsed);
                SpecialSkillRuntime.AdvanceRealtime(turn.Systems,Elapsed);
                turn.Systems.FactionState.Rewards?.ExpireRealtime(Elapsed);
                if(turn.IsGameOver) { CancelRealtimeCommands(); break; }
                ReconcileReservations(); ReconcileSkills();
                settlingPhase=RealtimeEventPhase.Resolution;
                DispatchDueEvents();
                SpecialSkillRuntime.ResolveRealtimeDelayed(turn.Systems,Elapsed);
                if(turn.IsGameOver) { CancelRealtimeCommands(); break; }
                settlingPhase=RealtimeEventPhase.Completion;
                turn.Systems.BuildSystem?.AdvanceRealtimeConstruction(Elapsed);
                if(turn.Systems.SubCrystalSystem?.AdvanceRealtimeReturns(Elapsed)==true) MarkBoardChanged();
                Recovery.SettleRecovery(Settings,windingUpQuery);
                SpecialSkillRuntime.CompleteRealtimeRecovery(turn.Systems,Elapsed);
                turn.Systems.DungeonSystem?.RefreshRealtimeControl(Elapsed);
                if(Elapsed+1e-8>=nextClockPruneAt) {PruneExpiredActorClocks();nextClockPruneAt=Elapsed+30;}
                settlingPhase=RealtimeEventPhase.Rewards;
                Recovery.SettleSouls(turn.Systems,Settings);
                turn.Systems.DungeonSystem?.DistributeRealtimeRewards(Elapsed);
                // Choice rewards are sequenced independently of every economy/effect clock.
                if(Elapsed+1e-8>=nextRewardAt) { nextRewardAt+=150; PrepareRealtimeRewards(); }
                if(resources.Revision!=resourceRevision || Recovery.Revision!=recoveryRevision) BoardRevision++;
                if(Recovery.CombatRevision!=combatRevision) ActionRevision++;
                settlingPhase=RealtimeEventPhase.Commands;
                // A zero-duration deadline must either be settled or advanced by its owner.
                if(next==0 && deadlines.NextDue>realtimeClock.Now && realtimeClock.Backlog==0) break;
            }
            if(Paused || turn.IsGameOver || realtimeClock.Backlog>0 || deadlines.NextDue<=realtimeClock.Now) return;
            PrepareAndCommitRealtimeInput(playerInput);
        }
        finally
        {
            LastTickMilliseconds=(System.Diagnostics.Stopwatch.GetTimestamp()-began)*1000d/System.Diagnostics.Stopwatch.Frequency;
            MaximumTickMilliseconds=Math.Max(MaximumTickMilliseconds,LastTickMilliseconds);
        }
    }
    long MillisecondsUntil(double absolute)
        => double.IsPositiveInfinity(absolute)?long.MaxValue:RealtimeClock.Milliseconds(Math.Max(0,absolute-Elapsed));
    void PruneExpiredActorClocks()
    {
        liveClockOwners.Clear();var actors=CombatRegistry.Enumerate();
        while(actors.MoveNext())if(actors.Current!=null && actors.Current.IsAlive)liveClockOwners.Add(actors.Current.ReflectionLifeId);
        PruneClockMap(ready,true);PruneClockMap(attackReady,true);PruneClockMap(summonAttackReady,true);
        PruneClockMap(moveReady,true);PruneClockMap(preparationReady,true);
        PruneClockMap(lastVoluntaryMove,false);PruneClockMap(lastDisplacement,false);
        liveClockOwners.Clear();
    }
    void PruneClockMap(Dictionary<string,double> map,bool removeExpired)
    {
        expired.Clear();foreach(var item in map)if(!liveClockOwners.Contains(item.Key) || removeExpired && item.Value<=Elapsed)expired.Add(item.Key);
        foreach(var id in expired)map.Remove(id);
    }
    void PrepareAndCommitRealtimeInput(Action playerInput)
    {
        var enemy=turn.Systems.AICommander;
        enemy?.PrepareSimultaneous(Elapsed);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        var player=turn.DeveloperPlayerAIEnabled?turn.PlayerAI?.EnsureCommander():null;
        player?.PrepareSimultaneous(Elapsed);
#endif
        if(priority==0)
        {
            if(!turn.DeveloperPlayerAIEnabled) playerInput?.Invoke();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            else player?.CommitSimultaneous(Elapsed);
#endif
            if(!Paused && !turn.IsGameOver) enemy?.CommitSimultaneous(Elapsed);
        }
        else
        {
            enemy?.CommitSimultaneous(Elapsed);
            if(!Paused && !turn.IsGameOver)
            {
                if(!turn.DeveloperPlayerAIEnabled) playerInput?.Invoke();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                else player?.CommitSimultaneous(Elapsed);
#endif
            }
        }
    }
    void DispatchDueEvents()
    {
        int count=0;
        while(deadlines.NextDue<=realtimeClock.Now && count<4096 && !turn.IsGameOver)
        {
            var first=deadlines.Peek;
            sameDeadline.Clear();
            while(deadlines.Peek!=null && deadlines.Peek.dueMilliseconds==first.dueMilliseconds && deadlines.Peek.phase==first.phase)
                sameDeadline.Add(deadlines.Dequeue());
            // Rotate only a genuine cross-faction tie. Uncontested events cannot bias the next contested one.
            bool player=false,enemy=false;
            foreach(var item in sameDeadline) { player|=item.owner==Team.Player; enemy|=item.owner==Team.Enemy; }
            if(player && enemy)
            {
                Team preferred=priority==0?Team.Player:Team.Enemy;
                sameDeadline.Sort((a,b)=> {int order=(a.owner==preferred?0:1).CompareTo(b.owner==preferred?0:1);return order!=0?order:a.commandId.CompareTo(b.commandId);});
                priority=1-priority;
            }
            foreach(var item in sameDeadline)
            {
                count++;
                if(turn.IsGameOver) break;
                if(item.kind==RealtimeEventKind.NormalAttack) ResolveScheduledAttack(item);
                else if(item.kind==RealtimeEventKind.MainCrystalCounter)ResolveCrystalCounter(item);
                else if(item.kind==RealtimeEventKind.Skill)
                {
                    for(int i=0;i<skills.Count;i++) if(skills[i].commandId==item.commandId && skills[i].generation==item.generation)
                    { ResolveSkill(skills[i]); break; }
                }
            }
        }
    }
    void CancelRealtimeCommands()
    {
        CancelAllAttacks("終局");
        while(skills.Count>0) CancelSkillAt(skills.Count-1);
        deadlines.Clear();
    }
    void PrepareRealtimeRewards()
    {
        var rewards=turn.Systems.FactionState?.Rewards;
        if(rewards==null || turn.IsGameOver) return;
        int sequence=(int)Math.Round((nextRewardAt-150)/150);
        var map=turn.Systems.MapCreate;
        int seed=unchecked(map.SeedX.GetHashCode()*397^map.SeedZ.GetHashCode());
        bool player=rewards.PrepareRealtime(Team.Player,sequence,Elapsed,seed);
        if(rewards.PrepareRealtime(Team.Enemy,sequence,Elapsed,seed))
            rewards.ClaimRealtime(turn.Systems.FactionState,Team.Enemy,sequence,Elapsed,rewards.Choose(turn.Systems,Team.Enemy));
        if(!player) return;
        if(turn.DeveloperPlayerAIEnabled)
        { rewards.ClaimRealtime(turn.Systems.FactionState,Team.Player,sequence,Elapsed,rewards.Choose(turn.Systems,Team.Player));return; }
        rewardPaused=true;
        rewardPanel=CampaignRewardPanel.Show(rewards,sequence,index=>
        {
            if(!rewardPaused || !rewards.ClaimRealtime(turn.Systems.FactionState,Team.Player,sequence,Elapsed,index)) return;
            rewardPaused=false;
            if(rewardPanel!=null) { rewardPanel.SetActive(false);UnityEngine.Object.Destroy(rewardPanel); }
            turn.Context.ConsumeUICommand();
        });
    }
    void CaptureRealtime(Snapshot snapshot,HashSet<string> alive)
    {
        snapshot.clock=realtimeClock.Capture(); snapshot.deadlines=deadlines.Capture();
        snapshot.commandHighWater=nextCommandId; snapshot.nextRewardAt=nextRewardAt;
        snapshot.commandJournal=commandJournal.Capture();
        snapshot.economy=turn.Systems.EconomySystem?.CaptureRealtime();
        snapshot.construction=turn.Systems.BuildSystem?.CaptureRealtimeConstruction();
        snapshot.subCrystalReturns=turn.Systems.SubCrystalSystem?.CaptureRealtimeReturns();
        snapshot.abilityDefinitions=abilityTimings;
        CaptureUnitTimings(snapshot,alive); CaptureReservations(snapshot);
        snapshot.hasEconomy=snapshot.economy!=null;snapshot.hasConstruction=snapshot.construction!=null;
        snapshot.hasSubCrystalReturns=snapshot.subCrystalReturns!=null;snapshot.hasUnitTimings=snapshot.unitTimings!=null;
        snapshot.hasAbilityDefinitions=snapshot.abilityDefinitions!=null;
    }
    static bool ValidRealtime(Snapshot value)
    {
        if(value.clock==null || !value.clock.Valid || value.deadlines==null || !value.deadlines.Valid
            || value.commandHighWater<0 || value.commandJournal!=null && (!value.commandJournal.Valid || value.commandJournal.highWater>value.commandHighWater)
            || value.actorTimings==null || value.actorTimings.Count>65536
            || value.pendingAttacks==null || value.pendingAttacks.Count>4096 || value.pendingSkills==null || value.pendingSkills.Count>4096
            || !Finite(value.nextRewardAt) || value.nextRewardAt<value.elapsed || value.hasEconomy && (value.economy==null || !value.economy.Valid)
            || value.hasConstruction && (value.construction==null || !value.construction.Valid)
            || value.hasSubCrystalReturns && (value.subCrystalReturns==null || !value.subCrystalReturns.Valid)) return false;
        var actors=new HashSet<string>();
        foreach(var item in value.actorTimings)
            if(item==null || string.IsNullOrEmpty(item.actor) || item.actor.Length>128 || !actors.Add(item.actor)
                || !Finite(item.moveRemaining) || item.moveRemaining<0 || item.moveRemaining>86400
                || !Finite(item.preparationRemaining) || item.preparationRemaining<0 || item.preparationRemaining>86400
                || !Finite(item.lastVoluntaryMove) || item.lastVoluntaryMove>value.elapsed
                || !Finite(item.lastDisplacement) || item.lastDisplacement>value.elapsed) return false;
        var commands=new HashSet<long>(); actors.Clear();
        foreach(var item in value.pendingAttacks) if(!ValidAttackReservation(item,value,commands,actors)) return false;
        foreach(var item in value.pendingSkills)
            if(item==null || item.commandId<=0 || item.commandId>value.commandHighWater || !commands.Add(item.commandId)
                || string.IsNullOrEmpty(item.actorLifeId) || !actors.Add(item.actorLifeId) || item.cost<0 || item.cost>APSystem.MaximumSkillAP
                || !Finite(item.resolveAt) || item.resolveAt<value.elapsed || !Finite(item.acceptedAt) || item.acceptedAt>value.elapsed
                || item.sacrifices==null || item.sacrifices.Count>128) return false;
        return true;
    }
}
