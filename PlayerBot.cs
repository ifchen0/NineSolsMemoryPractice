using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using B = NineSolsMemoryPractice.FakePlayer.Button;

namespace NineSolsMemoryPractice
{
    /// <summary>
    /// Test only (phase "bot", or "bot=skilled" / "bot=random", "botsec=N" for the seconds of each style): the
    /// player is played by a bot through the virtual pad against Yi's full AI, to cover by numbers the action
    /// chains no prediction or recording reaches. After each action the bot picks the next one among those the
    /// player's rules allow at that moment (roll cooldown, one air jump and one air roll a jump, a held charge
    /// rules out swings), at a random delay, so chains like roll + palm at 0.22 s come up as well as clumsy ones.
    /// - skilled: weighted toward how good players play (a charge held early and let go in reach, rolls and hops
    ///   to close in, a lot of time in the air with air jumps, air rolls and drifting, swings only up close).
    /// - random: every legal action alike, to find what Yi has no answer for.
    /// - tank: as skilled, with Yi's health kept high (he trades hits on 無懼玉 there).
    /// - kite: as skilled, keeping away from Yi (the charge and the arrow from range), for the sniping.
    /// - duel: reacts to what Yi does and fights to the end, "duels=N" bouts, nobody topped up (see Duel).
    /// "piercing" in the test items puts 穿雲箭 in hand for the run.
    /// Logs "[Bot] act" per action and "[Bot] STUCK" when Yi stays in one mode too long; health is topped up on
    /// both sides so the play goes on (Yi kept at full strength, never killed).
    /// </summary>
    internal partial class HubYi
    {
        private sealed class BotState
        {
            internal bool Ground, Holding, Full, CanRoll, CanAirJump;
            internal float Dx, Dy, Dist, Chi;
            internal int Toward;
            internal string Last = "";
            /// <summary>"duel": the roll away to drink is spent for this potion; it was just made; the potions left then.</summary>
            internal bool DrinkRolled, AfterDrinkRoll;
            internal float Potions = -1f;
        }

        private static IEnumerator PlayerBotTest(HubYi boss, Player player, PlayerParryState parry)
        {
            Plugin.Log.LogInfo("[HubYi] ===== test phase bot");
            var items = TestOnly.Split(',').Select(x => x.Trim()).ToList();
            string item = items.First(x => x.StartsWith("bot") && !x.StartsWith("botsec"));
            var styles = item.Contains("=") ? item.Substring(item.IndexOf('=') + 1).Split('|') : new[] { "skilled", "random" };
            float seconds = 90f;
            var sec = items.FirstOrDefault(x => x.StartsWith("botsec="));
            if (sec != null && float.TryParse(sec.Substring(7), out float s))
            {
                seconds = s;
            }
            bool oldAuto = parry != null && parry.AutoParry;
            if (parry != null)
            {
                parry.AutoParry = false;
            }
            FakePlayer.Attach();
            var home = player.transform.position;
            // "piercing": 穿雲箭 in hand for the whole run (the counter stance Yi takes for it)
            var weapons = player.weaponDataCollection;
            var savedWeapon = weapons != null ? weapons.current : null;
            if (items.Contains("piercing") && weapons != null)
            {
                var piercing = weapons.currentAcquiredList.FirstOrDefault(w => w != null && w.name.Contains("穿雲"));
                if (piercing != null)
                {
                    weapons.SetCurrent(piercing);
                }
            }
            try
            {
                foreach (var style in styles)
                {
                    if (style == "duel")
                    {
                        // Spawns its own Yi each bout: the test's one is gone after it, so it comes last
                        yield return DuelBouts(player, items);
                        yield break;
                    }
                    if (Current != boss)
                    {
                        yield break;
                    }
                    ReleaseAll();
                    boss.EndPattern("bot reset");
                    boss.ToIdle(0.3f);
                    player.health.GainFull();
                    player.chiContainer.GainFull();
                    // "tank": played as skilled with Yi's health high, where he trades on 無懼玉
                    float hpFloor = style == "tank" ? 0.75f : 0.35f;
                    boss.hp = MaxHp * (style == "tank" ? 0.8f : 0.45f);
                    player.transform.position = home;
                    boss.transform.position = new Vector3(home.x + 250f, boss.groundY, boss.transform.position.z);
                    yield return new WaitForSeconds(0.5f);
                    Plugin.Log.LogInfo($"[Bot] ===== style {style} for {seconds:F0}s");
                    float t0 = Time.time;
                    var keeper = boss.StartCoroutine(BotKeeper(boss, player, () => Time.time - t0 < seconds, hpFloor));
                    var st = new BotState();
                    int acts = 0;
                    while (Current == boss && Time.time - t0 < seconds)
                    {
                        BotRead(boss, player, st);
                        var chains = style == "kite" ? KiteChains : BotChains;
                        float chainRate = style == "kite" ? ChainRateKite : style != "random" ? ChainRateSkilled : ChainRateRandom;
                        string tpl = YiRandom.Value < chainRate ? chains[YiRandom.Range(0, chains.Length)] : null;
                        // A chain whose first step the rules rule out now (no roll yet, a charge already held) is
                        // not started
                        if (tpl != null && BotAction(boss, player, st, tpl.Split(' ')[0].Split('@')[0]) == null)
                        {
                            tpl = null;
                        }
                        if (tpl != null)
                        {
                            int[] count = { 0 };
                            yield return BotChain(boss, player, st, tpl, count);
                            acts += count[0];
                        }
                        else if (st.Chi >= 1f && boss.TalismanOnMe && YiRandom.Value < 0.5f)
                        {
                            // The talisman on Yi: set off now and then, at a random level
                            yield return BotStep(boss, player, st, "detonate", "");
                            acts++;
                        }
                        else
                        {
                            BotRead(boss, player, st);
                            var (name, run) = BotPick(player, st, style);
                            acts++;
                            LogAct(boss, player, st, name, "");
                            st.Last = name;
                            yield return run;
                        }
                        float gap = style != "random" ? YiRandom.Range(0f, 0.25f) : YiRandom.Range(0f, 0.4f);
                        float g0 = Time.time;
                        while (Time.time - g0 < gap)
                        {
                            yield return null;
                        }
                    }
                    boss.StopCoroutine(keeper);
                    ReleaseAll();
                    Plugin.Log.LogInfo($"[Bot] ===== style {style} done: {acts} actions");
                }
            }
            finally
            {
                ReleaseAll();
                FakePlayer.Detach();
                if (savedWeapon != null)
                {
                    weapons.SetCurrent(savedWeapon);
                }
                if (parry != null)
                {
                    parry.AutoParry = oldAuto;
                }
                Plugin.Log.LogInfo("[Bot] done");
            }
        }

        // Share of the picks that are a whole chain from BotChains instead of one action
        private const float ChainRateSkilled = 0.35f, ChainRateRandom = 0.2f, ChainRateKite = 0.2f;

        /// <summary>The kite style's chains: away from Yi, the charge or the arrow from range.</summary>
        private static readonly string[] KiteChains =
        {
            "hold roll- waitfull release",
            "hold walk-@0.2 waitfull release",
            "arrow roll-@0.1",
            "roll- hop-@0.27 roll-@0.05",
            "hold roll- hop-@0.27 waitfull release",
        };

        /// <summary>
        /// Chains good players use, written out step by step: each step is an action (as in BotAction) and the
        /// wait before it ("@0.2", jittered by a quarter either way; a few frames when none). "+" and "-" are
        /// toward and away from Yi when the step comes, so a step after passing over Yi turns back at him. A
        /// step the rules do not allow at its moment (no roll yet, not on the ground) ends the chain there.
        /// </summary>
        private static readonly string[] BotChains =
        {
            // Charge first, closed in with roll, hop, roll, let go in reach
            "hold roll+ hop+@0.27 roll+@0.05 waitfull release",
            "hold roll+ waitfull release",
            "hold roll+ hop+@0.27 jump+@0.3 waitfull release",
            // The talisman palm as the last step of a fast approach
            "roll+ palm@0.2",
            "roll+ hop+@0.27 roll+@0.05 palm@0.2",
            "roll- hop+@0.27 roll+@0.05 palm@0.2",
            // Over Yi in the air, turn, the air palm or a slash at his back
            "jump+ airroll+@0.2 drift+@0.05 airpalm@0.05",
            "jump+ airjump+@0.25 airroll+@0.1 swing@0.05",
            "jump+ airroll+@0.2 kick@0.1",
            // A long stay in the air, drifting both ways
            "jump0 airjump+@0.3 drift- drift+ airroll+ fall",
            "jump- airjump+@0.25 drift+ airroll+@0.1 airpalm@0.1",
            "hold jump+ airjump+@0.25 drift- land waitfull release",
            // Parry with the charge held, roll through, let go turned
            "hold parry@0.4 roll+@0.15 release@0.05",
            "hold parry@0.3 parry@0.35 waitfull release",
            "hold walk-@0.2 roll+ waitfull release",
            // Palm, wait for it to stick, set it off
            "palm waitstick detonate@0.1",
            "roll+ palm@0.2 waitstick detonate@0.05",
            // Up close
            "swing swing@0.32 swing@0.32",
            "roll+ swing@0.2",
            "parry@0.0 swing@0.15 swing@0.32",
            // From far
            "arrow roll-@0.1",
            "arrow roll+@0.15 palm@0.2",
        };

        /// <summary>Runs one chain from BotChains, ending it at the first step the rules do not allow.</summary>
        private static IEnumerator BotChain(HubYi boss, Player player, BotState st, string tpl, int[] count)
        {
            Plugin.Log.LogInfo($"[Bot] {Time.time:F2} chain {tpl}");
            var steps = tpl.Split(' ');
            for (int i = 0; i < steps.Length; i++)
            {
                string step = steps[i];
                float gap = 0.03f;
                int at = step.IndexOf('@');
                if (at >= 0)
                {
                    float.TryParse(step.Substring(at + 1), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out gap);
                    step = step.Substring(0, at);
                }
                float wait = gap * YiRandom.Range(0.75f, 1.25f);
                float w0 = Time.time;
                while (Time.time - w0 < wait)
                {
                    yield return null;
                }
                BotRead(boss, player, st);
                var run = BotAction(boss, player, st, step);
                if (run == null)
                {
                    Plugin.Log.LogInfo($"[Bot] {Time.time:F2} chain ends at {step} ({i + 1}/{steps.Length}): not allowed now");
                    yield break;
                }
                count[0]++;
                LogAct(boss, player, st, step, $" step={i + 1}/{steps.Length}");
                st.Last = step;
                yield return run;
            }
        }

        private static IEnumerator BotStep(HubYi boss, Player player, BotState st, string step, string tag)
        {
            BotRead(boss, player, st);
            var run = BotAction(boss, player, st, step);
            if (run == null)
            {
                yield break;
            }
            LogAct(boss, player, st, step, tag);
            st.Last = step;
            yield return run;
        }

        private static void LogAct(HubYi boss, Player player, BotState st, string name, string tag)
        {
            Plugin.Log.LogInfo($"[Bot] {Time.time:F2} act {name} p={player.CurrentStateType}{(st.Ground ? "" : " air")} dx={st.Dx:F0} dy={st.Dy:F0}{(st.Holding ? (st.Full ? " hold=full" : $" hold={player.AttackChargedTimer:F2}") : "")} chi={st.Chi:F0} yi={boss.ModeName}{tag}");
        }

        /// <summary>One named action when the player's rules allow it now, else null.</summary>
        private static IEnumerator BotAction(HubYi boss, Player player, BotState st, string name)
        {
            int t = st.Toward;
            int dir = name.EndsWith("+") ? t : name.EndsWith("-") ? -t : 0;
            string bare = name.TrimEnd('+', '-', '0');
            bool g = st.Ground;
            switch (bare)
            {
                case "walk":
                    return g ? BotWalk(dir, YiRandom.Range(0.15f, 0.4f)) : null;
                case "drift":
                    return !g ? BotWalk(dir, YiRandom.Range(0.1f, 0.3f)) : null;
                case "roll":
                    return g && st.CanRoll ? BotRoll(dir) : null;
                case "airroll":
                    return !g && st.CanRoll ? BotRoll(dir) : null;
                case "hop":
                    return g ? BotJump(dir, 0f) : null;
                case "jump":
                    return g ? BotJump(dir, YiRandom.Range(0.15f, 0.35f)) : null;
                case "airjump":
                    return st.CanAirJump ? BotAirJump(dir) : null;
                case "fall":
                    return !g ? BotFall() : null;
                case "land":
                    return BotUntil(() => player.IsOnGround, 1.2f);
                case "parry":
                case "airparry":
                    return BotTap(B.Parry, 0, 0.05f);
                case "palm":
                case "airpalm":
                    return st.Chi >= 1f ? BotTap(B.Foo, t, 0.05f) : null;
                case "waitstick":
                    return BotUntil(() => boss.TalismanOnMe, 0.5f);
                case "detonate":
                    return st.Chi >= 1f && boss.TalismanOnMe ? BotTap(B.Foo, 0, YiRandom.Range(0.3f, 1.3f)) : null;
                case "hold":
                    return !st.Holding ? BotHold() : null;
                case "waitfull":
                    return st.Holding ? BotUntil(() => player.AttackChargedTimer >= 999f, 1.6f) : null;
                case "release":
                    return st.Holding ? BotRelease(t) : null;
                case "swing":
                    return !st.Holding ? BotTap(B.Attack, dir != 0 ? dir : t, 0.05f) : null;
                case "kick":
                    return !g && !st.Holding && player.mainAbilities.DownAttack.IsActivated ? BotKick() : null;
                case "arrow":
                    return g ? BotTap(B.Arrow, t, 0.05f) : null;
                case "wait":
                    return BotWait(YiRandom.Range(0.1f, 0.4f));
            }
            return null;
        }

        private static IEnumerator BotUntil(Func<bool> done, float max)
        {
            float t0 = Time.time;
            while (!done() && Time.time - t0 < max)
            {
                yield return null;
            }
        }

        private static void ReleaseAll()
        {
            FakePlayer.Stick(0f);
            foreach (B b in Enum.GetValues(typeof(B)))
            {
                FakePlayer.Set(b, false);
            }
        }

        /// <summary>Health on both sides kept up, the player's chi too now and then; Yi stuck in one mode is logged.</summary>
        private static IEnumerator BotKeeper(HubYi boss, Player player, Func<bool> on, float hpFloor)
        {
            string lastMode = "";
            float modeFrom = Time.time;
            bool stuckLogged = false;
            float chiAt = Time.time;
            while (on() && Current == boss)
            {
                if (player.health.currentValue < player.health.maxHealth.Value * 0.4f)
                {
                    player.health.GainFull();
                }
                // Full strength and never killed (one hit is far less than this)
                boss.hp = Mathf.Max(boss.hp, MaxHp * hpFloor);
                if (Time.time - chiAt > 6f)
                {
                    chiAt = Time.time;
                    player.chiContainer.GainFull();
                }
                string m = boss.ModeName;
                // The air plan's name and the attack clip are part of ModeName: stuck means the same mode name
                if (m != lastMode)
                {
                    lastMode = m;
                    modeFrom = Time.time;
                    stuckLogged = false;
                }
                else if (!stuckLogged && Time.time - modeFrom > 4f)
                {
                    stuckLogged = true;
                    Plugin.Log.LogWarning($"[Bot] {Time.time:F2} STUCK yi in {m} for 4s at dx={player.transform.position.x - boss.transform.position.x:F0} {boss.BlitzState}");
                }
                yield return null;
            }
        }

        private static void BotRead(HubYi boss, Player player, BotState st)
        {
            st.Ground = player.IsOnGround;
            st.Holding = FakePlayer.IsDown(B.Attack);
            st.Full = player.AttackChargedTimer >= 999f;
            st.Dx = boss.transform.position.x - player.transform.position.x;
            st.Dy = player.transform.position.y - boss.groundY;
            st.Dist = Mathf.Abs(st.Dx);
            st.Toward = st.Dx >= 0f ? 1 : -1;
            st.Chi = player.chiContainer.Value;
            st.CanRoll = player.rollCooldownTimer <= 0f && (st.Ground || player.airDodgeCount == 0);
            st.CanAirJump = !st.Ground && player.airJumpCount == 0 && player.mainAbilities.AirJumpAbility.IsActivated;
        }

        /// <summary>The next action among those the player's rules allow now, weighted by style.</summary>
        private static (string name, IEnumerator run) BotPick(Player player, BotState st, string style)
        {
            bool skilled = style != "random";
            var opts = new List<(string name, float w, Func<IEnumerator> run)>();
            int t = st.Toward;
            void Add(string name, float skilledW, Func<IEnumerator> run)
            {
                float w = skilled ? skilledW : 1f;
                if (w > 0f)
                {
                    opts.Add((name, w, run));
                }
            }
            bool far = st.Dist > 180f, close = st.Dist < 80f;
            if (st.Ground)
            {
                Add("walk+", far ? 2f : 1f, () => BotWalk(t, YiRandom.Range(0.15f, 0.6f)));
                Add("walk-", close ? 1.5f : 0.6f, () => BotWalk(-t, YiRandom.Range(0.15f, 0.5f)));
                if (st.CanRoll)
                {
                    Add("roll+", far ? 3f : 1.5f, () => BotRoll(t));
                    Add("roll-", close ? 1.5f : 0.5f, () => BotRoll(-t));
                }
                // A hop right after a roll clears the cooldown for the next one
                bool afterRoll = st.Last.StartsWith("roll") || st.Last.StartsWith("airroll");
                Add("hop+", afterRoll ? 4f : 1f, () => BotJump(t, 0f));
                Add("hop-", 0.4f, () => BotJump(-t, 0f));
                Add("jump+", 2f, () => BotJump(t, YiRandom.Range(0.15f, 0.35f)));
                Add("jump0", 1f, () => BotJump(0, YiRandom.Range(0.15f, 0.35f)));
                Add("jump-", 1f, () => BotJump(-t, YiRandom.Range(0.15f, 0.35f)));
                Add("parry", close ? 2f : 0.5f, () => BotTap(B.Parry, 0, 0.05f));
                Add("wait", 0.8f, () => BotWait(YiRandom.Range(0.1f, 0.4f)));
                Add("arrow", 0.3f, () => BotTap(B.Arrow, t, 0.05f));
                if (st.Chi >= 1f)
                {
                    Add("palm", st.Dist < 140f ? (afterRoll ? 4f : 2f) : 0.3f, () => BotTap(B.Foo, t, 0.05f));
                }
            }
            else
            {
                Add("drift+", 1.5f, () => BotWalk(t, YiRandom.Range(0.1f, 0.3f)));
                Add("drift-", 1.2f, () => BotWalk(-t, YiRandom.Range(0.1f, 0.3f)));
                Add("fall", 0.8f, () => BotFall());
                if (st.CanAirJump)
                {
                    Add("airjump+", 2.5f, () => BotAirJump(t));
                    Add("airjump-", 1.5f, () => BotAirJump(-t));
                }
                if (st.CanRoll)
                {
                    Add("airroll+", 2.5f, () => BotRoll(t));
                    Add("airroll-", 1.5f, () => BotRoll(-t));
                }
                if (st.Chi >= 1f)
                {
                    Add("airpalm", st.Dist < 140f ? 2f : 0.3f, () => BotTap(B.Foo, t, 0.05f));
                }
                Add("airparry", 0.5f, () => BotTap(B.Parry, 0, 0.05f));
            }
            if (!st.Holding)
            {
                // A charge held early is the good player's habit; swings only close
                Add("hold", !close ? 3f : 1f, () => BotHold());
                Add("swing", close ? 3f : 0.3f, () => BotTap(B.Attack, t, 0.05f));
                if (!st.Ground && player.mainAbilities.DownAttack.IsActivated)
                {
                    Add("kick", st.Dist < 60f ? 2f : 0.3f, () => BotKick());
                }
            }
            else
            {
                float reach = 180f;
                Add("release", st.Full && st.Dist < reach ? 6f : st.Full ? 0.3f : 0.1f, () => BotRelease(t));
            }
            if (style == "kite")
            {
                // Keeps away: away from Yi when close, the charge and the arrow from range
                for (int i = 0; i < opts.Count; i++)
                {
                    var o = opts[i];
                    opts[i] = (o.name, o.w * KiteWeight(o.name, st), o.run);
                }
            }
            float total = opts.Sum(o => o.w);
            float r = YiRandom.Value * total;
            foreach (var o in opts)
            {
                r -= o.w;
                if (r <= 0f)
                {
                    return (o.name, o.run());
                }
            }
            var last = opts[opts.Count - 1];
            return (last.name, last.run());
        }

        private static float KiteWeight(string name, BotState st)
        {
            if (st.Dist < 170f)
            {
                if (name.EndsWith("-"))
                {
                    return 4f;
                }
                if (name.EndsWith("+"))
                {
                    return 0.3f;
                }
                return name == "swing" || name == "palm" ? 0.5f : 1f;
            }
            switch (name)
            {
                case "hold":
                case "wait":
                    return 2f;
                case "release":
                    return st.Dist < 190f ? 2f : 0.5f;
                case "arrow":
                    return 4f;
            }
            return name.EndsWith("+") && st.Dist < 260f ? 0.3f : 1f;
        }

        private static IEnumerator BotWalk(int dir, float seconds)
        {
            FakePlayer.Stick(dir);
            float t0 = Time.time;
            while (Time.time - t0 < seconds)
            {
                yield return null;
            }
            FakePlayer.Stick(0f);
        }

        private static IEnumerator BotRoll(int dir)
        {
            FakePlayer.Stick(dir);
            yield return FakePlayer.Press(B.Dodge);
            FakePlayer.Stick(0f);
        }

        /// <summary>A jump held this long (0 = a hop), steering the given way.</summary>
        private static IEnumerator BotJump(int dir, float hold)
        {
            FakePlayer.Stick(dir);
            FakePlayer.Set(B.Jump, true);
            float t0 = Time.time;
            yield return null;
            yield return null;
            while (Time.time - t0 < hold)
            {
                yield return null;
            }
            FakePlayer.Set(B.Jump, false);
            yield return null;
        }

        private static IEnumerator BotAirJump(int dir)
        {
            FakePlayer.Stick(dir);
            yield return FakePlayer.Press(B.Jump, YiRandom.Range(0.05f, 0.3f));
        }

        private static IEnumerator BotTap(B b, int dir, float seconds)
        {
            if (dir != 0)
            {
                FakePlayer.Stick(dir);
            }
            yield return FakePlayer.Press(b, seconds);
        }

        /// <summary>
        /// A parry facing the way given. On the ground one with the back to the hit stops nothing, and the game turns the
        /// player a frame after the stick: pressed together, the parry went the old way.
        /// </summary>
        private static IEnumerator BotParry(Player player, int dir)
        {
            FakePlayer.Stick(dir);
            for (int i = 0; i < 3 && (int)player.Facing != dir && player.CurrentStateType == PlayerStateType.Normal; i++)
            {
                yield return null;
            }
            yield return FakePlayer.Press(B.Parry, 0.05f);
        }

        private static IEnumerator BotHold()
        {
            // Attack stays down until a "release"
            FakePlayer.Set(B.Attack, true);
            yield return null;
            yield return null;
        }

        private static IEnumerator BotRelease(int dir)
        {
            FakePlayer.Stick(dir);
            FakePlayer.Set(B.Attack, false);
            yield return null;
            yield return null;
            FakePlayer.Stick(0f);
        }

        private static IEnumerator BotKick()
        {
            FakePlayer.Stick(0f, -1f);
            yield return null;
            yield return FakePlayer.Press(B.Attack);
            FakePlayer.Stick(0f);
        }

        private static IEnumerator BotWait(float seconds)
        {
            FakePlayer.Stick(0f);
            float t0 = Time.time;
            while (Time.time - t0 < seconds)
            {
                yield return null;
            }
        }

        private static IEnumerator BotFall()
        {
            FakePlayer.Stick(0f);
            float t0 = Time.time;
            var p = Player.i;
            while (Time.time - t0 < 0.4f && p != null && !p.IsOnGround)
            {
                yield return null;
            }
        }

        // ---- Style "duel": a bot that reacts, fought to the end ----

        /// <summary>What the duel bot sees Yi do: only what shows on the screen, never his plans.</summary>
        private enum Cue { None, Swing1, Swing2, Swing3, DashSlash, Glow, FullGlow, Charged, Palm, Talisman, AirHit, Guard, Drink, Hurt, Down, RollIn }

        // At full strength from the first second, unlike Yi, who eases off at high health: the bot is the weaker
        // side, as it has only what the player's buttons can do. It sees as fast as Yi does, no faster.
        private const float DuelReactMin = ReactMin, DuelReactMax = ReactMax;
        // How long before the hit a foreseen parry is pressed: inside AccurateWindow
        private const float DuelLeadMin = 0.02f, DuelLeadMax = 0.11f;
        // A bout with no winner by then is a draw
        private const float DuelMax = 180f;

        private static bool duelOn;
        private static bool duelLost;
        /// <summary>The bot is to let go of the player (DuelDriver).</summary>
        private static bool duelStop;

        private static bool DuelOver(HubYi boss, Player player)
        {
            return boss == null || Current != boss || boss.mode == Mode.Dead || duelLost || duelStop || player == null || player.health.currentValue <= 0f;
        }

        /// <summary>The hit that would kill the player ends the bout instead, so no death or respawn is played.</summary>
        [HarmonyLib.HarmonyPatch(typeof(PlayerHealth), nameof(PlayerHealth.ReceiveDamage))]
        [HarmonyLib.HarmonyPriority(HarmonyLib.Priority.First)]
        private static class DuelDamagePatch
        {
            private static bool Prefix(PlayerHealth __instance, DamageDealer damageDealer, ref bool __result)
            {
                var player = Player.i;
                if (!duelOn || damageDealer == null || player == null || __instance.IsInvincible)
                {
                    return true;
                }
                if (duelLost)
                {
                    __result = false;
                    return false;
                }
                // As ReceiveDamage works it out
                if (player.CurrentStateType == PlayerStateType.FooExplode && player.mainAbilities.EndureFooExplodeJade.IsActivated)
                {
                    return true;
                }
                float dmg = ScriptableObjectSingleton<GameConfig>.Instance.PlayerDefenseDamageGlobalRatio(damageDealer.DamageAmount);
                float left = __instance.currentValue;
                if (player.mainAbilities.EndureDamageJade.IsActivated)
                {
                    // Part of it comes off first as internal injury, which leaves at least 1
                    float asInternal = dmg * __instance.HurtAndInternalInjuryRatio.Value;
                    left = Mathf.Max(1f, left - asInternal);
                    dmg -= asInternal;
                }
                if (dmg < left)
                {
                    return true;
                }
                duelLost = true;
                __result = false;
                return false;
            }
        }

        /// <summary>
        /// Yi's own combo, not the player's: a swing follows 0.26 s after the last, and reaches the player 0.11 s in, the
        /// third 0.25 (measured in 32 bot fights 2026-12-26; the damage comes 3 frames later). Out of a roll through
        /// the player he swings 0.27 s after its start.
        /// </summary>
        private const float YiSwingGap = 0.26f, YiSwingHits = 0.11f, YiThirdHits = 0.25f, YiRollToSwing = 0.27f;

        /// <summary>How often a parry is guessed at with Yi close, and with him running in or just landed.</summary>
        private const float DuelGuessRate = 0.4f, DuelGuessRush = 0.6f;

        /// <summary>A roll that starts at the player from close: it ends behind them.</summary>
        private bool RollsAtPlayer
        {
            get
            {
                var p = Player.i;
                float dx = p != null ? p.transform.position.x - moveOrigin.x : 0f;
                return move == "Dash" && dx * moveFacing > 0f && Mathf.Abs(dx) < 90f;
            }
        }

        private Cue CueNow()
        {
            switch (mode)
            {
                case Mode.Attack:
                    return playing == "Attack1" ? Cue.Swing1 : playing == "Attack2" ? Cue.Swing2 : playing == "AttackCharged" ? Cue.Charged : Cue.Swing3;
                case Mode.Move:
                    return moveHash == AirChargeHash ? Cue.Charged : move == "DashAttack" ? Cue.DashSlash : RollsAtPlayer ? Cue.RollIn : Cue.None;
                case Mode.Air:
                    return moveHash == AirChargeHash ? Cue.Charged : airAction == KickClip || (airAction != null && airAction.StartsWith("AirAttack")) ? Cue.AirHit : Cue.None;
                case Mode.ChargeUp:
                    return chargeStage >= 3 ? Cue.FullGlow : chargeStage == 2 ? Cue.Glow : Cue.None;
                case Mode.Foo:
                    return fooPhase == FooPhase.Dash ? Cue.Palm : fooPhase == FooPhase.Charge || fooPhase == FooPhase.Release ? Cue.Talisman : Cue.None;
                case Mode.Parry:
                case Mode.Counter:
                    return Cue.Guard;
                case Mode.Heal:
                case Mode.Shield:
                    return Cue.Drink;
                case Mode.Hurt:
                    // The slide after his own parry is no opening
                    return lie == Lie.Down ? Cue.Down : hurtAnim.StartsWith("ParryDeflect") ? Cue.None : Cue.Hurt;
            }
            return Cue.None;
        }

        /// <summary>"duel": bouts to the end ("duels=N", 5 by default), nobody healed but by their own potions.</summary>
        private static IEnumerator DuelBouts(Player player, List<string> items)
        {
            int bouts = 5;
            var many = items.FirstOrDefault(x => x.StartsWith("duels="));
            if (many != null && int.TryParse(many.Substring(6), out int n))
            {
                bouts = n;
            }
            var home = player.transform.position;
            bool oldShots = TestShots, oldNoShield = NoShield, oldEase = testEase;
            var results = new List<string>();
            int wins = 0, losses = 0;
            // As in a real fight: his ease by health, his shield, no hit skipped by the tests
            TestShots = false;
            NoShield = false;
            testEase = true;
            try
            {
                for (int i = 1; i <= bouts; i++)
                {
                    ReleaseAll();
                    float w0 = Time.time;
                    while ((player.CurrentStateType != PlayerStateType.Normal || !player.IsOnGround) && Time.time - w0 < 4f)
                    {
                        yield return null;
                    }
                    player.transform.position = home;
                    player.health.GainFull();
                    player.potion.GainFull();
                    duelLost = false;
                    standStill = false;
                    // A new Yi each bout: health, potions and revive as at the start of a fight
                    var boss = Spawn(home + new Vector3(250f, 0f, 0f));
                    if (boss == null)
                    {
                        yield break;
                    }
                    yield return null;
                    duelOn = true;
                    var st = new DuelStats();
                    Plugin.Log.LogInfo($"[Duel] ===== bout {i}/{bouts} player hp={player.health.currentValue:F0} potions={player.potion.DrinkTimesLeft} yi hp={boss.hp:F0}");
                    yield return Duel(boss, player, st, DuelMax);
                    // Gone without dying: the scene was loaded anew (the player died after all), no result
                    string end = duelLost ? "YI WINS" : boss == null || Current != boss ? "GONE" : boss.mode == Mode.Dead ? "BOT WINS" : "DRAW";
                    duelOn = false;
                    ReleaseAll();
                    wins += end == "BOT WINS" ? 1 : 0;
                    losses += end == "YI WINS" ? 1 : 0;
                    string line = $"bout {i}: {end} in {st.Time:F0}s, yi hp left {(boss != null ? Mathf.Max(0f, boss.hp) : 0f):F0}, player hp left {(duelLost ? 0f : player.health.currentValue):F0}, bot dealt {st.Dealt:F0} took {st.Taken:F0}, potions left {player.potion.DrinkTimesLeft}, acts {string.Join(" ", st.Acts.OrderByDescending(a => a.Value).Select(a => a.Key + "=" + a.Value))}";
                    results.Add(line);
                    Plugin.Log.LogInfo("[Duel] " + line);
                    if (end == "GONE")
                    {
                        yield break;
                    }
                    if (end != "BOT WINS")
                    {
                        // Held still until the next one takes his place
                        standStill = true;
                        boss.ToIdle(999f);
                    }
                    player.health.GainFull();
                    yield return new WaitForSeconds(2f);
                }
            }
            finally
            {
                duelOn = false;
                duelLost = false;
                standStill = false;
                TestShots = oldShots;
                NoShield = oldNoShield;
                testEase = oldEase;
                Plugin.Log.LogInfo($"[Duel] ===== summary: bot {wins} wins, yi {losses} wins of {results.Count}");
                foreach (var r in results)
                {
                    Plugin.Log.LogInfo("[Duel] " + r);
                }
            }
        }

        private sealed class DuelStats
        {
            internal float Time, Dealt, Taken;
            internal readonly Dictionary<string, int> Acts = new Dictionary<string, int>();
        }

        /// <summary>
        /// One bout. Yi's moves are seen a reaction time late and answered the way Yi answers the player's (Answer):
        /// swings and dash slashes parried or rolled through, palms rolled from, openings chased, a glowing charge
        /// broken or kept away from. A swing hits 0.10 s in, too fast to react to: the next one of the combo is
        /// foreseen by its rhythm, the first only guessed at.
        /// </summary>
        private static IEnumerator Duel(HubYi boss, Player player, DuelStats stats, float max)
        {
            var st = new BotState();
            float t0 = Time.time, lastHp = player.health.currentValue, lastYi = boss.hp, lastH = 0f;
            Cue now = Cue.None, known = Cue.None;
            // What was seen and is not yet reacted to, oldest first
            var pending = new Queue<(Cue cue, float from, float due)>();
            // Parries foreseen, soonest first: kept apart from the plan, which the next cue replaces
            var guards = new List<float>();
            float rushFrom = -1f, landedAt = -99f;
            string plan = null;
            float planAt = 0f, nextAct = Time.time + 0.5f, nextGuess = 0f, holdFireUntil = 0f, moveUntil = 0f;
            int moveDir = 0;

            void Plan(string act, float at)
            {
                plan = act;
                planAt = at;
            }

            while (!DuelOver(boss, player) && Time.time - t0 < max)
            {
                float hp = player.health.currentValue;
                stats.Taken += Mathf.Max(0f, lastHp - hp);
                stats.Dealt += Mathf.Max(0f, lastYi - boss.hp);
                lastHp = hp;
                lastYi = boss.hp;
                stats.Time = Time.time - t0;
                BotRead(boss, player, st);
                bool low = DuelLow(player);
                // Off the ground and not about to land: a charged slash (0.25 s to its hit) goes under him
                float h = boss.transform.position.y - boss.groundY;
                float fall = Time.deltaTime > 0f ? (lastH - h) / Time.deltaTime : 0f;
                bool inAir = h > 20f && h - fall * 0.25f > 20f;
                if (h < 1f && lastH >= 1f)
                {
                    landedAt = Time.time;
                }
                lastH = h;
                rushFrom = boss.mode != Mode.Approach ? -1f : rushFrom < 0f ? Time.time : rushFrom;
                bool rushes = (rushFrom >= 0f && Time.time - rushFrom > DuelReactMin) || Time.time - landedAt < 0.3f;

                var cue = boss.CueNow();
                if (cue != now)
                {
                    now = cue;
                    float due = Time.time + YiRandom.Range(DuelReactMin, DuelReactMax);
                    pending.Enqueue((cue, Time.time, due));
                }
                while (pending.Count > 0 && Time.time >= pending.Peek().due)
                {
                    var (seenCue, from, _) = pending.Dequeue();
                    known = seenCue;
                    if (seenCue >= Cue.Swing1 && seenCue <= Cue.DashSlash || seenCue >= Cue.Charged && seenCue <= Cue.AirHit)
                    {
                        // After his attack one more roll away for the potion
                        st.DrinkRolled = false;
                    }
                    bool near = st.Dist < 130f;
                    float lead = YiRandom.Range(DuelLeadMin, DuelLeadMax);
                    float r = YiRandom.Value;
                    if (seenCue < Cue.Swing1 || seenCue > Cue.Swing3)
                    {
                        // The combo is over: the parries foreseen for it with it
                        guards.Clear();
                    }
                    switch (seenCue)
                    {
                        case Cue.Swing1:
                            if (near && r < 0.8f)
                            {
                                guards.Add(from + YiSwingGap + YiSwingHits - lead);
                            }
                            else if (near)
                            {
                                Plan("roll+", from + YiSwingGap + YiSwingHits - lead);
                            }
                            break;
                        case Cue.Swing2:
                            if (near && r < 0.75f)
                            {
                                guards.Add(from + YiSwingGap + YiThirdHits - lead);
                            }
                            else if (near)
                            {
                                Plan("roll+", from + YiSwingGap + YiThirdHits - lead);
                            }
                            break;
                        case Cue.RollIn:
                            // Past the player and round: met as he swings, turned to where he comes out
                            if (r < 0.8f)
                            {
                                guards.Add(from + YiRollToSwing + Mathf.Max(0f, YiSwingHits - lead - 0.03f));
                            }
                            break;
                        case Cue.Swing3:
                            // His long recovery: hit back once it is past, or use it to get away for a drink
                            if (near && !low)
                            {
                                Plan("swing", Mathf.Max(Time.time, from + ThirdOff));
                            }
                            break;
                        case Cue.DashSlash:
                            Plan(r < 0.65f ? "parry" : "roll+", Mathf.Max(Time.time, from + DashAttackLead - lead));
                            break;
                        case Cue.AirHit:
                            if (near)
                            {
                                Plan(r < 0.6f ? "parry" : "roll+", Time.time);
                            }
                            break;
                        case Cue.Palm:
                            if (near)
                            {
                                Plan(r < 0.5f ? "roll+" : "roll-", Time.time);
                            }
                            break;
                        case Cue.Talisman:
                            // Nothing stops it (無懼玉), but a hit from close is free meanwhile; else rolled from at a guess of
                            // its blast
                            Plan(st.Dist < 70f ? "swing" : "roll-", Time.time + (st.Dist < 70f ? 0f : YiRandom.Range(0.05f, 0.6f)));
                            break;
                        case Cue.Glow:
                            if (st.Dist < 120f && r < 0.6f)
                            {
                                Plan("swing", Time.time);
                            }
                            else if (st.Dist < ChargeReach)
                            {
                                moveDir = -st.Toward;
                                moveUntil = Time.time + 0.6f;
                            }
                            break;
                        case Cue.FullGlow:
                            if (st.Dist < ChargeReach)
                            {
                                Plan(st.Dist < 90f ? "roll+" : "roll-", Time.time);
                            }
                            break;
                        case Cue.Charged:
                            if (st.Dist < ChargeReach)
                            {
                                Plan("roll+", Time.time);
                            }
                            break;
                        case Cue.Guard:
                            holdFireUntil = Time.time + 0.5f;
                            break;
                        case Cue.Hurt:
                        case Cue.Drink:
                            nextAct = Mathf.Min(nextAct, Time.time);
                            break;
                    }
                }

                bool free = player.CurrentStateType == PlayerStateType.Normal || player.CurrentStateType == PlayerStateType.Attack;
                string act = null;
                if (guards.Count > 0 && Time.time >= guards[0])
                {
                    // Later than this the swing has hit
                    act = Time.time - guards[0] < 0.12f ? "parry" : null;
                    guards.RemoveAt(0);
                }
                else if (plan != null && Time.time >= planAt)
                {
                    // Pressed too late to matter (an action or a hurt was in the way): dropped
                    act = Time.time - planAt < 0.2f ? plan : null;
                    plan = null;
                }
                else if (plan == null && guards.Count == 0 && player.CurrentStateType == PlayerStateType.Normal && Time.time >= nextGuess && st.Dist < 80f && known == Cue.None)
                {
                    // Yi close and about to start: now and then his first swing is guessed at
                    nextGuess = Time.time + 0.4f;
                    act = YiRandom.Value < (rushes || low ? DuelGuessRush : DuelGuessRate) ? "parry" : null;
                }
                if (act == null && plan == null && guards.Count == 0 && free && Time.time >= nextAct)
                {
                    act = DuelPick(boss, player, st, known, Time.time < holdFireUntil, boss.shieldUp, inAir);
                    if (act == "in" || act == "out" || act == "stay")
                    {
                        moveDir = act == "in" ? st.Toward : act == "out" ? -st.Toward : 0;
                        moveUntil = Time.time + YiRandom.Range(0.15f, 0.35f);
                        nextAct = moveUntil;
                        act = null;
                    }
                }
                if (act != null)
                {
                    var steps = act.Split(' ');
                    for (int i = 0; i < steps.Length; i++)
                    {
                        string step = steps[i];
                        int at = step.IndexOf('@');
                        if (at >= 0)
                        {
                            // "@0.27": the wait before the step
                            yield return BotWait(float.Parse(step.Substring(at + 1), System.Globalization.CultureInfo.InvariantCulture));
                            step = step.Substring(0, at);
                        }
                        if (DuelOver(boss, player))
                        {
                            yield break;
                        }
                        BotRead(boss, player, st);
                        if (i > 0 && st.Dist < 130f && pending.Count > 0 && Time.time >= pending.Peek().due
                            && (pending.Peek().cue >= Cue.Swing1 && pending.Peek().cue <= Cue.DashSlash || pending.Peek().cue == Cue.Palm || pending.Peek().cue == Cue.RollIn))
                        {
                            // His attack seen in the middle of a chain: answered instead of the rest of it
                            break;
                        }
                        // A parry faces the hit; the rest is as the other styles press it
                        var run = step == "parry" ? BotParry(player, st.Toward)
                            : step == "drink" ? (st.Ground && !st.Holding && player.potion.CanDrink ? BotTap(B.Heal, 0, 0.05f) : null)
                            : step == "palm" ? (st.Chi >= 1f && !st.Holding ? DuelPalm(boss, player, st.Toward) : null)
                            : step == "swing" && st.Dist > DuelSwingReach ? null
                            : BotAction(boss, player, st, step);
                        if (run == null)
                        {
                            break;
                        }
                        stats.Acts[step] = stats.Acts.TryGetValue(step, out int c) ? c + 1 : 1;
                        LogAct(boss, player, st, step, $" saw={known}");
                        yield return run;
                        FakePlayer.Stick(0f);
                        if (step.StartsWith("roll"))
                        {
                            // Into the next step as the roll ends
                            yield return BotWait(i + 1 < steps.Length && !steps[i + 1].Contains("@") ? 0.2f : 0f);
                        }
                        if (DuelOver(boss, player))
                        {
                            yield break;
                        }
                    }
                    nextAct = Time.time + YiRandom.Range(0.05f, 0.15f);
                    continue;
                }
                FakePlayer.Stick(Time.time < moveUntil ? moveDir : 0f);
                yield return null;
            }
        }

        // The player's swing reaches 72 ahead
        private const float DuelSwingReach = 75f;

        /// <summary>
        /// The talisman palm with the button kept down until its blast, as the game wants it: let go before the palm
        /// ends, the talisman drops off and the chi is lost (PlayerFooAttackState). Nothing Yi does stops it on the
        /// way: with 無懼玉 the hits only hurt, and to give the blast up for a parry loses the trade.
        /// </summary>
        private static IEnumerator DuelPalm(HubYi boss, Player player, int toward)
        {
            FakePlayer.Stick(toward);
            FakePlayer.Set(B.Foo, true);
            float t0 = Time.time;
            bool begun = false;
            while (!DuelOver(boss, player) && Time.time - t0 < 3f)
            {
                var ps = player.CurrentStateType;
                bool on = ps == PlayerStateType.FooAttack || ps == PlayerStateType.FooExplode;
                begun |= on;
                if (begun ? !on : Time.time - t0 > 0.25f)
                {
                    break;
                }
                if (begun)
                {
                    FakePlayer.Stick(0f);
                }
                yield return null;
            }
            FakePlayer.Set(B.Foo, false);
            yield return null;
        }

        /// <summary>
        /// After the roll away a drink from closer than this is cut short: hit in 37% from 110-150, 17% from 150-200
        /// (393 drinks in bot fights, 2026-12-26). Yi's own is 120 (HealAfterEscapeMin), with the faster drink of 速藥玉.
        /// </summary>
        private const float DuelDrinkAfterRoll = 150f;

        /// <summary>Low on health with a potion left: nothing is begun up close until it is drunk (DuelPick).</summary>
        private static bool DuelLow(Player player)
        {
            return player.health.currentValue < player.health.maxHealth.Value * 0.45f && player.potion.CanDrink;
        }

        /// <summary>
        /// Yi's rules for a drink (HealsNow): far enough, never into an attack or a blast on its way, a charge near left
        /// first, and one roll away for each potion, one more after each attack of his. Null: no room yet. Before, it
        /// rolled once and drank wherever that ended: 33 of 92 bouts were lost within 1.6 s of a drink, 28 of them with Yi inside 150.
        /// </summary>
        private static string DuelDrink(HubYi boss, Player player, BotState st, Cue known)
        {
            bool after = st.AfterDrinkRoll;
            st.AfterDrinkRoll = false;
            float left = player.potion.DrinkTimesLeft;
            if (left != st.Potions)
            {
                st.Potions = left;
                st.DrinkRolled = false;
            }
            if (!DuelLow(player))
            {
                return null;
            }
            bool attacks = known >= Cue.Swing1 && known <= Cue.DashSlash || known == Cue.Charged || known == Cue.Palm || known == Cue.Talisman || known == Cue.AirHit;
            if (attacks || boss.talisman != null)
            {
                return null;
            }
            bool glows = known == Cue.Glow || known == Cue.FullGlow || (boss.Holding && boss.holdT >= ChargeGlowAt);
            if (st.Dist >= (glows ? DrinkChargeSafe : after ? DuelDrinkAfterRoll : HealFar))
            {
                return st.Holding ? "release" : "drink";
            }
            float back = player.transform.position.x - st.Toward * 100f;
            bool wall = YiArena.HasBounds && (back < YiArena.MinX || back > YiArena.MaxX);
            if (st.DrinkRolled || !st.CanRoll || !st.Ground || wall)
            {
                return null;
            }
            st.DrinkRolled = true;
            st.AfterDrinkRoll = true;
            // From up close one roll (85) is not enough
            return st.Dist < 70f ? "roll- hop-@0.27 land" : "roll-";
        }

        /// <summary>The bot's own move when nothing is to be answered; "in", "out" and "stay" only walk.</summary>
        private static string DuelPick(HubYi boss, Player player, BotState st, Cue known, bool noSwing, bool shield, bool inAir)
        {
            bool open = known == Cue.Hurt || known == Cue.Drink;
            bool attacks = known >= Cue.Swing1 && known <= Cue.DashSlash;
            string drink = DuelDrink(boss, player, st, known);
            if (drink != null)
            {
                return drink;
            }
            if (st.Holding)
            {
                if (st.Full && st.Dist < 165f && !noSwing)
                {
                    // Goes under a Yi who jumps: kept until he comes down
                    return inAir ? "stay" : "release";
                }
                return st.Full ? "in" : st.Dist < 130f ? "out" : "stay";
            }
            var opts = new List<(string act, float w)>();
            if (DuelLow(player))
            {
                // No room for the potion yet: he guards (the parries of Duel) and backs off, and begins nothing. Seven of
                // 28 bouts were lost with not one potion drunk, as he fought on here (2026-12-26)
                float behind = player.transform.position.x - st.Toward * 60f;
                bool cornered = YiArena.HasBounds && (behind < YiArena.MinX || behind > YiArena.MaxX);
                opts.Add(("out", cornered ? 0f : 3f));
                opts.Add(("stay", 1f));
                // Out of the corner, under him
                opts.Add(("roll+", cornered && !attacks && st.Dist < 90f ? 2f : 0f));
                return Weighted(opts);
            }
            if (known == Cue.Down)
            {
                return "hold";
            }
            if (attacks)
            {
                return "stay";
            }
            if (shield)
            {
                // The swings and the talisman only clink on it: the charged slash breaks it, and 穿雲箭 from afar
                opts.Add(("hold", 4f));
                opts.Add(("arrow", st.Dist > 120f ? 1.5f : 0f));
                opts.Add(("out", st.Dist < 90f ? 1f : 0f));
                opts.Add(("roll+", st.Dist < 70f ? 1f : 0f));
                return Weighted(opts);
            }
            bool chi = st.Chi >= 1f;
            // The blast takes all the chi, up to three, and hits as hard: saved up for, then sought
            float palm = !chi ? 0f : st.Chi >= 3f ? 3f : st.Chi >= 2f ? 2f : 1f;
            if (st.Dist < 70f)
            {
                opts.Add(("swing", noSwing ? 0f : open ? 2f : 3f));
                // To the third swing: the player's sword wave comes only with it, where Yi may pick his
                opts.Add(("swing swing@0.32 swing@0.32", noSwing ? 0f : open ? 5f : 1f));
                opts.Add(("palm", palm * (open || noSwing ? 4f : 1.5f)));
                opts.Add(("roll+", open ? 0f : 0.8f));
                opts.Add(("out", open ? 0f : 1f));
                opts.Add(("stay", open ? 0f : 0.7f));
            }
            else if (st.Dist < 200f)
            {
                opts.Add(("roll+ swing", noSwing || st.Dist > DuelSwingReach + 85f ? 0f : open ? 5f : 1.5f));
                // Yi's fast approach, with the player's own rolls and hop
                opts.Add(("roll+ hop+@0.27 land roll+ palm@0.2", st.Dist > 120f ? palm * 1.5f : 0f));
                opts.Add(("roll+ palm", palm * (open ? 3f : 1.2f)));
                opts.Add(("jump+ kick", noSwing ? 0f : 0.7f));
                opts.Add(("hold", open ? 0f : 1.2f));
                opts.Add(("in", 2f));
                opts.Add(("stay", open ? 0f : 1f));
            }
            else
            {
                opts.Add(("hold", 2f));
                opts.Add(("hold roll+ hop+@0.27 land roll+ waitfull release", noSwing ? 0f : 3f));
                opts.Add(("roll+ hop+@0.27 land roll+ palm@0.2", palm * 2f));
                opts.Add(("in", 1f));
                opts.Add(("arrow", 0.7f));
            }
            return Weighted(opts);
        }

        private static string Weighted(List<(string act, float w)> opts)
        {
            float r = YiRandom.Value * opts.Sum(o => o.w);
            foreach (var o in opts)
            {
                r -= o.w;
                if (o.w > 0f && r <= 0f)
                {
                    return o.act;
                }
            }
            return "stay";
        }
    }
}
