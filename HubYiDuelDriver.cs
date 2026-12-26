using System.Collections;
using System.Linq;
using UnityEngine;

namespace NineSolsMemoryPractice
{
    internal partial class HubYi
    {
        internal static KeyCode DuelKey = KeyCode.None;

        /// <summary>
        /// Hands the player to the duel bot (PlayerBot, style "duel") in Yi's arena, Eigong's room, and back, with a
        /// key. The fight is the real one: a death respawns in the room and the bot fights on, beating Yi returns to
        /// the hub, where the bot lets go. Pressed during the intro, the bot starts with the fight.
        /// </summary>
        internal sealed class DuelDriver : MonoBehaviour
        {
            private static DuelDriver instance;
            private bool on, fighting, wasDown;
            /// <summary>The Yi of the last fight that ended: the next one waits for a new Yi.</summary>
            private HubYi over;
            private int bouts;

            private void Awake()
            {
                instance = this;
            }

            private void Update()
            {
                if (DuelKey != KeyCode.None)
                {
                    bool down = Application.isFocused && (Spawner.GetAsyncKeyState(Spawner.VirtualKey(DuelKey)) & 0x8000) != 0;
                    if (down && !wasDown && (on || YiArena.Active))
                    {
                        Switch(!on);
                    }
                    wasDown = down;
                }
                if (!on)
                {
                    return;
                }
                if (!TeleportTabUnlock.InMemoryMode || InHub())
                {
                    Switch(false);
                    return;
                }
                var player = Player.i;
                if (!fighting && YiArena.Active && !YiArena.IntroPlaying && Current != null && Current != over && !Current.Held
                    && Current.mode != Mode.Dead && player.health.currentValue > 0f
                    && player.playerInput.currentStateType == PlayerInputStateType.Action)
                {
                    StartCoroutine(Fight(Current, player));
                }
            }

            private void Switch(bool to)
            {
                on = to;
                duelStop = !to;
                over = null;
                Plugin.Log.LogInfo($"[Duel] bot {(to ? "takes the player" : "lets go of the player")}");
            }

            /// <summary>Tests: every other fight without the caution.</summary>
            private static bool compare;

            private IEnumerator Fight(HubYi boss, Player player)
            {
                fighting = true;
                bouts++;
                careless = compare && bouts % 2 == 1;
                var st = new DuelStats();
                // Plugged in for each fight anew: the room is loaded again after a death
                FakePlayer.Attach();
                Plugin.Log.LogInfo($"[Duel] ===== arena bout {bouts} player hp={player.health.currentValue:F0} yi hp={boss.hp:F0}{(careless ? " careless" : "")}");
                try
                {
                    yield return Duel(boss, player, st, float.MaxValue);
                }
                finally
                {
                    ReleaseAll();
                    FakePlayer.Detach();
                    fighting = false;
                }
                bool died = player == null || player.health.currentValue <= 0f;
                string end = boss != null && boss.mode == Mode.Dead ? "BOT WINS" : died ? "YI WINS" : duelStop ? "HANDED BACK" : "GONE";
                if (!duelStop)
                {
                    over = boss;
                }
                Plugin.Log.LogInfo($"[Duel] arena bout {bouts}: {end} in {st.Time:F0}s, yi hp left {(boss != null ? Mathf.Max(0f, boss.hp) : 0f):F0}, bot dealt {st.Dealt:F0} took {st.Taken:F0}");
            }

            /// <summary>
            /// Auto test "arenaduel" ("duels=N", 2 by default): real fights in the arena, deaths and respawns included,
            /// then the player is handed back. Logs how long either fighter stood by a wall of the room. "yihp=N" keeps
            /// Yi at that health with no potions left, "compare" leaves his low health caution out of every other fight.
            /// </summary>
            internal static IEnumerator Test()
            {
                int want = 2;
                var many = TestOnly.Split(',').Select(x => x.Trim()).FirstOrDefault(x => x.StartsWith("duels="));
                if (many != null && int.TryParse(many.Substring(6), out int n))
                {
                    want = n;
                }
                var low = TestOnly.Split(',').Select(x => x.Trim()).FirstOrDefault(x => x.StartsWith("yihp="));
                float keep = low != null && float.TryParse(low.Substring(5), out float k) ? k : 0f;
                compare = TestOnly.Split(',').Any(x => x.Trim() == "compare");
                Player.i.health.RemoveInvincible(Plugin.Instance.GetComponent<AutoTester>());
                // Entered from the map, the entry is where a death comes back to; the auto test teleports without it
                SingletonBehaviour<ApplicationCore>.Instance.lastSaveTeleportPoint = SceneEntryButtons.EntryPoints
                    .First(e => e.sceneName == YiArena.Scene && e.name.Contains("Variant"));
                testEase = true;
                instance.bouts = 0;
                instance.Switch(true);
                float fought = 0f, byWall = 0f, t0 = Time.unscaledTime;
                while (instance.on && (instance.bouts < want || instance.fighting) && Time.unscaledTime - t0 < 240f * want)
                {
                    if (instance.fighting && Current != null && Player.i != null)
                    {
                        fought += Time.deltaTime;
                        if (keep > 0f && Current.mode != Mode.Dead)
                        {
                            Current.hp = keep;
                            Current.potions = 0;
                        }
                        byWall += NearWall(Player.i.transform.position) || NearWall(Current.transform.position) ? Time.deltaTime : 0f;
                    }
                    yield return null;
                }
                // The last death's respawn and the fight after it: the bot starts, then is told to let go
                t0 = Time.unscaledTime;
                while (instance.on && !instance.fighting && Time.unscaledTime - t0 < 40f)
                {
                    yield return null;
                }
                yield return new WaitForSecondsRealtime(3f);
                if (instance.on)
                {
                    instance.Switch(false);
                }
                yield return new WaitForSecondsRealtime(2f);
                testEase = false;
                compare = careless = false;
                Plugin.Log.LogInfo($"[Duel] ===== arena test: {instance.bouts} bouts, by a wall {byWall:F0}s of {fought:F0}s, pad off={!FakePlayer.Active} fighting={instance.fighting}");
            }

            private static bool NearWall(Vector3 at)
            {
                var eye = new Vector2(at.x, at.y + WallRayHeight);
                return Physics2D.Raycast(eye, Vector2.right, 60f, Player.i.solid_layer).collider != null
                    || Physics2D.Raycast(eye, Vector2.left, 60f, Player.i.solid_layer).collider != null;
            }
        }
    }
}
