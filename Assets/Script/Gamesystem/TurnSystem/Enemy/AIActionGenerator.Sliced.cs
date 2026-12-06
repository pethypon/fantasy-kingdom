using System.Collections;
using System.Collections.Generic;

public static partial class AIActionGenerator
{
    /// <summary>Same candidate order as GenerateAllCandidates; shared scratch buffers never survive a checkpoint.</summary>
    public static IEnumerator GenerateAllCandidatesSteps(AIBoardState board,List<AIAction> actions)
    {
        foreach(var unit in board.AliveEnemyUnits)
        {
            if(unit==null || !unit.gameObject.activeInHierarchy || unit.type!=Type.Unit || StatusEffectSystem.IsStunned(unit)) continue;
            GenerateMoveCandidates(unit,board,actions);
            GenerateAttackCandidates(unit,board,actions);
            GenerateSkillCandidates(unit,board,actions);
            GenerateRetreatCandidates(unit,board,actions);
            GenerateSupportCandidates(unit,board,actions);
            GenerateSurroundCandidates(unit,board,actions);
            GenerateDefenseReposCandidates(unit,board,actions);
            GenerateWaitCandidate(unit,board,actions);
            yield return null;
        }
        GenerateBuildCandidates(board,actions); yield return null;
        GenerateUpgradeCandidates(board,actions); yield return null;
        GenerateSummonCandidates(board,actions); yield return null;
        GenerateAuthoredSummonCandidates(board,actions); yield return null;
        GenerateSubCrystalCandidates(board,actions);
    }
}
