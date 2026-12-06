using System;

public sealed partial class SimultaneousRuntime
{
    readonly RealtimeCommandJournal commandJournal=new RealtimeCommandJournal();
    long committingCommandId;
    public bool TryCommitCommand(RealtimeCommandIntent intent,Func<bool> formalCommit,out string reason)
    {
        reason=null;
        if(!RealtimeV06 || intent==null || intent.commandId<=0 || formalCommit==null || IsCommitting)
        {reason="命令を受け付けられません";return false;}
        if(commandJournal.TryReplay(intent.commandId,out var prior)) {reason=prior.reason;return prior.success;}
        var actor=SpecialSkillRuntime.FindActor(intent.actorLifeId);
        bool eligible=string.IsNullOrEmpty(intent.actorLifeId) || actor!=null && actor.IsAlive && actor.team==intent.owner;
        bool success=false;
        RealtimeCommandFailure failure=RealtimeCommandFailure.ActorUnavailable;
        if(!eligible) reason="この駒は行動できません";
        else if(!CanAct(actor,out reason)) failure=Paused?RealtimeCommandFailure.Paused:
            realtimeClock.Backlog>0?RealtimeCommandFailure.UnsettledTime:RealtimeCommandFailure.ActorUnavailable;
        else
        {
            intent.acceptedAtMilliseconds=realtimeClock.Now;
            intent.issuedAtMilliseconds=Math.Max(realtimeClock.Now,intent.issuedAtMilliseconds);
            depth++;committingActor=actor;committingCommandId=intent.commandId;
            try {success=formalCommit();failure=success?RealtimeCommandFailure.None:RealtimeCommandFailure.FormalRuleRejected;}
            finally {depth--;committingActor=null;committingCommandId=0;}
            if(success) RecordAction(actor);
        }
        nextCommandId=Math.Max(nextCommandId,intent.commandId);
        commandJournal.Record(new RealtimeCommandReceipt {commandId=intent.commandId,settledAtMilliseconds=realtimeClock.Now,
            success=success,failure=failure,reason=reason});
        return success;
    }
}
