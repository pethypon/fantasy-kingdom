using System;
using System.Collections;
using System.Collections.Generic;

public static partial class AIActionEvaluator
{
    /// <summary>Cooperative version of the existing scorer. Checkpoints change scheduling, not candidate semantics.</summary>
    public static IEnumerator EvaluateAllSteps(List<AIAction> actions,AIPersonality personality,AIBoardState board,
        AILearning learning,TurnStrategy strategy=TurnStrategy.Balanced)
    {
        if(actions==null) yield break;
        actions.Clear();
        var generation=AIActionGenerator.GenerateAllCandidatesSteps(board,actions);
        try
        {
            while(true)
            {
                bool more;
                using(AIPerformanceCounters.Measure(AIPerformanceStage.CandidateGeneration)) more=generation.MoveNext();
                if(!more) break;
                yield return null;
            }
        }
        finally {(generation as IDisposable)?.Dispose();}
        using(AIPerformanceCounters.Measure(AIPerformanceStage.ActionEvaluation))
        {
            AIDecisionObserver.Emit(board,actions,null,"generated");
            RemoveIneffectiveProtectedAttacks(actions,board);
            if(board.Operations!=null)
                try {board.Operations.UpdateTacticalCoordination(actions,board);}
                catch(Exception error)
                {
                    board.Operations=null;
                    if(DevelopmentLog.IsEnabled(AILogLevel.Verbose))
                        DevelopmentLog.Log("[AI作戦] 連携案を通常判断へ戻しました: "+error.GetType().Name);
                }
            board.Governor?.Filter(actions,board);
            AIDecisionObserver.Emit(board,actions,null,"governor");
        }
        yield return null;
        for(int first=0;first<actions.Count;first+=16)
        {
            using(AIPerformanceCounters.Measure(AIPerformanceStage.ActionEvaluation))
                for(int i=first;i<Math.Min(first+16,actions.Count);i++) actions[i].Score=CalcScore(actions[i],personality,board,learning);
            yield return null;
        }
        using(AIPerformanceCounters.Measure(AIPerformanceStage.ActionEvaluation))
        {
            AIDecisionObserver.Emit(board,actions,null,"score:mixed_base");
            AIStrategyBonus.Apply(actions,strategy,board);
            AIDecisionObserver.Emit(board,actions,null,"score:OperationalProgress_strategy");
        }
        yield return null;
        using(AIPerformanceCounters.Measure(AIPerformanceStage.ActionEvaluation))
        {AIActionModifiers.ApplyCounterDangerPenalty(actions,board,personality); AIDecisionObserver.Emit(board,actions,null,"score:Safety_counter");}
        yield return null;
        using(AIPerformanceCounters.Measure(AIPerformanceStage.ActionEvaluation))
        {AIActionModifiers.ApplyRetreatRegroupBonus(actions,personality,board); AIDecisionObserver.Emit(board,actions,null,"score:Safety_regroup");}
        yield return null;
        using(AIPerformanceCounters.Measure(AIPerformanceStage.ActionEvaluation))
        {AIActionModifiers.ApplyBossFrontlineConditions(actions,personality,board); AIDecisionObserver.Emit(board,actions,null,"score:Safety_commander");}
        yield return null;
        using(AIPerformanceCounters.Measure(AIPerformanceStage.ActionEvaluation))
        {AIActionModifiers.ApplyGradualArmyExpansion(actions,board); AIDecisionObserver.Emit(board,actions,null,"score:EconomyFuture_expansion");}
        yield return null;
        using(AIPerformanceCounters.Measure(AIPerformanceStage.ActionEvaluation))
        {AIActionModifiers.ApplyTerrainAwareness(actions,board); AIDecisionObserver.Emit(board,actions,null,"score:OperationalProgress_terrain");}
        yield return null;
        using(AIPerformanceCounters.Measure(AIPerformanceStage.ActionEvaluation))
        {
            AIActionModifiers.ApplyDungeonAwareness(actions,board); AIDecisionObserver.Emit(board,actions,null,"score:OperationalProgress_dungeon");
            actions.Sort(AIAction.ComparePriorityThenScore);
        }
    }
}
