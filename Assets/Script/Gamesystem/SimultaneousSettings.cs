using UnityEngine;

public enum SimultaneousSummonPolicy { [InspectorName("15秒の共通待機")] Cooldown, [InspectorName("召喚AP2倍・回数無制限")] DoubleAPUnlimited }

/// <summary>Captured per match; changing this asset only changes subsequently started games.</summary>
[CreateAssetMenu(menuName = "Fantasy Kingdom/ゲーム設定/同時行動制")]
public sealed class SimultaneousSettings : ScriptableObject
{
    public const string ResourcePath = "GameContent/SimultaneousSettings";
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
    public bool Valid => Finite(roundSeconds,1,3600) && Finite(aiActionIntervalSeconds,.05f,60)
        && Finite(aiReactionDelaySeconds,.05f,60) && Finite(unitActionIntervalSeconds,.05f,60)
        && Finite(aiDecisionTickSeconds,.05f,60) && Finite(aiTacticalTickSeconds,.05f,120)
        && Finite(aiStrategicTickSeconds,.05f,120) && Finite(aiEconomyTickSeconds,.05f,300)
        && Finite(aiFrameBudgetMs,.1f,10) && apPerSecond >= 0 && apPerSecond <= 60
        && fatigueMaximum >= 1 && fatigueMaximum <= 10 && Finite(fatigueRecoverySeconds,.1f,300)
        && Finite(summonCooldownSeconds,.1f,300) && Finite(summonAttackLockSeconds,.1f,300) && System.Enum.IsDefined(typeof(SimultaneousSummonPolicy),summonPolicy);
    static bool Finite(float value,float minimum,float maximum) => !float.IsNaN(value) && !float.IsInfinity(value) && value >= minimum && value <= maximum;
    void OnValidate() => Sanitize();
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)] static void Reset() { cached = null; }
}
