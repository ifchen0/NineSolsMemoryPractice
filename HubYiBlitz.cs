using UnityEngine;

namespace NineSolsMemoryPractice
{
    /// <summary>
    /// Yi at full strength (Ease 0) plays as a skilled player does, measured on the real player (test phase
    /// "chains", 2026-12-24):
    /// - A held charge: attack is pressed early (Attack1, often into nothing) and the charge is kept while Yi
    ///   stands, walks, rolls, jumps, parries or palms, then let go the moment it fits. The three normal swings
    ///   are left to close, sustained fighting. A roll charges twice as fast (PlayerRollState calls
    ///   AttackChargingCheck twice a frame): a held attack, roll, hop and roll is full after about 1.03 s.
    /// - Blitz (疾行連段): roll, hop / jump / double jump, roll, then the finisher (the charged attack, the palm,
    ///   the palm and then the charged attack, or the swings when it ends up close without a charge). Every step
    ///   turns toward the player again, so a roll through the player turns the chain round; the first roll may
    ///   go away. Player numbers: roll 0.25 s over 85, a jump only once the roll is over, palm and charged attack
    ///   cut the roll at 0.22-0.23 s; a hop lands after 0.35 s about 60 on; landing clears the roll cooldown
    ///   (1 s, Player.ResetJumpAndDash), so the next roll goes on the landing frame; one air roll a jump, only
    ///   once the cooldown is over (about 1 s after the first roll, past the jump's top).
    /// - Rolls follow the player's cooldown instead of the 3 s spacing of rolls to get about.
    /// </summary>
    internal partial class HubYi
    {
        // ---- the held charge ----

        /// <summary>Seconds of charge held while Yi does other things (-1: attack not held). Full at ChargedAt.</summary>
        private float holdT = -1f;
        private int holdFx;
        /// <summary>The ChargeUp mode was entered from the held charge (to let it go): not turned back into it.</summary>
        private bool chargeFromHold;
        // The ChargeUp mode's wait for its moment is logged once per release
        private bool chargeWaitLogged;

        private bool Holding => holdT >= 0f;
        private bool HoldFull => holdT >= ChargedAt;

        // Chance at full strength that a decision from beyond close range is to start a charge
        // (0.55 left him holding a charge 4 times in 90 s against the bot: most turns are answers, not decisions)
        private const float HoldStartRate = 0.8f;

        // ---- the roll cooldown ----

        private float yiRollReadyAt;
        private bool wasInRoll;
        private float rollCooldown = -1f;

        private float RollCooldown
        {
            get
            {
                if (rollCooldown < 0f && Player.i != null)
                {
                    var rs = Player.i.FindState(PlayerStateType.Roll) as PlayerRollState;
                    rollCooldown = rs != null && rs.rollStat != null ? rs.rollStat.Value : 1f;
                    Plugin.Log.LogInfo($"[HubYi] roll cooldown {rollCooldown:F2}");
                }
                return rollCooldown < 0f ? 1f : rollCooldown;
            }
        }

        private bool RollCooled => Time.time >= yiRollReadyAt;

        // ---- the blitz ----

        private bool blitzOn;
        private bool blitzLaunching;
        // Movement steps done (rolls and jumps); at most BlitzMoves before the finisher
        private int blitzMoves;
        // 'R' after a roll, 'J' after a jump, '\0' before the first step
        private char blitzLast;
        private char blitzJump;
        private bool blitzAway;
        private bool blitzCutChecked;
        private float blitzReadyAt;
        private const int BlitzMoves = 3;
        // Roll cut: the finisher from 0.22 s (palm / charged attack), the jump once the roll is over
        private const float BlitzFinishCut = 0.22f;
        private const float BlitzJumpCut = 0.26f;
        // The speed a jump out of the roll's end carries (measured about 210 falling to 180)
        private const float BlitzJumpVx = 210f;
        // Range a blitz is started from
        private const float BlitzMin = 150f;
        private const float BlitzMax = 480f;
        // How far past its reach the charged attack still goes as the chain's last move
        // Bot test: finishers let go from 167 and 178 (plain reach 166) missed; the slide is about 15 by the hit
        private const float BlitzLungeExtra = 15f;

        private bool BlitzReady => Ease <= 0f && !blitzOn && Time.time >= blitzReadyAt && RollCooled;

        // ---- spacing: the charged slash is the long range tool ----

        // The charged slash has its delay and its gap, so it must be timed and placed exactly (Yi's own small
        // hit box makes that harder still): players let it go from range, to snipe a player keeping away or
        // to hold the gap, and fight up close with the swings. Under this the held charge is not let go: the
        // swings (or the palm) go instead, or Yi rolls back out to range
        private const float SnipeMin = 100f;

        // The player keeps away: at this distance or more for this long (out again under KeepAwayDist - 30)
        private const float KeepAwayDist = 130f, KeepAwayTime = 0.8f;
        private float farFrom = -1f;

        private bool PlayerKeepsAway => farFrom >= 0f && Time.time - farFrom >= KeepAwayTime;

        // The close blitz: roll, hop, roll and the palm, each step turned at the player (a roll through it turns
        // the next one back), from this close; it finishes after at least blitzMinMoves steps
        private const float CloseBlitzMax = 150f, CloseBlitzMin = 40f;
        private bool blitzClose;
        private int blitzMinMoves;

        internal string BlitzState => blitzOn ? $"blitz {blitzMoves}{blitzLast}" : Holding ? $"hold {holdT:F2}" : "";

        /// <summary>Every frame: the held charge grows (twice in a roll), its glow follows; the roll cooldown starts at each roll.</summary>
        private void BlitzUpdate(float dt)
        {
            bool inRoll = (mode == Mode.Move || mode == Mode.Air) && puppet.Animator.GetCurrentAnimatorStateInfo(0).IsName("DashRoll");
            if (inRoll && !wasInRoll)
            {
                yiRollReadyAt = Time.time + RollCooldown;
            }
            wasInRoll = inRoll;
            airRolled &= Airborne;
            airPalmed &= Airborne;
            var pl = Player.i;
            if (pl != null)
            {
                float d = Mathf.Abs(pl.transform.position.x - transform.position.x);
                if (d >= KeepAwayDist)
                {
                    if (farFrom < 0f)
                    {
                        farFrom = Time.time;
                    }
                }
                else if (d < KeepAwayDist - 30f)
                {
                    farFrom = -1f;
                }
            }
            if (!Holding)
            {
                return;
            }
            holdT += dt * (inRoll ? 2f : 1f);
            HoldFx();
        }

        private void HoldFx()
        {
            int want = holdT >= ChargedAt ? 2 : holdT >= ChargeGlowAt ? 1 : 0;
            if (want != holdFx)
            {
                holdFx = want;
                ChargeFx(want == 1, want == 2);
            }
        }

        /// <summary>The charge started by StartCharge goes on held while Yi does other things.</summary>
        private void TakeHold()
        {
            holdT = modeTime;
            holdFx = -1;
            HoldFx();
            Think($"keeps the charge held ({holdT:F2}s)");
            ToIdle(0f);
        }

        private void DropHold(string why)
        {
            if (!Holding)
            {
                return;
            }
            Think($"charge dropped ({why}) at {holdT:F2}s");
            holdT = -1f;
            holdFx = 0;
            ChargeFx(false, false);
        }

        /// <summary>The held charge goes back to the ChargeUp mode, which lets it go when the player is in reach.</summary>
        private void ReleaseHold(string why, bool force = false)
        {
            // A ground strike passes under a player up in the air (bot test: 7 of 11 releases missed so): held
            // on, met in the air or let go on the landing (HoldDecide)
            if (PlayerHighFor(0.25f))
            {
                Think($"keeps the charge ({why}): player up in the air");
                ToIdle(0.05f);
                return;
            }
            float t = holdT;
            holdT = -1f;
            holdFx = 0;
            var p = Player.i;
            float dist = p != null ? Mathf.Abs(p.transform.position.x - transform.position.x) : 0f;
            if (t >= ChargedAt)
            {
                // The big sword when it is needed for the reach, or with the chi for it at the end of a chain
                if (!ChargeFits(dist) && chi >= BigSwordChi)
                {
                    bigSwordForReach = true;
                }
                if (blitzOn && chi >= BigSwordChi)
                {
                    bigSwordForReach = true;
                }
            }
            Think($"lets the held charge go ({why}) at {t:F2}s from {dist:F0}");
            // Swings queued behind it (a dash attack's follow ups) would go first and lose the charge
            queue.Clear();
            chargeWaitLogged = false;
            if (p != null)
            {
                Face(p.transform.position.x - transform.position.x);
            }
            chargeFromHold = true;
            SetMode(Mode.ChargeUp);
            chargeAir = false;
            // Forced: past the longest wait, so HeldChargeGoes lets it go out of reach too
            modeTime = force && t >= ChargedAt ? ChargedAt + HeldChargeMax : Mathf.Min(t, ChargedAt);
            chargeStage = t >= ChargedAt ? 3 : t >= ChargeGlowAt ? 2 : 1;
            chargeRelease = ChargedAt;
            puppet.MoveScale = 0f;
            puppet.Play("Idle");
            ChargeFx(chargeStage == 2, chargeStage == 3);
        }

        /// <summary>
        /// From the ChargeUp mode let go from the hold: a player gone up in the air sends the charge back to
        /// being held (instead of the timed out release under it).
        /// </summary>
        private bool BackToHold()
        {
            if (!chargeFromHold || chargeStage < 3 || !PlayerHighFor(0.25f))
            {
                return false;
            }
            holdT = modeTime;
            holdFx = -1;
            HoldFx();
            chargeFromHold = false;
            Think("charge held again: player up in the air");
            ToIdle(0.05f);
            return true;
        }

        /// <summary>
        /// From SetMode: what breaks the held charge (hurt, death, drinking, the counter stance, a swing) and
        /// what ends a blitz (anything the blitz did not start itself).
        /// </summary>
        private void BlitzModeChange(Mode m)
        {
            // The charge let go from the hold, left for a dodge or a parry before its swing: held on, as the
            // player keeps attack down through a roll (a parry keeping it with chargeKept comes back by itself)
            if (mode == Mode.ChargeUp && m != Mode.ChargeUp && chargeFromHold && chargeStage >= 2 && !chargeAir
                && (m == Mode.Move || m == Mode.Air || m == Mode.Space || m == Mode.Idle || m == Mode.Approach || (m == Mode.Parry && !chargeKept)))
            {
                holdT = Mathf.Min(modeTime, ChargedAt + 0.1f);
                holdFx = -1;
                HoldFx();
                chargeFromHold = false;
                Think($"charge held on into the {m}");
            }
            if (Holding && (m == Mode.Hurt || m == Mode.Dead || m == Mode.Heal || m == Mode.Shield || m == Mode.Counter || m == Mode.Attack))
            {
                DropHold(m.ToString());
            }
            if (blitzOn && !blitzLaunching)
            {
                EndBlitz($"left for {m}");
            }
        }

        /// <summary>From NextAttack: a swing while attack is held is the charged attack when full, else the charge goes.</summary>
        private bool SwingWhileHolding()
        {
            if (!Holding)
            {
                return false;
            }
            var pp = Player.i;
            if (HoldFull && pp != null && Mathf.Abs(pp.transform.position.x - transform.position.x) >= SnipeMin)
            {
                queue.Clear();
                ReleaseHold("instead of a swing");
                return true;
            }
            DropHold(HoldFull ? "close: the swings instead" : "for a swing");
            return false;
        }

        /// <summary>From StartCharge: a charge already held is not started again.</summary>
        private bool ChargeAlreadyHeld()
        {
            if (!Holding)
            {
                return false;
            }
            ReleaseHold("charge asked for");
            return true;
        }

        /// <summary>From the ChargeUp mode once Attack1 is over: at full strength the charge is held on the move.</summary>
        private bool MayTakeHold()
        {
            if (Ease > 0f || chargeAir || chargeFromHold || standStill || Held || delayFollow)
            {
                return false;
            }
            // Up close a charge is let go as the pattern means it, not held (the held one is the long range tool)
            var p = Player.i;
            if (p != null && Mathf.Abs(p.transform.position.x - transform.position.x) < SnipeMin)
            {
                return false;
            }
            TakeHold();
            return true;
        }

        /// <summary>From StartMove: the dash attack with attack held is the roll and the charged attack out of it.</summary>
        private string DashAttackWhileHolding(string name)
        {
            if (name != "DashAttack" || !Holding)
            {
                return name;
            }
            if (!HoldFull)
            {
                DropHold("for the dash attack");
                return name;
            }
            return "Dash";
        }

        private void AfterDashForHold(string asked)
        {
            if (asked == "DashAttack" && Holding)
            {
                // A one roll chain whose finisher is the charged attack
                blitzOn = true;
                blitzMoves = BlitzMoves;
                blitzLast = 'R';
                blitzCutChecked = false;
                Think("dash attack with the charge held: roll, then the charged attack");
            }
        }

        /// <summary>Decide with attack held: let it go in reach, else close in (a blitz or a walk) or keep it waiting.</summary>
        private bool HoldDecide(float dx)
        {
            if (!Holding)
            {
                return false;
            }
            var p = Player.i;
            float dist = Mathf.Abs(dx);
            Face(dx);
            float reach = chi >= BigSwordChi ? BigChargeReach : PlainChargeReach;
            if (HoldFull && p != null && !p.IsOnGround && dist < AirChargeMeetRange + 60f)
            {
                // The player up in the air: met there with a jump, or the release waits for the landing
                if (Ease <= 0f && !blitzOn && Time.time >= blitzReadyAt && PredictPlayerAir(0.4f, out _) >= AirMeetMinH && YiRandom.Value < 0.6f)
                {
                    StartBlitz(jumpFirst: true);
                    return true;
                }
                if (dist < AirChargeMeetRange)
                {
                    ToIdle(0.1f);
                    return true;
                }
            }
            if (dist < SnipeMin)
            {
                // Up close the charge is no use: rolled back out to range to keep it, or let go for the swings
                if (RollCooled && YiRandom.Value < 0.4f && !WallWithin(dx > 0f ? -1 : 1, 120f))
                {
                    Think($"player close at {dist:F0} with the charge held: rolls back out to range");
                    BackOff(dx, "the close range", false);
                    return true;
                }
                DropHold($"close at {dist:F0}: the swings instead");
                return false;
            }
            if (HoldFull && dist <= reach && p != null && p.CurrentStateType != PlayerStateType.Parry)
            {
                if (KeepsFromDuel(dist) && LeavesDuel(dist, dx))
                {
                    return true;
                }
                ReleaseHold("in reach");
                return true;
            }
            // Just out of range a walk gets there; a blitz from there would carry past into close range
            if (BlitzReady && dist >= Mathf.Max(BlitzMin, reach + 40f) && dist <= BlitzMax && (testPick == "blitz" || YiRandom.Value < 0.55f))
            {
                StartBlitz();
                return true;
            }
            if (dist > reach)
            {
                // Not in at a full charge: out of its reach, he waits with his own
                if (DuelFree && DuelLost(p) && dist < ChargeSafe + 60f)
                {
                    if (dist >= ChargeSafe || !LeavesDuel(dist, dx))
                    {
                        ToIdle(0.15f);
                    }
                    return true;
                }
                if (YiRandom.Value < 0.6f)
                {
                    StartApproach(reach - 15f, Then.Decide);
                }
                else
                {
                    StartSpace(dx, "holding the charge");
                }
                return true;
            }
            // In reach but not full yet (or the player parrying): wait it out, or keep moving in the band (the
            // spacing lets it go once full, ReleaseHoldInReach)
            if (testPick == "outrange-space" || (testPick != "outrange" && YiRandom.Value < 0.5f))
            {
                StartSpace(dx, "charge not full");
            }
            else
            {
                ToIdle(0.15f);
            }
            return true;
        }

        /// <summary>From the spacing, every frame: a full charge in reach goes at once instead of waiting out the band.</summary>
        private bool ReleaseHoldInReach(float dist)
        {
            var p = Player.i;
            if (!HoldFull || p == null || dist < SnipeMin || p.CurrentStateType == PlayerStateType.Parry)
            {
                return false;
            }
            float reach = chi >= BigSwordChi ? BigChargeReach : PlainChargeReach;
            if (dist > reach)
            {
                return false;
            }
            if (KeepsFromDuel(dist))
            {
                float dx = p.transform.position.x - transform.position.x;
                if (WalkingClear(dx))
                {
                    return false;
                }
                if (LeavesDuel(dist, dx))
                {
                    return true;
                }
            }
            ReleaseHold("in reach while spacing");
            return true;
        }

        /// <summary>
        /// Pursue at full strength with attack held: the charged attack at once when full and in reach, else a
        /// blitz in (its rolls fill the charge twice as fast) or a walk into reach, the release coming there.
        /// </summary>
        private bool PursueWithHold(float dx, string why)
        {
            if (Ease > 0f || !Holding)
            {
                return false;
            }
            float dist = Mathf.Abs(dx);
            float reach = chi >= BigSwordChi ? BigChargeReach : PlainChargeReach;
            if (dist < SnipeMin)
            {
                // Up close the opening is taken with the swings
                DropHold($"punish the {why} up close with the swings");
                return false;
            }
            if (HoldFull && dist <= reach)
            {
                ReleaseHold($"punish the {why}");
                return true;
            }
            if (!blitzOn && Time.time >= blitzReadyAt && RollCooled && dist >= 90f)
            {
                StartBlitz();
                return true;
            }
            if (dist > reach - 15f)
            {
                StartApproach(reach - 15f, Then.Decide);
            }
            else
            {
                // In reach, charge not full yet: held on where it stands
                ToIdle(0.1f);
            }
            return true;
        }

        /// <summary>Decide at full strength without a charge: start one from beyond close range, or blitz in from far.</summary>
        private bool FullStrengthDecide(float dx)
        {
            if (Ease > 0f)
            {
                return false;
            }
            float dist = Mathf.Abs(dx);
            // A player keeping away is sniped: the charge held from here
            if (PlayerKeepsAway && !(DuelFree && dist < ChargeSafe && ChargeShows(Player.i)) && (testPick == "hold" || YiRandom.Value < HoldStartRate))
            {
                Face(dx);
                Think($"player keeps away at {dist:F0}: presses attack to hold a charge");
                StartCharge(false);
                return true;
            }
            // The fast moves chase from far
            if (BlitzReady && dist >= BlitzMin && dist <= BlitzMax && YiRandom.Value < 0.35f)
            {
                StartBlitz();
                return true;
            }
            // Up close: roll, hop, roll and the palm, turned at each step
            if (BlitzReady && CanFoo && dist >= CloseBlitzMin && dist <= CloseBlitzMax && YiRandom.Value < 0.3f)
            {
                StartBlitz(close: true);
                return true;
            }
            return false;
        }

        private void StartBlitz(char jump = '\0', int away = -1, bool jumpFirst = false, bool close = false)
        {
            var p = Player.i;
            if (p == null)
            {
                return;
            }
            float dx = p.transform.position.x - transform.position.x;
            // The jump is picked at each take off from where the player is going (a test may force one)
            blitzJump = jump;
            int back = dx > 0f ? -1 : 1;
            blitzAway = away >= 0 ? away == 1 : Mathf.Abs(dx) < 260f && YiRandom.Value < 0.2f && !WallWithin(back, 120f);
            blitzClose = close;
            // The close chain: roll and palm, or roll, hop, roll and palm
            blitzMinMoves = close ? (YiRandom.Value < 0.5f ? 1 : 3) : 0;
            if (close)
            {
                blitzAway = false;
            }
            blitzOn = true;
            blitzMoves = 0;
            blitzLast = '\0';
            Think($"{(close ? "close " : "")}blitz starts from {Mathf.Abs(dx):F0}{(jump != '\0' ? $": jump {jump}" : "")}{(jumpFirst ? ", jump first (player in the air)" : blitzAway ? ", first roll away" : "")}{(Holding ? $", charge held {holdT:F2}s" : "")}, chi {chi:F0}");
            if (jumpFirst)
            {
                blitzLaunching = true;
                try
                {
                    BlitzJumpStep(dx > 0f ? 1 : -1);
                }
                finally
                {
                    blitzLaunching = false;
                }
                return;
            }
            BlitzNext();
        }

        private void EndBlitz(string why)
        {
            if (!blitzOn)
            {
                return;
            }
            blitzOn = false;
            blitzReadyAt = Time.time + YiRandom.Range(1.2f, 2.5f);
            Think($"blitz ends: {why}");
        }

        /// <summary>From StepMove each frame of a roll in a blitz: the finisher or the jump at the roll's cuts.</summary>
        private bool BlitzRollTick(float t)
        {
            if (!blitzOn || move != "Dash")
            {
                return false;
            }
            if (t >= BlitzFinishCut && !blitzCutChecked)
            {
                blitzCutChecked = true;
                if (BlitzFinish(false))
                {
                    return true;
                }
            }
            if (t >= BlitzJumpCut)
            {
                if (blitzMoves >= BlitzMoves)
                {
                    // The roll is over: the finisher once more from where it ended
                    if (BlitzFinish(false))
                    {
                        return true;
                    }
                    EndBlitz("no steps left");
                    return false;
                }
                BlitzNext();
                return true;
            }
            return false;
        }

        /// <summary>From Land: the next roll goes on the landing frame (the landing cleared the cooldown).</summary>
        private bool BlitzLanded()
        {
            if (!blitzOn)
            {
                return false;
            }
            BlitzNext();
            return mode != Mode.Idle || blitzOn;
        }

        /// <summary>The blitz's next step from where it stands.</summary>
        private void BlitzNext()
        {
            var p = Player.i;
            if (p == null)
            {
                EndBlitz("no player");
                ToIdle(0.2f);
                return;
            }
            float dx = p.transform.position.x - transform.position.x;
            float dist = Mathf.Abs(dx);
            int toward = dx > 0f ? 1 : -1;
            blitzLaunching = true;
            try
            {
                // Chasing with the charge held: stopped once in its range, not carried past into close range
                // (bot test against a player keeping away: the chains ended 26-50 from it and the charge was
                // dropped for swings); let go there when full, else it fills where Yi stands (HoldDecide)
                if (Holding && !blitzClose && blitzLast != '\0' && dist >= SnipeMin && dist <= HeldChargeReach)
                {
                    if (HoldFull && BlitzFinish(blitzLast == 'J'))
                    {
                        return;
                    }
                    EndBlitz($"in range at {dist:F0} with the charge held");
                    ToIdle(0.05f);
                    return;
                }
                if (blitzLast == '\0')
                {
                    BlitzRoll(blitzAway ? -toward : toward);
                    return;
                }
                if (blitzLast == 'J')
                {
                    // Landed: close enough that a roll would carry past, the finisher from here
                    if (dist < 80f && BlitzFinish(true))
                    {
                        return;
                    }
                    if (blitzMoves >= BlitzMoves)
                    {
                        EndBlitz("landed, no steps left");
                        ToIdle(0.1f);
                        return;
                    }
                    BlitzRoll(toward);
                    return;
                }
                // Out of a roll
                if (blitzMoves >= BlitzMoves)
                {
                    EndBlitz("no steps left");
                    return;
                }
                BlitzJumpStep(toward);
            }
            finally
            {
                blitzLaunching = false;
            }
        }

        private void BlitzRoll(int dir)
        {
            puppet.Facing = dir;
            blitzMoves++;
            blitzLast = 'R';
            blitzCutChecked = false;
            MoveRolled();
            Think($"blitz roll {blitzMoves} {(dir > 0 ? "right" : "left")}");
            StartMove("Dash", 1f, 0.1f);
        }

        private void BlitzJumpStep(int dir)
        {
            var p = Player.i;
            float dist = p != null ? Mathf.Abs(p.transform.position.x - transform.position.x) : 0f;
            // Where the player will be about when Yi gets there: a guess only (good players drift about in the
            // air in ways no curve follows), so it picks the jump and the air finisher; the air jump, the
            // steering and the strike itself follow the player frame by frame
            float lead = Mathf.Clamp((dist - 50f) / 190f, 0.2f, 0.9f);
            float h = PredictPlayerAir(lead, out float px);
            bool canRise = p != null && !p.IsOnGround && p.airJumpCount == 0 && p.mainAbilities.AirJumpAbility.IsActivated;
            bool air = p != null && !p.IsOnGround && (h >= AirMeetMinH || canRise);
            char kind = blitzJump;
            if (kind == '\0')
            {
                kind = air ? 'j' : dist > 320f && YiRandom.Value < 0.3f ? 'j' : 'h';
            }
            puppet.Facing = dir;
            blitzMoves++;
            blitzLast = 'J';
            var plan = new AirPlan { Name = "Blitz" + kind, Steer = Steer.Forward, MoveFor = 99f, After = 0.1f };
            string act = "";
            if (kind == 'h')
            {
                plan.Hold = 0f;
            }
            else
            {
                plan.Hold = 1f;
                if (kind == 'd')
                {
                    plan.AirJumpAt = 0.3f;
                }
                // The air jump goes when the player is above (it may still be going up)
                plan.AirJumpFollow = kind == 'j' && air;
            }
            if (air && kind != 'h' && (HoldFull || CanFoo))
            {
                // Met in the air: the air big sword (or charged attack) or the air palm, when the player is
                // close and level, tracking where it goes
                // The air palm takes 0.24 s to its hit and missed a falling or drifting player 2 times in 3 (test
                // "blitz"): with a full charge the wide charged strike nearly always
                bool charge = HoldFull && (!CanFoo || YiRandom.Value < 0.85f);
                plan.Act = charge ? AirAct.Charge : AirAct.Foo;
                plan.ActAt = ActInRange;
                plan.ActRange = charge ? AirChargeRange : AirPalmRange;
                plan.ActMaxDy = AirMeetMaxDy;
                plan.ActFrom = 0.1f;
                // Both strikes land about 0.24 s after they start (air charged attack hit 0.24 s in, the
                // player's air palm box is live from 0.24 s)
                plan.ActLead = 0.24f;
                plan.Steer = Steer.Track;
                act = charge ? ", air charged attack when met" : ", air palm when met";
            }
            else if (kind != 'h')
            {
                // The air roll once the cooldown is over (it is not, at the take off)
                plan.Act = AirAct.Dash;
                plan.ActAt = Mathf.Max(0.25f, yiRollReadyAt - Time.time);
                act = $", air roll at {plan.ActAt:F2}s";
            }
            Think($"blitz {(kind == 'h' ? "hop" : kind == 'j' ? "jump" : "double jump")} {(dir > 0 ? "right" : "left")}: player {(air ? $"in the air, about {h:F0} up in {lead:F2}s{(canRise ? ", can still jump" : "")}" : "on the ground")}{act}");
            StartAir(plan);
            vel.x = dir * BlitzJumpVx;
        }

        // A player at least this high is met in the air
        private const float AirMeetMinH = 30f;
        // The air strikes go when the player is this close: across, and in height
        private const float AirChargeRange = 100f;
        private const float AirPalmRange = 100f;
        private const float AirMeetMaxDy = 32f;

        /// <summary>
        /// The player's height above the floor in lead seconds, falling by the player's own gravity from its
        /// present speed (its later air jumps or rolls cannot be known); px = its x then.
        /// </summary>
        private float PredictPlayerAir(float lead, out float px)
        {
            var p = Player.i;
            px = p != null ? p.transform.position.x : transform.position.x;
            var st = Air;
            if (p == null || st == null || p.IsOnGround)
            {
                return 0f;
            }
            float y = p.transform.position.y - groundY;
            float vy = p.Velocity.y, vx = Mathf.Clamp(p.Velocity.x, -250f, 250f);
            const float dt = 1f / 60f;
            for (float t = 0f; t < lead; t += dt)
            {
                vy = Approach(vy, st.MaxFall, st.Gravity * dt);
                y += vy * dt;
                px += vx * dt;
                if (y <= 0f)
                {
                    y = 0f;
                    break;
                }
            }
            px = ClampToArena(px);
            return y;
        }

        /// <summary>The player high enough that a ground strike passes under it.</summary>
        private bool PlayerHighFor(float lead)
        {
            var p = Player.i;
            return p != null && !p.IsOnGround && PredictPlayerAir(lead, out _) > AirMeetMaxDy;
        }

        /// <summary>From AirActCheck: the air charged attack uses the held charge, and ends a blitz.</summary>
        private void AirChargeFromHold()
        {
            if (Holding)
            {
                holdT = -1f;
                holdFx = 0;
                if (chi >= BigSwordChi)
                {
                    bigSwordForReach = true;
                }
                Think("air charged attack with the held charge");
            }
            if (blitzOn)
            {
                EndBlitz("air charged attack");
            }
        }

        /// <summary>
        /// The chain's end from here, if one fits: the charged attack (full and in reach; its wide first hit is
        /// what the charge is held for), the palm (maybe
        /// before the charged attack, which is kept through it), or the swings once close without a charge.
        /// </summary>
        private bool BlitzFinish(bool landed)
        {
            // With no steps left the charged attack is the last move in: its lunge and the big sword's reach
            // are let go a little out of reach too
            bool last = blitzMoves >= BlitzMoves;
            var p = Player.i;
            if (p == null)
            {
                return false;
            }
            // Up in the air the ground strikes pass under it: a jump step meets it instead
            if (PlayerHighFor(0.2f))
            {
                return false;
            }
            float dx = p.transform.position.x - transform.position.x;
            float dist = Mathf.Abs(dx);
            float reach = chi >= BigSwordChi ? BigChargeReach : PlainChargeReach;
            // The close chain goes on to its steps before it finishes
            if (blitzClose && blitzMoves < blitzMinMoves)
            {
                return false;
            }
            bool palmFits = CanFoo && dist <= PalmFrom;
            // The charged slash only from range; up close the palm or the swings
            bool chargeFits = !blitzClose && HoldFull && dist >= SnipeMin && dist <= reach + (last ? BlitzLungeExtra : 0f) && !KeepsFromDuel(dist);
            string what = null;
            if (chargeFits && palmFits && chi >= BigSwordChi + 1f && YiRandom.Value < 0.4f)
            {
                what = "palm, then the charged attack";
            }
            else if (chargeFits)
            {
                what = "charged attack";
            }
            else if (palmFits && (blitzClose || YiRandom.Value < (Holding ? 0.5f : 0.7f)))
            {
                what = "palm";
            }
            else if (dist <= ComboRange + 25f)
            {
                what = "swings";
            }
            if (what == null)
            {
                return false;
            }
            Face(dx);
            Think($"blitz finisher {what} from {dist:F0}{(landed ? " on the landing" : " out of the roll")}");
            blitzLaunching = true;
            try
            {
                if (what == "charged attack")
                {
                    ReleaseHold("blitz finisher", dist > reach);
                }
                else if (what == "swings")
                {
                    DropHold("close: the swings");
                    Combo(YiRandom.Value);
                }
                else
                {
                    // The palm; a charge held is kept through it and let go after it (Decide with attack held)
                    StartFoo(false, what == "palm" ? PickFooLevel() : 0);
                }
            }
            finally
            {
                blitzLaunching = false;
            }
            EndBlitz(what);
            return true;
        }

        /// <summary>Test hook: a blitz by jump kind, first roll away or not, with a full charge held or not.</summary>
        internal void DemoBlitz(char jump, bool away, bool charge, bool jumpFirst = false)
        {
            EndBlitz("test reset");
            DropHold("test reset");
            if (charge)
            {
                holdT = ChargedAt;
                holdFx = -1;
                HoldFx();
                chi = Mathf.Max(chi, 2f);
            }
            blitzReadyAt = 0f;
            yiRollReadyAt = 0f;
            ToIdle(0f);
            StartBlitz(jump, away ? 1 : 0, jumpFirst);
        }

        /// <summary>
        /// Test phase "blitz" (explicit only): each blitz against a player standing still (no auto parry, so the
        /// hits show), then Yi's own play at full strength for a while against an auto parrying player.
        /// </summary>
        private static System.Collections.IEnumerator BlitzTest(HubYi boss, Player player, PlayerParryState parry)
        {
            Plugin.Log.LogInfo("[HubYi] ===== test phase blitz");
            bool oldAuto = parry != null && parry.AutoParry;
            var home = player.transform.position;
            // air: the player's own air moves through the pad, started just before the blitz ("" = stands);
            // j full jump, d double jump, r air roll away from Yi, w drifting left and right
            var cases = new (string id, char jump, bool away, bool charge, float gap, string air, bool jumpFirst)[]
            {
                ("hop", 'h', false, false, 300f, "", false),
                ("hop charge", 'h', false, true, 300f, "", false),
                ("jump charge", 'j', false, true, 400f, "", false),
                ("double charge", 'd', false, true, 380f, "", false),
                ("away charge", 'h', true, true, 180f, "", false),
                ("far charge", 'h', false, true, 470f, "", false),
                ("near", 'h', false, false, 160f, "", false),
                ("air meet charge", '\0', false, true, 200f, "j", true),
                ("air meet double", '\0', false, true, 220f, "dw", true),
                ("air chain charge", '\0', false, true, 300f, "dr", false),
                ("air chain palm", '\0', false, false, 280f, "dw", false),
                ("air drift charge", '\0', false, true, 260f, "jw", false),
            };
            FakePlayer.Attach();
            try
            {
                foreach (var c in cases)
                {
                    if (Current != boss)
                    {
                        yield break;
                    }
                    boss.EndPattern("test reset");
                    boss.ToIdle(999f);
                    boss.ExpirePlayerFoo();
                    float w = Time.time;
                    while ((player.CurrentStateType != PlayerStateType.Normal || boss.FooPending) && Time.time - w < 3f)
                    {
                        yield return null;
                    }
                    yield return new WaitForSeconds(0.3f);
                    if (parry != null)
                    {
                        parry.AutoParry = false;
                    }
                    player.health.GainFull();
                    boss.hp = MaxHp * 0.4f;
                    boss.chi = 2f;
                    player.transform.position = home;
                    player.Facing = Facings.Right;
                    boss.transform.position = new Vector3(home.x + c.gap, boss.groundY, boss.transform.position.z);
                    boss.Face(-1f);
                    yield return null;
                    float hp0 = player.health.currentValue;
                    Plugin.Log.LogInfo($"[HubYi] blitz test {c.id} start gap={c.gap:F0}");
                    standStill = true;
                    if (c.air != "")
                    {
                        boss.StartCoroutine(PlayerAirScript(player, c.air));
                        yield return new WaitForSeconds(0.12f);
                    }
                    boss.DemoBlitz(c.jump, c.away, c.charge, c.jumpFirst);
                    float t0 = Time.time;
                    bool shot = false;
                    while (Current == boss && Time.time - t0 < 5f)
                    {
                        if (!shot && c.id == "hop charge" && Time.time - t0 >= 0.12f)
                        {
                            shot = true;
                            AttackAnalyzer.Shot("hubyi_blitz_charged_roll");
                        }
                        // Once the chain is over Yi plays on, so a charge it still holds is let go as it would be
                        if (Time.time - t0 > 0.3f && !boss.BlitzBusy)
                        {
                            standStill = false;
                        }
                        // Over once the chain and what it let go are done
                        if (Time.time - t0 > 0.5f && !boss.BlitzBusy && boss.mode == Mode.Idle && !boss.FooPending && !boss.HoldingCharge)
                        {
                            break;
                        }
                        yield return null;
                    }
                    Plugin.Log.LogInfo($"[HubYi] blitz test {c.id} end after {Time.time - t0:F2}s: yi moved {Mathf.Abs(boss.transform.position.x - (home.x + c.gap)):F0}, player hp {hp0:F0} -> {player.health.currentValue:F0}, mode {boss.mode}, {boss.BlitzState}");
                    standStill = false;
                    boss.DropHold("test end");
                }
                // Yi's own play at full strength
                if (Current == boss)
                {
                    if (parry != null)
                    {
                        parry.AutoParry = true;
                    }
                    player.health.GainFull();
                    boss.hp = MaxHp * 0.4f;
                    boss.chi = 2f;
                    player.transform.position = home;
                    boss.transform.position = new Vector3(home.x + 300f, boss.groundY, boss.transform.position.z);
                    Plugin.Log.LogInfo("[HubYi] blitz test free play start");
                    boss.ToIdle(0.2f);
                    float t0 = Time.time;
                    while (Current == boss && Time.time - t0 < 25f)
                    {
                        if (player.health.currentValue < player.health.maxHealth.Value * 0.5f)
                        {
                            player.health.GainFull();
                        }
                        boss.hp = Mathf.Max(boss.hp, MaxHp * 0.4f);
                        if (player.CurrentStateType == PlayerStateType.Normal)
                        {
                            player.Facing = boss.transform.position.x >= player.transform.position.x ? Facings.Right : Facings.Left;
                        }
                        yield return null;
                    }
                    Plugin.Log.LogInfo("[HubYi] blitz test free play end");
                }
            }
            finally
            {
                standStill = false;
                FakePlayer.Stick(0f);
                FakePlayer.Detach();
                if (parry != null)
                {
                    parry.AutoParry = oldAuto;
                }
            }
        }

        /// <summary>The player's air moves for a blitz test case (see BlitzTest's air letters).</summary>
        private static System.Collections.IEnumerator PlayerAirScript(Player player, string air)
        {
            float t0 = Time.time;
            FakePlayer.Set(FakePlayer.Button.Jump, true);
            yield return null;
            yield return null;
            while (Time.time - t0 < 0.8f && (player.IsOnGround || player.Velocity.y > 0f))
            {
                yield return null;
            }
            FakePlayer.Set(FakePlayer.Button.Jump, false);
            yield return null;
            if (air.Contains("d"))
            {
                FakePlayer.Set(FakePlayer.Button.Jump, true);
                yield return null;
                yield return null;
                float j0 = Time.time;
                while (Time.time - j0 < 0.8f && player.Velocity.y > 0f)
                {
                    yield return null;
                }
                FakePlayer.Set(FakePlayer.Button.Jump, false);
            }
            if (air.Contains("r"))
            {
                // Away from Yi (on the right at the start)
                FakePlayer.Stick(-1f);
                yield return FakePlayer.Press(FakePlayer.Button.Dodge);
            }
            float d0 = Time.time;
            int side = -1;
            while (Time.time - t0 < 3f && !player.IsOnGround)
            {
                if (air.Contains("w") && Time.time - d0 >= 0.25f)
                {
                    d0 = Time.time;
                    side = -side;
                    FakePlayer.Stick(side);
                }
                yield return null;
            }
            FakePlayer.Stick(0f);
        }

        internal bool BlitzBusy => blitzOn;
        internal bool HoldingCharge => Holding;
    }
}
