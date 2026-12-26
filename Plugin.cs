using BepInEx;
using BepInEx.Logging;

namespace NineSolsMemoryPractice
{
    /// <summary>
    /// Battle Memories practice: opens the regular teleport map in the save point menu during
    /// Battle Memories with the boss challenge points, side area entries and story-state entries merged into it.
    /// Boss rooms can also be entered on foot from the neighbouring areas.
    /// Story cutscenes and dialogues are left to the game; players skip them with the game's own skip.
    /// Everything only applies in the game's own memory mode, which starts from the built-in data with every
    /// save blocked, so no save slot is ever written.
    /// </summary>
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public class Plugin : BaseUnityPlugin
    {
        public const string PluginGuid = "ninesols.memorypractice";
        public const string PluginName = "Battle Memories Extended";
        public const string PluginVersion = "0.9.8";

        internal static ManualLogSource Log;
        internal static Plugin Instance;

        private void Awake()
        {
            Log = Logger;
            Instance = this;
            AttackAnalyzer.Enabled = Config.Bind("Debug", "AttackAnalyze", false,
                "During the auto test, make the player attack in the hub and log what the attacks switch on").Value;
            DamageProbe.Enabled = Config.Bind("Debug", "DamageProbe", false,
                "During the auto test, list the damage parts loaded in the hub").Value;
            MoveAnalyzer.Enabled = Config.Bind("Debug", "MoveAnalyze", false,
                "During the auto test, make the player perform Yi's moves in the hub and log them frame by frame").Value;
            ArenaProbe.Enabled = Config.Bind("Debug", "ArenaProbe", false,
                "During the auto test, survey each scene reached as a place to fight Hub Yi (BepInEx/arena)").Value;
            JadeProbe.Enabled = Config.Bind("Debug", "JadeProbe", false,
                "During the auto test, list every jade, what it changes and what reads it").Value;
            JadeOnEnemy.Enabled = Config.Bind("Debug", "JadeOnEnemy", false,
                "Auto test: in the tutorial scene the real player swings at the dummy with 爆劍玉 and 劍氣玉, logging the effects").Value;
            JadeOnEnemy.ArrowsEnabled = Config.Bind("Debug", "ArrowOnEnemy", false,
                "Auto test: in the tutorial scene the real player shoots each of its arrows at the dummy, logging how they fly").Value;
            PlayerMoveMeter.Enabled = Config.Bind("Debug", "PlayerMoveMeter", false,
                "During the auto test, make the player perform each attack in the hub and log when and where its hit boxes are live").Value;
            HubYi.Enabled = Config.Bind("YiBoss", "Enabled", true,
                "The Yi boss: the boss challenge \"羿\" on the Battle Memories map").Value;
            HubYi.TestOnly = Config.Bind("Debug", "HubYiTestOnly", "",
                "Comma list of Hub Yi auto test phases to run (moves, wall, talisman, answers, idle, parry, attack, kill); empty runs all").Value;
            HubYi.SpriteWatchOn = Config.Bind("Debug", "YiSpriteWatch", false,
                "Log (and screenshot to BepInEx/mapshots/yiwatch) each time a sprite on the Yi boss leaves his body's frame or place, to find drawing glitches").Value;
            HubYi.SpawnKey = Config.Bind("Debug", "HubYiKey", UnityEngine.KeyCode.None,
                "Key that spawns the Yi boss where you stand in the Battle Memories hub, e.g. F9 (F8 is the game's bug report); None turns it off").Value;
            HubYi.DuelKey = Config.Bind("Debug", "YiDuelKey", UnityEngine.KeyCode.None,
                "Key that hands the player to a bot in the Yi boss's arena, and takes it back, e.g. F10; None turns it off").Value;
            if (HubYi.Enabled)
            {
                gameObject.AddComponent<HubYi.DuelDriver>();
                if (HubYi.SpawnKey != UnityEngine.KeyCode.None)
                {
                    gameObject.AddComponent<HubYi.Spawner>();
                }
                gameObject.AddComponent<YiArena>();
                gameObject.AddComponent<EscortArt>();
            }
            FightRecorder.Enabled = Config.Bind("Debug", "FightRecord", false,
                "Record your own boss fights (distance, states, hits) to BepInEx/fightrec, one file per fight").Value;
            if (FightRecorder.Enabled)
            {
                gameObject.AddComponent<FightRecorder>();
            }
            SkipLogos.Enabled = Config.Bind("Debug", "SkipLogos", false,
                "Go straight to the title screen at game start, without the logo screens").Value;
            new HarmonyLib.Harmony(PluginGuid).PatchAll(typeof(Plugin).Assembly);
            gameObject.AddComponent<StuckCutsceneFallback>();
            gameObject.AddComponent<BossRoomAccess>();
            MemoryStateReset.Init();
            DoorAutoOpen.Enabled = Config.Bind("Gameplay", "AutoOpenDoors", true,
                "In Battle Memories, when the player comes close: unlock lifts and story-locked exits, use switches still red (hack and interact panels, Nymph hack points) and let down rolled-up ropes").Value;
            DoorAutoOpen.Radius = Config.Bind("Gameplay", "AutoOpenRadius", 300f,
                "How close the player has to be, in world units").Value;
            gameObject.AddComponent<DoorAutoOpen>();
            if (Config.Bind("Debug", "FsmTrace", false,
                "Log every change of the current state of every FSM in the level, with the player's position").Value)
            {
                FsmTrace.GraphFilter = Config.Bind("Debug", "FsmGraphFilter", "",
                    "With FsmTrace: FSMs whose path contains one of these texts ('|' between them) have their states and conditions logged on scene load").Value;
                gameObject.AddComponent<FsmTrace>();
            }
            if (Config.Bind("Debug", "FlagScan", false,
                "Log every game flag that each loaded scene refers to, with its current value").Value)
            {
                gameObject.AddComponent<FlagScanner>();
            }
            if (Config.Bind("Debug", "FlagTrace", false,
                "Log every change of a saved flag field while playing, and how the memory slot differs from the built-in data").Value)
            {
                gameObject.AddComponent<FlagTracer>();
            }
            bool keepLogs = Config.Bind("Debug", "KeepLogs", false,
                "Keep a log of each time the game is played (BepInEx/playlogs, the newest 30); not of auto test runs").Value;
            bool autoTest = Config.Bind("Debug", "AutoTest", false,
                "Enter Battle Memories from the title screen and teleport to every point, logging the results").Value;
            if (keepLogs && !autoTest)
            {
                PlayLogs.Start();
            }
            if (autoTest)
            {
                AutoTester.Filter = Config.Bind("Debug", "AutoTestFilter", "",
                    "Only test points whose name or scene contains this text (empty: all)").Value;
                AutoTester.Mode = Config.Bind("Debug", "AutoTestMode", "points",
                    "points: teleport to every teleport point; scenes: enter every scene without one through a door; entries: teleport to every scene entry added to the map; map: open the teleport map at the hub save point, log icons closer than two icon widths and take screenshots (BepInEx/mapshots)").Value;
                AutoTester.SourceSlot = Config.Bind("Debug", "AutoTestSourceSlot", -1,
                    "Start Battle Memories from this regular save slot, read-only with every save blocked (-1: built-in data)").Value;
                AutoTester.SourceSlotSuffix = Config.Bind("Debug", "AutoTestSourceSlotSuffix", "",
                    "Appended to the source slot folder name, e.g. _BeforeNoReturnPoint").Value;
                AutoTester.QuitWhenDone = Config.Bind("Debug", "AutoTestQuit", true,
                    "Quit the game when the auto test is done").Value;
                AutoTester.AutoOpenVisit = Config.Bind("Debug", "AutoOpenVisit", false,
                    "During the auto test, move the player next to everything Gameplay.AutoOpenDoors would open and log whether it opened").Value;
                string probeAt = Config.Bind("Debug", "DoorProbeAt", "",
                    "x,y: run the door probe a second time with the player moved there (empty: off)").Value;
                var xy = probeAt.Split(',');
                if (xy.Length == 2 && float.TryParse(xy[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float px)
                    && float.TryParse(xy[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float py))
                {
                    AutoTester.ProbeAt = new UnityEngine.Vector3(px, py, 0f);
                }
                BossProbe.Enabled = Config.Bind("Debug", "BossProbe", false, "Log player and boss animator clips and states at each test entry").Value;
                FightTrace.Enabled = Config.Bind("Debug", "FightTrace", false,
                    "With an AutoTestFilter, stay in the boss fight and log boss states, hits and parries").Value;
                FightTrace.Seconds = Config.Bind("Debug", "FightSeconds", 60f, "How long FightTrace records (real seconds)").Value;
                FightTrace.AutoParry = Config.Bind("Debug", "FightAutoParry", false,
                    "During FightTrace, use the game's developer auto parry (every parriable hit is parried)").Value;
                DoorProbe.Enabled = Config.Bind("Debug", "DoorProbe", false,
                    "During the auto test, log each scene's shut doors with their flag and the objects that refer to them").Value;
                gameObject.AddComponent<AutoTester>();
            }
            Log.LogInfo($"{PluginName} {PluginVersion} loaded");
        }

        private void OnDestroy() => Log.LogWarning("Plugin component destroyed");
    }
}
