#if UNITY_EDITOR
using System;
using System.Reflection;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Explicit synthetic round boundaries; these are correctness tests, not normal-match balance data.</summary>
public static class SimultaneousBoundaryTests
{
    static void Check(bool ok,string label)
    { if(!ok) throw new InvalidOperationException("[SimBoundary] FAIL "+label); Debug.Log("[SimBoundary] PASS "+label); }
    public static void Run(TurnGenerator turn)
    {
        var runtime=turn.Simultaneous;
        var round=typeof(SimultaneousRuntime).GetMethod("AdvanceRound",BindingFlags.Instance|BindingFlags.NonPublic);
        while(turn.Context.Turn<5 && !turn.IsGameOver) round.Invoke(runtime,null);
        var rewards=turn.Systems.FactionState.Rewards;
        Check(turn.Context.Turn==5 && runtime.RewardPaused && runtime.Paused,"round five enters modal reward pause");
        Check(rewards.enemy.lastOfferRound==5 && rewards.enemy.pending.Length==0 && rewards.player.pending.Length==3,"both factions prepare once; enemy claims before player resumes");
        double time=runtime.Elapsed; long actions=runtime.SuccessfulActions;
        runtime.Tick(5,()=>throw new Exception("must not accept input during rewards"));
        Check(runtime.Elapsed==time && runtime.SuccessfulActions==actions,"rewards freeze clock and action commits");
        GameMenuUI.Instance.Open();GameMenuUI.Instance.Close();
        Check(runtime.Paused && runtime.RewardPaused,"closing menu does not clear independent reward pause");
        var buttons=UIBuilder.ScreenCanvas.transform.Find("CampaignRewards").GetComponentsInChildren<Button>();
        Check(buttons.Length==3,"three existing reward buttons remain clickable");
        buttons[0].onClick.Invoke();int souls=rewards.player.souls;
        buttons[0].onClick.Invoke();
        Check(!runtime.Paused && rewards.player.pending.Length==0 && rewards.player.souls==souls,"claim resumes play once; duplicate button invocation cannot grant twice");
        Status king=null;
        foreach(var actor in turn.Systems.UnitSetting.PlayerUnit.GetComponentsInChildren<Status>()) if(actor.IsPrimaryCommander && actor.IsAlive) king=actor;
        Check(king!=null,"live decisive commander exists");
        turn.MarkDeveloperMatch();
        SpecialSkillRuntime.ApplyHpChange(null,king,king.HP,HpChangeKind.ForcedDeath);
        Check(turn.IsGameOver,"actual decisive commander death enters terminal state");
        var terminal=turn.CurrentState;time=runtime.Elapsed;
        runtime.Tick(10,()=>throw new Exception("must not execute after game over"));
        Check(!runtime.TryCommit(null,()=>throw new Exception("must reject terminal transaction"),out _) && runtime.Elapsed==time,"terminal match rejects new commands and clock updates");
        turn.ChangeState(new PlayerMove(turn));
        Check(turn.CurrentState==terminal,"later player-state transition cannot replace victory/defeat screen");
    }
}
#endif
