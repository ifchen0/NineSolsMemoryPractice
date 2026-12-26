using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace NineSolsMemoryPractice
{
    /// <summary>
    /// Yi's answers to a player standing in a charge, by distance: close in, one of his moves breaks it (the
    /// swings, the kick, the palm); from 150 his own charged attack, when it is let go
    /// first (the player's slash reaches about as far, 182 against 184); further out, the sword wave from where he stands.
    /// Each move that costs chi is only picked with the chi for it.
    /// </summary>
    internal partial class HubYi
    {
        /// <summary>Share of the decisions out of the charge's reach that take the charged attack, when it fits.</summary>
        private const float OutrangeRate = 0.5f;

        /// <summary>Share of the decisions far from a held charge that fire the sword wave, with two chi.</summary>
        private const float WaveAtChargeRate = 0.5f;

        /// <summary>
        /// Furthest the wave is fired from where Yi stands: the blade hit at 199 in the jades test and fell short
        /// at 208 and 215 in the charges test; from further, Yi first walks in to <see cref="WaveWalkTo"/>.
        /// </summary>
        private const float WaveChargeMax = 195f;

        private const float WaveWalkTo = 185f;

        /// <summary>
        /// From the wave's start to its blade's hit from <see cref="WaveWalkTo"/>. That is inside the slash's reach, and the
        /// recovery long: a player whose charge is full by then slashed him for 128 or 232 against the blade's 40
        /// (9 of 24 waves in 84 bot fights, 2026-12-26).
        /// </summary>
        private const float WaveHits = 0.45f;

        /// <summary>
        /// The charged attack answers a charge from past the break band. This is not out of the slash's reach (182 with
        /// the big sword, 162 without), so his has to be out first.
        /// </summary>
        private const float OutrangeFrom = 150f;

        /// <summary>Where Yi stops when he walks in on a held charge, inside the break band.</summary>
        private const float BreakChargeAt = 115f;

        /// <summary>From this close the roll ends behind the player.</summary>
        private const float BehindRollMax = 80f;

        /// <summary>The slash lands 0.18 s after the release; this much of it is left as a margin.</summary>
        private const float ChargeRace = 0.1f;

        /// <summary>Seconds until the player's charge is full (0 when it is); it can be let go from then on.</summary>
        private static float ChargeFullIn(Player p)
        {
            return p.AttackChargedTimer >= 999f ? 0f : Mathf.Max(0f, 0.5f + p.mainAbilities.ChargedAttackChargeTime.Value - p.AttackChargedTimer);
        }

        /// <summary>Whether a hit started now, or after a run down to a gap, comes too late for the charge glowing.</summary>
        private bool ChargeWins(float dist, float runTo = -1f)
        {
            var p = Player.i;
            if (p == null || !ChargePickFree || !ChargeShows(p))
            {
                return false;
            }
            float lead = runTo >= 0f && dist > runTo ? (dist - runTo) / RunSpeed + LeadFor(runTo) : LeadFor(dist);
            return lead > ChargeFullIn(p) + ChargeRace;
        }

        /// <summary>Out of the charged slash's reach, with a step of the player's to spare.</summary>
        private const float ChargeSafe = ChargeReach + 15f;

        /// <summary>
        /// A charge glowing that will be full before Yi could hit or walk clear of it, and he is in its reach.
        /// </summary>
        private bool InChargeReach(float dist)
        {
            var p = Player.i;
            return p != null && ChargePickFree && dist < ChargeSafe && ChargeShows(p)
                && (ChargeWins(dist) || ChargeFullIn(p) < (ChargeSafe - dist) / RunSpeed + 0.2f);
        }

        /// <summary>
        /// Out of a full charge's reach: rolled back, or run when the roll is not ready. The spacing band (90-150)
        /// and the wait at 150-200 were inside it (play 2026-12-25: hit there twice). False with a wall behind.
        /// </summary>
        private bool LeavesCharge(float dist, float dx)
        {
            return InChargeReach(dist) && ClearsCharge(dist, dx, ChargeSafe);
        }

        /// <summary>
        /// Clear of the slash through a drink: a player charging can run at him for the 0.5 s of it (play
        /// 2026-12-25: a drink begun at 210, hit as it ended).
        /// </summary>
        private const float DrinkChargeSafe = ChargeReach + 75f;

        /// <summary>The player's charge glows, near enough to land the slash in a drink begun now.</summary>
        private static bool ChargeNearDrink(float dist)
        {
            var p = Player.i;
            return p != null && dist < DrinkChargeSafe && ChargeShows(p);
        }

        /// <summary>Away from a charge until past the distance given. False with a wall behind.</summary>
        private bool ClearsCharge(float dist, float dx, float safe)
        {
            int away = dx > 0f ? -1 : 1;
            if (WallWithin(away, 80f))
            {
                return false;
            }
            if (RollCooled && !RetreatedRecently)
            {
                BackOff(dx, "the full charge", false);
                return true;
            }
            if (MeetsCharge(dist, dx))
            {
                return true;
            }
            GetsClear(dist, dx, safe);
            return true;
        }

        /// <summary>On his way out of a full charge's reach, a moment after deciding on it.</summary>
        private bool WalkingClear(float dx)
        {
            return mode == Mode.Space && Time.time - meetChargeAt < MeetChargeGap && stepDir == (dx > 0f ? -1 : 1) && Time.time < stepUntil;
        }

        /// <summary>
        /// A player coming after him catches his run from here: from 100 to 160 it was hit 10 of 23 times, from
        /// further or closer never in 38 (play 2026-12-25).
        /// </summary>
        private const float CaughtFrom = 100f, CaughtTo = 160f;

        /// <summary>
        /// Jumps back instead of running, the roll most often on its cooldown: as it is, or with the air roll as
        /// soon as that is over, on away or back over the player. Hit by the slash let go on landing (test A-57):
        /// 1 of 12, 0 of 12 and 0 of 12, against 4 of 12 for the run.
        /// </summary>
        private bool JumpsClear(float dist, float dx)
        {
            if (Airborne || dist < CaughtFrom || dist > CaughtTo || WallWithin(dx > 0f ? -1 : 1, 80f))
            {
                return false;
            }
            string way = forceBreak != null && forceBreak.StartsWith("jump:") ? forceBreak.Substring(5) : new[] { "alone", "roll away", "roll back in" }[YiRandom.Range(0, 3)];
            Think($"jump back clear of the full charge at {dist:F0}: {way}");
            JumpClear(way);
            return true;
        }

        private void JumpClear(string way)
        {
            lastRetreatAt = Time.time;
            // Not named as the plain jump back: that one may end in a palm
            var p = new AirPlan { Name = "JumpClear", Steer = Steer.Away, AirJumpAt = 0.3f, FaceBack = true, After = 0.15f };
            if (way != "alone")
            {
                p.Act = AirAct.Dash;
                p.ActAt = Mathf.Max(0.12f, yiRollReadyAt - Time.time);
                p.DashAway = way == "roll away";
            }
            StartAir(p);
        }

        /// <summary>Out of a charge's reach, past the distance given: run, or jumped back where the run is caught.</summary>
        private void GetsClear(float dist, float dx, float safe)
        {
            if (JumpsClear(dist, dx))
            {
                return;
            }
            if (mode != Mode.Space)
            {
                StartSpace(dx, "out of the full charge");
            }
            Step(dx > 0f ? -1 : 1, Mathf.Clamp((safe + 10f - dist) / RunSpeed, StepMin, 0.6f));
        }

        /// <summary>
        /// Running in at a charge that will be full first: stopped just out of its reach, and decided again. The
        /// glow is read once, and read from afar nothing was done about it: he ran on into the slash. Not on the way
        /// to the reach of his own full charge, which lies inside the player's: he never let it go.
        /// </summary>
        private bool StopsForCharge(float dist, float dx)
        {
            // Closer in, only a run for a hit
            if (dist < OutrangeFrom && (approachThen == Then.Queue || approachThen == Then.Combo || approachThen == Then.DashAttack) && ChargeBeatsRun(dist, dx, approachGoal))
            {
                StopsSwings(dist, dx);
                return true;
            }
            if (approachThen == Then.Wave || (HoldFull && approachThen == Then.Decide && approachGoal >= PlainChargeReach - 20f) || dist > ChargeSafe || dist < OutrangeFrom || !ChargeWins(dist, approachGoal))
            {
                return false;
            }
            Think($"stops at {dist:F0} for the full charge");
            queue.Clear();
            if (!LeavesCharge(dist, dx))
            {
                StartSpace(dx, "out of the full charge");
            }
            return true;
        }

        /// <summary>With chi, the share of blocked swings at a held charge answered with the palm instead of a roll.</summary>
        private const float BlockedPalmRate = 0.5f;

        /// <summary>
        /// The player parried a swing and still holds the charge (it is kept through a parry): the slash is what
        /// comes next. The palm, which no parry stops, or a roll: to the player's back from close, else back. Not
        /// every time, as with the palm feared. Play 2026-12-25: 3 of 6 slashes landed out of a blocked swing.
        /// </summary>
        private bool LeavesBlockedCharge(float dx, string why)
        {
            var p = Player.i;
            float dist = Mathf.Abs(dx);
            bool forced = testPick == "chargeblock" || testPick == "chargepalm";
            if (p == null || Airborne || !ChargeShows(p) || dist >= ChargeSafe || (testPick != null && !forced)
                || (!forced && YiRandom.Value >= Mathf.Lerp(0.85f, 0.5f, Ease)))
            {
                return false;
            }
            bool palm = CanFoo && dist > 30f && dist < PalmFrom && (testPick == "chargepalm" || YiRandom.Value < BlockedPalmRate);
            if (!palm && !RollCooled)
            {
                return false;
            }
            queue.Clear();
            if (InPattern)
            {
                EndPattern("a charge held through the block");
            }
            int back = dx > 0f ? -1 : 1;
            if (palm)
            {
                Think($"palm at the charge held {why} at {dist:F0}");
                Face(dx);
                StartFoo(false, PickFooLevel());
            }
            else if (dist <= BehindRollMax || WallWithin(back, 80f))
            {
                Think($"roll through the charge held {why} at {dist:F0}");
                RollThrough(dx);
            }
            else
            {
                Think($"roll back from the charge held {why} at {dist:F0}");
                lastRetreatAt = Time.time;
                puppet.Facing = back;
                StartMove("Dash", 1f, 0.15f, true);
            }
            return true;
        }

        // The answers to a charge not full yet, by weight. The charge is held as a bait too (play 2026-12-25: 38 of 58
        // answers were the swing, 22 of them parried or blocked, a talisman stuck within 1.3 s of 6): the swing is
        // about a third with no chi. The palm, which no parry stops, weighs most with the chi for it.
        // From past the run in (DashAttackMin) the swing is the dash attack, which a roll or the slash beat (bot fights
        // 2026-12-26: Yi lost 53, the player 39, against 6 and 33 from closer): seldom, the kick or a run in instead.
        private const float DashSwingWeight = 0.5f, FarKickWeight = 2.5f, StepWeight = 1.5f;
        private const float SwingWeight = 2f, KickWeight = 1.5f, PalmWeight = 4f, ThroughWeight = 1.5f, BackWeight = 1f, WaitWeight = 1.5f;

        /// <summary>Waiting for what the charge turns into: this long at most, and over this long before it is full.</summary>
        private const float BaitWaitMin = 0.25f, BaitWaitMax = 0.6f, BaitLeave = 0.35f;

        /// <summary>Until then he stands near a charge that is not full yet, and only then leaves its reach.</summary>
        private float baitUntil = -99f;

        /// <summary>What to do about a charge that is not full before a hit could land.</summary>
        private string PickBreak(float dist, float dx)
        {
            int back = dx > 0f ? -1 : 1;
            bool far = dist >= DashAttackMin;
            var ways = new List<(string way, float w)> { ("swing", far ? DashSwingWeight : SwingWeight) };
            if (far && !ChargeBeatsRun(dist, dx, ComboRange))
            {
                ways.Add(("step", StepWeight));
            }
            if (dist > 60f && Player.i.IsOnGround)
            {
                ways.Add(("kick", far ? FarKickWeight : KickWeight));
            }
            if (CanFoo && dist > 30f && dist < PalmFrom)
            {
                ways.Add(("palm", PalmWeight));
            }
            if (RollCooled && dist <= BehindRollMax + 20f)
            {
                ways.Add(("through", ThroughWeight));
            }
            if (RollCooled && !RetreatedRecently && !WallWithin(back, 80f))
            {
                ways.Add(("back", BackWeight));
            }
            if (ChargeFullIn(Player.i) > BaitLeave + BaitWaitMin && !WallWithin(back, WallCheck))
            {
                ways.Add(("wait", WaitWeight));
            }
            float r = YiRandom.Value * ways.Sum(x => x.w);
            foreach (var (way, w) in ways)
            {
                if (r < w)
                {
                    return way;
                }
                r -= w;
            }
            return "swing";
        }

        /// <summary>Close to a held charge: a move picked at random among those that fit the gap and the chi.</summary>
        private void BreakCharge(float dist, float dx, string given = null)
        {
            string pick = given ?? forceBreak;
            if (pick == null || (pick == "wait" && ChargeWins(dist)))
            {
                pick = ChargeWins(dist) ? PickFull(dist, dx) : PickBreak(dist, dx);
            }
            Think($"break the charge at {dist:F0}: {pick}");
            Face(dx);
            switch (pick)
            {
                case "kick":
                    StartAir(KickPlan(dist));
                    break;
                case "step":
                    // Decided again on the way when the charge gets there first (StopsForCharge)
                    StartApproach(ComboRange, Then.Combo);
                    break;
                case "through":
                    RollThrough(dx);
                    break;
                case "back":
                    BackOff(dx, "the charge", false);
                    break;
                case "palm":
                    StartFoo(false, PickFooLevel());
                    break;
                case "over":
                    StartAir(OverChargePlan());
                    break;
                case "clear":
                    GetsClear(dist, dx, ChargeSafe);
                    break;
                case "wait":
                    baitUntil = Time.time + Mathf.Min(YiRandom.Range(BaitWaitMin, BaitWaitMax), Mathf.Max(0f, ChargeFullIn(Player.i) - BaitLeave));
                    StartSpace(dx, "for what the charge turns into");
                    break;
                default:
                    if (dist < ComboRange + 10f)
                    {
                        Combo(0.3f + YiRandom.Value * 0.7f);
                    }
                    else
                    {
                        DashAttack(dist);
                    }
                    break;
            }
        }

        /// <summary>From further the kick falls short of a player standing with a full charge.</summary>
        private const float KickFullMax = 137f;

        /// <summary>
        /// Full before the hit could land: the slash wins that race. Rolled through to the player's back, over it
        /// with the kick, or left; swung at only from close by, with nothing else to do.
        /// </summary>
        private string PickFull(float dist, float dx)
        {
            int back = dx > 0f ? -1 : 1;
            var picks = new List<string>();
            if (dist <= BehindRollMax && RollCooled)
            {
                picks.Add("through");
            }
            // No jump slash: it swings at the top of its arc, over a player standing to charge (missed from 100 and 140).
            // No kick at a player in the air: met there, the charge lets go first (play 2026-12-25: twice). From 145 it
            // falls short, down in front of the charge (test A-55-run: 2 of 2; from 124 and 136 it hit)
            if (dist > 60f && dist < KickFullMax && Player.i.IsOnGround)
            {
                picks.Add("kick");
            }
            if (dist > BehindRollMax && RollCooled && !RetreatedRecently && !WallWithin(back, 80f))
            {
                picks.Add("back");
            }
            if (picks.Count == 0)
            {
                picks.Add(dist > BehindRollMax && !WallWithin(back, 80f) ? "clear" : "swing");
            }
            return picks[YiRandom.Range(0, picks.Count)];
        }

        /// <summary>Seconds until his own charged attack can go: what is left of a held charge, or a whole one (StartCharge).</summary>
        private float OwnChargeLeft => Holding ? Mathf.Max(0f, ChargedAt - holdT) + 0.1f : ChargedAt + 0.4f;

        /// <summary>
        /// From past the break band: the charged attack, plain or with the big sword, when it gets there and goes before
        /// the player's can; else out of the slash's reach. Begun from nothing at a glowing charge it was too late every
        /// time (bot fights 2026-12-26: hit 5 of 5, still charging).
        /// </summary>
        private bool OutrangeCharge(float dist, float dx)
        {
            if (dist < OutrangeFrom || Airborne || (!forceJades && (testPick != null ? !testPick.StartsWith("outrange") : YiRandom.Value >= OutrangeRate)))
            {
                return false;
            }
            // Tests of the attack itself ("outrange", "outrange-space") and the jades' take it whatever the time
            bool timed = !forceJades && (testPick == null || testPick == "outrange:timed");
            if (timed && OwnChargeLeft > ChargeFullIn(Player.i))
            {
                Think($"no time to outrange the charge from {dist:F0}: his in {OwnChargeLeft:F2}s, the player's in {ChargeFullIn(Player.i):F2}s");
                return ClearsCharge(dist, dx, ChargeSafe);
            }
            if (!ChargeFits(dist))
            {
                return false;
            }
            Think($"outrange the charge from {dist:F0}");
            Face(dx);
            StartCharge(false);
            return true;
        }

        /// <summary>
        /// Charging up already when the player's glow is seen: let go as soon as it is full when that is still first,
        /// else out of the slash's reach. He charged on into it before (bot fights 2026-12-26: hit 4 of 4).
        /// </summary>
        private bool ChargesTooLate(float dx)
        {
            var p = Player.i;
            float dist = Mathf.Abs(dx);
            if (mode != Mode.ChargeUp || chargeAir || chargeStage >= 3 || Airborne || p == null || dist >= ChargeSafe || !ChargeShows(p)
                || (testPick != null && testPick != "chargerace"))
            {
                return false;
            }
            if (testPick == null && EaseSkips(EaseSkipGuard, "charges on at the ChargeHold"))
            {
                return true;
            }
            float mine = ChargedAt - modeTime + 0.05f, theirs = ChargeFullIn(p);
            if (mine <= theirs)
            {
                chargeRelease = Mathf.Min(chargeRelease, ChargedAt);
                Think($"charge race at {dist:F0}: his in {mine:F2}s, the player's in {theirs:F2}s: goes first");
                return true;
            }
            if (WallWithin(dx > 0f ? -1 : 1, 80f))
            {
                return false;
            }
            Think($"charge race at {dist:F0}: his in {mine:F2}s, the player's in {theirs:F2}s: out of it");
            ChargeFx(false, false);
            return ClearsCharge(dist, dx, ChargeSafe);
        }

        /// <summary>The player's charge is full before the wave, walked in for or not, can hit.</summary>
        private bool WaveTooLate(float dist)
        {
            var p = Player.i;
            float walk = Mathf.Max(0f, dist > WaveChargeMax ? dist - WaveWalkTo : 0f) / RunSpeed;
            return testPick != "latewave" && p != null && ChargeFullIn(p) < walk + WaveHits;
        }

        /// <summary>Far from a held charge, with two chi: the sword wave, walking in first when the blade would fall short.</summary>
        private bool WaveAtCharge(float dist, float dx)
        {
            if (chi < SwordWaveChi || Airborne || (!forceJades && YiRandom.Value >= WaveAtChargeRate))
            {
                return false;
            }
            if (WaveTooLate(dist))
            {
                Think($"no wave at the charge from {dist:F0}: full in {ChargeFullIn(Player.i):F2}s");
                return false;
            }
            Face(dx);
            if (dist > WaveChargeMax)
            {
                Think($"walk in from {dist:F0} for the wave at the charge");
                StartApproach(WaveWalkTo, Then.Wave);
                return true;
            }
            WaveInPlace();
            return true;
        }

        /// <summary>The charged third swing where Yi stands, for its sword wave; short of chi, a short wait instead.</summary>
        private void WaveInPlace()
        {
            if (chi < SwordWaveChi || Airborne)
            {
                ToIdle(0.2f);
                return;
            }
            chi -= SwordWaveChi;
            Think($"sword wave at the charge (chi {chi:F0} left)");
            queue.Clear();
            playing = "Attack3Charged";
            SetMode(Mode.Attack);
            puppet.MoveScale = 0.55f;
            SetAttackDir();
            puppet.Play(playing);
        }

        /// <summary>Test runs: the break move to take, or null for a random one.</summary>
        private static string forceBreak;

        /// <summary>Test runs: the boss sees a held charge whatever the player does.</summary>
        private static bool fakeCharge;

        /// <summary>
        /// Auto test phase "idle": Yi standing, first with nothing to do, then with the player holding a charge
        /// out of reach and no chi for the wave; every 0.05 s the Idle clip's time and speed, Yi's and the
        /// player's, to see whether the clip keeps starting over.
        /// </summary>
        private static IEnumerator IdleClipTest(HubYi boss, Player player)
        {
            Plugin.Log.LogInfo("[HubYi] ===== test phase idle");
            foreach (var (what, charge) in new[] { ("still", false), ("farCharge", true) })
            {
                standStill = true;
                boss.ToIdle(999f);
                yield return new WaitForSeconds(0.5f);
                boss.chi = 0;
                boss.transform.position = new Vector3(player.transform.position.x + 260f, boss.groundY, boss.transform.position.z);
                fakeCharge = charge;
                standStill = !charge;
                boss.idleFor = charge ? 0f : 999f;
                Plugin.Log.LogInfo($"[HubYi] idle test {what} start");
                float t0 = Time.time;
                float next = 0f;
                while (Time.time - t0 < 2f && Current == boss)
                {
                    if (Time.time >= next)
                    {
                        next = Time.time + 0.05f;
                        var yi = boss.puppet.Animator.GetCurrentAnimatorStateInfo(0);
                        var pl = player.animator.GetCurrentAnimatorStateInfo(0);
                        Plugin.Log.LogInfo($"[HubYi] idle test {what} {Time.time - t0:F2} Yi idle={yi.IsName("Idle")} t={yi.normalizedTime:F3} len={yi.length:F2} speed={yi.speed:F2}x{yi.speedMultiplier:F2} anim={boss.puppet.Animator.speed:F2} mode={boss.ModeName}"
                            + $" | player idle={pl.IsName("Idle")} t={pl.normalizedTime:F3} len={pl.length:F2} speed={pl.speed:F2}x{pl.speedMultiplier:F2} anim={player.animator.speed:F2}");
                    }
                    yield return null;
                }
                fakeCharge = false;
            }
            standStill = false;
        }

        /// <summary>
        /// Auto test phase "charges": the boss sees the player hold a charge from each distance and answers it:
        /// each break move from close, the charged attack from out of the charge's reach, the wave from far (and
        /// from further, after a walk in), and no wave without the chi. The log tells what it did and what hit.
        /// </summary>
        private static IEnumerator ChargeAnswerTest(HubYi boss, Player player, PlayerParryState parry)
        {
            Plugin.Log.LogInfo("[HubYi] ===== test phase charges");
            bool oldAuto = parry != null && parry.AutoParry;
            if (parry != null)
            {
                parry.AutoParry = false;
            }
            forceJades = true;
            try
            {
                var cases = new (string what, float gap, string brk, bool chi)[]
                {
                    ("BreakSwing", 100f, "swing", true), ("BreakKick", 100f, "kick", true),
                    ("BreakPalm", 80f, "palm", true), ("OutrangePlain", 166f, null, false), ("OutrangeBig", 184f, null, true),
                    ("NoOutrangeFar", 176f, null, false),
                    ("WaveNear", 205f, null, true), ("WaveWalk", 290f, null, true), ("WaveNoChi", 215f, null, false),
                };
                foreach (var c in cases)
                {
                    if (Current != boss)
                    {
                        break;
                    }
                    fakeCharge = false;
                    // Set up with the boss held still, so the last case's pursuit does not run into this one
                    standStill = true;
                    boss.ToIdle(999f);
                    float w = Time.time;
                    while ((player.CurrentStateType != PlayerStateType.Normal || boss.FooPending) && Time.time - w < 3f)
                    {
                        yield return null;
                    }
                    yield return new WaitForSeconds(0.3f);
                    player.health.GainFull();
                    boss.hp = MaxHp;
                    boss.chi = c.chi ? boss.ChiMax : 0;
                    player.Facing = Facings.Right;
                    boss.transform.position = new Vector3(player.transform.position.x + c.gap, boss.groundY, boss.transform.position.z);
                    yield return null;
                    forceBreak = c.brk;
                    fakeCharge = true;
                    standStill = false;
                    float hp0 = player.health.currentValue;
                    Plugin.Log.LogInfo($"[HubYi] charge test {c.what} start: gap {c.gap:F0} chi={boss.chi}");
                    boss.idleFor = 0f;
                    float t0 = Time.time;
                    bool shot = false;
                    // One answer: once the boss has acted and is back to Idle, the case is over
                    bool acted = false;
                    while (Current == boss && Time.time - t0 < 4f)
                    {
                        if (boss.mode != Mode.Idle)
                        {
                            acted = true;
                            fakeCharge = boss.mode == Mode.Approach;
                            if (!shot && Time.time - t0 > 0.35f)
                            {
                                shot = true;
                                boss.StartCoroutine(ShotLater($"hubyi_charge_{c.what}", 0f));
                            }
                        }
                        else if (acted)
                        {
                            break;
                        }
                        yield return null;
                    }
                    fakeCharge = false;
                    forceBreak = null;
                    Plugin.Log.LogInfo($"[HubYi] charge test {c.what} end: player hp {hp0:F0} -> {player.health.currentValue:F0}, chi={boss.chi}, moved to {boss.transform.position.x - player.transform.position.x:F0}");
                }
            }
            finally
            {
                standStill = false;
                fakeCharge = false;
                forceBreak = null;
                forceJades = false;
                if (parry != null)
                {
                    parry.AutoParry = oldAuto;
                }
                boss.hp = MaxHp;
                player.health.GainFull();
            }
        }

        /// <summary>Debug: a charge held for seconds against a hurt boss with potions, logging where each answer leaves him.</summary>
        private static IEnumerator ChargeHoldTest(HubYi boss, Player player, PlayerParryState parry)
        {
            Plugin.Log.LogInfo($"[HubYi] ===== test phase chargehold arena {YiArena.MinX:F0}..{YiArena.MaxX:F0}");
            // A player walking in while charging is what made the boss roll back again and again
            foreach (var (gap, walk) in new[] { (176f, 0f), (190f, 0f), (176f, 120f), (120f, 0f) })
            {
                standStill = true;
                boss.ToIdle(999f);
                yield return new WaitForSeconds(0.5f);
                boss.hp = MaxHp * 0.35f;
                boss.potions = Potions;
                boss.chi = 0;
                player.Facing = Facings.Right;
                boss.transform.position = new Vector3(player.transform.position.x + gap, boss.groundY, boss.transform.position.z);
                yield return null;
                fakeCharge = true;
                standStill = false;
                boss.idleFor = 0f;
                Plugin.Log.LogInfo($"[HubYi] chargehold gap {gap:F0} walk {walk:F0} player x={player.transform.position.x:F0}");
                float t0 = Time.time;
                string last = null;
                while (Current == boss && Time.time - t0 < 6f)
                {
                    if (boss.ModeName != last)
                    {
                        last = boss.ModeName;
                        Plugin.Log.LogInfo($"[HubYi] chargehold {Time.time - t0:F2} {last} yi x={boss.transform.position.x:F0} player x={player.transform.position.x:F0}");
                    }
                    yield return null;
                    if (walk > 0f && boss.mode != Mode.Hurt)
                    {
                        float ddx = boss.transform.position.x - player.transform.position.x;
                        if (Mathf.Abs(ddx) > 60f)
                        {
                            player.transform.position += new Vector3(Mathf.Sign(ddx) * walk * Time.deltaTime, 0f, 0f);
                        }
                    }
                }
                fakeCharge = false;
            }
            standStill = false;
            boss.hp = MaxHp;
        }
    }
}
