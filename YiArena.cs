using System.Collections;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace NineSolsMemoryPractice
{
    /// <summary>
    /// Hub Yi's arena: Eigong's boss room entered through its own Battle Memories entry (SceneEntryButtons
    /// variant "Yi"). There the room's cutscenes do not play, Eigong is taken out, Yi spawns across from the
    /// player with Eigong's third phase music or the village battle's (at random), the room's push-away walls
    /// bound Yi, and beating Yi returns to the hub. A death goes through the game's own respawn, which keeps the variant.
    /// </summary>
    internal sealed class YiArena : MonoBehaviour
    {
        internal const string Scene = "A11_S0_Boss_YiGung";
        internal const string VariantName = "Yi";
        internal const string Music = "BGM_Boss_A11_P3";

        /// <summary>
        /// Themes the fight picks from at random: Yi's own (Eigong's third phase) and the village battle.
        /// Other bosses' themes are left out, as they belong to those bosses.
        /// </summary>
        internal static readonly string[] Themes = { Music, "BGM_EventBattle_A0_S7VillageInside" };
        private const float SpawnDelay = 0.5f;
        private const float SpawnDistance = 300f;
        private const float ReturnDelay = 3f;
        /// <summary>Seconds the screen takes to come up once Yi is there, and the longest it stays black for him.</summary>
        private const float UncoverTime = 0.2f, CoverMax = 5f;

        /// <summary>Arena x bounds: the camera's edge walls, which keep the player on screen (NaN: none).</summary>
        internal static float MinX = float.NaN;
        internal static float MaxX = float.NaN;

        private Object level;
        private float levelSince;
        private bool spawned;
        private float deadSince = -1f;
        private bool returning;
        private CameraBoundWalls camWalls;
        /// <summary>Walls this arena voted on: the boss fight's own vote went with Eigong.</summary>
        private CameraBoundWalls votedWalls;
        private float nextClear;
        /// <summary>The room's own intro, played with Yi standing in Eigong's place (null: none, or over).</summary>
        private SimpleCutsceneManager intro;
        private bool introDecided;
        private Animator dummy;
        private Renderer[] dummyShadows;
        /// <summary>The two behind Yi in the intro (null: none, or gone).</summary>
        private YiEscort escort;
        private float nextIntroShot;
        /// <summary>
        /// The screen is kept black after the room's own fade until Yi is made: making him stalls the game, which
        /// showed as a jerk at the start of each try.
        /// </summary>
        private bool covering;
        private float coveredAt, uncoverAt;
        private float longestFrame;
        /// <summary>Loads of the room so far (auto test).</summary>
        private static int entered;

        private static readonly AccessTools.FieldRef<SimpleCutsceneManager, bool> OnMissionRef =
            AccessTools.FieldRefAccess<SimpleCutsceneManager, bool>("_onMission");
        private static readonly System.Collections.Generic.HashSet<SimpleCutsceneManager> Skipped =
            new System.Collections.Generic.HashSet<SimpleCutsceneManager>();

        /// <summary>The room's intro is playing with Yi in Eigong's place.</summary>
        internal static bool IntroPlaying;

        internal static bool HasBounds => !float.IsNaN(MinX) && !float.IsNaN(MaxX);

        /// <summary>True in Eigong's room entered through the Yi entry.</summary>
        internal static bool Active
        {
            get
            {
                if (ScenePresets.ActiveKey != Scene + " (" + VariantName + ")" || Player.i == null
                    || !SingletonBehaviour<GameCore>.IsAvailable())
                {
                    return false;
                }
                var gl = SingletonBehaviour<GameCore>.Instance.gameLevel;
                return gl != null && gl.gameObject.scene.name == Scene;
            }
        }

        private void Update()
        {
            if (!Active)
            {
                covering = false;
                IntroPlaying = false;
                Unblock();
                if (level != null)
                {
                    level = null;
                    MinX = MaxX = float.NaN;
                }
                return;
            }
            var gl = SingletonBehaviour<GameCore>.Instance.gameLevel;
            if (gl != level)
            {
                // A new load of the room, the first entry or a respawn after a death
                level = gl;
                levelSince = Time.time;
                spawned = false;
                deadSince = -1f;
                returning = false;
                Unblock();
                camWalls = null;
                nextClear = 0f;
                intro = null;
                IntroPlaying = false;
                introDecided = false;
                dummy = null;
                dummyShadows = null;
                nextIntroShot = 5f;
                entered++;
                if (escort != null)
                {
                    Destroy(escort.gameObject);
                }
                Skipped.Clear();
                Plugin.Log.LogInfo("[YiArena] entered");
                covering = true;
                coveredAt = Time.unscaledTime;
                uncoverAt = -1f;
                longestFrame = 0f;
                YiRecolor.Preload();
            }
            ReadBounds();
            if (!introDecided)
            {
                // The first cutscene of the room is its intro: it plays, the camera's slow look down at the arena
                // and the music held back to its end, as it does for Eigong
                var c = Object.FindObjectsOfType<SimpleCutsceneManager>()
                    .FirstOrDefault(m => m.gameObject.scene.name == Scene && OnMissionRef(m) && m.playableDirector != null);
                if (c != null)
                {
                    intro = c;
                    introDecided = true;
                    Skipped.Add(c);
                    Plugin.Log.LogInfo($"[YiArena] intro {c.name} plays ({c.playableDirector.duration:F2}s)");
                    IntroPlaying = true;
                }
                else if (Time.time - levelSince >= SpawnDelay)
                {
                    introDecided = true;
                }
            }
            if (intro != null)
            {
                // Built from a copy of the player: not before the scene's transition has given the player's sprite
                // its material, or the copy has no body
                if (!spawned && Time.time - levelSince >= SpawnDelay
                    && Player.i.playerInput.currentStateType != PlayerInputStateType.GameCoreTransition)
                {
                    Begin();
                }
                if (OnMissionRef(intro))
                {
                    HideDummy();
                    if (Time.time - levelSince >= nextIntroShot && GetComponent<AutoTester>() != null)
                    {
                        // Auto test: the floor comes into view, Yi where Eigong stands, and his escort leaves
                        nextIntroShot = Time.time - levelSince + 0.5f;
                        string introDir = System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath, "mapshots", "yiarena");
                        System.IO.Directory.CreateDirectory(introDir);
                        ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(introDir, $"intro{entered}_{Time.time - levelSince:00.0}.png"));
                    }
                    if (Time.time >= nextClear)
                    {
                        nextClear = Time.time + 0.25f;
                        RemoveEigong(false);
                    }
                    return;
                }
                Plugin.Log.LogInfo($"[YiArena] intro ended at {Time.time - levelSince:F2}s, longest frame seen {longestFrame * 1000f:F0} ms");
                IntroPlaying = false;
                intro = null;
                if (escort != null)
                {
                    // Only after an intro cut short (StuckCutsceneFallback): they do not stay for the fight
                    escort.LeaveNow();
                }
                if (!spawned)
                {
                    Begin();
                }
                StartFight();
            }
            SkipCutscenes();
            if (Time.time >= nextClear)
            {
                // The skipped cutscenes' ends may bring Eigong or his dummy back: keep them out the whole time
                nextClear = Time.time + 0.25f;
                RemoveEigong(true);
                FollowYi();
                KeepListener();
            }
            if (!spawned)
            {
                if (Time.time - levelSince >= SpawnDelay)
                {
                    Begin();
                    StartFight();
                }
                return;
            }
            var yi = HubYi.Current;
            if (yi == null || returning)
            {
                return;
            }
            if (!yi.IsDead)
            {
                deadSince = -1f;
                return;
            }
            if (deadSince < 0f)
            {
                Unblock();
                deadSince = Time.time;
                Plugin.Log.LogInfo("[YiArena] Yi defeated");
            }
            else if (Time.time - deadSince >= ReturnDelay)
            {
                returning = true;
                Plugin.Log.LogInfo("[YiArena] returning to the hub");
                SingletonBehaviour<GameCore>.Instance.TeleportToSavePoint(ScriptableObjectSingleton<GameConfig>.Instance.memoryChallengeStartPoint);
            }
        }

        /// <summary>Holds the game's own black cover up until Yi is made, then lets it fade.</summary>
        private void LateUpdate()
        {
            if (!covering)
            {
                if (IntroPlaying)
                {
                    longestFrame = Mathf.Max(longestFrame, Time.unscaledDeltaTime);
                }
                return;
            }
            float now = Time.unscaledTime;
            // From the frame after the one Yi was made in, whose length would swallow the fade
            if (uncoverAt < 0f && (spawned || now - coveredAt >= CoverMax))
            {
                uncoverAt = float.MaxValue;
            }
            else if (uncoverAt == float.MaxValue)
            {
                uncoverAt = now;
            }
            float alpha = uncoverAt < 0f ? 1f : Mathf.Clamp01(1f - (now - uncoverAt) / UncoverTime);
            var cover = SingletonBehaviour<GameCore>.Instance.blackCover;
            cover.color = new Color(0f, 0f, 0f, alpha);
            covering = alpha > 0f;
            cover.gameObject.SetActive(covering);
            if (!covering)
            {
                Plugin.Log.LogInfo($"[YiArena] screen up {now - coveredAt:F2}s after the room loaded, intro at {Time.time - levelSince:F2}s");
            }
        }

        /// <summary>
        /// The skipped intro leaves the sound listener on GameCore at the world's origin, far from the fight, so
        /// sounds that fade with distance go unheard: put it back on the player, as the game does on entering a scene.
        /// </summary>
        private static readonly System.Reflection.FieldInfo ListenerField = AccessTools.Field(typeof(SoundManager), "audioListener");

        private static void KeepListener()
        {
            var core = SingletonBehaviour<GameCore>.Instance;
            // Read as a Component: its own type lives in a Wwise assembly the mod does not reference
            var listener = core.soundManager != null ? ListenerField.GetValue(core.soundManager) as Component : null;
            if (listener == null || Player.i == null || core.currentCoreState == GameCore.GameCoreState.ChangingScene)
            {
                return;
            }
            if (listener.transform.parent != Player.i.transform)
            {
                Plugin.Log.LogInfo($"[YiArena] sound listener back on the player (was on {(listener.transform.parent != null ? listener.transform.parent.name : "-")})");
                core.soundManager.SetListenerTarget(Player.i.transform);
            }
        }

        /// <summary>
        /// A cutscene of the room that starts is ended at once through the game's own skip (the timeline jumps to
        /// its end), so its end still hands the camera and the player's control back.
        /// </summary>
        private static void SkipCutscenes()
        {
            foreach (var c in Object.FindObjectsOfType<SimpleCutsceneManager>())
            {
                if (c.gameObject.scene.name == Scene && OnMissionRef(c) && c.playableDirector != null && Skipped.Add(c))
                {
                    Plugin.Log.LogInfo($"[YiArena] skipped cutscene {c.name}");
                    c.TrySkip();
                }
            }
        }

        /// <summary>
        /// Takes out every boss level monster of the room (Eigong), the cutscenes' Eigong dummies, and any boss
        /// health bar but Yi's (the skipped intro's end shows Eigong's).
        /// </summary>
        private static void RemoveEigong(bool dummies)
        {
            foreach (var bar in Object.FindObjectsOfType<UIBossHP>())
            {
                if (HubYi.Current != null && !HubYi.Current.IsDead && bar != HubYi.Current.HpUi && bar.gameObject.activeSelf)
                {
                    Plugin.Log.LogInfo($"[YiArena] hid boss bar {bar.name}");
                    bar.gameObject.SetActive(false);
                }
            }
            foreach (var a in dummies ? Object.FindObjectsOfType<Animator>() : new Animator[0])
            {
                if (a.name == "YiGung_Dummy" && a.gameObject.scene.name == Scene)
                {
                    Plugin.Log.LogInfo($"[YiArena] hid {a.name} at {a.transform.position.x:F0},{a.transform.position.y:F0}");
                    a.gameObject.SetActive(false);
                }
            }
            foreach (var m in Object.FindObjectsOfType<MonsterBase>())
            {
                if (m.monsterStat != null && m.monsterStat.monsterLevel >= MonsterLevel.MiniBoss && m.gameObject.activeSelf)
                {
                    Plugin.Log.LogInfo($"[YiArena] removed {m.name} ({m.monsterStat.monsterLevel}) at {m.transform.position.x:F0},{m.transform.position.y:F0}");
                    m.gameObject.SetActive(false);
                }
            }
        }

        /// <summary>
        /// Eigong's intro dummy, kept unseen while the intro plays: the timeline still drives it, so it is not
        /// taken out of the scene until the intro is over.
        /// </summary>
        private void HideDummy()
        {
            if (dummy == null)
            {
                dummy = Object.FindObjectsOfType<Animator>().FirstOrDefault(a => a.name == "YiGung_Dummy" && a.gameObject.scene.name == Scene);
            }
            if (dummy == null)
            {
                return;
            }
            foreach (var r in dummy.GetComponentsInChildren<Renderer>())
            {
                r.enabled = false;
            }
            if (dummyShadows == null)
            {
                // The room's shadow sprites under Eigong, on the floor and up his body: not his children
                float x = dummy.transform.position.x;
                dummyShadows = Object.FindObjectsOfType<SpriteRenderer>()
                    .Where(r => r.name == "Shadow" && r.gameObject.scene.name == Scene && Mathf.Abs(r.bounds.center.x - x) < 20f)
                    .ToArray<Renderer>();
                Plugin.Log.LogInfo($"[YiArena] intro hides {dummyShadows.Length} shadows of Eigong");
            }
            // Switched off whole: their own script turns a hidden renderer back on
            foreach (var r in dummyShadows)
            {
                if (r != null && r.gameObject.activeSelf)
                {
                    r.gameObject.SetActive(false);
                }
            }
        }

        /// <summary>Spawns Yi: in Eigong's place, held still, while the intro plays; else across from the player.</summary>
        private void Begin()
        {
            spawned = true;
            float t0 = Time.realtimeSinceStartup;
            var player = Player.i;
            float px = player.transform.position.x;
            if (intro != null)
            {
                HideDummy();
                float ix = dummy != null ? dummy.transform.position.x : px + SpawnDistance;
                var held = HubYi.Spawn(new Vector3(ix, player.transform.position.y, player.transform.position.z), true);
                Plugin.Log.LogInfo($"[YiArena] Yi spawned={held != null} held for the intro at x={ix:F0}, player x={px:F0}");
                if (held != null)
                {
                    escort = YiEscort.Begin(held, levelSince);
                }
                Plugin.Log.LogInfo($"[YiArena] made in {(Time.realtimeSinceStartup - t0) * 1000f:F0} ms");
                return;
            }
            ReadBounds();
            // Across from the player, on the side with more room
            float dir = 1f;
            if (HasBounds)
            {
                dir = MaxX - px >= px - MinX ? 1f : -1f;
            }
            float x = px + dir * SpawnDistance;
            if (HasBounds)
            {
                x = Mathf.Clamp(x, MinX + 60f, MaxX - 60f);
            }
            var yi = HubYi.Spawn(new Vector3(x, player.transform.position.y, player.transform.position.z));
            Plugin.Log.LogInfo($"[YiArena] Yi spawned={yi != null} at x={x:F0}, player x={px:F0}");
        }

        /// <summary>The fight starts: the walls hold the player on screen, the music starts and Yi moves.</summary>
        private void StartFight()
        {
            if (camWalls != null)
            {
                // Keep the player on screen as the boss fight does; Yi is held between the same walls
                camWalls.VoteBlockPlayer(this);
                votedWalls = camWalls;
                ReadBounds();
            }
            Plugin.Log.LogInfo($"[YiArena] bounds {MinX:F0}..{MaxX:F0} walls={(camWalls != null ? camWalls.name + " active=" + camWalls.isActiveAndEnabled + " at " + camWalls.transform.position.x.ToString("F0") : "none")}");
            if (HubYi.Current != null)
            {
                HubYi.Current.EndIntro();
            }
            string theme = Themes[YiRandom.Range(0, Themes.Length)];
            if (!PlayTheme(theme) && theme != Music)
            {
                PlayTheme(Music);
            }
        }

        /// <summary>Plays a theme as the fight's music; false when Wwise did not start it.</summary>
        private static bool PlayTheme(string theme)
        {
            try
            {
                uint id = PostTheme(theme);
                Plugin.Log.LogInfo($"[YiArena] music {theme} id={id}");
                return id != 0;
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogWarning($"[YiArena] music {theme}: {e.Message}");
                return false;
            }
        }

        private static uint PostTheme(string theme)
        {
            var ambience = SingletonBehaviour<ApplicationCore>.Instance.soundManager.ambienceManager;
            ambience.PlayAmbience(AmbienceManager.AmbienceType.BGM, theme, AmbienceManager.BGMLayerState.EventStat, 0f, 1f);
            var tracks = Traverse.Create(ambience).Field("_ambDic").GetValue<System.Collections.Generic.Dictionary<AmbienceManager.AmbienceType, AmbienceTrack>>();
            return Traverse.Create(tracks[AmbienceManager.AmbienceType.BGM]).Field("_playID").GetValue<uint>();
        }

        /// <summary>
        /// The camera's edge walls (CameraBoundWalls) follow the camera every frame and push the player back on
        /// screen; Yi is held between the same two walls.
        /// </summary>
        private void ReadBounds()
        {
            if (camWalls == null)
            {
                camWalls = Resources.FindObjectsOfTypeAll<CameraBoundWalls>().FirstOrDefault(w => w != null && w.gameObject.scene.name == Scene);
            }
            if (camWalls == null || !camWalls.isActiveAndEnabled || camWalls.leftWall == null || camWalls.rightWall == null
                || camWalls.leftWall.parentSolid == null || camWalls.rightWall.parentSolid == null)
            {
                MinX = MaxX = float.NaN;
                return;
            }
            MinX = camWalls.leftWall.parentSolid.bounds.max.x;
            MaxX = camWalls.rightWall.parentSolid.bounds.min.x;
        }

        private void Unblock()
        {
            if (votedWalls != null)
            {
                votedWalls.RevokeVoteBlockPlayer(this);
            }
            votedWalls = null;
        }

        internal static string TestResult = "";

        /// <summary>
        /// Auto test: the fight goes on for a while with the player standing still, then the player walks far
        /// left and back right, so the camera carries the fight along the room. Yi must stay on screen, within the
        /// camera walls of each moment; then Yi is beaten and the room must hand over to the hub.
        /// </summary>
        internal static IEnumerator Test()
        {
            var player = Player.i;
            if (HubYi.TestOnly.Split(',').Any(x => x.Trim() == "arenaduel"))
            {
                yield return HubYi.DuelDriver.Test();
                TestResult = "duel";
                yield break;
            }
            if (HubYi.TestOnly.Split(',').Any(x => x.Trim() == "arenadeath"))
            {
                // The player dies once: the room comes back with its intro, escort included
                int before = entered;
                yield return new WaitForSeconds(2f);
                player.health.RemoveInvincible(Plugin.Instance.GetComponent<AutoTester>());
                // Entered from the map, the entry is where a death comes back to; the auto test teleports without it
                SingletonBehaviour<ApplicationCore>.Instance.lastSaveTeleportPoint = SceneEntryButtons.EntryPoints
                    .First(e => e.sceneName == Scene && e.name.Contains("Variant"));
                // No damage number of its own: the health is taken down, then the game's own death runs
                player.health.CoughHurt(99999f);
                try
                {
                    player.health.Die();
                    player.DeadCheck();
                }
                catch (System.Exception ex)
                {
                    Plugin.Log.LogWarning($"[YiArena] test: death: {ex}");
                }
                for (float w = 0f; entered == before && w < 12f; w += Time.unscaledDeltaTime)
                {
                    yield return null;
                }
                Plugin.Log.LogInfo($"[YiArena] test: died, room loaded again={entered > before}");
                yield return new WaitForSecondsRealtime(7f);
                Plugin.Log.LogInfo($"[YiArena] test: escort after a death={FindObjectOfType<YiEscort>() != null}");
                yield return new WaitForSecondsRealtime(7f);
                Plugin.Log.LogInfo($"[YiArena] test: escort gone in the fight={FindObjectOfType<YiEscort>() == null}");
                player = Player.i;
                player.health.BecomeInvincible(Plugin.Instance.GetComponent<AutoTester>());
            }
            var yi = HubYi.Current;
            float t0 = Time.time;
            while (yi == null && Time.time - t0 < 5f)
            {
                yield return null;
                yi = HubYi.Current;
            }
            if (yi == null)
            {
                TestResult = "no Yi";
                yield break;
            }
            t0 = Time.time;
            while (yi.Held && Time.time - t0 < 15f)
            {
                yield return null;
            }
            Plugin.Log.LogInfo($"[YiArena] test: Yi released after {Time.time - t0:F2}s held={yi.Held}");
            string dir = System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath, "mapshots", "yiarena");
            System.IO.Directory.CreateDirectory(dir);
            int eigong = Object.FindObjectsOfType<MonsterBase>().Count(m => m.monsterStat != null && m.monsterStat.monsterLevel >= MonsterLevel.MiniBoss);
            float minYi = float.MaxValue, maxYi = float.MinValue;
            int frames = 0, outside = 0;
            float worst = 0f;
            int shot = 0;
            SoundLog.On = true;
            for (int s = 0; s < 16 && HubYi.Current == yi; s++)
            {
                // The player walks: left from 4 s to 9 s, right from 10 s to 15 s, and the camera follows
                if (s == 4 || s == 10 || s == 15)
                {
                    PlayerMoveMeter.SetHeld("Left", s == 4);
                    PlayerMoveMeter.SetHeld("Right", s == 10);
                    Plugin.Log.LogInfo($"[YiArena] test: player walks {(s == 4 ? "left" : s == 10 ? "right" : "no more")} from x={player.transform.position.x:F0}");
                }
                for (float t = 0f; t < 1f && HubYi.Current == yi; t += Time.deltaTime)
                {
                    float x = yi.transform.position.x;
                    minYi = Mathf.Min(minYi, x);
                    maxYi = Mathf.Max(maxYi, x);
                    if (HasBounds)
                    {
                        // Past the camera walls of this moment, with some slack for a frame of lag
                        float past = Mathf.Max(MinX - x, x - MaxX);
                        frames++;
                        if (past > 10f)
                        {
                            outside++;
                            worst = Mathf.Max(worst, past);
                        }
                    }
                    yield return null;
                }
                var cam = Resources.FindObjectsOfTypeAll<CameraBoundWalls>().FirstOrDefault(w => w != null && w.gameObject.scene.name == Scene);
                Plugin.Log.LogInfo($"[YiArena] test t={s + 1} cam x={(cam != null ? cam.transform.position.x : 0f):F0} bounds={MinX:F0}..{MaxX:F0} yi={yi.ModeName} x={yi.transform.position.x:F0} y={yi.transform.position.y:F0} player x={player.transform.position.x:F0} input={player.playerInput.currentStateType}");
                if (s == 2 || s == 10)
                {
                    ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(dir, $"fight{shot++}.png"));
                }
            }
            SoundLog.On = false;
            PlayerMoveMeter.SetHeld("Left", false);
            PlayerMoveMeter.SetHeld("Right", false);
            // Written before leaving the room: its bounds are cleared on the way out
            string fight = $"eigong={eigong} yiRange={minYi:F0}..{maxYi:F0} onScreen={(frames > 0 && outside == 0)} outside={outside}/{frames} worst={worst:F0}";
            yi.TestKill();
            string scene = SceneName();
            t0 = Time.time;
            while (Time.time - t0 < ReturnDelay + 10f && (scene = SceneName()) == Scene)
            {
                yield return null;
            }
            // Let the hub settle before the next entry
            yield return new WaitForSecondsRealtime(3f);
            scene = SceneName();
            TestResult = $"{fight} after={scene}";
            Plugin.Log.LogInfo($"[YiArena] test: {TestResult}");
        }

        /// <summary>
        /// The boss fight has the camera follow Eigong too, so it frames both fighters. With Eigong taken out
        /// his target stays where he stood and holds the camera half way: that target follows Yi instead.
        /// </summary>
        private static void FollowYi()
        {
            var yi = HubYi.Current;
            if (yi == null || !SingletonBehaviour<CameraManager>.IsAvailable())
            {
                return;
            }
            var cam = SingletonBehaviour<CameraManager>.Instance.camera2D;
            if (cam == null || cam.CameraTargets == null)
            {
                return;
            }
            var player = Player.i;
            foreach (var target in cam.CameraTargets)
            {
                var t = target?.TargetTransform;
                if (t == null || t == yi.transform || (player != null && t.IsChildOf(player.transform))
                    || t == SingletonBehaviour<CameraManager>.Instance.dummyFollowingTarget || t.gameObject.activeInHierarchy)
                {
                    continue;
                }
                Plugin.Log.LogInfo($"[YiArena] camera target {t.name} at {t.position.x:F0} (influence {target.TargetInfluenceH:F2},{target.TargetInfluenceV:F2}) now follows Yi");
                target.TargetTransform = yi.transform;
            }
        }

        private static string SceneName()
        {
            if (!SingletonBehaviour<GameCore>.IsAvailable() || SingletonBehaviour<GameCore>.Instance.gameLevel == null)
            {
                return "-";
            }
            return SingletonBehaviour<GameCore>.Instance.gameLevel.gameObject.scene.name;
        }

    }

    /// <summary>
    /// Eigong's own sounds in the intro he is taken out of (he draws his light sword late in it): not played.
    /// SoundManager.PlaySound(string, GameObject, callback), as SoundLog finds it.
    /// </summary>
    [HarmonyPatch]
    internal static class YiArenaIntroSounds
    {
        private static System.Reflection.MethodBase TargetMethod()
        {
            return AccessTools.GetDeclaredMethods(typeof(SoundManager)).First(m =>
            {
                var ps = m.GetParameters();
                return m.Name == "PlaySound" && ps.Length == 3 && ps[0].ParameterType == typeof(string) && ps[1].ParameterType == typeof(GameObject);
            });
        }

        private static bool Prefix(string soundName, ref uint __result)
        {
            if (!YiArena.IntroPlaying || soundName == null || !soundName.StartsWith("EnemySFX_YiGong"))
            {
                return true;
            }
            Plugin.Log.LogInfo($"[YiArena] intro sound of Eigong not played: {soundName}");
            __result = 0;
            return false;
        }
    }
}
