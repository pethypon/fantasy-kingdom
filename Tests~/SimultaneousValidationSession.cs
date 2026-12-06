#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Isolated native Play Mode and real-time performance runner. Never modifies the production profile.</summary>
[InitializeOnLoad]
public static class SimultaneousValidationSession
{
    const string Key="FK.SimultaneousValidation";
    static TurnGenerator turn;
    static int bootFrame=-1, errors, matches, sampleFrame=-1;
    static Unity.Profiling.ProfilerRecorder mainThread, gcRecorder;
    static readonly List<double> mainSamples=new List<double>(50000);
    static long gcBytes;
    static bool running, testing, screenshot, finishingCapture;
    static double started, previous, seconds;
    static long allocations, oldAlloc;
    static readonly List<double> frames=new List<double>(50000), cpu=new List<double>(50000), ai=new List<double>(50000);
    static long enemyActions,playerActions;
    static double oldAI;
    static string output;
    static SimultaneousValidationSession() { EditorApplication.update+=Tick; Application.logMessageReceived+=Log; }
    public static void Run()
    {
        if(!Application.dataPath.Contains("UnityValidation")) throw new InvalidOperationException("Isolated clone required");
        SessionState.SetString(Key+"Company",PlayerSettings.companyName);
        SessionState.SetString(Key+"Product",PlayerSettings.productName);
        PlayerSettings.companyName="CodexValidation";
        PlayerSettings.productName="Simultaneous_"+DateTime.UtcNow.ToString("yyyyMMddHHmmss");
        var settings=SimultaneousSettings.Active;
        settings.ApplyV02();
        string profile=Environment.GetEnvironmentVariable("FK_COMBAT_PROFILE");
        if(profile == "P0") settings.ApplyV03P0();
        if(profile == "P1" || profile == "P2") settings.ApplyV03P1();
        if(profile == "B" || profile == "C") { settings.ApplyV03P0();settings.normalAttackWindupSeconds=profile == "B" ? 0 : .6f;settings.summonPolicy=SimultaneousSummonPolicy.Cooldown;settings.summonAttackLockSeconds=15; }
        if(profile == "D") settings.ApplyV03P0();
        if(profile == "E") settings.ApplyV03P1();
        if(profile == "V06") settings.ApplyV06();
        if(Environment.GetEnvironmentVariable("FK_SIM_P2_ECONOMY")=="1") settings.fractionalProduction=true;
        if(Environment.GetEnvironmentVariable("FK_SIM_P2_GROUP")=="1") settings.groupMovement=true;
        settings.enabled=Environment.GetEnvironmentVariable("FK_SIM_LEGACY")!="1";
        if(string.IsNullOrEmpty(profile)) settings.summonPolicy=Environment.GetEnvironmentVariable("FK_SIM_DOUBLE")=="1" ? SimultaneousSummonPolicy.DoubleAPUnlimited : SimultaneousSummonPolicy.Cooldown;
        EditorUtility.SetDirty(settings); AssetDatabase.SaveAssets();
        output=Environment.GetEnvironmentVariable("FK_SIM_OUTPUT") ?? Path.GetFullPath("../simultaneous-validation");
        Directory.CreateDirectory(output);
        seconds=double.TryParse(Environment.GetEnvironmentVariable("FK_SIM_SECONDS"),out double configured) ? configured : 15;
        testing=Environment.GetEnvironmentVariable("FK_SIM_CONTRACTS")=="1";
        SessionState.SetBool(Key,true);

        if(Environment.GetEnvironmentVariable("FK_SIM_LEGACY")=="1" && Environment.GetEnvironmentVariable("FK_SIM_REGRESSION")=="1") CoreLogicTests.RunAll();
        EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity");
        EditorApplication.EnterPlaymode();
    }
    static void Log(string text,string stack,LogType type) { if(type==LogType.Exception || type==LogType.Error || type==LogType.Assert) errors++; }
    static void Check(bool ok,string label)
    { if(!ok) throw new InvalidOperationException("[SimPlay] FAIL "+label); UnityEngine.Debug.Log("[SimPlay] PASS "+label); }
    static void Tick()
    {
        if(!SessionState.GetBool(Key,false) || !EditorApplication.isPlaying || EditorApplication.isCompiling) return;
        if(finishingCapture)return;
        try
        {
            if(output == null)
            {
                output=Environment.GetEnvironmentVariable("FK_SIM_OUTPUT") ?? Path.GetFullPath("../simultaneous-validation");
                Directory.CreateDirectory(output);
                seconds=double.TryParse(Environment.GetEnvironmentVariable("FK_SIM_SECONDS"),out double configured) ? configured : 15;
                testing=Environment.GetEnvironmentVariable("FK_SIM_CONTRACTS")=="1";
            }
            if(!running)
            {
                var button=UIBuilder.ScreenCanvas?.transform.Find("TitleScreenOverlay/ButtonArea/はじめからBtn")?.GetComponent<Button>();
                if(button!=null && bootFrame<0) { UnityEngine.Random.InitState(int.TryParse(Environment.GetEnvironmentVariable("FK_SIM_SEED"),out int seed)?seed:12345); button.onClick.Invoke(); bootFrame=Time.frameCount; return; }
                turn=UnityEngine.Object.FindFirstObjectByType<TurnGenerator>();
                if(turn==null || !(turn.CurrentState is PlayerMove) || Time.frameCount-bootFrame<10) return;
                if(Environment.GetEnvironmentVariable("FK_REALTIME_V06_SAVE_ONLY")=="1")
                {RealtimeV06SaveTests.Run(turn);Finish(0);return;}
                if(Environment.GetEnvironmentVariable("FK_REALTIME_V06_TEST")=="1")
                {
                    RealtimeV06ClockTests.Core();RealtimeV06TimingTests.Core();RealtimeV06TimingTests.SnapshotCore();
                    RealtimeV06EconomyTests.Core();RealtimeV06EffectsTests.Core();
                    RealtimeV06TimingTests.Catalog(turn.Systems,output);RealtimeV06AbilityAudit.Run(turn,output);
                    RealtimeV06CommandTests.Run(turn);RealtimeV06EconomyTests.Run(turn);
                    RealtimeV06CounterTests.Run(turn);
                    RealtimeV06ConstructionTests.Run(turn);
                    RealtimeV06SaveTests.Run(turn);
                    Finish(0);return;
                }
                if(Environment.GetEnvironmentVariable("FK_COMBAT_TEST")=="1")
                {
                    CombatV03AttackTests.Run(turn);
                    CombatV03SimulationTests.Core();
                    CombatV03RecoveryTests.Run(turn);
                    CombatV03SkillFatigueTests.Run(turn);
                    CombatV03SimulationTests.RecoveryCore();
                    CombatV03UITests.Run();
                    CombatV03RosterAudit.Run(turn,output);
                    CombatV03BoundaryContracts.Run(turn);
                    CombatV03SimulationTests.ObservationAndScheduling(turn.Systems,turn);
                    CombatV03AIRetreatTests.Run(turn);
                    if(Environment.GetEnvironmentVariable("FK_SIM_P2_TEST")=="1")
                    {CombatV03EconomyLedgerTests.Run(turn);CombatV03GroupMovementTests.Run(turn);}
                    SaveCompatibilityTests.RunAll();
                    if(Environment.GetEnvironmentVariable("FK_SIM_DUELS")=="1")CombatV03DuelMeasurements.Run(turn,output);
                    UnitHeadLayoutTests.Run(turn,output);
                    if(Environment.GetEnvironmentVariable("FK_SIM_UI_CAPTURE")=="1")
                    {finishingCapture=true;turn.StartCoroutine(CombatV03VisualSession.Capture(turn,output,ok=>Finish(ok?0:1)));return;}
                    Finish(0);return;
                }
                if(Environment.GetEnvironmentVariable("FK_SIM_BOUNDARIES")=="1")
                { SimultaneousBoundaryTests.Run(turn); Finish(0); return; }
                if(testing)
                {
                    SimultaneousResourceTests.Core();
                    SimultaneousPlayerInputTests.Run(turn);
                    SimultaneousSummonTests.Run(turn);
                    SimultaneousAITests.Run(turn.Systems,turn);
                    SimultaneousConflictTests.Run(turn);
                    Contracts();
                    SaveCompatibilityTests.RunAll();
                }
                if(Environment.GetEnvironmentVariable("FK_SIM_LEGACY")=="1" && Environment.GetEnvironmentVariable("FK_SIM_REGRESSION")=="1")
                {
                    SummonTurnRulesTests.Core(); CrystalHPTests.Core();
                    NormalAttackTurnTests.Run(turn.Systems,turn); SummonTurnRulesTests.PlayMode(turn.Systems,turn);
                }
                SetupScale();
                if(int.TryParse(Environment.GetEnvironmentVariable("FK_SIM_AI_SEED"),out int aiSeed))
                {
                    var s=turn.Systems;
                    s.AICommander.StopSimultaneous(false);s.AICommander.ReleaseRuntimeReferences();
                    int level=int.TryParse(Environment.GetEnvironmentVariable("FK_SIM_THREAT"),out int threat) ? threat : s.AICommander.ThreatLevel.Level;
                    SystemInitializer.InitAI(turn,s.MoveGenerator,s.VisionGenerator,s.APSystem,s.UnitSetting,s.CrystalSystem,s.MapCreate,s.BuildSystem,s.SummonSystem,s.FactionState,s.SkillSystem,s.SubCrystalSystem,
                        new SaveSystem.GameSaveData {ThreatLevel=level,AI=new SaveSystem.AISaveData{HasDeterministicSeed=true,RngSeed=Environment.GetEnvironmentVariable("FK_SIM_SWAP")=="1" ? 15015 : aiSeed,MajorPersonality="Intellect"}});
                }
                CombatV03MatchMetrics.Start();
                turn.PlayerAI.SetEnabled(true,false);
                turn.PlayerAI.EnsureCommander();
                if(Environment.GetEnvironmentVariable("FK_SIM_SWAP")=="1" && int.TryParse(Environment.GetEnvironmentVariable("FK_SIM_AI_SEED"),out int swappedSeed))
                {
                    var s=turn.Systems;var old=turn.PlayerAI.Commander;old.StopSimultaneous(false);old.ReleaseRuntimeReferences();
                    var replacement=new AICommander(turn,s.MoveGenerator,s.AttackGenerator,s.BattleSystem,s.VisionGenerator,s.APSystem,s.UnitSetting,s.CrystalSystem,s.MapCreate,MajorPersonality.Intellect,s.BuildSystem,s.SummonSystem,s.FactionState,s.SkillSystem,s.SubCrystalSystem,DeveloperPlayerAIController.ThreatLevel,swappedSeed,Team.Player);
                    typeof(DeveloperPlayerAIController).GetField("commander",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).SetValue(turn.PlayerAI,replacement);
                }
                started=previous=EditorApplication.timeSinceStartup;
                oldAlloc=GC.GetAllocatedBytesForCurrentThread();
                mainThread=Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Internal,"Main Thread");
                gcRecorder=Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Memory,"GC Allocated In Frame");
                running=true; matches++;
                if(float.TryParse(Environment.GetEnvironmentVariable("FK_SIM_SPEED"),out float speed)) Time.timeScale=Mathf.Clamp(speed,1,20);
                if(int.TryParse(Environment.GetEnvironmentVariable("FK_SIM_TARGET_FPS"),out int fps)){QualitySettings.vSyncCount=0;Application.targetFrameRate=Mathf.Clamp(fps,30,240);}
                UnityEngine.Debug.Log("[SimPlay] START mode="+(turn.Simultaneous.Enabled?turn.Simultaneous.Settings.summonPolicy.ToString():"Legacy")+" seed="+(Environment.GetEnvironmentVariable("FK_SIM_SEED") ?? "12345")+" seconds="+seconds);
                return;
            }
            if(sampleFrame==Time.frameCount) return; sampleFrame=Time.frameCount;
            if(CombatV03MatchMetrics.Sample(turn) && Environment.GetEnvironmentVariable("FK_SIM_LIVE")=="1")CombatV03MatchMetrics.Write(output);
            double now=EditorApplication.timeSinceStartup;
            double delta=(now-previous)*1000;previous=now;
            if(frames.Count<1000000)
            {
                frames.Add(delta);
                if(mainThread.Valid) mainSamples.Add(mainThread.LastValue/1000000d);
                if(gcRecorder.Valid) gcBytes+=Math.Max(0,gcRecorder.LastValue);
                cpu.Add(turn?.Simultaneous?.LastTickMilliseconds ?? 0);
                double current=(turn.Systems.AICommander?.SimultaneousTotalMilliseconds ?? 0)+(turn.PlayerAI.Commander?.SimultaneousTotalMilliseconds ?? 0);
                ai.Add(Math.Max(0,current-oldAI));oldAI=current;
            }
            long allocated=GC.GetAllocatedBytesForCurrentThread();allocations+=Math.Max(0,allocated-oldAlloc);oldAlloc=allocated;
            if(!screenshot && now-started>5 && (Environment.GetEnvironmentVariable("FK_SIM_TROOPS") != null || Environment.GetEnvironmentVariable("FK_SIM_CAPTURE")=="1"))
            {
                screenshot=true;
                turn.StartCoroutine(UIQualityAudit.Capture(UIBuilder.ScreenCanvas,"simultaneous",new Vector2Int(1280,800),output,new UIQualityAudit.Report()));
            }
            if(turn.IsGameOver)
            {
                if(Environment.GetEnvironmentVariable("FK_SIM_ONE_MATCH")=="1") {Finish(0);return;}
                enemyActions+=turn.Systems.AICommander?.SimultaneousSuccessfulActions ?? 0;
                playerActions+=turn.PlayerAI.Commander?.SimultaneousSuccessfulActions ?? 0;
                if(now-started<seconds)
                {
                    running=false;bootFrame=-1;
                    // Keep the test wall-clock deadline across restarted native matches.
                    seconds-=now-started;
                    mainThread.Dispose();gcRecorder.Dispose();
                    UnityEngine.SceneManagement.SceneManager.LoadScene("SampleScene");
                    return;
                }
            }
            if(now-started>=seconds || double.TryParse(Environment.GetEnvironmentVariable("FK_SIM_GAME_SECONDS"),out double gameLimit) && turn.Simultaneous.Elapsed>=gameLimit) Finish(0);
        }
        catch(Exception e) { UnityEngine.Debug.LogException(e);Finish(1); }
    }
    static void SetupScale()
    {
        if(!int.TryParse(Environment.GetEnvironmentVariable("FK_SIM_TROOPS"),out int desired) || desired < 1) return;
        desired=Math.Min(20,desired);
        var game=turn.Systems;
        foreach(var team in new[] {Team.Player,Team.Enemy})
        {
            var parent=team==Team.Player?game.UnitSetting.PlayerUnit:game.UnitSetting.EnemyUnit;
            int count=0;foreach(var actor in parent.GetComponentsInChildren<Status>()) if(actor.IsAlive && actor.type==Type.Unit) count++;
            game.MoveGenerator.UnitPointCore();
            foreach(var tile in game.MapCreate.SetPos)
            {
                if(count>=desired) break;
                if(!game.MapCreate.InHomeRows((int)tile.z,team) || game.MoveGenerator.IsOccupied(game.MoveGenerator.Cell(tile))
                    || game.MapCreate.Environment.BlocksMovement((int)tile.x,(int)tile.z)) continue;
                var kind=count%3==0?Kind.WhiteMage:count%3==1?Kind.Knight:Kind.Archer;
                var data=game.UnitSetting.UnitDataMap[kind];
                var created=game.SummonSystem.SpawnUnitForLoad(kind,team,tile,data.definitionId);
                if(created!=null) count++;
            }
            Check(count==desired,"controlled scale fixture: "+team+" starts with "+desired+" legal units (includes commander)");
        }
        game.RefreshVision();
    }
    static void Contracts()
    {
        var runtime=turn.Simultaneous;
        Check(runtime.Enabled && turn.Context.Turn==1,"new simultaneous match starts once at common round 1");
        double elapsed=runtime.Elapsed;
        GameMenuUI.Instance.Open();runtime.Tick(5,null);
        Check(runtime.Paused && runtime.Elapsed==elapsed,"menu freezes clock and both AI runners");
        GameMenuUI.Instance.Close();
        Check(!runtime.Paused,"closing menu resumes match");
        var actor=turn.Systems.UnitSetting.PlayerUnit.GetComponentInChildren<Status>();
        long revision=runtime.BoardRevision;
        Check(runtime.TryCommit(actor,()=>true,out _) && runtime.BoardRevision==revision+1,"one successful transaction advances revision once");
        Check(!runtime.TryCommit(actor,()=>throw new Exception("must not execute"),out _) && runtime.BoardRevision==revision+1,"unit interval rejects repeated input before any effect");
        var snapshot=runtime.Capture();
        Check(snapshot.Valid(turn.Context.Turn),"clock and actor cooldown snapshot validate");
        var clone=JsonUtility.FromJson<SimultaneousRuntime.Snapshot>(JsonUtility.ToJson(snapshot));
        Check(clone.Valid(turn.Context.Turn) && clone.elapsed==snapshot.elapsed && clone.cooldowns.Count==snapshot.cooldowns.Count,"snapshot roundtrip preserves fractional clock and cooldowns");
        clone.roundElapsed=double.NaN;Check(!clone.Valid(turn.Context.Turn),"corrupt clock rejected");
        var game=turn.Systems;
        var data=SaveSystem.CollectGameState(turn,game.FactionState,game.TimerSystem,game.VisionGenerator,game.AICommander);
        Check(SaveSystem.TrySaveGame(0,data,out var reason),"real simultaneous save: "+reason);
        Check(SaveSystem.TryLoadGame(0,out var loaded,out reason) && loaded.HasSimultaneousMode,"real disk load keeps simultaneous marker: "+reason);
        int savedAP=game.FactionState.GetAP(Team.Player),savedTurns=game.FactionState.PlayerNation.TurnsAlive;
        turn.ConfigureSimultaneous(loaded.Simultaneous);
        SaveGameApplier.Apply(loaded,game.FactionState,turn,game.UnitSetting,game.CrystalSystem,game.BuildSystem,game.MoveGenerator,game.VisionGenerator,game.MapCreate,game.SummonSystem);
        turn.StartFirstTurn();runtime=turn.Simultaneous;
        Check(runtime.Elapsed==snapshot.elapsed && game.FactionState.GetAP(Team.Player)==savedAP && game.FactionState.PlayerNation.TurnsAlive==savedTurns,
            "production restore does not duplicate owner start, AP or elapsed time");
        int oldRound=turn.Context.Turn;
        int playerTurns=turn.Systems.FactionState.PlayerNation.TurnsAlive,enemyTurns=turn.Systems.FactionState.EnemyNation.TurnsAlive;
        runtime.Tick(runtime.RoundRemaining,null);
        for(int drain=0;drain<10 && turn.Context.Turn==oldRound;drain++)runtime.Tick(0,null);
        Check(turn.Context.Turn==oldRound+1 && turn.Systems.FactionState.PlayerNation.TurnsAlive==playerTurns+1
            && turn.Systems.FactionState.EnemyNation.TurnsAlive==enemyTurns+1,"round boundary starts both owners exactly once");
        turn.Systems.FactionState.SetAP(Team.Player,0);turn.Systems.FactionState.SetAP(Team.Enemy,0);
        runtime.Tick(.999,null);
        Check(turn.Systems.FactionState.GetAP(Team.Player)==0,"continuous recovery waits a full game second");
        runtime.Tick(.001,null);
        Check(turn.Systems.FactionState.GetAP(Team.Player)==2 && turn.Systems.FactionState.GetAP(Team.Enemy)==2,"both factions receive exactly two AP per second");
    }
    static double Percentile(List<double> values,double quantile)
    { if(values.Count==0) return 0;values.Sort();return values[Math.Min(values.Count-1,(int)Math.Ceiling(values.Count*quantile)-1)]; }
    static void Finish(int code)
    {
        if(!SessionState.GetBool(Key,false)) return;
        SessionState.SetBool(Key,false);
        CombatV03MatchMetrics.Sample(turn,true);CombatV03MatchMetrics.Write(output);
        enemyActions+=turn?.Systems.AICommander?.SimultaneousSuccessfulActions ?? 0;
        playerActions+=turn?.PlayerAI?.Commander?.SimultaneousSuccessfulActions ?? 0;
        bool mainValid=mainThread.Valid,gcValid=gcRecorder.Valid;
        mainThread.Dispose(); gcRecorder.Dispose();
        string report="Unity "+Application.unityVersion+"; resolution="+Screen.width+"x"+Screen.height+"; quality="+QualitySettings.names[QualitySettings.GetQualityLevel()]
            +"\nmode="+(turn?.Simultaneous?.Enabled==true?turn.Simultaneous.Settings.summonPolicy.ToString():"Legacy")
            +"\nscaleFixture="+(Environment.GetEnvironmentVariable("FK_SIM_TROOPS") ?? "shipped")
            +"\nprofile="+(Environment.GetEnvironmentVariable("FK_COMBAT_PROFILE") ?? "v02")+" speed="+(Environment.GetEnvironmentVariable("FK_SIM_SPEED") ?? "1")
            +"\nmapSeedX="+turn?.Systems.MapCreate.SeedX+" mapSeedZ="+turn?.Systems.MapCreate.SeedZ+" aiSeed="+turn?.Systems.AICommander?.RandomSeed+" enemyThreat="+turn?.Systems.AICommander?.ThreatLevel.Level
            +" playerAiSeed="+turn?.PlayerAI?.Commander?.RandomSeed+" playerThreat="+turn?.PlayerAI?.Commander?.ThreatLevel.Level
            +"\nframes="+frames.Count+" matches="+matches+" exceptionsOrErrors="+errors
            +"\nEditor update interval ms (includes Editor/render waiting): median="+Percentile(frames,.5)+" p95="+Percentile(frames,.95)+" p99="+Percentile(frames,.99)
            +"\nRuntime tick CPU ms: median="+Percentile(cpu,.5)+" p95="+Percentile(cpu,.95)+" p99="+Percentile(cpu,.99)
            +"\nBoth AI CPU ms per sample: median="+Percentile(ai,.5)+" p95="+Percentile(ai,.95)+" p99="+Percentile(ai,.99)
            +"\nProfiler Main Thread ms: available="+mainValid+" median="+Percentile(mainSamples,.5)+" p95="+Percentile(mainSamples,.95)+" p99="+Percentile(mainSamples,.99)
            +"\nProfiler GC allocated bytes (includes editor/test): available="+gcValid+" total="+gcBytes
            +"\nAI maximum slices ms: enemy="+(turn?.Systems.AICommander?.SimultaneousMaximumSliceMilliseconds ?? 0)+" player="+(turn?.PlayerAI?.Commander?.SimultaneousMaximumSliceMilliseconds ?? 0)
            +"\nGameElapsed="+turn?.Simultaneous?.Elapsed+" wallSegment="+(EditorApplication.timeSinceStartup-started)
            +"\nplayerSuccess="+playerActions+" enemySuccess="+enemyActions+" commonRound="+turn?.Context.Turn
            +"\noutcome="+(turn?.CurrentState is GameEndState ending ? ending.OutcomeReason : "未決着")
            +"\nTest uses shipped initial roster/resources, developer player AI, no resource grants during measured interval. Native Editor batch mode; not standalone Profiler GPU/FPS measurement.";
        File.WriteAllText(Path.Combine(output,"result.txt"),report);
        var stages=new System.Text.StringBuilder("stage,count,average_ms,p95_ms,max_ms,allocation_bytes\n");
        foreach(AIPerformanceStage stage in Enum.GetValues(typeof(AIPerformanceStage)))
        {
            if(stage==AIPerformanceStage.Count)continue;
            var p=AIPerformanceCounters.Summary(stage);
            stages.Append(stage).Append(',').Append(p.Count).Append(',').Append(p.AverageMilliseconds.ToString(System.Globalization.CultureInfo.InvariantCulture))
                .Append(',').Append(p.P95Milliseconds.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append(',').Append(p.MaximumMilliseconds.ToString(System.Globalization.CultureInfo.InvariantCulture))
                .Append(',').Append(p.AllocationBytes).AppendLine();
        }
        File.WriteAllText(Path.Combine(output,"ai-phases.csv"),stages.ToString());
        if(testing && (playerActions==0 || enemyActions==0)) code=1;
        if(errors>0) code=1;
        UnityEngine.Debug.Log("[SimPlay] COMPLETE exit="+code+"\n"+report);
        PlayerSettings.companyName=SessionState.GetString(Key+"Company", "CodexValidation");PlayerSettings.productName=SessionState.GetString(Key+"Product", "UnityValidation");
        EditorApplication.Exit(code);
    }
}
#endif
