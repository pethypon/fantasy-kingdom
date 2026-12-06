using UnityEngine;

public enum SimultaneousSummonPolicy { [InspectorName("15秒の共通待機")] Cooldown, [InspectorName("召喚AP2倍・回数無制限")] DoubleAPUnlimited }

/// <summary>Captured per match; changing this asset only changes subsequently started games.</summary>
[CreateAssetMenu(menuName = "Fantasy Kingdom/ゲーム設定/同時行動制")]
public sealed class SimultaneousSettings : ScriptableObject
{
    public const string ResourcePath = "GameContent/SimultaneousSettings";
    [InspectorName("戦闘プロファイル版（2/3=移行前、6=移行試作）")] public int combatVersion = 2;
    [InspectorName("通常攻撃の基本AP"), Range(1,60)] public int normalAttackBaseAP = 3;
    [InspectorName("通常攻撃の開始間隔（秒）"), Min(.4f)] public float normalAttackCycleSeconds = 1.2f;
    [InspectorName("通常攻撃の予備動作（秒）"), Min(0)] public float normalAttackWindupSeconds = .6f;
    [InspectorName("駒ごとに疲労回復を計時")] public bool individualFatigue;
    [InspectorName("非戦闘時の回復")] public bool nonCombatRecovery;
    [InspectorName("HP回復までの非戦闘時間")] public float hpQuietSeconds = 20;
    [InspectorName("HP回復周期")] public float hpHealIntervalSeconds = 10;
    [InspectorName("HP回復割合")] public float hpHealPercent = .1f;
    [InspectorName("バリア回復までの非戦闘時間")] public float barrierQuietSeconds = 15;
    [InspectorName("バリア回復周期")] public float barrierHealIntervalSeconds = 10;
    [InspectorName("バリア回復割合")] public float barrierHealPercent = .2f;
    [InspectorName("受動魂の供給")] public bool passiveSouls;
    [InspectorName("受動魂の間隔")] public float passiveSoulIntervalSeconds = 90;
    [InspectorName("受動魂の量")] public int passiveSoulAmount = 1;
    [InspectorName("退路に残すAPの目安")] public int retreatReserveAP = 6;
    [InspectorName("複数選択・グループ")] public bool groupsEnabled;
    [InspectorName("部隊呼出にAltキーを使う（攻撃1・スキル2を維持）")] public bool groupRecallWithAlt = true;
    [InspectorName("グループ移動（比較試験）")] public bool groupMovement;
    [InspectorName("5秒生産（比較試験・30秒ラウンド専用）")] public bool fractionalProduction;
    [InspectorName("同時行動制を既定にする")] public bool enabled = true;
    [InspectorName("共通ラウンド（秒）"), Min(1)] public float roundSeconds = 30;
    [InspectorName("AI陣営の行動間隔（秒）"), Min(.05f)] public float aiActionIntervalSeconds = .75f;
    [InspectorName("AIの最短反応時間（秒）"), Min(.05f)] public float aiReactionDelaySeconds = .75f;
    [InspectorName("同じ駒の行動間隔（秒）"), Min(.05f)] public float unitActionIntervalSeconds = .4f;
    [InspectorName("局所判断間隔（秒）"), Min(.05f)] public float aiDecisionTickSeconds = .5f;
    [InspectorName("部隊方針更新間隔（秒）"), Min(.05f)] public float aiTacticalTickSeconds = 2;
    [InspectorName("戦略更新間隔（秒）"), Min(.05f)] public float aiStrategicTickSeconds = 5;
    [InspectorName("経済方針更新間隔（秒）"), Min(.05f)] public float aiEconomyTickSeconds = 10;
    [InspectorName("AIのフレーム予算目標（ms）"), Range(.1f,10)] public float aiFrameBudgetMs = 2;
    [InspectorName("毎秒回復するAP"), Range(0,60)] public int apPerSecond = 2;
    [InspectorName("疲労の最大段階"), Range(1,10)] public int fatigueMaximum = 3;
    [InspectorName("疲労1段階の回復間隔（秒）"), Min(.1f)] public float fatigueRecoverySeconds = 5;
    [InspectorName("召喚方式")] public SimultaneousSummonPolicy summonPolicy = SimultaneousSummonPolicy.Cooldown;
    [InspectorName("陣営共有の召喚待機時間（秒）"), Min(.1f)] public float summonCooldownSeconds = 15;
    [InspectorName("召喚直後の攻撃待機時間（秒）"), Min(.1f)] public float summonAttackLockSeconds = 15;
    static SimultaneousSettings cached, fallback;
    public static SimultaneousSettings Active
    {
        get
        {
            if (cached == null) cached = Resources.Load<SimultaneousSettings>(ResourcePath);
            if (cached != null) return cached;
            if (fallback == null) { fallback = CreateInstance<SimultaneousSettings>(); fallback.hideFlags = HideFlags.HideAndDontSave; }
            return fallback;
        }
    }
    public SimultaneousSettings Copy()
    {
        var result = CreateInstance<SimultaneousSettings>();
        JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(this),result);
        result.hideFlags = HideFlags.HideAndDontSave;
        result.Sanitize();
        return result;
    }
    public void Sanitize()
    {
        combatVersion = combatVersion >= 6 ? 6 : combatVersion >= 3 ? 3 : 2;
        normalAttackBaseAP = Mathf.Clamp(normalAttackBaseAP,1,60);
        normalAttackCycleSeconds = Safe(normalAttackCycleSeconds,1.2f,.4f,60);
        normalAttackWindupSeconds = Safe(normalAttackWindupSeconds,.6f,0,normalAttackCycleSeconds);
        hpQuietSeconds=Safe(hpQuietSeconds,20,.1f,3600); hpHealIntervalSeconds=Safe(hpHealIntervalSeconds,10,.1f,3600);
        hpHealPercent=Safe(hpHealPercent,.1f,0,1);
        barrierQuietSeconds=Safe(barrierQuietSeconds,15,.1f,3600); barrierHealIntervalSeconds=Safe(barrierHealIntervalSeconds,10,.1f,3600);
        barrierHealPercent=Safe(barrierHealPercent,.2f,0,1);
        passiveSoulIntervalSeconds=Safe(passiveSoulIntervalSeconds,90,1,3600); passiveSoulAmount=Mathf.Clamp(passiveSoulAmount,0,1000);
        retreatReserveAP=Mathf.Clamp(retreatReserveAP,0,60);
        roundSeconds = Safe(roundSeconds,30,1,3600);
        aiActionIntervalSeconds = Safe(aiActionIntervalSeconds,.75f,.05f,60);
        aiReactionDelaySeconds = Safe(aiReactionDelaySeconds,.75f,.05f,60);
        unitActionIntervalSeconds = Safe(unitActionIntervalSeconds,.4f,.05f,60);
        aiDecisionTickSeconds = Safe(aiDecisionTickSeconds,.5f,.05f,60);
        aiTacticalTickSeconds = Safe(aiTacticalTickSeconds,2,.05f,120);
        aiStrategicTickSeconds = Safe(aiStrategicTickSeconds,5,.05f,120);
        aiEconomyTickSeconds = Safe(aiEconomyTickSeconds,10,.05f,300);
        aiFrameBudgetMs = Safe(aiFrameBudgetMs,2,.1f,10);
        apPerSecond = Mathf.Clamp(apPerSecond,0,60); fatigueMaximum = Mathf.Clamp(fatigueMaximum,1,10);
        fatigueRecoverySeconds = Safe(fatigueRecoverySeconds,5,.1f,300);
        summonCooldownSeconds = Safe(summonCooldownSeconds,15,.1f,300);
        summonAttackLockSeconds = Safe(summonAttackLockSeconds,15,.1f,300);
        if (!System.Enum.IsDefined(typeof(SimultaneousSummonPolicy),summonPolicy)) summonPolicy = SimultaneousSummonPolicy.Cooldown;
    }
    static float Safe(float value,float fallbackValue,float minimum,float maximum)
        => float.IsNaN(value) || float.IsInfinity(value) ? fallbackValue : Mathf.Clamp(value,minimum,maximum);
    public bool Valid => (combatVersion == 2 || combatVersion == 3 || combatVersion == 6) && normalAttackBaseAP >= 1 && normalAttackBaseAP <= 60
        && Finite(normalAttackCycleSeconds,.4f,60) && Finite(normalAttackWindupSeconds,0,normalAttackCycleSeconds)
        && Finite(hpQuietSeconds,.1f,3600) && Finite(hpHealIntervalSeconds,.1f,3600) && Finite(hpHealPercent,0,1)
        && Finite(barrierQuietSeconds,.1f,3600) && Finite(barrierHealIntervalSeconds,.1f,3600) && Finite(barrierHealPercent,0,1)
        && Finite(passiveSoulIntervalSeconds,1,3600) && passiveSoulAmount >= 0 && passiveSoulAmount <= 1000
        && Finite(roundSeconds,1,3600) && Finite(aiActionIntervalSeconds,.05f,60)
        && Finite(aiReactionDelaySeconds,.05f,60) && Finite(unitActionIntervalSeconds,.05f,60)
        && Finite(aiDecisionTickSeconds,.05f,60) && Finite(aiTacticalTickSeconds,.05f,120)
        && Finite(aiStrategicTickSeconds,.05f,120) && Finite(aiEconomyTickSeconds,.05f,300)
        && Finite(aiFrameBudgetMs,.1f,10) && apPerSecond >= 0 && apPerSecond <= 60
        && fatigueMaximum >= 1 && fatigueMaximum <= 10 && Finite(fatigueRecoverySeconds,.1f,300)
        && Finite(summonCooldownSeconds,.1f,300) && Finite(summonAttackLockSeconds,.1f,300) && System.Enum.IsDefined(typeof(SimultaneousSummonPolicy),summonPolicy);
    static bool Finite(float value,float minimum,float maximum) => !float.IsNaN(value) && !float.IsInfinity(value) && value >= minimum && value <= maximum;
    public void ApplyV02()
    {
        combatVersion=2; individualFatigue=false; nonCombatRecovery=false; passiveSouls=false;
        groupsEnabled=false; groupMovement=false; fractionalProduction=false;
        summonPolicy=SimultaneousSummonPolicy.Cooldown; summonAttackLockSeconds=15;
    }
    public void ApplyV03P0()
    {
        ApplyV02(); combatVersion=3; normalAttackBaseAP=3; normalAttackCycleSeconds=1.2f; normalAttackWindupSeconds=.6f;
        individualFatigue=true; summonPolicy=SimultaneousSummonPolicy.DoubleAPUnlimited; summonAttackLockSeconds=3;
    }
    public void ApplyV03P1() { ApplyV03P0(); nonCombatRecovery=true; passiveSouls=true; groupsEnabled=true; }
    // The compatibility presets above are retained during migration tests only. They are not a v0.6 product mode.
    public void ApplyV06()
    {
        ApplyV03P1(); combatVersion=6; enabled=true; fractionalProduction=false;
        groupsEnabled=true; groupMovement=true;
        unitActionIntervalSeconds=.4f; apPerSecond=2; fatigueMaximum=3; fatigueRecoverySeconds=5;
        summonPolicy=SimultaneousSummonPolicy.DoubleAPUnlimited; summonAttackLockSeconds=3;
    }
    void OnValidate() => Sanitize();
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)] static void Reset() { cached = null; }
}
