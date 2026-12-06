#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>Exports the running match's resolved recruitment data; this is a roster audit, not an all-unit playtest.</summary>
public static class CombatV03RosterAudit
{
    static string Cell(object value)=>"\""+Convert.ToString(value,CultureInfo.InvariantCulture).Replace("\"","\"\"")+"\"";
    public static void Run(TurnGenerator turn,string output)
    {
        if(turn?.Systems?.UnitSetting?.UnitDataMap==null||turn.Systems.SummonSystem==null)throw new ArgumentException("Running recruitment data is required.");
        Directory.CreateDirectory(output);
        var csv=new StringBuilder("definition_id,name,kind,asset_path,hp,barrier,atk,normal_attack_enabled,role,soul,base_summon_ap,effective_summon_ap,over60,over_initial35,player_available,ai_available,skill,skill_enabled,skill_ap,legacy_skill_id,upkeep_wood,upkeep_stone,upkeep_iron,upkeep_magic,upkeep_water,upkeep_bread,upkeep_citizen,move_mask,attack_mask,vision_mask,warnings\n");
        var missing=new List<string>();int count=0;
        foreach(var kind in UnitRoster.SummonableKinds)
        {
            if(!turn.Systems.UnitSetting.UnitDataMap.TryGetValue(kind,out var data)||data==null){missing.Add(kind.ToString());continue;}
            var resolved=new SimRecruitmentDefinition(data);
            var profile=data.actionProfile;
            var upkeep=data.GetFixedUpkeep();
            int ap=turn.Systems.SummonSystem.SummonAPCost(data);
            bool attack=data.FixedATK>0 && (profile==null||profile.CanAttack);
            string warnings=ap>60 ? "AP exceeds maximum60" : ap>35 ? "AP exceeds ordinary initial cap35" : "";
            if(!attack)warnings+=(warnings.Length>0?";":"")+"support/passive: do not value as normal attack damage";
            if(data.specialSkill!=null&&!data.specialSkill.enabledForPlay)warnings+=(warnings.Length>0?";":"")+"special skill disabled";
            object[] row={data.definitionId,data.DisplayName,kind,AssetDatabase.GetAssetPath(data),data.FixedMaxHP,resolved.Barrier,data.FixedATK,
                attack,profile!=null?profile.actionType.ToString():"InheritedPattern",turn.Systems.SummonSystem.Rewards?.Cost(data)??-1,
                data.costAP,ap,ap>60,ap>35,data.AvailableFor(Team.Player),data.AvailableFor(Team.Enemy),
                data.specialSkill!=null?data.specialSkill.ability.ToString():"None",data.specialSkill!=null&&data.specialSkill.enabledForPlay,
                data.specialSkill?.apCost??-1,resolved.SkillId,upkeep.Wood,upkeep.Stone,upkeep.Iron,upkeep.MagicOre,upkeep.Water,upkeep.Bread,upkeep.Citizen,
                Mask(profile?.movement),Mask(profile?.attack),Mask(profile?.vision),warnings};
            for(int i=0;i<row.Length;i++){if(i>0)csv.Append(',');csv.Append(Cell(row[i]));}csv.AppendLine();count++;
        }
        File.WriteAllText(Path.Combine(output,"roster.csv"),csv.ToString(),new UTF8Encoding(true));
        File.WriteAllText(Path.Combine(output,"roster-audit.txt"),$"runtime roster definitions={count}\nexpected={UnitRoster.SummonableKinds.Length}\nmissing={string.Join(",",missing)}\nInitial-cap warnings compare ordinary cap35, not current purchases. AI availability is a definition audit; actual AI usage is measured separately.\n");
        if(missing.Count>0||count!=35)throw new InvalidOperationException("[CombatV03Roster] missing definitions: "+string.Join(",",missing));
        Debug.Log("[CombatV03Roster] EXPORTED "+count+" actual definitions to "+output);
    }
    static string Mask(BoardTilePattern pattern)=>pattern!=null&&pattern.useCustom ? unchecked((ulong)pattern.cells).ToString("X16",CultureInfo.InvariantCulture):"Inherited";
}
#endif
