using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using B = NineSolsMemoryPractice.FakePlayer.Button;

namespace NineSolsMemoryPractice
{
    /// <summary>
    /// The rest of the player's chain of swings, once one of them was parried or landed (play 2026-12-25, the player
    /// with 快攻玉). The chain is one attack state to the reads, so only its first swing was ever read: the counter
    /// after a parry ran into the next swing (18 hits of 89), and a swing that landed was followed by the next (27).
    /// </summary>
    internal partial class HubYi
    {
        /// <summary>From one ground swing's start to the next one's, pressed at once: with 快攻玉, and without.</summary>
        private const float QuickChainGap = 0.25f, PlainChainGap = 0.345f;

        private static float ChainGap
        {
            get
            {
                var p = Player.i;
                return p != null && p.mainAbilities.QuickAttack.IsActivated ? QuickChainGap : PlainChainGap;
            }
        }

        /// <summary>With another swing to come: how often he parries again, and rolls (after an accurate parry only).
        /// The rest counters at once, as before. After a late parry nothing but a parry is open to the player.</summary>
        private const float ChainParryRate = 0.5f, ChainRollRate = 0.2f, ChainLateParryRate = 0.7f;

        /// <summary>How often a swing that landed has the next one expected.</summary>
        private const float ChainHurtRate = 0.7f;

        /// <summary>The parry goes up this long before the next swing can hit, somewhere in between.</summary>
        private const float ChainLeadMin = 0.05f, ChainLeadMax = 0.2f;


        /// <summary>A swing coming sooner than this cannot be rolled from: the roll takes a moment to turn invincible.</summary>
        private const float ChainRollWait = 0.3f;

        private enum ChainPlan { None, Parry, Roll }

        private ChainPlan chainPlan;
        private float chainAt;
        /// <summary>The counter the plan took the place of: it comes after all when the player leaves the chain.</summary>
        private bool chainCounter;
        /// <summary>Hit, and not asked yet for the chain's next swing (a parry's or a counter's recoil is no hit).</summary>
        private bool chainExpected;

        /// <summary>
        /// When the player's chain can hit next, its next swing pressed at once; false out of a chain or at its end.
        /// Right after a parry only the swings not started yet count: the one parried may have come a frame early.
        /// </summary>
        private bool NextSwing(bool parried, out float hitAt)
        {
            hitAt = -1f;
            var th = threat;
            if (th == null || (th.Move != PMove.Swing1 && th.Move != PMove.Swing2 && th.Move != PMove.Swing3))
            {
                return false;
            }
            foreach (var w in th.Wins)
            {
                if (w.From > Time.time && (w.Maybe || !parried) && (hitAt < 0f || w.From < hitAt))
                {
                    hitAt = w.From;
                }
            }
            return hitAt > 0f;
        }

        /// <summary>
        /// After a parry in the middle of a chain: parry again, roll, or neither (false: the counter, as ever). The
        /// parry out of the deflect comes at the hurt's own time (HurtCancelAt): the user parried Yi's swings 0.25 s
        /// apart one after the other, over 20 times in five plays.
        /// </summary>
        private bool PlansChain(bool accurate)
        {
            chainPlan = ChainPlan.None;
            bool forced = testPick != null && testPick.StartsWith("chain:");
            if (testGuard.HasValue || (testPick != null && !forced) || !NextSwing(true, out float hitAt))
            {
                return false;
            }
            float wait = hitAt - Time.time;
            float ease = Mathf.Lerp(1f, LeaveEase, Ease);
            bool rolls = accurate && RollCooled && wait >= ChainRollWait;
            float parry = (accurate ? ChainParryRate : ChainLateParryRate) * ease, roll = rolls ? ChainRollRate * ease : 0f;
            float r = YiRandom.Value;
            // Tests: the roll where one is open, and a parry in the others
            if (forced ? testPick != "chain:roll" || !rolls : r < parry)
            {
                chainPlan = ChainPlan.Parry;
                chainAt = Mathf.Max(HurtCancelAt, wait - YiRandom.Range(ChainLeadMin, ChainLeadMax));
            }
            else if (forced ? testPick == "chain:roll" : r < parry + roll)
            {
                chainPlan = ChainPlan.Roll;
                chainAt = DeflectMoveAt;
            }
            return chainPlan != ChainPlan.None;
        }

        /// <summary>Still at the chain: without 快攻玉 the player stands for a moment between two swings.</summary>
        private static bool AtChain(Player p)
        {
            return p != null && (p.CurrentStateType == PlayerStateType.Attack || p.CurrentStateType == PlayerStateType.Normal);
        }

        /// <summary>From the hurt's step: the planned answer to the chain's next swing. True when one was given.</summary>
        private bool StepChain(float dx)
        {
            if (chainPlan != ChainPlan.None && modeTime >= chainAt && !Airborne)
            {
                var plan = chainPlan;
                chainPlan = ChainPlan.None;
                float dist = Mathf.Abs(dx);
                if (!AtChain(Player.i) || GuardHit(Guard.Stay, threat, dx) < 0f)
                {
                    // Left off, or carried out of its reach: the counter, as after any parry
                    counterNext = chainCounter;
                    return false;
                }
                if (plan == ChainPlan.Roll)
                {
                    Think($"roll through the chain's next swing at {dist:F0}");
                    RollThrough(dx);
                }
                else
                {
                    Think($"parry again, the chain's next swing at {dist:F0}");
                    StartParry(dx);
                }
                return true;
            }
            return ExpectsChain(dx);
        }

        /// <summary>
        /// Hit by a swing with nothing else read: the chain's next swing is answered as a read one is, out of the
        /// hurt. Asked once for each hit.
        /// </summary>
        private bool ExpectsChain(float dx)
        {
            if (!chainExpected || modeTime < HurtCancelAt || Airborne || lie != Lie.None)
            {
                return false;
            }
            chainExpected = false;
            bool forced = testPick == "chain:hurt";
            if (testGuard.HasValue || (testPick != null && !forced) || (seen != Read.None && seen != Read.Open && seen != Read.Whiff)
                || !AtChain(Player.i) || !NextSwing(false, out _) || GuardHit(Guard.Stay, threat, dx) < 0f
                || (!forced && YiRandom.Value >= ChainHurtRate * Mathf.Lerp(1f, LeaveEase, Ease)))
            {
                return false;
            }
            Think($"expects the chain's next swing at {Mathf.Abs(dx):F0}");
            OnSeen(Read.Swing, dx);
            return mode != Mode.Hurt;
        }

        // ---- Cases ----

        private static IEnumerable<Case> ChainCases()
        {
            // The counter after a late parry waits for the deflect's end; after an accurate one it need not
            yield return new Case { Id = "D-21-late", Gap = 50f, Pick = "latecounter", Input = CounterTimed(false), Watch = 1.5f, Check = r => Need((r.Has("PARRY late"), "no late parry"), (r.Has("counter after the parry"), "no counter"), (r.Has("to the end"), "countered before the deflect was over")) };
            yield return new Case { Id = "D-21-accurate", Gap = 50f, Pick = "latecounter", Input = CounterTimed(true), Watch = 1.5f, Check = r => Need((r.Has("PARRY accurate"), "no accurate parry"), (r.Has("counter after the parry"), "no counter"), (r.Has("cut short"), "the counter came late")) };
            // The player rolls away after the parried swing instead of going on with the chain: the counter
            yield return new Case { Id = "D-22", Gap = 50f, Pick = "chain:parry", Input = LeavesChain("RollLeft"), Watch = 1.5f, Check = r => Need((r.Has("PARRY accurate"), "no accurate parry"), (r.Has("counter after the parry"), "no counter")) };
            // The first swing parried, the rest of the chain mashed: with 快攻玉 and without
            foreach (bool quick in new[] { true, false })
            {
                string tail = quick ? "" : "-plain";
                yield return new Case { Id = "D-19-parry" + tail, Gap = 50f, PlayerQuick = quick, Pick = "chain:parry", Input = ChainAtYi(true), Watch = 1.6f, Check = r => Need((r.Has("SWINGS 3"), "no chain of three"), (r.Has("parry again, the chain's next swing"), "no second parry"), (r.Count("PARRY") >= 2, "the second parry met nothing"), (r.YiClean, "Yi hurt")) };
                yield return new Case { Id = "D-19-roll" + tail, Gap = 50f, PlayerQuick = quick, Pick = "chain:roll", Input = ChainAtYi(true), Watch = 1.6f, Check = r => Need((r.Has("SWINGS 3"), "no chain of three"), (r.Has("roll through the chain's next swing"), "no roll"), (r.YiClean, "Yi hurt")) };
                // The first swing lands, and its read is used up
                yield return new Case { Id = "D-20" + tail, Gap = 50f, PlayerQuick = quick, Pick = "chain:hurt", Input = ChainAtYi(false), Watch = 1.6f, Check = r => Need((r.Has("SWINGS 3"), "no chain of three"), (r.Has("expects the chain's next swing"), "the next swing not expected"), (r.YiHurt == 1, $"hit {r.YiHurt} times")) };
            }
        }

        /// <summary>One swing parried, late or accurate: how long the recoil held Yi before his counter.</summary>
        private static System.Func<HubYi, Player, CaseRun, IEnumerator> CounterTimed(bool accurate)
        {
            return (boss, player, run) => CounterTime(boss, player, accurate);
        }

        private static IEnumerator CounterTime(HubYi boss, Player player, bool accurate)
        {
            int from = swingSeq;
            boss.StartCoroutine(FakePlayer.Press(B.Attack));
            float t0 = Time.time;
            while (swingSeq == from && Time.time - t0 < 0.5f)
            {
                yield return null;
            }
            boss.StartParry(player.transform.position.x - boss.transform.position.x);
            boss.parryRoll = accurate;
            while (boss.mode == Mode.Parry)
            {
                yield return null;
            }
            float met = Time.time;
            while (boss.mode == Mode.Hurt && Time.time - met < 1.5f)
            {
                yield return null;
            }
            float held = Time.time - met;
            Rec($"MARK held {held:F2}s, {(held >= LateCounterAfter - 0.02f ? "to the end" : "cut short")}");
        }

        /// <summary>One swing, parried accurately with the answer to the next one planned; then another move instead.</summary>
        private static System.Func<HubYi, Player, CaseRun, IEnumerator> LeavesChain(string move)
        {
            return (boss, player, run) => LeaveChain(boss, player, move);
        }

        private static IEnumerator LeaveChain(HubYi boss, Player player, string move)
        {
            int from = swingSeq;
            boss.StartCoroutine(FakePlayer.Press(B.Attack));
            float t0 = Time.time;
            while (swingSeq == from && Time.time - t0 < 0.5f)
            {
                yield return null;
            }
            boss.StartParry(player.transform.position.x - boss.transform.position.x);
            boss.parryRoll = true;
            while (boss.mode == Mode.Parry)
            {
                yield return null;
            }
            Rec($"MARK plan {boss.chainPlan} in {boss.chainAt:F2}s");
            yield return PlayerMoveMeter.Perform(move);
        }

        /// <summary>The player mashes three swings at Yi, who parries the first or takes it.</summary>
        private static System.Func<HubYi, Player, CaseRun, IEnumerator> ChainAtYi(bool parried)
        {
            return (boss, player, run) => ChainAt(boss, player, parried);
        }

        private static IEnumerator ChainAt(HubYi boss, Player player, bool parried)
        {
            float Toward() => boss.transform.position.x > player.transform.position.x ? 1f : -1f;
            int from = swingSeq;
            bool answered = false;
            float t0 = Time.time;
            while (swingSeq - from < 3 && Time.time - t0 < 1.4f)
            {
                // Attack mashed, following Yi as he is pushed back
                FakePlayer.Stick(Toward());
                FakePlayer.Set(B.Attack, (int)((Time.time - t0) / 0.04f) % 2 == 0);
                if (parried && !answered && swingSeq > from)
                {
                    answered = true;
                    boss.StartParry(player.transform.position.x - boss.transform.position.x);
                    boss.parryRoll = true;
                }
                if (!parried && !answered && boss.mode == Mode.Hurt)
                {
                    answered = true;
                }
                if (swingSeq - from <= 1)
                {
                    boss.seen = Read.None;
                }
                yield return null;
            }
            FakePlayer.Set(B.Attack, false);
            FakePlayer.Stick(0f);
            Rec($"SWINGS {swingSeq - from}");
            yield return new WaitForSeconds(0.6f);
        }
    }
}
