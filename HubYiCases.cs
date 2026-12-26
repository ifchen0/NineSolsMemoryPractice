using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using B = NineSolsMemoryPractice.FakePlayer.Button;

namespace NineSolsMemoryPractice
{
    /// <summary>
    /// Auto test phase "cases" (docs/yi-test-cases.md): one fixed case per answer of the answer table. Each case
    /// sets the scene (gap, health, chi, weapon), forces the branch under test, plays the player's input, and
    /// checks both what Yi did (his think lines and modes) and whether it worked (hits taken, talisman stuck).
    /// Logs "[Case] PASS id" or "[Case] FAIL id: why", and a summary at the end. "case=A-|I-0" in the test
    /// items runs only the cases whose id starts so.
    /// </summary>
    internal partial class HubYi
    {
        // ---- Recording and forcing (read by the AI) ----

        /// <summary>What Yi did during the case running: think lines, modes, parries, hits. Null outside cases.</summary>
        private static List<string> caseEvents;

        /// <summary>The guard forced in the prediction's pick and in the table's fallbacks; also rules retreats and trades.</summary>
        private static Guard? testGuard;

        /// <summary>A named branch forced elsewhere: ignorehold, nobreak, step, outrange(-space), palmdodge, hold, blitz, stance, healescape, accurate.</summary>
        private static string testPick;

        /// <summary>The guesses before a reaction (the first swing, the palm): 1 always, -1 never, 0 by chance.</summary>
        private static int testGuess;

        /// <summary>Test cases: Yi at the ease his health gives (tests otherwise measure him at full strength).</summary>
        private static bool testEase;

        /// <summary>Openings and whiffs are not pursued (the swing a held charge starts with whiffs).</summary>
        private static bool testNoPursue;

        private static void Rec(string e)
        {
            caseEvents?.Add(e);
        }

        /// <summary>The table's fallback roll for a read, set so the forced guard is the branch taken.</summary>
        private float ForcedRoll(Read s, float r)
        {
            if (!testGuard.HasValue)
            {
                return r;
            }
            var g = testGuard.Value;
            switch (s)
            {
                case Read.Swing:
                case Read.AirSwing:
                case Read.Other:
                case Read.Arrow:
                    return g == Guard.Parry ? 0f : 0.99f;
                case Read.DashIn:
                case Read.ChargeRelease:
                case Read.GroundPalm:
                case Read.AirPalm:
                    return g == Guard.RollThrough ? 0f : 0.99f;
                case Read.JumpIn:
                    return g == Guard.Parry ? MeetJumpRate + 0.01f : 0.999f;
                default:
                    return r;
            }
        }

        // ---- Cases ----

        private enum Bow { None, Piercing, Exploding, Homing }

        private sealed class Case
        {
            internal string Id;
            internal float Gap = 100f;
            internal float YiHp = 1f;
            internal int YiChi;
            internal bool PlayerChi;
            internal Bow Weapon;
            internal Guard? Force;
            internal string Pick;
            internal string Break;
            internal int Guess = -1;
            internal bool Meet;
            internal bool AutoParry;
            internal bool NoPursue;
            /// <summary>The jades' chances taken as sure (神手玉's second counter among them).</summary>
            internal bool Jades;
            internal bool Endure;
            /// <summary>Yi decides freely (his own moves too), not only answering.</summary>
            internal bool Free;
            internal bool NoPotion;
            /// <summary>The player with 劍氣玉 (ThirdAttackPowerJade): the third swing shoots the chi blade.</summary>
            internal bool PlayerWave;
            /// <summary>The player with 快攻玉 (QuickAttack): off in every other case, whatever the save wears.</summary>
            internal bool PlayerQuick;
            /// <summary>Yi with internal injury enough for 奉還玉's stance (InternalHigh).</summary>
            internal bool Injured;
            /// <summary>At the ease his health gives (full health: loose).</summary>
            internal bool Ease;
            /// <summary>The player's move (PlayerMoveMeter), pressed 0.1 s after the case starts.</summary>
            internal string Move;
            /// <summary>Set up with Yi held still, before the recording starts.</summary>
            internal Func<HubYi, Player, CaseRun, IEnumerator> Setup;
            /// <summary>The input, recorded; instead of Move.</summary>
            internal Func<HubYi, Player, CaseRun, IEnumerator> Input;
            internal float Watch = 2f;
            /// <summary>Also run 0.05 s early and 0.05 s late (the input's timing, as a person's varies).</summary>
            internal bool Jitter;
            /// <summary>Null when it passes, else why not.</summary>
            internal Func<CaseRun, string> Check;
        }

        private sealed class CaseRun
        {
            internal readonly List<string> Events = new List<string>();
            internal float Offset;
            internal float Gap;
            internal bool PlayerHit;
            /// <summary>The player's health went down by more than the internal injury laid on (which takes its share of the bar).</summary>
            internal bool PlayerHurt;
            /// <summary>Internal injury laid on the player (a counter's, among others).</summary>
            internal bool PlayerInternal;
            /// <summary>The player hurt while lying down.</summary>
            internal bool HitDown;
            internal bool Stuck;
            internal float YiHp0, YiHpEnd, MinGap = 9999f;

            internal int Potions0, PotionsEnd;
            internal bool Has(string s) => Events.Any(e => e.Contains(s));
            /// <summary>Something between the first event with the anchor in it and the next one with the end in it.</summary>
            internal bool Between(string anchor, string end, string s) => Between(anchor, end, e => e.Contains(s));

            internal bool Between(string anchor, string end, Func<string, bool> match)
            {
                int i = Events.FindIndex(e => e.Contains(anchor));
                if (i < 0)
                {
                    return false;
                }
                int j = Events.FindIndex(i + 1, e => e.Contains(end));
                return Events.Skip(i + 1).Take((j < 0 ? Events.Count : j) - i - 1).Any(match);
            }
            internal int Count(string s) => Events.Count(e => e.Contains(s));
            /// <summary>The first mode Yi went into ("-> Approach" gives "Approach"), or "".</summary>
            internal string FirstMode => (Events.FirstOrDefault(e => e.StartsWith("-> ")) ?? "-> ").Substring(3);
            /// <summary>Both happened, the first one first.</summary>
            internal bool Before(string first, string then)
            {
                int i = Events.FindIndex(e => e.Contains(first)), j = Events.FindIndex(e => e.Contains(then));
                return i >= 0 && j > i;
            }
            internal int YiHurt => Count("HURT ");
            /// <summary>
            /// The forced branch was taken, or the prediction found it would be hit and took a safe guard
            /// instead (its "(not X)" note) with Yi left unhurt: the answer working as made.
            /// </summary>
            internal bool Took(string think, Guard forced) => Has(think) || (Has($"(not {forced})") && YiClean);
            internal bool YiClean => YiHurt == 0;
        }

        /// <summary>The first condition that fails, as the reason; null when all hold.</summary>
        private static string Need(params (bool ok, string why)[] conds)
        {
            foreach (var c in conds)
            {
                if (!c.ok)
                {
                    return c.why;
                }
            }
            return null;
        }

        private static IEnumerable<Case> Cases()
        {
            // ---- A. Ground answers ----
            // A-02 to A-04 (the swing answered after the reaction time) cannot come about from a single swing: it
            // hits in 0.10 s, the reaction takes 0.15-0.25 s; in reach only the guess (A-05) or the hurt branch acts
            yield return new Case { Id = "A-05", Gap = 70f, Move = "Attack1", Guess = 1, Check = r => Need((r.Has("think: read the swing"), "no guess"), (r.Has("PARRY"), "the parry met nothing"), (r.YiClean, "Yi hurt")) };
            yield return new Case { Id = "A-10", Gap = 150f, PlayerChi = true, Move = "RollFoo", Check = r => Need((!r.Has("think: parry the"), "parried a roll that may palm"), (r.Has("think: roll through") || r.Has("think: jump"), "neither rolled through nor jumped"), (!r.Stuck, "talisman stuck")) };
            yield return new Case { Id = "A-11", NoPursue = true, Gap = 120f, Move = "Charge", Break = "swing", Watch = 2.2f, Check = r => Need((r.Has("think: break the charge"), "no break"), (r.PlayerHit, "player not hit"), (r.YiClean, "Yi hurt")) };
            yield return new Case { Id = "A-12", NoPursue = true, Move = "Charge", Pick = "nobreak", Watch = 2.2f, Setup = WallBehindYi, Check = r => Need((r.Has("think: break the charge"), "no break with the wall behind")) };
            yield return new Case { Id = "A-13", NoPursue = true, Gap = 160f, Move = "ChargeLong", Pick = "outrange", Watch = 3.6f, Check = r => Need((r.Has("think: outrange the charge"), "no charged attack"), (r.PlayerHit, "player not hit")) };
            // The same with the wait for the full charge spent in the spacing band
            yield return new Case { Id = "A-13-space", NoPursue = true, Gap = 160f, Move = "ChargeLong", Pick = "outrange-space", Watch = 3.6f, Check = r => Need((r.Has("think: space charge not full"), "no spacing"), (r.Has("in reach while spacing"), "not let go in the spacing"), (r.PlayerHit, "player not hit")) };
            yield return new Case { Id = "A-14", NoPursue = true, Gap = 160f, Move = "Charge", Pick = "step", Watch = 2.2f, Check = r => Need((r.Has("think: step into the charge"), "no step in")) };
            yield return new Case { Id = "A-16", NoPursue = true, Gap = 110f, Move = "Charge", Pick = "ignorehold", Force = Guard.RollThrough, Watch = 2.8f, Check = r => Need((r.Took("think: roll through the", Guard.RollThrough), "no roll through"), (r.YiClean, "Yi hurt")) };
            yield return new Case { Id = "A-17", NoPursue = true, Gap = 160f, Move = "Charge", Pick = "ignorehold", Force = Guard.Jump, Watch = 2.8f, Check = r => Need((r.Took("think: jump the", Guard.Jump), "no jump"), (r.YiClean, "Yi hurt")) };
            yield return new Case { Id = "A-18", Gap = 200f, Move = "FwdJumpAttack", Meet = true, Check = r => Need((r.Has("think: meet the jump"), "no meeting jump"), (r.PlayerHit, "player not hit")) };
            yield return new Case { Id = "A-19", Gap = 200f, Move = "FwdJumpAttack", Force = Guard.Parry, Check = r => Need((r.Has("think: waits for the jump in to land"), "no wait for the landing"), (r.YiClean, "Yi hurt")) };
            yield return new Case { Id = "A-20", Gap = 200f, Move = "FwdJumpAttack", Force = Guard.RollThrough, Check = r => Need((r.Has("think: roll under the jump in"), "no roll under"), (r.YiClean, "Yi hurt")) };
            yield return new Case { Id = "A-25", Gap = 125f, PlayerChi = true, Move = "FooTap", Force = Guard.RollThrough, Check = r => Need((r.Has("think: roll through the"), "no roll through"), (!r.Stuck, "talisman stuck")) };
            yield return new Case { Id = "A-26", Gap = 125f, PlayerChi = true, Move = "FooTap", Force = Guard.RollBack, Check = r => Need((r.Has("back from") || r.Has("(not RollBack)"), "no roll or jump back"), (!r.Stuck, "talisman stuck")) };
            yield return new Case { Id = "A-27", Gap = 100f, PlayerChi = true, Move = "FooTap", Guess = 1, Check = r => Need((r.Has("think: read the palm"), "no guess"), (!r.Stuck, "talisman stuck")) };
            yield return new Case { Id = "A-28", Gap = 120f, Weapon = Bow.Homing, Move = "Arrow", Force = Guard.Parry, Watch = 2.5f, Check = r => Need((r.Has("PARRY"), "arrow not parried"), (r.YiClean, "Yi hurt")) };
            yield return new Case { Id = "A-28-rapid", Gap = 120f, Weapon = Bow.Homing, Move = "ArrowRapid", Force = Guard.Parry, Watch = 5f, Check = r => Need((r.Has("PARRY"), "arrow not parried"), (r.YiClean, "Yi hurt")) };
            yield return new Case { Id = "A-29", Gap = 120f, Weapon = Bow.Piercing, Move = "Arrow", Force = Guard.RollThrough, Check = r => Need((r.Has("think: roll through"), "no roll through"), (r.YiClean, "Yi hurt")) };
            yield return new Case { Id = "A-30", Gap = 300f, Weapon = Bow.Piercing, Move = "Arrow", Force = Guard.Jump, Check = r => Need((r.Took("think: jump the", Guard.Jump), "no jump"), (r.YiClean, "Yi hurt")) };
            yield return new Case { Id = "A-31", Gap = 300f, Weapon = Bow.Exploding, Move = "Arrow", Force = Guard.RollThrough, Watch = 2.5f, Check = r => Need((r.Has("think: roll through"), "no roll through"), (r.YiClean, "Yi hurt")) };

            // ---- B. Detonation (never rolled from: broken, or taken) ----
            yield return new Case { Id = "B-01", Gap = 50f, Endure = false, Pick = "notrade", Setup = TalismanStuck, Input = Detonate, Check = r => Need((r.Has("think: break the detonation"), "no break"), (!r.Has("HURT FooExplode"), "blasted")) };
            yield return new Case { Id = "B-02", Gap = 120f, Endure = false, Pick = "notrade", Setup = TalismanStuck, Input = Detonate, Check = r => Need((r.Has("think: break the detonation"), "no break"), (!r.Has("HURT FooExplode"), "blasted")) };
            yield return new Case { Id = "B-03", Gap = 50f, Endure = true, Pick = "notrade", Setup = TalismanStuck, Input = Detonate, Check = r => Need((r.Has("cannot be broken"), "tried to break it"), (!r.Between("detonation", "HURT FooExplode", "think: roll"), "rolled"), (r.Has("HURT FooExplode"), "not blasted")) };
            yield return new Case { Id = "B-04", Gap = 250f, Endure = false, Setup = TalismanStuck, Input = Detonate, Check = r => Need((r.Has("cannot be broken"), "tried to break it"), (!r.Between("detonation", "HURT FooExplode", "think: roll"), "rolled"), (r.Has("HURT FooExplode"), "not blasted")) };

            // ---- D. Hurt: the bounce of an accurately parried swing, the palm feared ----
            yield return new Case { Id = "D-04", Gap = 60f, PlayerChi = true, AutoParry = true, Pick = "palmdodge", Input = PalmAfterBounce(60f), Watch = 3f, Jitter = true, Check = r => Need((r.Has("roll through the palm feared out of the parried swing"), "no roll through out of the bounce"), (!r.Stuck, "talisman stuck")) };
            yield return new Case { Id = "D-05", Gap = 60f, PlayerChi = true, AutoParry = true, Pick = "palmdodge", Input = PalmAfterBounce(120f), Watch = 3f, Check = r => Need((r.Has("roll back from the palm feared out of the parried swing"), "no roll back out of the bounce"), (!r.Stuck, "talisman stuck")) };

            // ---- I. The counter against arrows ----
            foreach (float gap in new[] { 150f, 300f, 450f })
            {
                yield return new Case { Id = $"I-01@{gap:F0}", Gap = gap, Weapon = Bow.Piercing, Setup = Stance(0.6f), Move = "Arrow", Check = r => Need((r.Has("COUNTER afar"), "not countered"), (r.YiClean, "Yi hurt"), (r.PlayerInternal, "no counter injury on the shooter"), (!r.PlayerHurt, "player hurt")) };
            }
            // 奉還玉 from afar: Yi's internal injury moved over to the shooter
            yield return new Case { Id = "I-01-injured", Gap = 300f, Weapon = Bow.Piercing, Injured = true, Setup = Stance(0.6f), Move = "Arrow", Check = r => Need((r.Has("COUNTER afar"), "not countered"), (r.Has("TRANSFER moved"), "nothing moved by 奉還玉"), (r.PlayerInternal, "no injury on the shooter")) };
            yield return new Case { Id = "I-02", Gap = 300f, Weapon = Bow.Piercing, Setup = Stance(0f), Move = "Arrow", Check = r => Need((r.Has("drop the counter stance and roll"), "stance not dropped for a roll"), (r.YiClean, "Yi hurt")) };
            yield return new Case { Id = "I-03", Gap = 300f, Weapon = Bow.Piercing, Setup = Stance(1.6f), Move = "Arrow", Check = r => Need((r.Has("drop the counter stance and roll"), "stance not dropped for a roll"), (r.YiClean, "Yi hurt")) };
            foreach (float gap in new[] { 150f, 300f, 450f })
            {
                yield return new Case { Id = $"I-04@{gap:F0}", Gap = gap, Weapon = Bow.Exploding, Setup = Stance(0.6f), Move = "Arrow", Watch = 2.5f, Check = r => Need((r.Has("drop the counter stance and roll"), "stance not dropped for a roll"), (r.YiClean, "Yi hurt")) };
            }
            yield return new Case { Id = "I-05", Gap = 150f, Weapon = Bow.Homing, Setup = Stance(0.6f), Move = "Arrow", Watch = 3f, Check = r => Need((r.Has("drop the counter stance for the homing arrow"), "stance kept"), (r.YiClean, "Yi hurt")) };
            yield return new Case { Id = "I-09-swing", Gap = 60f, Setup = Stance(0.6f), Move = "Attack1", Jades = true, Check = r => Need((r.Has("COUNTER"), "not countered"), (r.YiClean, "Yi hurt"), (!r.Has("counter again"), "countered again on the same swing")) };
            // 神手玉: the combo's next swing is a new attack, countered again
            yield return new Case { Id = "I-10", Gap = 60f, Setup = Stance(0.6f), Move = "Combo3", Jades = true, Watch = 2.5f, Check = r => Need((r.Has("COUNTER"), "not countered"), (r.Has("counter again"), "no second counter for the next swing"), (r.YiClean, "Yi hurt")) };
            yield return new Case { Id = "I-09-charge", NoPursue = true, Gap = 60f, Setup = ChargeIntoStance, Watch = 1.5f, Check = r => Need((r.Has("COUNTER"), "not countered"), (r.YiClean, "Yi hurt")) };
        }

        // ---- P. The ground parry faces one way ----

        private static IEnumerable<Case> ParryCases()
        {
            yield return new Case { Id = "P-01", Gap = 50f, Input = SwingAtParry(false), Check = r => Need((r.Has("PARRY"), "not parried from the front"), (r.YiClean, "Yi hurt")) };
            yield return new Case { Id = "P-02", Gap = 50f, Input = SwingAtParry(true), Check = r => Need((r.Has("BEHIND parry"), "parried from behind"), (r.YiHurt > 0, "not hit from behind")) };
            // The player's ground parry, as in the game: only facing the hit (no direction held). Only the first
            // swing counts: a hit player turns to face Yi, and the next swing is parried
            yield return new Case { Id = "P-03", Gap = 60f, AutoParry = true, Input = SwingAtPlayer(true), Watch = 1.5f, Check = r => Need((!r.Between("-> Attack", "-> ", "PARRIED"), "parried with the back to Yi"), (r.PlayerHit, "not hit")) };
            yield return new Case { Id = "P-04", Gap = 60f, AutoParry = true, Input = SwingAtPlayer(false), Watch = 1.5f, Check = r => Need((r.Between("-> Attack", "-> ", "PARRIED"), "not parried facing Yi")) };
        }

        /// <summary>Yi's swing at the player on the ground, the player facing him or away.</summary>
        private static System.Func<HubYi, Player, CaseRun, IEnumerator> SwingAtPlayer(bool away)
        {
            return (boss, player, run) => SwingAtPlayerRun(boss, player, away);
        }

        private static IEnumerator SwingAtPlayerRun(HubYi boss, Player player, bool away)
        {
            player.Facing = away ? Facings.Left : Facings.Right;
            boss.Face(-1f);
            boss.Combo(1f);
            yield return new WaitForSeconds(1.2f);
        }

        /// <summary>The player's swing, and Yi parrying facing the player or away from him.</summary>
        private static System.Func<HubYi, Player, CaseRun, IEnumerator> SwingAtParry(bool away)
        {
            return (boss, player, run) => SwingAtParryRun(boss, away);
        }

        private static IEnumerator SwingAtParryRun(HubYi boss, bool away)
        {
            boss.StartCoroutine(PlayerMoveMeter.Perform("Attack1"));
            yield return null;
            boss.StartParry(away ? 50f : -50f);
            yield return new WaitForSeconds(1f);
        }

        // ---- Set ups and inputs ----

        /// <summary>Yi in the counter stance, held until let go by what he reads, this long into it.</summary>
        private static Func<HubYi, Player, CaseRun, IEnumerator> Stance(float into)
        {
            return (boss, player, run) => StanceFor(boss, into);
        }

        private static IEnumerator StanceFor(HubYi boss, float into)
        {
            boss.StartCounter();
            boss.counterHoldFor = 99f;
            yield return new WaitForSeconds(into);
        }

        /// <summary>The player's charge held 0.9 s, then Yi takes the stance; the release (1.7 s) meets it.</summary>
        private static IEnumerator ChargeIntoStance(HubYi boss, Player player, CaseRun run)
        {
            // Out of reach of the swing a held attack starts with, then put close
            float gap = boss.transform.position.x - player.transform.position.x;
            boss.transform.position = new Vector3(player.transform.position.x + 160f, boss.groundY, boss.transform.position.z);
            boss.StartCoroutine(PlayerMoveMeter.Perform("Charge"));
            yield return new WaitForSeconds(0.9f);
            boss.transform.position = new Vector3(player.transform.position.x + gap, boss.groundY, boss.transform.position.z);
            boss.StartCounter();
            boss.counterHoldFor = 99f;
            yield return new WaitForSeconds(0.5f);
        }

        /// <summary>Yi with a wall just behind him and the player 120 in front.</summary>
        private static IEnumerator WallBehindYi(HubYi boss, Player player, CaseRun run)
        {
            Vector2 eye = new Vector2(player.transform.position.x, player.transform.position.y + WallRayHeight);
            var right = Physics2D.Raycast(eye, Vector2.right, 2000f, player.solid_layer);
            if (right.collider == null)
            {
                run.Events.Add("SETUP no wall to the right");
                yield break;
            }
            boss.transform.position = new Vector3(right.point.x - BodyHalfWidth - 5f, boss.groundY, boss.transform.position.z);
            player.transform.position = new Vector3(boss.transform.position.x - 120f, player.transform.position.y, player.transform.position.z);
            yield return null;
        }

        /// <summary>The player's palm stuck on Yi (low on health); the case's gap is kept for the detonation.</summary>
        private static IEnumerator TalismanStuck(HubYi boss, Player player, CaseRun run)
        {
            boss.hp = MaxHp * 0.35f;
            player.chiContainer.GainFull();
            run.Gap = boss.transform.position.x - player.transform.position.x;
            boss.transform.position = new Vector3(player.transform.position.x + 70f, boss.groundY, boss.transform.position.z);
            yield return null;
            FakePlayer.Set(B.Foo, true);
            float t0 = Time.time;
            while (!boss.TalismanOnMe && Time.time - t0 < 0.8f)
            {
                yield return null;
            }
            FakePlayer.Set(B.Foo, false);
            if (!boss.TalismanOnMe)
            {
                run.Events.Add("SETUP talisman did not stick");
            }
        }

        /// <summary>
        /// The detonation chained from the palm (the talisman drops when the palm ends), the player first put at
        /// the case's gap.
        /// </summary>
        private static IEnumerator Detonate(HubYi boss, Player player, CaseRun run)
        {
            player.transform.position = new Vector3(boss.transform.position.x - run.Gap, player.transform.position.y, player.transform.position.z);
            player.Facing = Facings.Right;
            yield return new WaitForSeconds(0.05f);
            yield return FakePlayer.Press(B.Foo, 1.2f);
        }

        /// <summary>
        /// Yi swings into the player's parry (auto, accurate); once the bounce is over the player palms, the
        /// offset later. A gap puts the player that far as the bounce goes on.
        /// </summary>
        private static Func<HubYi, Player, CaseRun, IEnumerator> PalmAfterBounce(float gap)
        {
            return (boss, player, run) => PalmAfterBounceRun(boss, player, run, gap);
        }

        private static IEnumerator PalmAfterBounceRun(HubYi boss, Player player, CaseRun run, float gap)
        {
            // The auto parry is not always accurate, and only an accurate one counts: up to three swings
            for (int k = 0; k < 3 && !run.Has("palm feared"); k++)
            {
                boss.Face(-1f);
                boss.Combo(1f);
                float t0 = Time.time;
                while (boss.mode != Mode.Hurt && Time.time - t0 < 1.5f)
                {
                    yield return null;
                }
                if (boss.mode != Mode.Hurt)
                {
                    run.Events.Add("SETUP the swing was not bounced");
                    yield break;
                }
                // The player kept at the gap while the bounce carries Yi back
                while (boss.mode == Mode.Hurt && Time.time - t0 < 2.5f)
                {
                    player.transform.position = new Vector3(boss.transform.position.x - gap, player.transform.position.y, player.transform.position.z);
                    yield return null;
                }
                if (!run.Has("palm feared"))
                {
                    float w = Time.time;
                    while (boss.mode != Mode.Idle && Time.time - w < 2f)
                    {
                        yield return null;
                    }
                    player.transform.position = new Vector3(boss.transform.position.x - 60f, player.transform.position.y, player.transform.position.z);
                    continue;
                }
                yield return new WaitForSeconds(Mathf.Max(0f, 0.05f + run.Offset));
                yield return PlayerMoveMeter.Perform("FooTap");
            }
        }

        // ---- Runner ----

        private static IEnumerator CaseTest(HubYi boss, Player player, PlayerParryState parry)
        {
            Plugin.Log.LogInfo("[HubYi] ===== test phase cases");
            var item = TestOnly.Split(',').Select(x => x.Trim()).FirstOrDefault(x => x.StartsWith("case="));
            var only = item != null ? item.Substring(5).Split('|').Where(x => x.Length > 0).ToArray() : new string[0];
            // "times=N": each case N times, for how often one fails by chance
            var many = TestOnly.Split(',').Select(x => x.Trim()).FirstOrDefault(x => x.StartsWith("times="));
            int times = many != null && int.TryParse(many.Substring(6), out int n) ? n : 1;
            var weapons = player.weaponDataCollection;
            var savedWeapon = weapons.current;
            var endure = player.mainAbilities.EndureFooExplodeJade;
            bool endureWas = endure.equipped.CurrentValue;
            var wave = player.mainAbilities.ThirdAttackPowerJade.AbilityData;
            var waveWas = (wave.acquired.CurrentValue, wave.equipped.CurrentValue);
            var quick = player.mainAbilities.QuickAttack.AbilityData;
            var quickWas = (quick.acquired.CurrentValue, quick.equipped.CurrentValue);
            bool oldAuto = parry != null && parry.AutoParry;
            Vector3 home = player.transform.position;
            var passed = new List<string>();
            bool arrowsOut = false;
            var failed = new List<string>();
            FakePlayer.Attach();
            try
            {
                foreach (var c in Cases().Concat(ParryCases()).Concat(Batch2Cases()).Concat(BlastCases()).Concat(HabitCases()).Concat(LeaveCases()).Concat(JumpInCases()).Concat(ChainCases()).Concat(WakeParryCases()).Concat(LandingCases()).Concat(CautionCases()).Concat(DuelCases()).Concat(FooCases()).Concat(RollOutCases()).Concat(ChargedJumpCases()).Concat(RuleCases()).Where(c => only.Length == 0 || only.Any(o => c.Id.StartsWith(o))).SelectMany(c => Enumerable.Repeat(c, times)))
                {
                    foreach (float offset in c.Jitter ? new[] { -0.05f, 0f, 0.05f } : new[] { 0f })
                    {
                        if (Current != boss)
                        {
                            yield break;
                        }
                        string id = c.Jitter ? $"{c.Id}{(offset < 0f ? " early" : offset > 0f ? " late" : "")}" : c.Id;
                        var run = new CaseRun { Offset = offset, Gap = c.Gap };
                        // ---- Reset, held still ----
                        standStill = true;
                        defendOnly = true;
                        boss.ToIdle(999f);
                        // Arrows of the last case still flying (the homing one shoots several) hit the next
                        if (arrowsOut)
                        {
                            yield return new WaitForSeconds(2f);
                        }
                        arrowsOut = c.Weapon != Bow.None;
                        boss.ExpirePlayerFoo();
                        // A button the last case left down went on into the next (D-29's charge into L-01 to L-03)
                        // (and by PlayerMoveMeter's moves: ChargeLong's 3 s from L-04 into L-02)
                        bool charged = FakePlayer.IsDown(B.Attack) || MoveAnalyzer.InputSim.Held.Count > 0;
                        FakePlayer.ReleaseAll();
                        PlayerMoveMeter.StopMoves();
                        if (charged)
                        {
                            // The slash of the charge let go starts some frames later; over before he is put back
                            yield return new WaitForSeconds(0.2f);
                        }
                        float w = Time.time;
                        while ((player.CurrentStateType != PlayerStateType.Normal || boss.FooPending || boss.mode != Mode.Idle) && Time.time - w < 4f)
                        {
                            yield return null;
                        }
                        yield return new WaitForSeconds(0.3f);
                        if (parry != null)
                        {
                            parry.AutoParry = c.AutoParry;
                        }
                        endure.equipped.CurrentValue = c.Endure;
                        if (c.PlayerWave)
                        {
                            wave.acquired.CurrentValue = true;
                        }
                        wave.equipped.CurrentValue = c.PlayerWave ? true : waveWas.Item2;
                        if (c.PlayerQuick)
                        {
                            quick.acquired.CurrentValue = true;
                        }
                        quick.equipped.CurrentValue = c.PlayerQuick;
                        player.health.GainFull();
                        if (c.PlayerChi)
                        {
                            player.chiContainer.GainFull();
                        }
                        else
                        {
                            player.chiContainer.Clear();
                        }
                        player.ammo.GainFull();
                        if (c.Weapon != Bow.None)
                        {
                            var bow = weapons.currentAcquiredList.FirstOrDefault(x => x != null && BowOf(x.name) == c.Weapon);
                            if (bow != null)
                            {
                                weapons.SetCurrent(bow);
                            }
                        }
                        boss.hp = MaxHp * c.YiHp;
                        boss.chi = c.YiChi;
                        boss.internalInjury = 0f;
                        boss.potions = c.NoPotion ? 0 : Potions;
                        boss.healEscapeUsed = false;
                        boss.healAfterEscape = false;
                        boss.lastRetreatAt = -99f;
                        boss.landedAt = -99f;
                        boss.leftAt = -99f;
                        boss.lastPlayerArrowAt = -99f;
                        boss.lastBlockedAt = -99f;
                        boss.lastParriedAt = -99f;
                        boss.detonateFrom = -9f;
                        boss.homingWaitAt = -99f;
                        boss.blitzReadyAt = 0f;
                        boss.yiRollReadyAt = 0f;
                        boss.airParryReadyAt = 0f;
                        boss.airRolled = false;
                        boss.airPalmed = false;
                        boss.DropHold("case reset");
                        player.transform.position = home;
                        player.Facing = Facings.Right;
                        boss.transform.position = new Vector3(home.x + c.Gap, boss.groundY, boss.transform.position.z);
                        boss.Face(-1f);
                        yield return null;
                        if (c.Setup != null)
                        {
                            yield return c.Setup(boss, player, run);
                        }
                        if (c.Injured)
                        {
                            boss.internalInjury = boss.TransferCap / boss.PlayerScale * 1.5f;
                            boss.internalSince = Time.time;
                            run.Events.Add($"NOTE internal high={boss.InternalHigh}");
                        }
                        // ---- Recorded ----
                        testGuard = c.Force;
                        testPick = c.Pick;
                        testGuess = c.Guess;
                        forceMeet = c.Meet;
                        forceBreak = c.Break;
                        testNoPursue = c.NoPursue;
                        forceJades = c.Jades;
                        testEase = c.Ease;
                        caseEvents = run.Events;
                        // What the player did in the set up is not read as new
                        boss.lastPlayerState = player.CurrentStateType;
                        boss.seen = Read.None;
                        float hp0 = player.health.currentValue, internal0 = player.health.CurrentInternalInjuryValue;
                        run.YiHp0 = boss.hp;
                        run.Potions0 = boss.potions;
                        Plugin.Log.LogInfo($"[Case] {id} start: gap {boss.transform.position.x - player.transform.position.x:F0}");
                        standStill = false;
                        defendOnly = !c.Free;
                        boss.idleFor = 0f;
                        float t0 = Time.time;
                        bool inputDone = false;
                        bool wasDown = PlayerDown(player);

                        IEnumerator input = c.Input != null ? c.Input(boss, player, run) : MoveLater(c.Move, 0.1f + offset);
                        boss.StartCoroutine(Flag(input, () => inputDone = true));
                        while (Current == boss && (Time.time - t0 < c.Watch || !inputDone) && Time.time - t0 < c.Watch + 3f)
                        {
                            run.Stuck |= boss.TalismanOnMe;
                            bool hit = player.health.currentValue < hp0 - 0.5f || player.health.CurrentInternalInjuryValue > internal0 + 0.5f;
                            run.PlayerHit |= hit;
                            float internalGain = Mathf.Max(0f, player.health.CurrentInternalInjuryValue - internal0);
                            run.PlayerHurt |= hp0 - player.health.currentValue > internalGain + 0.5f;
                            run.PlayerInternal |= internalGain > 0.5f;
                            // The hit that knocks the player down is not one on the ground
                            run.HitDown |= hit && wasDown;
                            wasDown = PlayerDown(player);
                            hp0 = Mathf.Min(hp0, player.health.currentValue);
                            internal0 = Mathf.Max(internal0, player.health.CurrentInternalInjuryValue);
                            run.MinGap = Mathf.Min(run.MinGap, Mathf.Abs(boss.transform.position.x - player.transform.position.x));

                            yield return null;
                        }
                        run.YiHpEnd = boss.hp;
                        run.PotionsEnd = boss.potions;
                        caseEvents = null;
                        testGuard = null;
                        testPick = null;
                        testGuess = 0;
                        forceMeet = false;
                        forceBreak = null;
                        testNoPursue = false;
                        forceJades = false;
                        testEase = false;
                        string why = run.Events.FirstOrDefault(e => e.StartsWith("SETUP")) ?? c.Check(run);
                        string story = string.Join(" | ", run.Events.Take(14));
                        if (why == null)
                        {
                            passed.Add(id);
                            Plugin.Log.LogInfo($"[Case] PASS {id} :: {story}");
                        }
                        else
                        {
                            failed.Add(id);
                            Plugin.Log.LogInfo($"[Case] FAIL {id}: {why} (player hit={run.PlayerHit} stuck={run.Stuck}) :: {story}");
                        }
                    }
                }
            }
            finally
            {
                caseEvents = null;
                testGuard = null;
                testPick = null;
                testGuess = 0;
                forceMeet = false;
                forceBreak = null;
                testNoPursue = false;
                forceJades = false;
                testEase = false;
                defendOnly = false;
                standStill = false;
                FakePlayer.Set(B.Foo, false);
                FakePlayer.Detach();
                endure.equipped.CurrentValue = endureWas;
                wave.acquired.CurrentValue = waveWas.Item1;
                wave.equipped.CurrentValue = waveWas.Item2;
                quick.acquired.CurrentValue = quickWas.Item1;
                quick.equipped.CurrentValue = quickWas.Item2;
                if (savedWeapon != null)
                {
                    weapons.SetCurrent(savedWeapon);
                }
                if (parry != null)
                {
                    parry.AutoParry = oldAuto;
                }
                boss.hp = MaxHp;
                player.health.GainFull();
            }
            Plugin.Log.LogInfo($"[Case] ===== {passed.Count}/{passed.Count + failed.Count} passed{(failed.Count > 0 ? "; FAIL: " + string.Join(", ", failed) : "")}");
        }

        private static Bow BowOf(string name)
        {
            return name.Contains("穿雲") ? Bow.Piercing : name.Contains("追蹤") ? Bow.Homing : Bow.Exploding;
        }

        private static IEnumerator MoveLater(string move, float delay)
        {
            yield return new WaitForSeconds(Mathf.Max(0f, delay));
            yield return PlayerMoveMeter.Perform(move);
        }

        private static IEnumerator Flag(IEnumerator inner, Action done)
        {
            yield return inner;
            done();
        }
    }
}
