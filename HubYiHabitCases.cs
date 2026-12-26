using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace NineSolsMemoryPractice
{
    /// <summary>
    /// Auto test phase "cases": the habits a player learned to punish in play (2026-12-25): the palm after a
    /// blocked combo, the roll's open start, the stance waited out, the run into a full charge, the drink with
    /// the blast on its way.
    /// </summary>
    internal partial class HubYi
    {
        private static IEnumerable<Case> HabitCases()
        {
            // The palm as the roll starts, and at the end of the blocked combo
            yield return new Case { Id = "R-01", Gap = 60f, PlayerChi = true, Input = RollAtPalm, Watch = 1.5f, Check = r => Need((r.Has("MARK roll"), "no palm to roll from"), (!r.Has("MARK open"), "receivers open on the roll's first frame"), (!r.Stuck, "talisman stuck in the roll's start")) };
            yield return new Case { Id = "R-02", Gap = 60f, PlayerChi = true, Pick = "palmdodge", Input = PalmAfterBlockedCombo, Watch = 2f, Check = r => Need((r.Has("after the blocked combo"), "no roll after the blocked combo"), (!r.Stuck, "talisman stuck")) };
            // The stance: none with a palm possible; left by itself; let go for a slash from past a swing's reach
            yield return new Case { Id = "I-12", Gap = 70f, PlayerChi = true, Injured = true, Jades = true, Free = true, Watch = 2.5f, Check = r => Need((r.Has("internal high=True"), "internal injury not high"), (!r.Has("-> Counter"), "a stance with the palm possible")) };
            yield return new Case { Id = "I-13", Pick = "leave", Gap = 100f, Setup = StanceUntil(0.5f), Watch = 1.5f, Check = r => Need((r.Has("leaves the stance"), "stance not left")) };
            yield return new Case { Id = "I-14", NoPursue = true, Gap = 140f, Setup = ChargeIntoStance, Watch = 1.5f, Check = r => Need((r.Has("COUNTER"), "slash not countered"), (r.YiClean, "Yi hurt")) };
            // The stance's own time over with the charge still held in reach: kept for the slash
            yield return new Case { Id = "I-16", NoPursue = true, Gap = 100f, Setup = ChargeHeldOn, Input = StanceAtCharge, Watch = 2f, Check = r => Need((r.Has("MARK slash"), "no slash"), (!r.Between("-> Counter", "MARK slash", "let go of the stance"), "let go ahead of the slash"), (r.Has("COUNTER"), "slash not countered"), (r.YiClean, "Yi hurt")) };
            // Both with a full charge: run in with his own, he does not let it go at the player's from the edge of his reach
            yield return new Case { Id = "A-51", NoPursue = true, Gap = 240f, Free = true, Setup = ChargeHeldOn, Input = OwnChargeIn, Watch = 1.6f, Check = r => Need((!r.Has("lets the held charge go"), "his charge let go at the player's"), (r.YiClean, "Yi hurt")) };
            // The full charge: a run in stopped, the close break a roll to the player's back
            yield return new Case { Id = "A-36", Gap = 330f, Setup = ChargeHeld, Input = RunsIn, Watch = 2.4f, Check = r => Need((r.Has("for the full charge"), "did not stop"), (r.YiClean, "Yi hurt")) };
            yield return new Case { Id = "A-37", NoPursue = true, Gap = 70f, Setup = ChargeHeld, Watch = 2.2f, Check = r => Need((r.Has("the charge"), "no answer to the charge"), (!r.Has(": swing"), "swung into a full charge"), (r.YiClean, "Yi hurt")) };
            // Spacing, or deciding, with a full charge held in reach: out of it before it is let go
            yield return new Case { Id = "A-38", Gap = 130f, Setup = ChargeHeld, Input = Spaces, Watch = 2.2f, Check = r => Need((r.YiClean, "Yi hurt"), (r.Has("MARK slash"), "no slash"), (!r.Has("MARK slash in reach"), "still in the slash's reach")) };
            yield return new Case { Id = "A-39", NoPursue = true, Free = true, Gap = 180f, Setup = ChargeHeld, Input = SlashMark, Watch = 2.2f, Check = r => Need((r.YiClean, "Yi hurt"), (r.Has("MARK slash"), "no slash"), (!r.Has("MARK slash in reach"), "still in the slash's reach")) };
            // The bow changed while the homing arrow flies: the arrow is parried all the same
            yield return new Case { Id = "A-28-swap", Gap = 330f, Weapon = Bow.Homing, Setup = HomingChases(true), Input = UntilHomingGone, Watch = 3f, Check = r => Need((r.Has("PARRY"), "no arrow parried")) };
            // A palm that sticks is always charged and set off
            yield return new Case { Id = "E-11", Gap = 60f, YiChi = 1, Endure = true, Input = PalmsPlayer, Watch = 1.5f, Check = r => Need((!r.Has("MARK no level"), "a palm picked with no level"), (r.Has("MARK sticks"), "did not stick"), (r.Has("talisman explodes"), "stuck and not set off")) };
            // A swing blocked, or parried, by a player who keeps the charge: no more swings into the slash
            yield return new Case { Id = "A-41", Gap = 60f, Pick = "chargeblock", Input = BlockedByCharge, Watch = 1.5f, Check = r => Need((r.Has("the charge held after the blocked swing"), "the combo went on")) };
            yield return new Case { Id = "A-42", Gap = 60f, AutoParry = true, Pick = "chargeblock", Setup = ChargeHeld, Input = SwingsAtCharge, Watch = 2.2f, Check = r => Need((r.Has("PARRIED"), "the swing not parried"), (r.Has("the charge held out of the parried swing"), "no answer to the charge"), (r.YiClean, "Yi hurt")) };
            // The same with the chi for the palm: it sticks and is set off
            yield return new Case { Id = "A-43", Gap = 60f, YiChi = 1, Endure = true, Pick = "chargepalm", Input = BlockedByCharge, Watch = 2f, Check = r => Need((r.Has("palm at the charge held after the blocked swing"), "no palm"), (r.Has("talisman explodes"), "not stuck and set off")) };
            // The piercing bow in hand, but a charge glowing: no stance for the arrow
            yield return new Case { Id = "I-15", Gap = 250f, Weapon = Bow.Piercing, Free = true, Pick = "stance", Setup = ChargeAfterShot, Watch = 0.6f, Check = r => Need((!r.Has("counter stance for the arrow"), "a stance with the charge glowing")) };
            // The palm's talisman on him: the player charging it is swung at
            yield return new Case { Id = "D-14", Gap = 60f, PlayerChi = true, Endure = true, Pick = "trade", Input = PalmInHurt, Watch = 2f, Check = r => Need((r.Stuck, "no talisman"), (r.Has("stays with the talisman"), "did not stay"), (r.PlayerHit, "player not hit"), (r.Count("LANDED 55") <= 1, "the third swing landed twice")) };
            // The same with the palm not read by the time he is free, and rolled away from (the control)
            yield return new Case { Id = "D-27", Gap = 60f, PlayerChi = true, Endure = true, Pick = "trade", Input = PalmUnread, Watch = 2f, Check = r => Need((r.Stuck, "no talisman"), (r.Has("stays with the talisman"), "did not stay"), (!r.Has("guard vs GroundPalm"), "dodged the palm on him already"), (r.PlayerHit, "player not hit")) };
            yield return new Case { Id = "D-27-leave", Gap = 60f, PlayerChi = true, Endure = true, Pick = "notrade", Input = PalmUnread, Watch = 2f, Check = r => Need((r.Stuck, "no talisman"), (!r.Has("stays with the talisman"), "stayed")) };
            // A charge let go as soon as it is full, from where his own reaches too: not started any more, unless his is
            // nearly full; and started all the same (the control)
            yield return new Case { Id = "A-58", Gap = 160f, PlayerChi = true, NoPursue = true, Pick = "outrange:timed", Input = ChargesUp, Watch = 2f, Check = r => Need((r.Has("MARK slash"), "no slash"), (r.Has("no time to outrange"), "the time not looked at"), (!r.Has("think: outrange"), "charged up all the same"), (r.YiClean, "Yi hurt")) };
            yield return new Case { Id = "A-58-ready", Gap = 160f, PlayerChi = true, NoPursue = true, Pick = "outrange:timed", Setup = NearlyFullHold, Input = ChargesUp, Watch = 2f, Check = r => Need((r.PlayerHit, "player not hit"), (r.Has("lets the held charge go"), "his charge not let go"), (r.YiClean || r.Before("LANDED", "HURT"), "hit first")) };
            yield return new Case { Id = "A-58-none", Gap = 160f, PlayerChi = true, NoPursue = true, Pick = "outrange", Input = ChargesUp, Watch = 2f, Check = r => Need((r.Has("MARK slash"), "no slash"), (r.Has("think: outrange the charge"), "did not charge up"), (!r.YiClean, "the slash did not land")) };
            // His own charge begun before the player's glow shows: too late, and early enough; and charged on (the control)
            yield return new Case { Id = "A-59", Gap = 160f, PlayerChi = true, NoPursue = true, Ease = true, Pick = "chargerace", Input = RacesCharge(0.2f), Watch = 2.4f, Check = r => Need((r.Has("MARK slash"), "no slash"), (r.Has(": out of it"), "charged on"), (r.YiClean, "Yi hurt")) };
            yield return new Case { Id = "A-59-first", Gap = 160f, PlayerChi = true, NoPursue = true, Ease = true, Pick = "chargerace", Input = RacesCharge(-0.4f), Watch = 2.4f, Check = r => Need((r.Has(": goes first"), "did not go first"), (r.PlayerHit, "player not hit"), (r.YiClean || r.Before("LANDED", "HURT"), "hit first")) };
            yield return new Case { Id = "A-59-none", Gap = 160f, PlayerChi = true, NoPursue = true, Ease = true, Pick = "nobreak", Input = RacesCharge(0.2f), Watch = 2.4f, Check = r => Need((r.Has("MARK slash"), "no slash"), (!r.YiClean, "the slash did not land")) };
            // The sword wave at a held charge: not at a full one; thrown all the same (the control); and one that
            // is in time (watched until the pressed keys of 3.8 s are over: they let go of the next one's charge)
            yield return new Case { Id = "A-63", Gap = 250f, YiChi = 2, Free = true, Jades = true, NoPursue = true, Setup = ChargeHeld, Input = SlashMark, Watch = 2.2f, Check = r => Need((r.Has("no wave at the charge"), "the wave not thought of"), (!r.Has("sword wave at the charge"), "a wave at the full charge"), (r.YiClean, "Yi hurt")) };
            yield return new Case { Id = "A-63-late", Gap = 250f, YiChi = 2, Free = true, Jades = true, NoPursue = true, Pick = "latewave", Setup = ChargeHeld, Input = SlashMark, Watch = 2.2f, Check = r => Need((r.Has("sword wave at the charge"), "no wave")) };
            yield return new Case { Id = "A-63-early", Gap = 215f, YiChi = 2, Jades = true, NoPursue = true, Input = WavesAtGlow, Watch = 3.5f, Check = r => Need((r.Has("sword wave at the charge"), "no wave"), (r.PlayerHit, "player not hit"), (r.YiClean, "Yi hurt")) };
            // An arrow shot as he decides: answered, no charge begun into it; and the control, which begins one
            yield return new Case { Id = "A-64", Gap = 330f, Weapon = Bow.Exploding, Free = true, NoPotion = true, Input = DecidesAtArrow, Watch = 1.2f, Check = r => Need((r.Has("MARK decides"), "no arrow seen"), (!r.Between("MARK decides", "guard vs Arrow", "-> ChargeUp"), "a charge begun into the arrow"), (r.Has("guard vs Arrow"), "the arrow not answered"), (!r.Has("HURT [effect]"), "hit by the arrow")) };
            yield return new Case { Id = "A-64-blind", Gap = 330f, Weapon = Bow.Exploding, Free = true, NoPotion = true, Pick = "arrowblind", Input = DecidesAtArrow, Watch = 1.2f, Check = r => Need((r.Has("MARK decides"), "no arrow seen"), (r.Between("MARK decides", "guard vs Arrow", "-> ChargeUp"), "no charge begun")) };
            // A jump in with the chi for the palm, and the air palm out of it
            yield return new Case { Id = "A-40", Gap = 150f, PlayerChi = true, Pick = "jumppalm", Move = "FwdFooAir", Check = r => Need((r.Has("the jump in"), "jump in not read"), (!r.Has("parry the jump in"), "parried a jump that may palm"), (!r.Stuck, "talisman stuck")) };
            // A charge held within a run of the slash's reach: got away from, then the drink
            yield return new Case { Id = "G-08", Gap = 230f, YiHp = 0.45f, Free = true, Setup = ChargeHeld, Input = DrinkMark, Watch = 2.2f, Check = r => Need((r.Has("the charge first"), "the charge not minded"), (!r.Has("MARK drink near"), "drank near the charge"), (r.YiClean, "Yi hurt")) };
            // The drink
            yield return new Case { Id = "G-05", Gap = 220f, Free = true, Endure = true, Setup = TalismanStuck, Input = DetonateAsDrinking, Check = r => Need((r.Has("MARK drink"), "no detonation to ask in"), (!r.Between("MARK drink", "HURT FooExplode", "-> Heal"), "drank into the blast")) };
            // A homing arrow out: neither the drink nor the shield is begun, with the bow changed since or not
            foreach (bool swap in new[] { false, true })
            {
                yield return new Case { Id = swap ? "G-06-swap" : "G-06", Gap = 330f, YiHp = 0.45f, Free = true, Weapon = Bow.Homing, Setup = HomingChases(swap), Input = UntilHomingGone, Watch = 4.5f, Check = r => Need((r.Has("a homing arrow is out"), "the arrow not minded"), (!r.Between("NOTE chased", "MARK arrows gone", "-> Heal"), "drank with the arrow out"), (r.Between("MARK arrows gone", "no such event", "drink at"), "no drink after the arrow")) };
            }
            yield return new Case { Id = "G-07", Gap = 330f, YiHp = 0.45f, NoPotion = true, Pick = "shield", Free = true, Weapon = Bow.Homing, Setup = HomingChases(true), Input = UntilHomingGone, Watch = 0.5f, Check = r => Need((r.Has("a homing arrow is out"), "the arrow not minded"), (!r.Between("NOTE chased", "MARK arrows gone", "-> Shield"), "raised the shield with the arrow out")) };
        }

        /// <summary>The player, away for a while, shoots; Yi has to decide on the frame he sees it.</summary>
        private static IEnumerator DecidesAtArrow(HubYi boss, Player player, CaseRun run)
        {
            boss.idleFor = 999f;
            yield return new WaitForSeconds(KeepAwayTime + 0.1f);
            boss.StartCoroutine(PlayerMoveMeter.Perform("Arrow"));
            float t0 = Time.time;
            while (boss.seen != Read.Arrow && Time.time - t0 < 1f)
            {
                yield return null;
            }
            if (boss.seen == Read.Arrow)
            {
                Rec("MARK decides");
                boss.idleFor = 0f;
            }
            yield return new WaitForSeconds(1f);
        }

        /// <summary>Yi's stance with its time over early, the player's full charge let go 1.2 s into it.</summary>
        private static IEnumerator StanceAtCharge(HubYi boss, Player player, CaseRun run)
        {
            boss.StartCounter();
            boss.counterHoldFor = 0.5f;
            yield return new WaitForSeconds(1.2f);
            Rec($"MARK slash at {Mathf.Abs(boss.transform.position.x - player.transform.position.x):F0}");
            FakePlayer.Set(FakePlayer.Button.Attack, false);
            yield return new WaitForSeconds(0.5f);
        }

        /// <summary>Yi, his own charge full and held, runs into its reach of a player holding one too.</summary>
        private static IEnumerator OwnChargeIn(HubYi boss, Player player, CaseRun run)
        {
            boss.holdT = ChargedAt;
            boss.holdFx = -1;
            boss.HoldFx();
            boss.StartApproach(boss.HeldChargeReach - 15f, Then.Decide);
            yield return new WaitForSeconds(1.2f);
            FakePlayer.Set(FakePlayer.Button.Attack, false);
            yield return new WaitForSeconds(0.3f);
        }

        /// <summary>A homing arrow shot and chasing Yi as the case starts; the bow then changed, or not.</summary>
        private static Func<HubYi, Player, CaseRun, IEnumerator> HomingChases(bool swap)
        {
            return (boss, player, run) => HomingChasesRun(boss, player, run, swap);
        }

        private static IEnumerator HomingChasesRun(HubYi boss, Player player, CaseRun run, bool swap)
        {
            boss.StartCoroutine(PlayerMoveMeter.Perform("Arrow"));
            float t0 = Time.time;
            while (!boss.ArrowsChasing && Time.time - t0 < 2f)
            {
                yield return null;
            }
            run.Events.Add(boss.ArrowsChasing ? "NOTE chased" : "SETUP no arrow chased Yi");
            while (player.CurrentStateType != PlayerStateType.Normal && Time.time - t0 < 3f)
            {
                yield return null;
            }
            var weapons = player.weaponDataCollection;
            var other = weapons.currentAcquiredList.FirstOrDefault(x => x != null && BowOf(x.name) == Bow.Piercing);
            if (swap && other != null)
            {
                weapons.SetCurrent(other);
            }
        }

        /// <summary>Marks when the last homing arrow is gone.</summary>
        private static IEnumerator UntilHomingGone(HubYi boss, Player player, CaseRun run)
        {
            float t0 = Time.time;
            while (boss.HomingOut && Time.time - t0 < 5f)
            {
                yield return null;
            }
            Rec("MARK arrows gone");
        }

        /// <summary>The player's palm, and Yi's roll on the very frame it starts.</summary>
        private static IEnumerator RollAtPalm(HubYi boss, Player player, CaseRun run)
        {
            boss.StartCoroutine(PlayerMoveMeter.Perform("FooTap"));
            float t0 = Time.time;
            while (player.CurrentStateType != PlayerStateType.FooAttack && Time.time - t0 < 0.5f)
            {
                yield return null;
            }
            if (player.CurrentStateType == PlayerStateType.FooAttack)
            {
                Rec("MARK roll");
                boss.RollThrough(player.transform.position.x - boss.transform.position.x);
                if (boss.hurtCol != null && boss.hurtCol.enabled)
                {
                    Rec("MARK open");
                }
            }
            yield return new WaitForSeconds(0.6f);
        }

        /// <summary>Yi hurt, so nothing dodges the palm, and the palm held into the detonation.</summary>
        private static IEnumerator PalmInHurt(HubYi boss, Player player, CaseRun run)
        {
            boss.KnockBack(40f, 0f, "HurtOnGroundKnockBack");
            float yi0 = boss.hp, most = 0f;
            boss.StartCoroutine(PlayerMoveMeter.Perform("FooHold"));
            for (float t0 = Time.time; Time.time - t0 < 1.6f; )
            {
                most = Mathf.Max(most, player.health.CurrentInternalInjuryValue);
                yield return null;
            }
            Rec($"NOTE player health {player.health.currentValue:F0} most internal {most:F0}, Yi lost {yi0 - boss.hp:F0}");
            // The move played to its end (2.5 s): its end lets go of the button the next case holds
            yield return new WaitForSeconds(1f);
        }

        /// <summary>As PalmInHurt, the read of the palm lost: he comes free without having decided on it.</summary>
        private static IEnumerator PalmUnread(HubYi boss, Player player, CaseRun run)
        {
            boss.KnockBack(40f, 0f, "HurtOnGroundKnockBack");
            boss.StartCoroutine(PlayerMoveMeter.Perform("FooHold"));
            for (float t0 = Time.time; Time.time - t0 < 2.6f;)
            {
                if (boss.mode == Mode.Hurt)
                {
                    boss.seen = Read.None;
                }
                yield return null;
            }
        }

        /// <summary>Both charge up, Yi this long after the player (before, when negative); the slash goes as soon as it is full.</summary>
        private static Func<HubYi, Player, CaseRun, IEnumerator> RacesCharge(float after)
        {
            return (boss, player, run) => RacesChargeRun(boss, player, run, after);
        }

        private static IEnumerator RacesChargeRun(HubYi boss, Player player, CaseRun run, float after)
        {
            if (after < 0f)
            {
                boss.Face(player.transform.position.x - boss.transform.position.x);
                boss.StartCharge(false);
                yield return new WaitForSeconds(-after);
                yield return ChargesUp(boss, player, run);
                yield break;
            }
            boss.StartCoroutine(ChargesUp(boss, player, run));
            yield return new WaitForSeconds(after);
            boss.Face(player.transform.position.x - boss.transform.position.x);
            boss.StartCharge(false);
            yield return new WaitForSeconds(2.2f);
        }

        /// <summary>Yi's own charge held, half a second short of full.</summary>
        private static IEnumerator NearlyFullHold(HubYi boss, Player player, CaseRun run)
        {
            boss.holdT = ChargedAt - 0.5f;
            boss.holdFx = -1;
            boss.HoldFx();
            yield return null;
        }

        /// <summary>Marks a drink begun with the charge glowing within a run of the slash's reach.</summary>
        private static IEnumerator DrinkMark(HubYi boss, Player player, CaseRun run)
        {
            var was = boss.mode;
            for (float t0 = Time.time; Time.time - t0 < 2.2f; was = boss.mode)
            {
                yield return null;
                float dist = Mathf.Abs(player.transform.position.x - boss.transform.position.x);
                if (boss.mode == Mode.Heal && was != Mode.Heal && ChargeNearDrink(dist))
                {
                    Rec($"MARK drink near at {dist:F0}");
                }
            }
        }

        /// <summary>Yi's palm at the levels he picks himself: many picks looked at, then one played out.</summary>
        private static IEnumerator PalmsPlayer(HubYi boss, Player player, CaseRun run)
        {
            for (int i = 0; i < 200; i++)
            {
                if (boss.PickFooLevel() < 1)
                {
                    Rec("MARK no level");
                    break;
                }
            }
            boss.Face(player.transform.position.x - boss.transform.position.x);
            boss.StartFoo(false, boss.PickFooLevel());
            float t0 = Time.time;
            while (boss.talisman == null && Time.time - t0 < 0.5f)
            {
                yield return null;
            }
            if (boss.talisman != null)
            {
                Rec("MARK sticks");
            }
        }

        /// <summary>The detonation, and Yi's decision to drink 0.3 s before its blast, with room to.</summary>
        private static IEnumerator DetonateAsDrinking(HubYi boss, Player player, CaseRun run)
        {
            boss.StartCoroutine(Detonate(boss, player, run));
            float t0 = Time.time;
            while (Time.time - t0 < 1.5f)
            {
                if (boss.TalismanOnMe && boss.detonateFrom > 0f && Time.time >= boss.detonateFrom + DetonateBlastAt - 0.3f)
                {
                    boss.ToIdle(0.5f);
                    Rec("MARK drink");
                    boss.HealsNow(HealFar + 20f, player.transform.position.x - boss.transform.position.x, PlayerStateType.Normal);
                    break;
                }
                yield return null;
            }
            yield return new WaitForSeconds(0.6f);
        }

        /// <summary>Yi's combo with its first swing noted as blocked and the player's charge taken as glowing.</summary>
        private static IEnumerator BlockedByCharge(HubYi boss, Player player, CaseRun run)
        {
            boss.Face(player.transform.position.x - boss.transform.position.x);
            fakeCharge = true;
            boss.Combo(1f);
            for (float t0 = Time.time; boss.mode == Mode.Attack && Time.time - t0 < 1.2f; )
            {
                boss.lastBlockedAt = Time.time;
                yield return null;
            }
            fakeCharge = false;
            boss.lastBlockedAt = -99f;
        }

        /// <summary>Yi's combo at the full charge, the player parrying it.</summary>
        private static IEnumerator SwingsAtCharge(HubYi boss, Player player, CaseRun run)
        {
            boss.Face(player.transform.position.x - boss.transform.position.x);
            boss.Combo(1f);
            yield return SlashMark(boss, player, run);
        }

        private static IEnumerator ChargeAfterShot(HubYi boss, Player player, CaseRun run)
        {
            yield return ChargeHeld(boss, player, run);
            boss.lastPlayerArrowAt = Time.time - 2f;
        }

        /// <summary>
        /// Yi's combo with its last swing noted as blocked (the auto parry is an accurate one), the palm 0.15 s
        /// after the combo's end.
        /// </summary>
        private static IEnumerator PalmAfterBlockedCombo(HubYi boss, Player player, CaseRun run)
        {
            boss.Face(-1f);
            boss.Combo(1f);
            float t0 = Time.time;
            while (!(boss.mode == Mode.Attack && boss.queue.Count == 0) && Time.time - t0 < 2.5f)
            {
                yield return null;
            }
            while (boss.mode == Mode.Attack && Time.time - t0 < 3.5f)
            {
                boss.lastBlockedAt = Time.time;
                yield return null;
            }
            yield return new WaitForSeconds(0.15f);
            yield return PlayerMoveMeter.Perform("FooTap");
        }

        private static Func<HubYi, Player, CaseRun, IEnumerator> StanceUntil(float hold)
        {
            return (boss, player, run) => StanceUntilRun(boss, hold);
        }

        private static IEnumerator StanceUntilRun(HubYi boss, float hold)
        {
            boss.StartCounter();
            boss.counterHoldFor = hold;
            yield return new WaitForSeconds(0.2f);
        }

        /// <summary>The player's charge full, Yi kept out of the swing it starts with.</summary>
        private static IEnumerator ChargeHeld(HubYi boss, Player player, CaseRun run)
        {
            boss.transform.position = new Vector3(player.transform.position.x + 330f, boss.groundY, boss.transform.position.z);
            // The charge of the case before is let go first
            float t0 = Time.time;
            while (ChargeShows(player) && Time.time - t0 < 3f)
            {
                yield return null;
            }
            boss.StartCoroutine(PlayerMoveMeter.Perform("ChargeLong"));
            t0 = Time.time;
            while (player.AttackChargedTimer < 999f && Time.time - t0 < 2.6f)
            {
                yield return null;
            }
            if (player.AttackChargedTimer < 999f)
            {
                run.Events.Add("SETUP the charge never got full");
            }
            boss.transform.position = new Vector3(player.transform.position.x + run.Gap, boss.groundY, boss.transform.position.z);
        }

        /// <summary>The player's charge just showing, Yi put in place and asked for the wave.</summary>
        private static IEnumerator WavesAtGlow(HubYi boss, Player player, CaseRun run)
        {
            boss.StartCoroutine(PlayerMoveMeter.Perform("ChargeLong"));
            float t0 = Time.time;
            while (!ChargeShows(player) && Time.time - t0 < 1.5f)
            {
                yield return null;
            }
            boss.transform.position = new Vector3(player.transform.position.x + run.Gap, boss.groundY, boss.transform.position.z);
            float dx = player.transform.position.x - boss.transform.position.x;
            Rec($"MARK glow, full in {ChargeFullIn(player):F2}");
            boss.WaveAtCharge(Mathf.Abs(dx), dx);
        }

        private static IEnumerator Spaces(HubYi boss, Player player, CaseRun run)
        {
            boss.StartSpace(player.transform.position.x - boss.transform.position.x, "for the test");
            yield return SlashMark(boss, player, run);
        }

        /// <summary>Marks where Yi is on the frame the full charge is let go (the slash then carries the player 50 on).</summary>
        private static IEnumerator SlashMark(HubYi boss, Player player, CaseRun run)
        {
            float t0 = Time.time;
            while (player.CurrentStateType != PlayerStateType.Attack && Time.time - t0 < 2.2f)
            {
                yield return null;
            }
            if (player.CurrentStateType == PlayerStateType.Attack)
            {
                float dist = Mathf.Abs(player.transform.position.x - boss.transform.position.x);
                Rec($"MARK slash {(dist < ChargeReach ? "in reach" : "clear")} at {dist:F0}");
            }
        }

        private static IEnumerator RunsIn(HubYi boss, Player player, CaseRun run)
        {
            boss.StartApproach(DashAttackReach, Then.DashAttack);
            yield return new WaitForSeconds(1f);
        }
    }
}
