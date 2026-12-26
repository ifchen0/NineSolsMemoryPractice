using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using B = NineSolsMemoryPractice.FakePlayer.Button;

namespace NineSolsMemoryPractice
{
    /// <summary>
    /// Auto test phase "cases", second batch (docs/yi-test-cases.md): the rows that had no test before. Same
    /// runner as the first batch (HubYiCases.cs); the free cases let Yi decide his own moves too.
    /// </summary>
    internal partial class HubYi
    {
        private static IEnumerable<Case> Batch2Cases()
        {
            // ---- A. Ground answers ----
            yield return new Case { Id = "A-01", Gap = 115f, Move = "Attack1", Check = r => Need((r.Has("out of reach"), "no out of reach note"), (!r.Between("read Swing", "read Whiff", "-> "), "moved for a swing out of reach"), (r.YiClean, "Yi hurt")) };
            // The drift in the air varies: from the late press the slash may fall short (seen so, and missing)
            yield return new Case { Id = "A-06", Gap = 125f, Jitter = true, Move = "JumpAirSwing", Force = Guard.Parry, Check = r => Need((r.Has("read AirSwing"), "no air swing read"), (r.Took("parry the", Guard.Parry) || (r.Has("AirSwing out of reach") && r.Has("read Whiff")), "no parry"), (r.YiClean, "Yi hurt")) };
            // From 150 the slash out of the roll reaches (from 200 it falls short, and the prediction knows it)
            yield return new Case { Id = "A-08", Gap = 150f, Move = "DashAttack", Force = Guard.RollThrough, Check = r => Need((r.Has("read DashIn"), "no dash in read"), (r.Took("roll through the", Guard.RollThrough), "no roll through"), (r.YiClean, "Yi hurt")) };
            yield return new Case { Id = "A-09", Gap = 150f, Move = "DashAttack", Force = Guard.Parry, Check = r => Need((r.Has("read DashIn"), "no dash in read"), (r.Took("parry the", Guard.Parry), "no parry"), (r.YiClean, "Yi hurt")) };
            // The charge already glowing when Yi starts deciding (from 250 he would walk into the band first)
            yield return new Case { Id = "A-15", Gap = 215f, YiChi = 2, Free = true, Jades = true, NoPursue = true, Setup = ChargeFirst, Watch = 2.5f, Check = r => Need((r.Has("sword wave at the charge"), "no sword wave")) };
            // A parry tapped: the release waits for its end (a parry held turns into the counter stance after 0.3 s,
            // ParryCounter, which a release goes through: no wait for that)
            yield return new Case { Id = "A-24", Gap = 150f, Setup = ParryThenFullHold, Input = ParryOver, Watch = 2f, Check = r => Need((r.Has("lets the held charge go"), "never let go"), (!r.Has("MARK let go in the parry"), "let go into the parry")) };
            yield return new Case { Id = "A-32", Gap = 60f, Move = "Heal", Check = r => Need((r.Has("read Open"), "drink not read"), (r.Has("pursue DrinkPotion"), "no pursuit"), (r.PlayerHit, "player not hit")) };
            yield return new Case { Id = "A-33", Gap = 120f, Move = "Attack1", Check = r => Need((r.Has("pursue whiff"), "no pursuit"), (r.PlayerHit, "player not hit")) };
            // The pursuit from 140-200 (the jump slash or the kick): the drink stands for the bounce, which the
            // player cannot be put in from that far
            yield return new Case { Id = "A-34", Gap = 180f, Move = "Heal", Check = r => Need((r.Has("pursue DrinkPotion"), "no pursuit"), (r.Has("-> Air"), "no jump slash or kick"), (r.PlayerHit, "player not hit")) };

            // ---- B. Detonation ----
            // B-05 (the detonation read with Yi hurt) cannot be set up: the talisman drops once the palm is over, so
            // no swing comes between, and the palm's own hurt is over before the detonation is read
            yield return new Case { Id = "B-06", Gap = 50f, Setup = TalismanStuck, Input = DrinkThenDetonate, Watch = 2.5f, Check = r => Need((r.Has("read Detonate"), "no detonation read"), (r.Has("break the detonation") || r.Has("cannot be broken"), "no decision on it"), (r.Has("break the detonation") ? !r.Has("HURT FooExplode") : r.Has("HURT FooExplode"), "broken but blasted, or not broken and not blasted")) };
            yield return new Case { Id = "B-07", Gap = 200f, Free = true, Setup = TalismanStuck, Input = Detonate, Check = r => Need((r.Has("read Detonate"), "no detonation read"), (!r.Between("read Detonate", "detonation", e => e.StartsWith("-> ") && e != "-> Idle"), "started a move before the answer"), (r.Has("break the detonation") || r.Has("cannot be broken"), "no decision on it")) };

            // ---- C. In the air ----
            yield return new Case { Id = "C-02", Gap = 150f, Weapon = Bow.Homing, Force = Guard.Parry, Input = JumpThen("Arrow", 0.05f), Watch = 2.5f, Check = r => Need((r.Has("air parry the Arrow"), "no air parry"), (r.YiClean, "Yi hurt")) };
            yield return new Case { Id = "C-03", Gap = 150f, Weapon = Bow.Piercing, Force = Guard.RollThrough, Input = JumpThen("Arrow", 0.05f), Check = r => Need((r.Has("air roll away from the Arrow"), "no air roll"), (r.YiClean, "Yi hurt")) };
            yield return new Case { Id = "C-04", Gap = 120f, PlayerChi = true, Force = Guard.RollThrough, Input = JumpThen("FooTap", 0.05f), Check = r => Need((r.Has("air roll away from the GroundPalm"), "no air roll"), (!r.Stuck, "talisman stuck")) };
            yield return new Case { Id = "C-05", Gap = 150f, Pick = "ignorehold", NoPursue = true, Force = Guard.Parry, Input = ChargeAtJump, Watch = 2.6f, Check = r => Need((r.Has("air parry the ChargeRelease"), "no air parry"), (r.YiClean, "Yi hurt")) };
            yield return new Case { Id = "C-06", Gap = 100f, Force = Guard.RollThrough, Input = JumpThen("JumpAttack", 0.05f), Check = r => Need((r.Has("air roll away from the"), "no air roll"), (r.YiClean, "Yi hurt")) };
            yield return new Case { Id = "C-07", Gap = 100f, Setup = TalismanStuck, Input = AirDetonate, Check = r => Need((r.Has("detonation seen in the air: taken"), "not taken in the air"), (r.Has("HURT FooExplode"), "not blasted")) };

            // ---- D. Hurt ----
            yield return new Case { Id = "D-01", Gap = 60f, Move = "Combo2", Force = Guard.Parry, Check = r => Need((r.Has("parry out of the hurt"), "no parry out of the hurt"), (r.Has("PARRY"), "the parry met nothing"), (r.YiHurt == 1, "the second swing landed")) };
            yield return new Case { Id = "D-02", Gap = 60f, PlayerChi = true, Pick = "palmdodge", Input = HitThenPalm, Check = r => Need((r.Has("palm feared out of the hurt"), "no roll for the palm out of the hurt"), (!r.Stuck, "talisman stuck")) };
            yield return new Case { Id = "D-03", Gap = 60f, Move = "Combo2", Force = Guard.RollBack, Check = r => Need((r.Has("escape") || r.Has("back from"), "no break away"), (r.Has("out of the hurt"), "not out of the hurt")) };
            // A homing arrow out of the hurt, the player with the chi: parried, not rolled (it follows a roll). The
            // hurt is put on directly: a swing's own read, which comes first, already rolls for the palm (D-02)
            yield return new Case { Id = "D-02-arrow", Gap = 60f, PlayerChi = true, Weapon = Bow.Homing, Pick = "palmdodge", Force = Guard.Parry, Input = HurtThenArrow, Watch = 2.5f, Check = r => Need((r.Has("read Arrow"), "no arrow read"), (r.Has("out of the hurt"), "not answered out of the hurt"), (!r.Has("palm feared"), "rolled for a palm with a homing arrow coming"), (r.YiClean, "hit by the arrow")) };
            yield return new Case { Id = "D-06", Gap = 60f, Input = ComboIntoEarlyParry, Watch = 2f, Check = r => Need((r.Has("PARRIED accurate=False"), "no late parry"), (!r.Has("palm feared"), "rolled for a palm after a late parry")) };

            // ---- E. Decide ----
            yield return new Case { Id = "E-05", Gap = 300f, Free = true, Ease = true, Watch = 2f, Check = r => Need((r.FirstMode == "Approach" || r.FirstMode.StartsWith("Air") || r.FirstMode.StartsWith("Move"), $"first went into {r.FirstMode}, not a move in"), (r.MinGap <= 170f, $"closest {r.MinGap:F0}, never in the band")) };

            // ---- F. Full strength ----
            // The player walks away in the set up (Yi held still), past the 0.8 s that tell keeping away
            yield return new Case { Id = "F-03", Gap = 200f, YiHp = 0.45f, NoPotion = true, Free = true, Pick = "hold", Setup = WalkAway, Watch = 1f, Check = r => Need((r.Has("player keeps away"), "no charge held")) };
            yield return new Case { Id = "F-04", Gap = 300f, YiHp = 0.45f, NoPotion = true, Free = true, Pick = "blitz", Setup = FullHold, Watch = 3f, Check = r => Need((r.Has("blitz starts"), "no blitz"), (r.Has("lets the held charge go"), "the charge not let go"), (r.PlayerHit, "player not hit")) };
            yield return new Case { Id = "F-09", Gap = 120f, YiHp = 0.4f, NoPotion = true, Free = true, Jades = true, Pick = "hold", Setup = KnockDown, Watch = 2.5f, Check = r => Need((r.Has("player down"), "no charge for the get up"), (!r.HitDown, "player hit while down")) };

            // ---- G. Potions ----
            yield return new Case { Id = "G-02", Gap = 100f, YiHp = 0.45f, Free = true, Pick = "healescape", Watch = 3f, Check = r => Need((r.Has("to heal"), "no break away to drink"), (r.Has("drink at"), "no drink"), (r.YiHpEnd > r.YiHp0, "no health back")) };
            yield return new Case { Id = "G-03", Gap = 200f, YiHp = 0.45f, Free = true, Input = HitTheDrink, Watch = 1f, Check = r => Need((r.Has("-> Heal"), "no drink"), (r.Has("HURT"), "not hit in the drink"), (r.PotionsEnd == r.Potions0, "potion used up")) };
            // The sword wave (the swings are dropped at full strength from 200)
            yield return new Case { Id = "G-04", Gap = 200f, YiHp = 0.45f, YiChi = 2, Free = true, Input = WaveFirst, Watch = 2f, Check = r => Need((r.Has("-> Attack"), "no attack"), (!r.Between("-> Attack", "-> Idle", "-> Heal"), "drank in the attack")) };

            // ---- H. Jades ----
            // 奉還玉's stance never taken for homing arrows: its window holds one, the next comes in its prepare
            yield return new Case { Id = "A-28-injured", Gap = 120f, Weapon = Bow.Homing, Move = "ArrowRapid", Force = Guard.Parry, Jades = true, Injured = true, Watch = 5f, Check = r => Need((r.Has("internal high=True"), "internal injury not high"), (!r.Has("counter stance for 奉還玉"), "counter stance against the homing arrows"), (r.Has("PARRY"), "arrow not parried"), (r.YiClean, "Yi hurt")) };
            yield return new Case { Id = "H-06", Gap = 120f, Weapon = Bow.Homing, Move = "Arrow", Force = Guard.Parry, Pick = "accurate", Jades = true, Watch = 2.5f, Check = r => Need((r.Has("PARRY accurate"), "no accurate parry"), (!r.PlayerHit, "the arrow parried hurt the player")) };

            // ---- I. The counter against arrows ----
            yield return new Case { Id = "I-06", Gap = 250f, Weapon = Bow.Piercing, Free = true, Pick = "stance", Setup = ShotAgo(2f), Watch = 1f, Check = r => Need((r.Has("counter stance for the arrow"), "no stance")) };
            // Past 0.6 s since the shot the stance may come: only the first 0.25 s are watched
            yield return new Case { Id = "I-07", Gap = 250f, Weapon = Bow.Piercing, Free = true, Pick = "stance", Setup = ShotAgo(0.3f), Watch = 0.25f, Check = r => Need((!r.Has("counter stance for the arrow"), "stance with the arrow in flight")) };
            // A homing shot from afar into the counter let go: dropped too (its attack blocks nothing), the arrow parried
            yield return new Case { Id = "I-05-released", Pick = "bluff", Gap = 150f, Weapon = Bow.Homing, Input = ArrowAtRelease, Watch = 3f, Check = r => Need((r.Has("read Arrow"), "no arrow read"), (r.Has("drop the counter stance"), "the counter kept"), (r.YiClean, "Yi hurt")) };
            // The player's chi blade into Yi's counter window: the counter injury and 奉還玉 reach the player
            yield return new Case { Id = "I-11-blade", NoPursue = true, Gap = 150f, PlayerChi = true, PlayerWave = true, Injured = true, Input = BladeAt(true), Watch = 2.5f, Check = r => Need((r.Has("MARK counter for the blade"), "no blade came"), (r.Has("COUNTER"), "blade not countered"), (r.Has("TRANSFER moved"), "nothing moved by 奉還玉"), (r.PlayerInternal, "no counter injury on the player"), (!r.PlayerHurt, "player hurt"), (r.YiClean, "Yi hurt")) };
            // The player's chi blade from out of the swing's reach, Yi left to answer it himself
            yield return new Case { Id = "A-35-blade", NoPursue = true, Gap = 150f, PlayerChi = true, PlayerWave = true, Input = BladeAt(false), Watch = 2.5f, Check = r => Need((r.Has("MARK blade near"), "no blade came"), (r.YiClean, "Yi hurt by the blade")) };
            // Measurement, not a check: the player's chi blade flying free (Yi far off), logged every frame
            yield return new Case { Id = "M-blade", NoPursue = true, Gap = 600f, PlayerChi = true, PlayerWave = true, Input = BladeMeter, Watch = 2.5f, Check = r => Need((r.Has("MARK blade seen"), "no blade")) };
            yield return new Case { Id = "I-08", Gap = 250f, Weapon = Bow.Piercing, Free = true, Pick = "stance", Force = Guard.RollThrough, Setup = ShotAgo(2f), Input = JumpThen("Arrow", 0.05f), Check = r => Need((!r.Between("read Arrow", "-> Idle", "counter stance"), "stance in the air"), (r.Has("air roll away from the Arrow"), "no air roll"), (r.YiClean, "Yi hurt")) };
        }

        // ---- Set ups and inputs, second batch ----

        /// <summary>Yi jumps straight up; the player's move this long after.</summary>
        private static Func<HubYi, Player, CaseRun, IEnumerator> JumpThen(string move, float delay)
        {
            return (boss, player, run) => JumpThenRun(boss, move, delay);
        }

        private static IEnumerator JumpThenRun(HubYi boss, string move, float delay)
        {
            boss.YiJumpsUp();
            yield return new WaitForSeconds(delay);
            yield return PlayerMoveMeter.Perform(move);
        }

        private void YiJumpsUp()
        {
            StartAir(new AirPlan { Name = "JumpUp", Steer = Steer.None, Hold = 0.6f, After = 0.15f });
        }

        /// <summary>Yi's attack held, full.</summary>
        private static IEnumerator FullHold(HubYi boss, Player player, CaseRun run)
        {
            boss.holdT = ChargedAt + 0.2f;
            boss.holdFx = -1;
            boss.HoldFx();
            yield return null;
        }

        /// <summary>The player's shot this long before the case.</summary>
        private static Func<HubYi, Player, CaseRun, IEnumerator> ShotAgo(float seconds)
        {
            return (boss, player, run) => ShotAgoRun(boss, seconds);
        }

        private static IEnumerator ShotAgoRun(HubYi boss, float seconds)
        {
            boss.lastPlayerArrowAt = Time.time - seconds;
            yield break;
        }

        /// <summary>The player's long charge started in the set up, glowing by the time Yi decides.</summary>
        private static IEnumerator ChargeFirst(HubYi boss, Player player, CaseRun run)
        {
            boss.StartCoroutine(PlayerMoveMeter.Perform("ChargeLong"));
            yield return new WaitForSeconds(0.6f);
        }

        /// <summary>The player's parry tapped, then Yi's attack held, full.</summary>
        private static IEnumerator ParryThenFullHold(HubYi boss, Player player, CaseRun run)
        {
            boss.StartCoroutine(PlayerMoveMeter.Perform("Parry"));
            yield return new WaitForSeconds(0.05f);
            yield return FullHold(boss, player, run);
        }

        /// <summary>The end of the player's parry, marked; marked too if the charge goes while it is on.</summary>
        private static IEnumerator ParryOver(HubYi boss, Player player, CaseRun run)
        {
            float t0 = Time.time;
            while (player.CurrentStateType == PlayerStateType.Parry && Time.time - t0 < 1f)
            {
                if (boss.mode == Mode.ChargeUp || boss.mode == Mode.Attack)
                {
                    run.Events.Add("MARK let go in the parry");
                    break;
                }
                yield return null;
            }
            run.Events.Add($"MARK parry over ({Time.time - t0:F2}s)");
            yield return new WaitForSeconds(1.2f);
        }

        /// <summary>
        /// Yi busy drinking (his combo would hit the player and cut the detonation), the detonation 0.05 s into it:
        /// answered once the drink is over.
        /// </summary>
        private static IEnumerator DrinkThenDetonate(HubYi boss, Player player, CaseRun run)
        {
            player.transform.position = new Vector3(boss.transform.position.x - run.Gap, player.transform.position.y, player.transform.position.z);
            player.Facing = Facings.Right;
            boss.StartHeal();
            yield return new WaitForSeconds(0.05f);
            yield return FakePlayer.Press(B.Foo, 1.2f);
        }

        /// <summary>Yi jumps straight up, the detonation as he goes.</summary>
        private static IEnumerator AirDetonate(HubYi boss, Player player, CaseRun run)
        {
            player.transform.position = new Vector3(boss.transform.position.x - run.Gap, player.transform.position.y, player.transform.position.z);
            player.Facing = Facings.Right;
            boss.YiJumpsUp();
            yield return new WaitForSeconds(0.1f);
            yield return FakePlayer.Press(B.Foo, 1.2f);
        }

        /// <summary>The player's charge (let go at 1.7 s); Yi jumps 0.2 s before the release.</summary>
        private static IEnumerator ChargeAtJump(HubYi boss, Player player, CaseRun run)
        {
            boss.StartCoroutine(PlayerMoveMeter.Perform("Charge"));
            yield return new WaitForSeconds(1.5f);
            boss.YiJumpsUp();
            yield return new WaitForSeconds(1f);
        }

        /// <summary>The swing on Yi, the palm 0.3 s after.</summary>
        private static IEnumerator HitThenPalm(HubYi boss, Player player, CaseRun run)
        {
            boss.StartCoroutine(PlayerMoveMeter.Perform("Attack1"));
            yield return new WaitForSeconds(0.3f);
            yield return PlayerMoveMeter.Perform("FooTap");
        }

        /// <summary>Yi knocked back as by a swing (no read of it), and a homing shot while he is hurt.</summary>
        private static IEnumerator HurtThenArrow(HubYi boss, Player player, CaseRun run)
        {
            boss.KnockBack(120f, 0f, "HurtOnGroundKnockBack");
            yield return PlayerMoveMeter.Perform("Arrow");
        }

        /// <summary>
        /// The player's three swings from out of reach, the third shooting the chi blade; as the blade comes near,
        /// Yi is put in the counter window (the window itself is tested here, not when he would let go for it).
        /// </summary>
        private static Func<HubYi, Player, CaseRun, IEnumerator> BladeAt(bool counter)
        {
            return (boss, player, run) => BladeRun(boss, run, counter);
        }

        private static IEnumerator BladeRun(HubYi boss, CaseRun run, bool counter)
        {
            // Attack pressed every 0.3 s until the blade flies (a press landing between swings is dropped)
            bool found = false;
            boss.StartCoroutine(PressUntil(B.Attack, 0.3f, 8, () => found));
            float t0 = Time.time;
            while (Time.time - t0 < 3f)
            {
                foreach (var t in UnityEngine.Object.FindObjectsOfType<Transform>())
                {
                    if (t.name.Contains("氣刃 chi blade") && t.GetComponentInParent<YiBlade>() == null
                        && Mathf.Abs(t.position.x - boss.transform.position.x) < 70f)
                    {
                        found = true;
                        run.Events.Add($"MARK {(counter ? "counter for the blade" : "blade near")} at {Mathf.Abs(t.position.x - boss.transform.position.x):F0}");
                        if (counter)
                        {
                            boss.CounterWindowNow();
                        }
                        yield return new WaitForSeconds(1f);
                        yield break;
                    }
                }
                yield return null;
            }
        }

        /// <summary>
        /// The player's third swing with 劍氣玉: from the Attack3Charged clip's start, every frame the blade's
        /// position (from the player at the swing), its hit box and whether its dealer is live, until it goes.
        /// </summary>
        private static IEnumerator BladeMeter(HubYi boss, Player player, CaseRun run)
        {
            bool swung = false;
            boss.StartCoroutine(PressUntil(B.Attack, 0.3f, 8, () => swung));
            float t0 = Time.time, start = -1f, x0 = player.transform.position.x;
            int f = player.Facing == Facings.Right ? 1 : -1;
            while (start < 0f && Time.time - t0 < 3f)
            {
                if (player.animator.GetCurrentAnimatorStateInfo(0).IsName("Attack3Charged"))
                {
                    swung = true;
                    start = Time.time;
                    x0 = player.transform.position.x;
                    f = player.Facing == Facings.Right ? 1 : -1;
                }
                yield return null;
            }
            if (start < 0f)
            {
                run.Events.Add("SETUP no third swing with the wave");
                yield break;
            }
            Plugin.Log.LogInfo($"[BladeMeter] swing start, player x={x0:F1} facing {f} y={player.transform.position.y:F1}");
            Transform blade = null;
            bool seen = false;
            while (Time.time - start < 1.5f)
            {
                if (blade == null)
                {
                    blade = UnityEngine.Object.FindObjectsOfType<Transform>().FirstOrDefault(t => t.name.Contains("氣刃 chi blade") && t.GetComponentInParent<YiBlade>() == null);
                }
                if (blade != null)
                {
                    if (!seen)
                    {
                        seen = true;
                        run.Events.Add("MARK blade seen");
                    }
                    if (!blade.gameObject.activeInHierarchy)
                    {
                        Plugin.Log.LogInfo($"[BladeMeter] {Time.time - start:F3} blade inactive");
                        break;
                    }
                    var det = blade.Find("Projectile FSM/FSM Animator/LogicRoot/HitFXProvider/rayCastDetector");
                    var box = det != null ? det.GetComponent<BoxCollider2D>() : null;
                    var pd = det != null ? det.Find("Posture Dealer") : null;
                    var ed = pd != null ? pd.GetComponent<EffectDealer>() : null;
                    string b = box != null ? $"box x[{(box.bounds.min.x - x0) * f:F1},{(box.bounds.max.x - x0) * f:F1}] y[{box.bounds.min.y - player.transform.position.y:F1},{box.bounds.max.y - player.transform.position.y:F1}] on={box.enabled && box.gameObject.activeInHierarchy}" : "no box";
                    Plugin.Log.LogInfo($"[BladeMeter] {Time.time - start:F3} root {(blade.position.x - x0) * f:F1} {b} dealer={(ed != null ? $"{ed.isActiveAndEnabled}" : "-")} player x {(player.transform.position.x - x0) * f:F1}");
                }
                yield return null;
            }
        }

        private static IEnumerator PressUntil(B button, float every, int times, Func<bool> done)
        {
            for (int i = 0; i < times && !done(); i++)
            {
                yield return FakePlayer.Press(button);
                yield return new WaitForSeconds(every);
            }
        }

        /// <summary>Yi's counter stance let go by itself (no attack), and the player shoots as the counter goes.</summary>
        private static IEnumerator ArrowAtRelease(HubYi boss, Player player, CaseRun run)
        {
            boss.StartCounter();
            boss.counterHoldFor = 0.3f;
            float t0 = Time.time;
            while (!(boss.mode == Mode.Counter && boss.counterPhase == CounterPhase.Defense) && Time.time - t0 < 2f)
            {
                yield return null;
            }
            if (boss.mode != Mode.Counter)
            {
                run.Events.Add("SETUP the counter was not let go");
                yield break;
            }
            run.Events.Add("MARK counter let go");
            yield return PlayerMoveMeter.Perform("Arrow");
        }

        /// <summary>The player's parry pressed early, then Yi's combo (its first hit 0.1 s in): not accurate.</summary>
        private static IEnumerator ComboIntoEarlyParry(HubYi boss, Player player, CaseRun run)
        {
            boss.StartCoroutine(PlayerMoveMeter.Perform("Parry"));
            yield return new WaitForSeconds(0.12f);
            boss.Face(-1f);
            boss.Combo(1f);
            yield return new WaitForSeconds(1.5f);
        }

        /// <summary>Once Yi drinks, the player is put next to him and swings.</summary>
        private static IEnumerator HitTheDrink(HubYi boss, Player player, CaseRun run)
        {
            float t0 = Time.time;
            while (boss.mode != Mode.Heal && Time.time - t0 < 1f)
            {
                yield return null;
            }
            if (boss.mode != Mode.Heal)
            {
                run.Events.Add("SETUP no drink");
                yield break;
            }
            player.transform.position = new Vector3(boss.transform.position.x - 60f, player.transform.position.y, player.transform.position.z);
            player.Facing = Facings.Right;
            yield return PlayerMoveMeter.Perform("Attack1");
        }

        /// <summary>Yi's sword wave at once (before anything else is decided).</summary>
        private static IEnumerator WaveFirst(HubYi boss, Player player, CaseRun run)
        {
            boss.Face(-1f);
            boss.WaveInPlace();
            yield return new WaitForSeconds(2f);
        }

        /// <summary>The player walks away from Yi for 0.9 s.</summary>
        private static IEnumerator WalkAway(HubYi boss, Player player, CaseRun run)
        {
            boss.StartCoroutine(PlayerMoveMeter.Perform("WalkLeft"));
            yield return new WaitForSeconds(0.9f);
        }

        /// <summary>The big sword knocks the player down (HubYiStrongTest); the case starts with the player lying.</summary>
        private static IEnumerator KnockDown(HubYi boss, Player player, CaseRun run)
        {
            forceJades = true;
            boss.chi = boss.ChiMax;
            boss.Demo("Charge");
            float t0 = Time.time;
            while (!PlayerDown(player) && Time.time - t0 < 3f)
            {
                yield return null;
            }
            if (!PlayerDown(player))
            {
                run.Events.Add("SETUP player not knocked down");
                yield break;
            }
            // The swing over before Yi is let free
            while ((boss.mode == Mode.ChargeUp || boss.mode == Mode.Attack) && Time.time - t0 < 4f)
            {
                yield return null;
            }
        }
    }
}
