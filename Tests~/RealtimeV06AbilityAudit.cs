#if UNITY_EDITOR
using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;

/// <summary>Resolved runtime catalog audit, not proof that every ability was exercised.</summary>
public static class RealtimeV06AbilityAudit
{
    static string Cell(object value) => "\"" + Convert.ToString(value, CultureInfo.InvariantCulture).Replace("\"", "\"\"") + "\"";
    public static void Run(TurnGenerator turn, string output)
    {
        var map = turn?.Systems?.UnitSetting?.UnitDataMap;
        if (map == null) throw new ArgumentException("A running match catalog is required.");
        Directory.CreateDirectory(output);
        var csv = new StringBuilder("kind,definition_id,unit_asset,ability_id,ability_guid,enabled,configuration_error,authored_ap,old_cd_turns,new_cd_seconds,windup_seconds,lifetime,hostile,voluntary_movement,replaces_normal_attack,effect_policy,test_ids\n");
        int count = 0;
        foreach (var kind in UnitRoster.SummonableKinds)
        {
            if (!map.TryGetValue(kind, out var unit) || unit == null) throw new InvalidOperationException("Missing catalog definition " + kind);
            var definition = unit.specialSkill;
            var timing = RealtimeAbilityRules.For(definition);
            string path = definition != null ? AssetDatabase.GetAssetPath(definition) : "";
            object[] values = { kind, unit.definitionId, AssetDatabase.GetAssetPath(unit), definition != null ? definition.ability.ToString() : "None",
                string.IsNullOrEmpty(path) ? "" : AssetDatabase.AssetPathToGUID(path), definition != null && definition.enabledForPlay,
                definition != null ? definition.ConfigurationError : "No active definition; existing passive/mask unchanged", definition?.apCost ?? -1,
                definition?.cooldown ?? -1, definition != null ? timing.CooldownSeconds : 0, definition != null ? timing.WindupSeconds : 0,
                definition != null && timing.Lifetime, definition != null && timing.Hostile, definition != null && timing.VoluntaryMovement,
                definition != null && timing.ReplacesNormalAttack, "Authored amount/mask retained; duration rules v0.6 section6/22", "T65/T66/T67/T68" };
            for (int i = 0; i < values.Length; i++) { if (i > 0) csv.Append(','); csv.Append(Cell(values[i])); }
            csv.AppendLine(); count++;
        }
        File.WriteAllText(Path.Combine(output, "abilities-v06.csv"), csv.ToString(), new UTF8Encoding(true));
        UnityEngine.Debug.Log("[RealtimeV06AbilityAudit] EXPORTED resolved definitions=" + count);
    }
}
#endif
