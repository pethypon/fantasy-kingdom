#if UNITY_EDITOR
using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

/// <summary>Bounded native-match measurements, not a change to game AI or balance.</summary>
public static class CombatV03MatchMetrics
{
    static double next;
    static int rows,match;
    static readonly StringBuilder csv=new StringBuilder(8192);
    public static void Start()
    {
        next=0;match++;
        if(rows>0)return;
        csv.Clear();
        csv.AppendLine("match,gameSeconds,round,faction,units,buildings,hp,barrier,crystalHP,wood,stone,water,iron,bread,wheat,magic,citizens,souls,rawAP,reservedAP,attacksStarted,attacksResolved,attacksCancelled,windups,strategy");
    }
    public static bool Sample(TurnGenerator turn,bool force=false)
    {
        var live=turn?.Simultaneous;
        if(live==null || rows>=10000 || !force && live.Elapsed<next) return false;
        next=live.Elapsed+5;
        foreach(Team team in new[]{Team.Player,Team.Enemy})
        {
            int units=0,buildings=0,hp=0,barrier=0,crystalHP=0;
            var it=CombatRegistry.Enumerate();
            while(it.MoveNext())
            {
                var actor=it.Current;if(actor==null || !actor.IsAlive || actor.team!=team) continue;
                if(actor.kind==Kind.Crystal) crystalHP=actor.HP;
                else if(actor.type==Type.Unit) {units++;hp+=actor.HP;barrier+=actor.Barrier;}
                else buildings++;
            }
            var state=turn.Systems.FactionState;var r=state.GetResources(team);
            int souls=state.Rewards?.Account(team)?.souls ?? 0;
            csv.Append(match).Append(',').Append(live.Elapsed.ToString("F3",CultureInfo.InvariantCulture)).Append(',').Append(turn.Context.Turn).Append(',').Append(team)
                .Append(',').Append(units).Append(',').Append(buildings).Append(',').Append(hp).Append(',').Append(barrier).Append(',').Append(crystalHP)
                .Append(',').Append(r.Wood).Append(',').Append(r.Stone).Append(',').Append(r.Water).Append(',').Append(r.Iron)
                .Append(',').Append(r.Bread).Append(',').Append(r.Wheat).Append(',').Append(r.MagicOre).Append(',').Append(r.Citizen)
                .Append(',').Append(souls).Append(',').Append(state.GetAPData(team).Current).Append(',').Append(live.ReservedAP(team))
                .Append(',').Append(live.AttacksStarted).Append(',').Append(live.AttacksResolved).Append(',').Append(live.AttacksCancelled)
                .Append(',').Append(live.PendingAttacks.Count).Append(',');
            var commander=team==Team.Enemy ? turn.Systems.AICommander : turn.PlayerAI?.Commander;
            csv.Append('"').Append((commander?.CurrentStrategyReason ?? "").Replace("\"","\"\"")).AppendLine("\"");
            rows++;
        }
        return true;
    }
    public static void Write(string output) {File.WriteAllText(Path.Combine(output,"match-metrics.csv"),csv.ToString());}
}
#endif
