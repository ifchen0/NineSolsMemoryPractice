using UnityEngine;

namespace NineSolsMemoryPractice
{
    /// <summary>
    /// How the boss reads the fight: what the player does is seen after a human reaction time, openings are
    /// punished at once, and a run of hits taken makes it break away instead of standing in the combo.
    /// </summary>
    internal partial class HubYi
    {
        /// <summary>What the boss has read in the player's action; each has its own answers (see Answer).</summary>
        private enum Read
        {
            None,
            /// <summary>A ground swing; its first hit lands 0.10 s in, so only the next ones can be answered.</summary>
            Swing,
            /// <summary>A slash in the air, 0.10 s from its start.</summary>
            AirSwing,
            /// <summary>A roll at the boss: the dash slash follows 0.23 s in and reaches 166.</summary>
            DashIn,
            /// <summary>The charge glow (the held attack shows nothing in the player's state).</summary>
            ChargeHold,
            /// <summary>A charged slash let go: hits 0.17 s later, 18 to 184 in front.</summary>
            ChargeRelease,
            /// <summary>A jump at the boss: its slash comes about 0.33 s after the take off.</summary>
            JumpIn,
            /// <summary>The talisman palm on the ground: live at once for 0.34 s, dashing 99, reaching 116.</summary>
            GroundPalm,
            /// <summary>The talisman palm in the air: 0.23 s in, reaching 130 (174 with the jump).</summary>
            AirPalm,
            /// <summary>An arrow: flies 0.33 s after the draw, across the room.</summary>
            Arrow,
            /// <summary>Any other attack (kicks, down attacks).</summary>
            Other,
            Open,
            Whiff,
            /// <summary>The player sets off its talismans (PlayerFooExplodeState: the all and charge styles) with one on a low boss.</summary>
            Detonate,
        }

        // Seconds from a player action to the boss acting on it
        private const float ReactMin = 0.15f;
        private const float ReactMax = 0.25f;
        // Share of the boss's parries that land in the accurate window
        private const float AccurateRate = 0.5f;
        // A player's first swing is too fast to react to: this share of them is read in advance and parried
        private const float GuessParryRate = 0.3f;
        private const float GuessParryRange = 90f;
        // The ground palm is live at once: this share of them, close by, is read in advance and rolled through
        private const float GuessPalmRate = 0.5f;
        private const float GuessPalmRange = 120f;
        // A full charge reaches 184: the boss keeps outside this, or goes in to break it
        private const float ChargeReach = 200f;
        // How long a read the boss was too busy to act on is kept, while the player is still doing it
        private const float ReadKeep = 0.5f;
        // Openings this far away are chased
        private const float PursueRange = 260f;
        // Hits taken within this many seconds of each other count as one combo
        private const float StreakGap = 1.2f;
        // The earliest a hurt boss can parry or break away
        private const float HurtCancelAt = 0.2f;
        private const float WallCheck = 140f;

        private Read seen;
        private float seenUntilOverride = -1f;
        private float seenAt;
        private float seenUntil;
        private PlayerStateType seenState;
        private float playerAttackFrom = -1f;
        private int hitStreak;
        private float lastHurtAt = -9f;
        // Set when the boss's parry was pressed by the AI: whether it lands accurate, else the timing decides
        private bool? parryRoll;
        // Hits are dodged until then (a roll)
        private float dodgeUntil = -1f;
        // The recorded roll's DashRoll clip, and with it the invincibility, ends here
        private const float RollCutAt = 0.26f;
        // Set by a roll through the player: it turns and attacks once past
        private bool rollThenAttack;
        private bool playerWasGrounded = true;
        private float playerAirFrom = -1f;
        private bool jumpNoted;
        private bool chargeNoted;
        // Last time the player's charge was full (Player.ChargeAttackFullCharge adds 999 to the timer)
        private float chargeFullAt = -9f;
        // The boss backed off a jump and waits to hit the landing until then
        private float punishLandingUntil = -1f;

        private static bool IsThreat(PlayerStateType s)
        {
            switch (s)
            {
                case PlayerStateType.Attack:
                case PlayerStateType.ChargedAttack:
                case PlayerStateType.JumpKick:
                case PlayerStateType.DownAttack:
                case PlayerStateType.StunAttack:
                case PlayerStateType.SpecialCharged:
                case PlayerStateType.FooAttack:
                case PlayerStateType.ShootArrow:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>The player cannot act for a while: hurt, knocked down, drinking or bounced off a parry.</summary>
        private static bool IsOpen(PlayerStateType s)
        {
            switch (s)
            {
                case PlayerStateType.Hurt:
                case PlayerStateType.HurtFlying:
                case PlayerStateType.HurtGrabbed:
                case PlayerStateType.Knockback:
                case PlayerStateType.LieDown:
                case PlayerStateType.DrinkPotion:
                case PlayerStateType.Concentrate:
                case PlayerStateType.AttackParried:
                case PlayerStateType.Parried:
                case PlayerStateType.ParryBreak:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>The charge glow shows: PlayerChargingUpdate lights it after MinChargeTime (0.5 s).</summary>
        private static bool ChargeShows(Player p) => fakeCharge || (p.IsCharging && p.AttackChargedTimer > 0.5f);

        /// <summary>What a new player state is, as the boss reads it.</summary>
        private Read ReadOf(Player p, PlayerStateType s, PlayerStateType was)
        {
            switch (s)
            {
                case PlayerStateType.Attack:
                    // The release clears the charge, so a full charge just before is what tells it
                    if (Time.time - chargeFullAt < 0.2f)
                    {
                        return Read.ChargeRelease;
                    }
                    return !p.IsOnGround ? Read.AirSwing : Read.Swing;
                case PlayerStateType.FooAttack:
                    return p.IsOnGround ? Read.GroundPalm : Read.AirPalm;
                case PlayerStateType.ShootArrow:
                    return Read.Arrow;
                default:
                    return IsThreat(s) ? Read.Other : IsOpen(s) ? Read.Open : Read.None;
            }
        }

        /// <summary>Called every frame with the player's state: notes changes and acts on them a reaction time later.</summary>
        private void Sense(Player player, float dx)
        {
            var ps = player.CurrentStateType;
            float dist = Mathf.Abs(dx);
            bool toward = Mathf.Abs(player.Velocity.x) > 30f && Mathf.Sign(player.Velocity.x) == -Mathf.Sign(dx);
            // A roll starts from a stand: its facing says where it goes
            bool facingBoss = (player.Facing == Facings.Right ? 1f : -1f) == -Mathf.Sign(dx);
            bool free = mode == Mode.Idle || mode == Mode.Approach || mode == Mode.Space;
            if (ps != lastPlayerState)
            {
                var was = lastPlayerState;
                lastPlayerState = ps;
                NoteRoll(player, ps);
                var r = ReadOf(player, ps, was);
                if (IsThreat(ps) && !IsThreat(was))
                {
                    playerAttackFrom = Time.time;
                }
                // Reads that need no reaction: a counter stance releases on the attack itself, and a guess goes
                // before the attack is seen
                if (r == Read.Arrow)
                {
                    lastPlayerArrowAt = Time.time;
                    // Before the stance answers it: what is known of the bow was the last shot's
                    NoteBow();
                }
                // In the stance: 穿雲箭 is let go for from any distance; the exploding arrow, or 穿雲箭 the window
                // cannot meet, is rolled from (answered here, not again once seen); 追蹤箭 from afar drops the
                // stance for its ordinary answer (it flies 0.47-0.94 s), from close it is any attack
                if (r == Read.Arrow && mode == Mode.Counter && !ArrowParriable)
                {
                    if (!PiercingInHand || !CounterSeesArrow(dist))
                    {
                        CounterRollsFromArrow(dx, PiercingInHand ? $"穿雲箭 out of the window at {dist:F0}" : $"the exploding arrow at {dist:F0}");
                    }
                    // Answered here: not again once seen
                    r = Read.None;
                }
                else if (r == Read.Arrow && mode == Mode.Counter && dist >= 110f)
                {
                    // Also a counter already let go: its attack blocks nothing and reaches no one that far (test
                    // I-05-released: kept, the arrow hit him in it)
                    Think($"drop the counter stance for the homing arrow at {dist:F0}");
                    ToIdle(0f);
                }
                else if (r != Read.None && r != Read.Open && r != Read.GroundPalm && r != Read.AirPalm && mode == Mode.Counter && dist < (r == Read.ChargeRelease ? ChargeReach : 110f))
                {
                    CounterSeesAttack();
                    // The counter answers it: not answered again once seen (test I-10: the swing just countered
                    // came back as a parry out of the counter's deflect, ahead of 神手玉's second counter)
                    r = Read.None;
                }
                else if (r == Read.Swing && free && dist < GuessParryRange && Reaches(dx) && (testGuess != 0 ? testGuess > 0 : YiRandom.Value < GuessParryRate + 0.25f * Caution))
                {
                    Think("read the swing");
                    StartParry(dx);
                }
                else if (r == Read.GroundPalm && free && RollCooled && dist < GuessPalmRange && Reaches(dx) && (testGuess != 0 ? testGuess > 0 : YiRandom.Value < GuessPalmRate))
                {
                    Think("read the palm");
                    RollThrough(dx);
                    // Answered already: not again once seen
                    r = Read.None;
                }
                // The roll a roll punish pattern drives the player to is what it waits for, not a dash in
                else if (r == Read.None && ps == PlayerStateType.Roll && facingBoss && dist < 220f && pattern != Pattern.RollPunish && pattern != Pattern.TurnQuick)
                {
                    r = Read.DashIn;
                }
                // The palm going on into the detonation: ahead of the whiff read (the palm's own end)
                if (ps == PlayerStateType.FooExplode && TalismanOnMe)
                {
                    detonateFrom = Time.time;
                }
                if (r == Read.None && ps == PlayerStateType.FooExplode && TalismanOnMe && hp < MaxHp * DetonateHp)
                {
                    r = Read.Detonate;
                }
                // An attack that ended without touching the boss leaves the player in its recovery
                // A shot is no whiff: its arrows are still on the way (the homing ones come one after another)
                if (r == Read.None && IsThreat(was) && was != PlayerStateType.ShootArrow && playerAttackFrom >= 0f && lastHurtAt < playerAttackFrom)
                {
                    r = Read.Whiff;
                }
                if (r != Read.None)
                {
                    Note(r, ps);
                }
            }
            if (ps == PlayerStateType.ShootArrow && Time.time - lastPlayerArrowAt < ArrowLeavesAt)
            {
                NoteBow();
            }
            // Reads that are not a state of the player's: the charge glow, and a take off at the boss
            if (!ChargeShows(player))
            {
                chargeNoted = false;
            }
            else if (!chargeNoted)
            {
                chargeNoted = true;
                Note(Read.ChargeHold, ps);
            }
            bool grounded = player.IsOnGround;
            if (playerWasGrounded && !grounded)
            {
                playerAirFrom = Time.time;
                jumpNoted = false;
            }
            // A jump gathers its speed over the first frames: read in its first quarter second
            if (!grounded && !jumpNoted && Time.time - playerAirFrom < 0.25f && dist < 260f && (toward || dist < 120f)
                && (ps == PlayerStateType.Normal || ps == PlayerStateType.Attack))
            {
                jumpNoted = true;
                Note(Read.JumpIn, ps);
            }
            if (!playerWasGrounded && grounded && Time.time < punishLandingUntil && free)
            {
                punishLandingUntil = -1f;
                Pursue(dx, "the landing");
            }
            playerWasGrounded = grounded;
            if (player.AttackChargedTimer >= 999f)
            {
                chargeFullAt = Time.time;
            }
            if (seen != Read.None && Time.time >= seenAt)
            {
                var s = seen;
                // Gone by the time the boss saw it
                if (s != Read.Whiff && !StillOn(s, player))
                {
                    seen = Read.None;
                    return;
                }
                seen = Read.None;
                if (!OnSeen(s, dx) && Time.time < seenUntil)
                {
                    // Too busy now: kept while the player is still at it
                    seen = s;
                }
            }
        }

        private void Note(Read r, PlayerStateType ps)
        {
            // A threat already pending is not pushed back by a recovery or an opening behind it
            bool pendingThreat = seen != Read.None && seen != Read.Open && seen != Read.Whiff;
            if (pendingThreat && (r == Read.Open || r == Read.Whiff))
            {
                return;
            }
            // The slash out of a jump in, or the next swing, is part of what is already being answered; only a
            // different kind of move takes its place
            if (pendingThreat && r != Read.Detonate && r != Read.GroundPalm && r != Read.AirPalm && r != Read.ChargeRelease && r != Read.Arrow)
            {
                return;
            }
            if (!string.IsNullOrEmpty(TestOnly))
            {
                Plugin.Log.LogInfo($"[HubYi] {Time.time:F2} noted {r} ({ps}) in {ModeName}");
            }
            Rec($"read {r}");
            seen = r;
            seenState = ps;
            // A jump in is decided on at its take off, so the jump can be met on its way; a swing at the boss
            // jumping to meet it is parried in time
            // A detonation is kept until its blast: a boss busy with a move still answers it once free
            seenUntilOverride = r == Read.Detonate ? detonateFrom + DetonateBlastAt : -1f;
            // At ease he is slower to react (not to a swing he is already jumping to meet)
            seenAt = Time.time + (r == Read.JumpIn ? YiRandom.Range(JumpReactMin, JumpReactMax) + EaseReact * Ease
                : MeetingInAir && (r == Read.AirSwing || r == Read.Swing) ? 0.03f
                : YiRandom.Range(ReactMin, ReactMax) + EaseReact * Ease);
            seenUntil = seenUntilOverride > 0f ? seenUntilOverride : seenAt + ReadKeep;
        }

        private bool StillOn(Read r, Player p)
        {
            switch (r)
            {
                case Read.ChargeHold:
                    return ChargeShows(p);
                case Read.JumpIn:
                    return !p.IsOnGround;
                case Read.DashIn:
                    return p.CurrentStateType == PlayerStateType.Roll || p.CurrentStateType == PlayerStateType.Attack;
                default:
                    return p.CurrentStateType == seenState;
            }
        }

        /// <summary>Acts on a read; false when the boss is too busy to, so the read is kept a while.</summary>
        private bool OnSeen(Read s, float dx)
        {
            // Walking in to send the wave at a charge, the charge itself does not turn it from its way
            bool waveWalk = mode == Mode.Approach && approachThen == Then.Wave && s == Read.ChargeHold;
            bool free = (mode == Mode.Idle || (mode == Mode.Approach && !waveWalk) || mode == Mode.Space)
                // Its own charge is let go when the player comes at it
                || (mode == Mode.ChargeUp && Mathf.Abs(dx) < 130f && s != Read.Open && s != Read.Whiff && s != Read.ChargeHold);
            switch (s)
            {
                case Read.Open:
                case Read.Whiff:
                    // Test cases on a charge: the swing a held attack starts with is not pursued
                    if (testNoPursue)
                    {
                        return true;
                    }
                    if (free)
                    {
                        Pursue(dx, s == Read.Whiff ? "whiff" : seenState.ToString());
                    }
                    else if (mode == Mode.ChargeUp && chargeStage == 3 && !chargeAir && Mathf.Abs(dx) <= HeldChargeReach)
                    {
                        // A full charge held: let go at the opening
                        Think($"let the charge go at the {(s == Read.Whiff ? "whiff" : seenState.ToString())}");
                        chargeRelease = modeTime;
                    }
                    return true;
            }
            if (ParryKeepingCharge(s, dx))
            {
                return true;
            }
            if (s == Read.JumpIn && KeepChargeAtJump(dx))
            {
                return true;
            }
            if (s == Read.ChargeHold && ChargesTooLate(dx))
            {
                return true;
            }
            if (free)
            {
                if (EaseSkips(EaseSkipGuard, $"lets the {s} come"))
                {
                    return true;
                }
                if (mode == Mode.ChargeUp)
                {
                    ChargeFx(false, false);
                }
                Answer(s, dx);
                return true;
            }
            if (mode == Mode.Air)
            {
                // Mid air action: answered when it is over, if the player is still at it
                if (segment != null || airAction != null)
                {
                    return false;
                }
                if (!EaseSkips(EaseSkipGuard, $"lets the {s} come in the air"))
                {
                    AirReact(s, dx);
                }
                return true;
            }
            if (mode == Mode.Hurt)
            {
                // Knocked down: the getting up, or the roll from the predicted hit (RollsLying)
                if (lie != Lie.None)
                {
                    return false;
                }
                if (counterNext || chainPlan != ChainPlan.None)
                {
                    // Bounced back by its own parry: the counter, or the answer to the chain's next swing, goes first
                    return true;
                }
                if (modeTime < HurtCancelAt || Airborne)
                {
                    return false;
                }
                if (OnlyParryYet)
                {
                    // The charge kept through it: only a new hit is worth another parry, not the one just met
                    var next = guardOff ? null : ThreatNow();
                    if (chargeKept && (next == null || FirstHit(next, t => new Vector2(transform.position.x, groundY), -1f, -1f, -1f, -1f, false, GuardMargin) < 0f))
                    {
                        return true;
                    }
                    // The rest waits for the recoil's end
                    bool stops = (s == Read.Swing || s == Read.AirSwing || s == Read.DashIn || s == Read.Other || (s == Read.Arrow && shotParriable)) && Mathf.Abs(dx) < 110f;
                    if (stops)
                    {
                        Think("parry out of the recoil");
                        WakeParry(dx, false);
                    }
                    return stops;
                }
                if (s == Read.Detonate)
                {
                    // The palm that stuck it left the boss hurt: a parry does nothing against the blast
                    AnswerDetonate(dx);
                    return true;
                }
                if ((s == Read.GroundPalm || s == Read.AirPalm) && TradesForBlast(dx))
                {
                    return true;
                }
                if (Mathf.Abs(dx) < 110f && s != Read.ChargeHold)
                {
                    // Still in the combo: parry the next hit or break away. A player with the chi for the palm
                    // may throw it next, which no parry stops (test D-02: a swing, the palm 0.3 s after it,
                    // stuck in the parry): rolled from, as after an accurately parried swing. Not a homing arrow:
                    // it follows a roll back (test D-02-arrow)
                    if (!(s == Read.Arrow && shotParriable) && DodgesPalm(dx, "out of the hurt"))
                    {
                    }
                    else if (!Retreats(0.5f) && s != Read.GroundPalm && s != Read.AirPalm)
                    {
                        Think("parry out of the hurt");
                        WakeParry(dx, false);
                    }
                    else
                    {
                        Escape(dx, "out of the hurt");
                    }
                }
                return true;
            }
            // Attacking, moving, healing: the move goes on, and the read waits for its end
            return false;
        }

        /// <summary>The answers to each read on the ground, as the table of the player's moves sets them.</summary>
        private void Answer(Read s, float dx)
        {
            float dist = Mathf.Abs(dx);
            float r = ForcedRoll(s, YiRandom.Value);
            switch (s)
            {
                case Read.Swing:
                case Read.AirSwing:
                case Read.Other:
                    // Low on health more is parried, for the chi
                    if (GuardPredicted(s, dx, (Guard.Parry, 0.4f + 0.4f * Caution), (Guard.RollThrough, 0.4f), (Guard.Jump, 0.2f * (1f - Caution))))
                    {
                        break;
                    }
                    if (dist > 110f)
                    {
                        return;
                    }
                    if (Retreats(0.2f))
                    {
                        BackOff(dx, $"the {s}", true);
                    }
                    else if (r < 0.5f)
                    {
                        Think($"parry the {s}");
                        StartParry(dx);
                    }
                    else
                    {
                        Think($"roll through the {s}");
                        RollThrough(dx, true);
                    }
                    break;
                case Read.DashIn:
                    // Coming in fast: the two pass each other and the boss hits the back. A roll in may end in the
                    // palm (it cuts the roll at 0.22 s), which no parry stops: then it is rolled through or jumped
                    bool palmNext = PalmPossible(dist);
                    if (palmNext ? GuardPredicted(s, dx, (Guard.RollThrough, 0.7f), (Guard.Jump, 0.3f))
                        : GuardPredicted(s, dx, (Guard.RollThrough, 0.46f), (Guard.Parry, 0.34f), (Guard.Jump, 0.2f)))
                    {
                        break;
                    }
                    if (Retreats(0.2f))
                    {
                        BackOff(dx, "the dash in", false);
                    }
                    else if (r < 0.56f || palmNext)
                    {
                        Think($"roll through the dash in{(palmNext ? " (a palm may follow)" : "")}");
                        RollThrough(dx, !palmNext);
                    }
                    else
                    {
                        Think("parry the dash in");
                        StartParry(dx);
                    }
                    break;
                case Read.ChargeHold:
                    if (WalkingClear(dx))
                    {
                        // Decided on already, before the read of the same glow came through
                        break;
                    }
                    if (testPick == "ignorehold" || (dist > BehindRollMax && MeetsCharge(dist, dx)))
                    {
                        break;
                    }
                    if (dist < OutrangeFrom && (forceBreak != null || (testPick != "nobreak" && r < Mathf.Lerp(0.85f, 0.95f, Pressure)) || WallWithin(dx > 0f ? -1 : 1, WallCheck)))
                    {
                        BreakCharge(dist, dx);
                    }
                    else if (dist < ChargeReach && dist > BehindRollMax && LeavesCharge(dist, dx))
                    {
                        // Out of it before it is let go
                    }
                    else if (dist < ChargeReach && testPick == null && ChargeWins(dist))
                    {
                        // A wall behind (or too close to back out of it): broken from here after all
                        BreakCharge(dist, dx);
                    }
                    else if (dist < ChargeReach && !OutrangeCharge(dist, dx))
                    {
                        // The player walks while charging, so rolling back buys nothing: once at most, else
                        // into the break band, or a short wait for the release
                        if (dist < OutrangeFrom && RollCooled && !RetreatedRecently)
                        {
                            BackOff(dx, "the charge", false);
                        }
                        else if (testPick == "step" || (testPick == null && !ChargeWins(dist, BreakChargeAt) && YiRandom.Value < Mathf.Lerp(0.6f, 0.85f, Pressure)))
                        {
                            Think($"step into the charge from {dist:F0}");
                            Face(dx);
                            StartApproach(BreakChargeAt, Then.Decide);
                        }
                        else
                        {
                            ToIdle(0.25f);
                        }
                    }
                    break;
                case Read.ChargeRelease:
                    if (GuardPredicted(s, dx, (Guard.RollThrough, 0.6f), (Guard.Jump, 0.4f), (Guard.Parry, 0f)))
                    {
                        break;
                    }
                    if (dist > ChargeReach)
                    {
                        return;
                    }
                    if (r < 0.6f && dist < 130f)
                    {
                        Think("roll through the charged slash");
                        RollThrough(dx);
                    }
                    else
                    {
                        Think("jump the charged slash");
                        Face(dx);
                        StartAir(new AirPlan { Name = "JumpUp", Steer = Steer.None, Hold = 0.6f, After = 0.15f });
                    }
                    break;
                case Read.JumpIn:
                    if (AvoidsChargedJump(dx))
                    {
                    }
                    else if (!forceMeet && !JumpInPicked && Retreats(0.3f))
                    {
                        BackOff(dx, "the jump in", false);
                        punishLandingUntil = Time.time + 1.2f;
                    }
                    else if (!forceMeet && !Trades && RollCooled && PlayerPalmLikely(Player.i))
                    {
                        // Low on health: a jump from a player with full chi, likely to turn into the air palm, is
                        // not met in the air (the palm would be traded for the slash); rolled under instead
                        Think($"roll under the jump in (palm likely, hp {hp / MaxHp:P0})");
                        RollThrough(dx);
                    }
                    else if ((forceMeet || (r < MeetJumpRate && testPick != "jumppalm" && !JumpInPicked)) && MeetJump(dx))
                    {
                    }
                    else if (AvoidsJumpPalm(dx))
                    {
                    }
                    else
                    {
                        AnswersJumpIn(dx);
                    }
                    break;
                case Read.Detonate:
                    AnswerDetonate(dx);
                    break;
                case Read.GroundPalm:
                case Read.AirPalm:
                    // The palm dashes in: rolled through, its back is open
                    if (GuardPredicted(s, dx, (Guard.RollThrough, 0.6f), (Guard.RollBack, 0.4f), (Guard.Jump, 0f)))
                    {
                        break;
                    }
                    if (dist < 200f)
                    {
                        if (r < 0.6f && dist < 160f)
                        {
                            Think($"roll through the {s}");
                            RollThrough(dx);
                        }
                        else
                        {
                            BackOff(dx, $"the {s}", true);
                        }
                    }
                    break;
                case Read.Arrow:
                    // Seen 0.1 s or so before it flies: mostly a parry or a roll at it, a jump when the prediction has
                    // it clear of the arrow; the first two arrows go through a parry, so only rolled or jumped
                    if (shotParriable
                        ? GuardPredicted(s, dx, (Guard.Parry, 0.43f), (Guard.RollThrough, 0.42f), (Guard.Jump, 0.15f))
                        : GuardPredicted(s, dx, (Guard.RollThrough, 0.75f), (Guard.Jump, 0.25f)))
                    {
                        break;
                    }
                    if (r < 0.5f && shotParriable)
                    {
                        Think("parry the arrow");
                        StartParry(dx);
                    }
                    else if (dist < 150f)
                    {
                        Think("roll through the arrow");
                        RollThrough(dx);
                    }
                    else
                    {
                        Think("roll at the arrow");
                        Face(dx);
                        StartMove("Dash", 1f, 0.1f);
                    }
                    break;
            }
        }

        /// <summary>A roll at the player that ends past it: the roll's invincibility carries through the attack.</summary>
        /// <param name="parriable">With the roll on its cooldown and nothing predicted: a parry may stop what comes.</param>
        private void RollThrough(float dx, bool parriable = false)
        {
            if (!RollCooled)
            {
                WithoutRoll(dx, parriable);
                return;
            }
            Face(dx);
            // The recorded roll covers 102, the DashRoll part 81 of it; kept near its own length (0.8-1.1), so
            // from further than about 45 it ends short of the player and attacks forward instead
            StartMove("Dash", Mathf.Clamp((Mathf.Abs(dx) + 45f) / 81f, MoveScaleMin, MoveScaleMax), 0.1f, true);
            rollThenAttack = true;
        }

        /// <summary>
        /// Share of the answer table's retreats that are taken. It does not grow at low health: a boss running
        /// away the whole second half was found tiresome in play, so low health makes him press instead.
        /// </summary>
        private const float RetreatFloor = 0.2f;

        /// <summary>No retreat this soon after the last one, so getting away never chains.</summary>
        private const float RetreatGap = 2f;

        private float lastRetreatAt = -99f;

        private bool RetreatedRecently => Time.time - lastRetreatAt < RetreatGap;

        /// <summary>Whether to retreat where the answer table gives retreating this share.</summary>
        private bool Retreats(float share)
        {
            if (testGuard.HasValue)
            {
                return testGuard == Guard.RollBack;
            }
            if (testPick == "chain:hurt")
            {
                return false;
            }
            return !RetreatedRecently && YiRandom.Value < share * RetreatFloor;
        }

        /// <summary>Gets away from the player: a roll back, or a jump back when it may.</summary>
        private void BackOff(float dx, string why, bool mayJump)
        {
            lastRetreatAt = Time.time;
            int back = dx > 0f ? -1 : 1;
            if (WallWithin(back, 80f))
            {
                // Nowhere to go: stand and parry; the talisman palm and the first two arrows, which no parry
                // stops, are rolled through
                var th = ThreatNow();
                if (th != null && (th.Move == PMove.GroundPalm || th.Move == PMove.AirPalm || (th.Move == PMove.Arrow && !shotParriable)))
                {
                    Think($"roll through {why} at the wall");
                    RollThrough(dx);
                    return;
                }
                Think($"parry {why} at the wall");
                StartParry(dx);
                return;
            }
            if (!RollCooled)
            {
                // From a hit on its way, a guard that needs no roll; else the jump, or on foot with a talisman on him
                var hit = guardOff ? null : ThreatNow();
                if (hit != null && GuardHit(Guard.Stay, hit, dx) >= 0f)
                {
                    WithoutRoll(dx, false);
                    return;
                }
                if (TalismanOnMe)
                {
                    StartSpace(dx, $"from {why}, no roll");
                    Step(back, StepMax);
                    return;
                }
            }
            // With the player's talisman on him, he stays on the ground, where he can roll from its blast
            if (!RollCooled || (mayJump && !TalismanOnMe && YiRandom.Value < 0.5f))
            {
                Think($"jump back from {why}");
                StartAir(new AirPlan { Name = "JumpBack", Steer = Steer.Away, AirJumpAt = 0.3f, FaceBack = true, After = 0.15f });
            }
            else
            {
                Think($"roll back from {why} at {Mathf.Abs(dx):F0} x={transform.position.x:F0}");
                puppet.Facing = back;
                StartMove("Dash", 1f, 0.15f, true);
            }
        }

        /// <summary>The player has been attacking close by for longer than a reaction time.</summary>
        private bool UnderAttack(PlayerStateType ps, float dist)
        {
            return IsThreat(ps) && dist < 110f && Time.time - playerAttackFrom >= ReactMin;
        }

        /// <summary>
        /// The air palm through what comes: 無懼玉 keeps the palm from being knocked out of, so the hit is taken and
        /// the palm goes on, out of the place it lands at. The answer to an arrow no parry stops once the roll is
        /// gone, and now and then before that with health to spare. Only ahead of the hit: the in-air hurt lets the
        /// player roll (0.167 s) but never palm.
        /// </summary>
        private bool AirPalmThrough(Read s, bool arrowThrough, bool mayRoll, float dx)
        {
            if (!arrowThrough || !CanFoo || airPalmed || (testGuard.HasValue && testGuard != Guard.Palm))
            {
                return false;
            }
            if (mayRoll && testGuard != Guard.Palm && (!Trades || caseEvents != null || YiRandom.Value >= TankRateHigh))
            {
                return false;
            }
            Think($"air palm through the {s} on 無懼玉{(mayRoll ? "" : ", no roll left")}");
            acted = true;
            Face(dx);
            StartFoo(true, PickFooLevel());
            return true;
        }

        /// <summary>A read in the air: roll away or parry; an arrow is parried more.</summary>
        private void AirReact(Read s, float dx)
        {
            if (s == Read.Detonate)
            {
                // Out of reach of a hit that would break it in time: the blast is taken
                Think("detonation seen in the air: taken");
                return;
            }
            float reach = s == Read.Arrow ? 9999f : s == Read.AirPalm || s == Read.GroundPalm ? 180f : s == Read.ChargeRelease ? ChargeReach : 130f;
            if (Mathf.Abs(dx) > reach || s == Read.ChargeHold)
            {
                return;
            }
            // On his way out of a full charge: no parry stops it, and one held up at the jump itself costs him the roll
            if (s == Read.JumpIn && plan != null && plan.Name == "JumpClear")
            {
                return;
            }
            if (MeetingInAir && (s == Read.AirSwing || s == Read.Swing))
            {
                // The planned slash stays: once the parry is over it comes at once
                Think($"air parry the {s} on the way to meet the jump");
                Face(dx);
                AirParry();
                return;
            }
            float r = YiRandom.Value;
            // The player's own limits: one roll in the air, off its cooldown
            bool mayRoll = RollCooled && !airRolled;
            bool arrowThrough = s == Read.Arrow && !shotParriable;
            if (AirPalmThrough(s, arrowThrough, mayRoll, dx))
            {
                return;
            }
            // The palm is never parried, nor are the first two arrows: rolled from, or left to pass
            float rollRate = s == Read.Arrow ? (shotParriable ? 0.35f : 0.85f) : s == Read.AirPalm || s == Read.GroundPalm ? 0.85f : 0.45f;
            if (testGuard.HasValue)
            {
                r = testGuard == Guard.Parry ? rollRate : 0f;
            }
            if (!mayRoll)
            {
                if (arrowThrough || s == Read.AirPalm || s == Read.GroundPalm)
                {
                    Think($"no air roll left from the {s}");
                    if (plan != null && WallBlast(dx))
                    {
                        plan.Steer = Steer.Toward;
                    }
                    return;
                }
                r = Mathf.Max(r, rollRate);
            }
            else if (!AirParryReady)
            {
                r = 0f;
            }
            acted = true;
            if (r < rollRate)
            {
                bool past = s == Read.Arrow && WallBlast(dx, AirRollReach);
                Think(past ? $"air roll past the {s}, the wall behind" : $"air roll away from the {s}");
                puppet.Facing = dx > 0f == past ? 1 : -1;
                StartSegment("AirDash");
            }
            else if (r < 0.85f)
            {
                Think($"air parry the {s}");
                Face(dx);
                acted = AirParry();
            }
            else
            {
                acted = false;
            }
        }

        /// <summary>Goes for an opening at once, with the move that reaches from this far.</summary>
        private bool Pursue(float dx, string why)
        {
            float dist = Mathf.Abs(dx);
            // Knocked down: waited for (Decide), not chased
            if (PlayerDown(Player.i))
            {
                return false;
            }
            // Homing arrows on their way to him: parried as they come, not run into
            if (ArrowsChasing)
            {
                return false;
            }
            if (dist > PursueRange || EaseSkips(EaseSkipPursue, $"does not chase the {why}"))
            {
                return false;
            }
            // Not into a charge that is full before he gets there
            if (dist < ChargeSafe && ChargeWins(dist))
            {
                return false;
            }
            Face(dx);
            Think($"pursue {why} at {dist:F0}");
            // Full strength with attack held: the opening is taken with the held charge
            if (PursueWithHold(dx, why))
            {
                return true;
            }
            if (dist < ComboRange + 10f)
            {
                Combo(0.3f + YiRandom.Value * 0.7f);
            }
            else if (dist < DashAttackReach + 30f)
            {
                DashAttack(dist);
            }
            else if (dist < 200f)
            {
                StartAir(YiRandom.Value < 0.5f ? JumpAttackPlan(dist) : KickPlan(dist));
            }
            else
            {
                StartApproach(DashAttackReach, Then.DashAttack);
            }
            return true;
        }

        /// <summary>Breaks away from the player: back off, or over the player when a wall is behind.</summary>
        /// <param name="toHeal">Away to drink: never over the player, which lands next to it again (test G-02), unless a wall leaves no other way.</param>
        private void Escape(float dx, string why, bool toHeal = false)
        {
            lastRetreatAt = Time.time;
            hitStreak = 0;
            int back = dx > 0f ? -1 : 1;
            float r = YiRandom.Value;
            // Never over a player swinging close by: that jumps into the swing
            var p = Player.i;
            if (TalismanOnMe || (p != null && IsThreat(p.CurrentStateType) && Mathf.Abs(dx) < 110f))
            {
                BackOff(dx, why, true);
                return;
            }
            if (WallWithin(back, WallCheck) || (r >= 0.8f && !toHeal))
            {
                Think($"escape over {why}");
                StartAir(new AirPlan { Name = "JumpOver", Steer = Steer.Over, AirJumpAt = 0.35f, FaceBack = true, After = 0.15f });
            }
            else if (r < 0.45f || !RollCooled)
            {
                Think($"escape jump back {why}");
                StartAir(new AirPlan { Name = "JumpBack", Steer = Steer.Away, AirJumpAt = 0.3f, FaceBack = true, After = 0.15f });
            }
            else
            {
                Think($"escape dash back {why}");
                puppet.Facing = back;
                StartMove("Dash", 1f, 0.15f, true);
            }
        }

        private void StartParry(float dx)
        {
            if (CounterForParry(dx))
            {
                return;
            }
            Face(dx);
            SetMode(Mode.Parry);
            puppet.MoveScale = 0f;
            puppet.Play("Parry_1");
            parryStart = Time.time;
            parryRoll = testPick == "accurate" || testPick == "careful:chi" || testPick == "chain:roll" || YiRandom.Value < AccurateRate;
        }

        /// <summary>Counts a hit taken into the current combo.</summary>
        private void CountHit()
        {
            if (Time.time - lastHurtAt > StreakGap)
            {
                hitStreak = 0;
            }
            hitStreak++;
            lastHurtAt = Time.time;
        }

        /// <summary>When a hurt ends: a long combo taken makes the boss break away, a short one sometimes.</summary>
        private bool EscapeAfterHurt(float dx)
        {
            float chance = (hitStreak >= 2 ? 0.75f : 0.2f) * RetreatFloor;
            if (Mathf.Abs(dx) > 150f || RetreatedRecently || YiRandom.Value >= chance)
            {
                return false;
            }
            Escape(dx, $"after {hitStreak} hits");
            return true;
        }

        /// <summary>A gap after the boss's own move: short and never the same twice; shorter at low health and at full strength.</summary>
        private float Rhythm()
        {
            // Full strength can come at high health (revive used, potions gone), where Pressure is still low
            return YiRandom.Range(0.15f, Ease <= 0f ? 0.28f : Mathf.Lerp(0.45f, 0.28f, Pressure));
        }

        private bool WallWithin(int dir, float dist)
        {
            var p = Player.i;
            if (p == null)
            {
                return false;
            }
            if (YiArena.HasBounds)
            {
                float x = transform.position.x + dir * dist;
                if (x < YiArena.MinX || x > YiArena.MaxX)
                {
                    return true;
                }
            }
            var hit = Physics2D.Raycast(new Vector2(transform.position.x, groundY + 24f), new Vector2(dir, 0f), dist, p.solid_layer);
            return hit.collider != null;
        }

        private void Think(string what)
        {
            Plugin.Log.LogInfo($"[HubYi] {Time.time:F2} think: {what}");
            Rec("think: " + what);
        }
    }
}
