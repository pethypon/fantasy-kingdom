#if UNITY_EDITOR
using System;
using System.IO;
using System.Reflection;
using UnityEngine;

public static class RealtimeV06SaveTests
{
    static int checks;
    static void Check(bool ok,string message)
    {if(!ok)throw new InvalidOperationException("[RealtimeV06Save] FAIL "+message);checks++;Debug.Log("[RealtimeV06Save] PASS "+message);}
    public static void Run(TurnGenerator turn)
    {
        checks=0;var s=turn.Systems;
        var data=SaveSystem.CollectGameState(turn,s.FactionState,s.TimerSystem,s.VisionGenerator,s.AICommander);
        Check(SaveSystem.CurrentSaveVersion==17 && data.Simultaneous!=null,"T29 v17 realtime format captured");
        Check(SaveSystem.ValidateGameData(data,out var reason),"T29 complete production game payload validates: "+reason);
        string directory=Path.Combine(Path.GetTempPath(),"FK-RealtimeV06-Save-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(directory,"saves"));
        using(var isolation=(IDisposable)typeof(SaveSystem).GetMethod("UseTestStorageRoot",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{directory}))
        {
            Check(SaveSystem.TrySaveGame(0,data,out reason),"T29 atomic real-time save: "+reason);
            Check(SaveSystem.TryLoadGame(0,out var loaded,out reason),"T29 native JSON read: "+reason);
            Check(loaded.Simultaneous.clock.nowMilliseconds==data.Simultaneous.clock.nowMilliseconds
                && loaded.Simultaneous.commandHighWater==data.Simultaneous.commandHighWater,"T29 loading preserves time and command high water");
            var legacy=JsonUtility.FromJson<SaveSystem.GameSaveData>(JsonUtility.ToJson(data));
            legacy.Version=legacy.SchemaVersion=16;legacy.Simultaneous.clock=null;
            legacy.Simultaneous.deadlines=null;legacy.Simultaneous.economy=null;
            string raw=JsonUtility.ToJson(legacy,true);string original=Path.Combine(directory,"saves","save_1.json");
            File.WriteAllText(original,raw);
            Check(SaveSystem.TryLoadGame(1,out loaded,out reason),"T30 legacy16 converted without old runtime: "+reason);
            Check(loaded.PreserveLegacySave && loaded.HasSimultaneousMode && loaded.Simultaneous.clock!=null
                && loaded.Simultaneous.elapsed==legacy.Simultaneous.elapsed,"T30 migration retains known game time");
            bool migratedSaved=SaveSystem.TrySaveGame(1,loaded,out reason);
            if(!migratedSaved)
            {
                string output=Environment.GetEnvironmentVariable("FK_SIM_OUTPUT")??directory;
                var parse=typeof(SaveSystem).GetMethod("ParseGame",BindingFlags.Static|BindingFlags.NonPublic);
                string convertedJson=JsonUtility.ToJson(loaded,true);
                var copied=(SaveSystem.GameSaveData)parse.Invoke(null,new object[]{convertedJson});
                File.WriteAllText(Path.Combine(output,"migration-loaded.json"),convertedJson);
                File.WriteAllText(Path.Combine(output,"migration-copy.json"),JsonUtility.ToJson(copied,true));
                Debug.Log("[RealtimeV06Save] migration diagnostic source="+loaded.Simultaneous.Valid(loaded.Turn)+" copy="+copied.Simultaneous.Valid(copied.Turn)+" path="+output);
            }
            Check(migratedSaved && File.Exists(Path.Combine(directory,"saves","save_1_realtime.json")),"T30 migrated save uses separate filename: "+reason);
            Check(File.ReadAllText(original)==raw,"T30 original legacy file remains byte-for-byte intact");
        }
        Debug.Log("[RealtimeV06Save] COMPLETE checks="+checks+" evidence="+directory);
    }
}
#endif
