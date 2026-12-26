using UnityEngine;

namespace NineSolsMemoryPractice
{
    /// <summary>
    /// Hub Yi in the air, by the player's own rules (Player.GroundJump / AirJump / VariableJumpCheck / Fall /
    /// HorizontalMoveCheck, with the live player's numbers): jump height comes from how long jump is held, the
    /// air jump can come at any time, and the boss steers left or right each frame as a player would. Air
    /// attacks keep that physics; the air dash, air parry and air charged attack move as recorded from the
    /// player and hand their exit velocity back to it.
    /// </summary>
    internal partial class HubYi
    {
        private enum JumpPhase { Jumping, PrepareToFall, Falling }

        internal enum Steer { None, Forward, Toward, Over, Away, Point, Track }

        internal enum AirAct { None, Attack, Dash, Parry, Charge, Foo, Kick }

        /// <summary>One jump: how jump is held, where the boss steers, and what it does in the air.</summary>
        internal class AirPlan
        {
            internal string Name = "Jump";
            /// <summary>Seconds jump is held from the ground jump (0 is a tap).</summary>
            internal float Hold = 1f;
            internal Steer Steer = Steer.Toward;
            /// <summary>For Steer.Forward: seconds the direction is held.</summary>
            internal float MoveFor = 99f;
            /// <summary>Seconds into the jump for the air jump, or -1 for none.</summary>
            internal float AirJumpAt = -1f;
            internal float AirJumpHold = 1f;
            internal AirAct Act = AirAct.None;
            /// <summary>When to act: seconds into the jump, ActAtApex, or ActInRange (player within ActRange).</summary>
            internal float ActAt = ActInRange;
            internal float ActRange = 70f;
            /// <summary>For ActInRange: also within this height of the player (-1: any height).</summary>
            internal float ActMaxDy = -1f;
            /// <summary>For ActInRange: not before this many seconds into the jump (up off the ground first).</summary>
            internal float ActFrom;
            internal int Hits = 2;
            internal float After = 0.3f;
            internal bool FaceBack;
            /// <summary>For AirAct.Dash: away from the player, not at it.</summary>
            internal bool DashAway;
            /// <summary>For Steer.Point: the x steered to.</summary>
            internal float TargetX;
            /// <summary>The air jump goes once the player is above Yi (instead of at AirJumpAt).</summary>
            internal bool AirJumpFollow;
            /// <summary>For ActInRange: the player's place this many seconds ahead (the strike's own delay) is checked, not its place now.</summary>
            internal float ActLead;
        }

        internal const float ActAtApex = -2f;
        internal const float ActInRange = -1f;

        /// <summary>The live player's jump and air movement numbers.</summary>
        private class AirStats
        {
            internal float JumpSpeed, VarJumpTime, VarJumpAtLeast, ReleaseRatio, ReleaseRatioAfter, Gravity, MaxFall;
            internal float AirJumpSpeed, AirJumpVarTime, AirJumpDelay, MaxRun, AirAccel, AirReduce, OffInputAirReduce, RunAccel;
            internal bool AirJumpResetVelY;

            internal static AirStats Read(Player p)
            {
                var s = p.statData;
                return new AirStats
                {
                    JumpSpeed = s.JumpSpeedStat.Value,
                    VarJumpTime = s.VariableJumpTime,
                    VarJumpAtLeast = p.VariableJumpAtLeast,
                    ReleaseRatio = s.JumpReleaseReduceRatio,
                    ReleaseRatioAfter = s.JumpReleaseReduceRatioAfterVariablePeriod,
                    Gravity = s.Gravity,
                    MaxFall = s.MaxFallSpeed,
                    AirJumpSpeed = s.AirJumpSpeed,
                    AirJumpVarTime = s.AirJumpVariableJumpTime,
                    AirJumpDelay = s.AirJumpDelay,
                    AirJumpResetVelY = s.AirJumpResetVelY,
                    MaxRun = s.MaxRunStat.Value,
                    AirAccel = s.AirRunControlAccel.Value,
                    AirReduce = s.AirRunControlReduce.Value,
                    OffInputAirReduce = s.OffInputAirRunReduce,
                    RunAccel = s.RunAccel.Value,
                };
            }

            public override string ToString()
            {
                return $"jump={JumpSpeed} varTime={VarJumpTime} atLeast={VarJumpAtLeast} release={ReleaseRatio}/{ReleaseRatioAfter} gravity={Gravity} maxFall={MaxFall} "
                    + $"airJump={AirJumpSpeed} airVarTime={AirJumpVarTime} airDelay={AirJumpDelay} resetVelY={AirJumpResetVelY} maxRun={MaxRun} airAccel={AirAccel} airReduce={AirReduce} offInputAir={OffInputAirReduce} runAccel={RunAccel}";
            }
        }

        private AirStats air;
        private AirPlan plan;
        private Vector2 vel;
        private JumpPhase jumpPhase;
        private float airTime;
        private float varJumpTimer;
        private float varJumpSpeed;
        private float holdUntil;
        private bool wasHeld;
        private bool airJumping;
        private bool airJumpUsed;
        private float airJumpDelay = -1f;
        private int airHits;
        private int airMoveX;
        private int steerSide;
        private float apexAt = -1f;
        private bool acted;
        // An air attack clip or a recorded air action playing now
        private string airAction;
        private Curve segment;
        private string segmentName;
        private float segmentTime;
        private Vector3 segmentOrigin;
        /// <summary>The facing the air action set off with: its path and exit speed follow it (as moveFacing).</summary>
        private int segmentFacing = 1;
        private int segmentIdx;
        private float airStartX;
        private float peakY;
        private float peakAt;

        private AirStats Air
        {
            get
            {
                if (air == null && Player.i != null)
                {
                    air = AirStats.Read(Player.i);
                    Plugin.Log.LogInfo($"[HubYi] air stats {air}");
                }
                return air;
            }
        }

        /// <summary>Jumps from the ground with a plan, keeping the run speed when it was running.</summary>
        /// <summary>The air mode from where he is, with the speed he has.</summary>
        private void BeginAir(AirPlan p, Vector2 speed)
        {
            plan = p;
            var player = Player.i;
            steerSide = player != null && player.transform.position.x < transform.position.x ? -1 : 1;
            vel = speed;
            airTime = 0f;
            airStartX = transform.position.x;
            peakY = 0f;
            peakAt = 0f;
            airJumping = false;
            airJumpUsed = false;
            airJumpDelay = -1f;
            airHits = 0;
            apexAt = -1f;
            acted = false;
            airAction = null;
            segment = null;
            moveHash = 0;
            queue.Clear();
            ResetLanding();
            puppet.MoveScale = 0f;
            SetMode(Mode.Air);
        }

        /// <summary>Player.airDodgeCount: one roll in the air, given back by the ground and not by a hit.</summary>
        private bool airRolled;

        /// <summary>Player.airFooAttackCount: one palm in the air, given back by the ground.</summary>
        private bool airPalmed;

        /// <summary>Out of a hurt in the air with a roll, as PlayerHurtState's dodge check lets the player.</summary>
        private void AirRollOutOfHurt(int dir)
        {
            hurtVel = 0f;
            hurtVelY = 0f;
            BeginAir(new AirPlan { Name = "HurtAirRoll", Steer = Steer.None, After = 0.1f }, Vector2.zero);
            // The plan's own act is the roll; no second jump
            acted = true;
            airJumpUsed = true;
            airMoveX = 0;
            puppet.Facing = dir;
            StartSegment("AirDash");
        }

        private void StartAir(AirPlan p)
        {
            var st = Air;
            if (st == null)
            {
                ToIdle(0.5f);
                return;
            }
            AddFollowUp(p);
            // A jump out of a run keeps the run's speed
            BeginAir(p, new Vector2(runVel, 0f));
            // The jump frame is still on the ground: the run accelerates toward the held direction
            airMoveX = SteerX();
            if (airMoveX != 0)
            {
                puppet.Facing = airMoveX;
                vel.x = Approach(vel.x, st.MaxRun * airMoveX, st.RunAccel * Time.deltaTime);
            }
            Jump(st.JumpSpeed, st.VarJumpTime);
            holdUntil = p.Hold;
            wasHeld = true;
            puppet.Play("Jump");
            SetAttackDir();
        }

        /// <summary>Player.MechanicalJump.</summary>
        private void Jump(float speed, float varTime)
        {
            jumpPhase = JumpPhase.Jumping;
            varJumpTimer = varTime;
            vel.y = speed;
            varJumpSpeed = speed;
        }

        private static float Approach(float v, float target, float step)
        {
            return v < target ? Mathf.Min(v + step, target) : Mathf.Max(v - step, target);
        }

        /// <summary>The direction held this frame, from the plan's steering.</summary>
        private int SteerX()
        {
            var player = Player.i;
            if (plan == null || player == null)
            {
                return 0;
            }
            float px = player.transform.position.x;
            float x = transform.position.x;
            float target;
            switch (plan.Steer)
            {
                case Steer.Forward:
                    return airTime < plan.MoveFor ? puppet.Facing : 0;
                case Steer.Toward:
                    // Land just in front of the player; a kick comes down onto the player
                    target = plan.Act == AirAct.Kick && !acted ? px : px - steerSide * ComboRange * 0.6f;
                    break;
                case Steer.Over:
                    target = px + steerSide * 80f;
                    break;
                case Steer.Away:
                    return -steerSide;
                case Steer.Point:
                    target = plan.TargetX;
                    break;
                case Steer.Track:
                    {
                        // Just short of where the player is about to be, from whichever side it is now
                        float ahead = PredictPlayerX(0.15f);
                        target = ahead - (ahead >= x ? 1f : -1f) * 40f;
                        break;
                    }
                default:
                    return 0;
            }
            return Mathf.Abs(target - x) > 4f ? (target > x ? 1 : -1) : 0;
        }

        private void StepAir(float dt)
        {
            var st = Air;
            airTime += dt;
            if (segment != null)
            {
                StepSegment(dt);
                return;
            }
            bool held = airTime < holdUntil;
            bool released = wasHeld && !held;
            wasHeld = held;
            if (varJumpTimer > 0f)
            {
                varJumpTimer -= dt;
            }
            airMoveX = SteerX();
            if (airMoveX != 0 && airAction == null)
            {
                puppet.Facing = airMoveX;
            }

            // Player.HorizontalMoveCheck, airborne (Mathf.Sign(0) is 1, as in the game)
            if (airMoveX == 0)
            {
                vel.x = Approach(vel.x, 0f, st.OffInputAirReduce * dt);
            }
            else if (Mathf.Abs(vel.x) > st.MaxRun)
            {
                float rate = Mathf.Sign(vel.x) == Mathf.Sign(airMoveX) ? st.OffInputAirReduce : st.AirReduce;
                vel.x = Approach(vel.x, st.MaxRun * airMoveX, rate * dt);
            }
            else
            {
                float rate = Mathf.Sign(vel.x) == Mathf.Sign(airMoveX) ? st.AirAccel : st.AirReduce;
                vel.x = Approach(vel.x, st.MaxRun * airMoveX, rate * dt);
            }

            // Following the player up: the air jump once it is above (and Yi is no longer rising fast)
            if (plan.AirJumpFollow && !airJumpUsed && airAction == null && airTime >= 0.15f && plan.AirJumpAt < 0f)
            {
                var pl = Player.i;
                if (pl != null && pl.transform.position.y - transform.position.y > 30f && vel.y < 150f)
                {
                    plan.AirJumpAt = airTime;
                    Think($"air jump after the player ({pl.transform.position.y - transform.position.y:F0} above)");
                }
            }
            // Player.AirJump: the jump itself comes after a short delay
            if (plan.AirJumpAt >= 0f && !airJumpUsed && airAction == null && airTime >= plan.AirJumpAt)
            {
                airJumpUsed = true;
                airJumping = true;
                if (st.AirJumpResetVelY)
                {
                    vel.y = 0f;
                }
                airJumpDelay = st.AirJumpDelay;
                holdUntil = airTime + plan.AirJumpHold;
                wasHeld = true;
            }
            if (airJumpDelay >= 0f)
            {
                airJumpDelay -= dt;
                if (airJumpDelay < 0f)
                {
                    Jump(st.AirJumpSpeed, st.AirJumpVarTime);
                    jumpPhase = JumpPhase.Falling;
                    if (airAction == null)
                    {
                        puppet.Play("AirJump");
                    }
                }
            }

            // Player.Fall, then Player.VariableJumpCheck
            if (jumpPhase != JumpPhase.Jumping)
            {
                vel.y = Approach(vel.y, st.MaxFall, st.Gravity * dt);
            }
            if (jumpPhase == JumpPhase.Jumping)
            {
                if (!held)
                {
                    jumpPhase = JumpPhase.PrepareToFall;
                }
                else if (varJumpTimer <= 0f)
                {
                    if (!airJumping && transform.position.y - groundY > 36f)
                    {
                        jumpPhase = JumpPhase.Falling;
                    }
                }
                else if (vel.y > 0f)
                {
                    vel.y = Mathf.Max(vel.y, varJumpSpeed);
                }
            }
            else if (jumpPhase == JumpPhase.PrepareToFall)
            {
                if (st.VarJumpTime - varJumpTimer > st.VarJumpAtLeast)
                {
                    if (vel.y > 0f)
                    {
                        vel.y *= st.ReleaseRatio;
                    }
                    jumpPhase = JumpPhase.Falling;
                }
            }
            else if (released && vel.y > 0f)
            {
                vel.y *= st.ReleaseRatioAfter;
            }
            if (apexAt < 0f && vel.y <= 0f)
            {
                apexAt = airTime;
            }

            var pos = transform.position + new Vector3(vel.x * dt, vel.y * dt, 0f);
            if (pos.y - groundY > peakY)
            {
                peakY = pos.y - groundY;
                peakAt = airTime;
            }
            if (pos.y <= groundY && vel.y <= 0f)
            {
                transform.position = new Vector3(pos.x, groundY, pos.z);
                Land();
                return;
            }
            transform.position = pos;
            AirAnimation();
            AirActCheck();
            if (segment == null)
            {
                LooksAtLanding();
            }
        }

        /// <summary>As PlayerNormalState in the air: Fall unless the jump, air jump or fall loop is playing.</summary>
        private void AirAnimation()
        {
            if (StepAirParry())
            {
                return;
            }
            if (airAction != null)
            {
                if (puppet.StateDone(airAction) || !puppet.Animator.GetCurrentAnimatorStateInfo(0).IsName(airAction))
                {
                    airAction = null;
                    puppet.MoveScale = 0f;
                    // A second hit follows the first, as a press during the first would
                    if (airHits < Mathf.Min(plan.Hits, 2) && airHits > 0)
                    {
                        AirAttack();
                    }
                }
                return;
            }
            var info = puppet.Animator.GetCurrentAnimatorStateInfo(0);
            bool done = info.normalizedTime >= 1f;
            if (info.IsName("FallLoop"))
            {
                return;
            }
            if (info.IsName("Jump") || info.IsName("Fall") || info.IsName("AirJump"))
            {
                if (done)
                {
                    puppet.Play(info.IsName("Jump") ? "Fall" : "FallLoop");
                }
                return;
            }
            puppet.Play("Fall");
        }

        private void AirActCheck()
        {
            if (acted || airAction != null || plan.Act == AirAct.None)
            {
                return;
            }
            var player = Player.i;
            float dx = player != null ? player.transform.position.x - transform.position.x : 99f;
            if (plan.ActAt == ActInRange && plan.ActLead > 0f && player != null)
            {
                // Where the player will be when the strike lands (falling by its own gravity); Yi hovers through
                // the air strike, so his own height stays
                float h = PredictPlayerAir(plan.ActLead, out float px);
                float pdx = px - (transform.position.x + vel.x * plan.ActLead);
                float pdy = groundY + h - transform.position.y;
                bool goAhead = Mathf.Abs(pdx) <= plan.ActRange && airTime >= plan.ActFrom && Mathf.Abs(pdy) <= plan.ActMaxDy;
                if (!goAhead)
                {
                    return;
                }
                Think($"air strike aimed {plan.ActLead:F2}s ahead: player then at dx {pdx:F0} dy {pdy:F0} (now {dx:F0}, {player.transform.position.y - transform.position.y:F0})");
                dx = pdx;
            }
            bool go = plan.ActLead > 0f && plan.ActAt == ActInRange ? true : plan.ActAt >= 0f ? airTime >= plan.ActAt
                : plan.ActAt == ActAtApex ? apexAt >= 0f
                : Mathf.Abs(dx) <= plan.ActRange && airTime >= plan.ActFrom
                    && (plan.ActMaxDy < 0f || player == null || Mathf.Abs(transform.position.y - player.transform.position.y) <= plan.ActMaxDy);
            // The kick's hit box covers the body itself (30 x 60 from the feet up), so it goes on the way down,
            // low enough to meet the player beside it
            float height = transform.position.y - groundY;
            if (plan.Act == AirAct.Kick && (vel.y > 0f || height < 10f || height > 55f))
            {
                go = false;
            }
            // The roll waits for its cooldown, the parry too
            if (!go || (plan.Act == AirAct.Dash && (!RollCooled || airRolled)) || (plan.Act == AirAct.Parry && !AirParryReady))
            {
                return;
            }
            acted = true;
            var act = plan.Act == AirAct.Attack ? AirChiAct() : plan.Act;
            if (act != plan.Act)
            {
                Think($"air {act} for the slash (chi {chi:F0})");
            }
            switch (act)
            {
                case AirAct.Attack:
                    Face(dx);
                    AirAttack();
                    break;
                case AirAct.Dash:
                    Face(plan.DashAway ? -dx : dx);
                    StartSegment("AirDash");
                    break;
                case AirAct.Parry:
                    Face(dx);
                    AirParry();
                    break;
                case AirAct.Charge:
                    Face(dx);
                    AirChargeFromHold();
                    ChargeFx(false, false);
                    PickBigSword();
                    StartSegment("AirCharge");
                    break;
                case AirAct.Kick:
                    Face(dx);
                    Kick();
                    break;
                case AirAct.Foo:
                    if (CanFoo)
                    {
                        Face(dx);
                        StartFoo(true, PickFooLevel());
                    }
                    break;
            }
        }

        /// <summary>The two air slashes of a jump; the hit boxes come from the clips, the physics goes on.</summary>
        private void AirAttack()
        {
            DropHold("air slash");
            airAction = airHits == 0 ? "AirAttack" : "AirAttack2";
            airHits++;
            puppet.MoveScale = 1f;
            SetAttackDir();
            puppet.Play(airAction);
        }

        private void StartSegment(string name)
        {
            var c = GetCurve("Seg:" + name);
            if (c == null)
            {
                return;
            }
            if (name == "AirDash")
            {
                if (!RollCooled || airRolled)
                {
                    Think($"no air roll{(airRolled ? " left" : $" for {yiRollReadyAt - Time.time:F2}s more")}");
                    return;
                }
                yiRollReadyAt = Time.time + RollCooldown;
            }
            segment = c;
            segmentName = name;
            airRolled |= name == "AirDash";
            segmentTime = 0f;
            segmentIdx = 0;
            segmentOrigin = transform.position;
            segmentFacing = puppet.Facing;
            moveHash = 0;
            puppet.MoveScale = 0f;
            SetAttackDir();
            StepSegment(0f);
            DodgesFromStart(c);
        }

        /// <summary>A recorded air action: position and states as recorded, then its exit velocity.</summary>
        private void StepSegment(float dt)
        {
            segmentTime += dt;
            var c = segment;
            while (segmentIdx + 1 < c.T.Length && c.T[segmentIdx + 1] <= segmentTime)
            {
                segmentIdx++;
            }
            int i = segmentIdx;
            float x = c.X[i], y = c.Y[i];
            if (i + 1 < c.T.Length)
            {
                float f = Mathf.Clamp01((segmentTime - c.T[i]) / Mathf.Max(0.001f, c.T[i + 1] - c.T[i]));
                x = Mathf.Lerp(x, c.X[i + 1], f);
                y = Mathf.Lerp(y, c.Y[i + 1], f);
            }
            var pos = new Vector3(segmentOrigin.x + segmentFacing * x, segmentOrigin.y + y, segmentOrigin.z);
            if (pos.y < groundY)
            {
                pos.y = groundY;
            }
            transform.position = pos;
            if (c.H[i] != moveHash)
            {
                moveHash = c.H[i];
                puppet.Animator.Play(moveHash, 0, 0f);
            }
            if (segmentTime >= c.Length)
            {
                var v = YiMoveData.SegmentEndVelocity.TryGetValue(segmentName, out var ev) ? ev : Vector2.zero;
                vel = new Vector2(v.x * segmentFacing, v.y);
                jumpPhase = JumpPhase.Falling;
                segment = null;
                moveHash = 0;
                // Low air actions can end on the ground
                if (transform.position.y <= groundY + 0.5f)
                {
                    Land();
                }
            }
        }

        private void Land()
        {
            Plugin.Log.LogInfo($"[HubYi] {Time.time:F2} landed {AirName} peak dy={peakY:F1} at {peakAt:F3} land at {airTime:F3} dx={(transform.position.x - airStartX) * puppet.Facing:F1} (|dx|={Mathf.Abs(transform.position.x - airStartX):F1})");
            if (airAction != null)
            {
                ClearAttack();
                airAction = null;
            }
            segment = null;
            moveHash = 0;
            vel = Vector2.zero;
            // The player's landing sound is not in the landing clip; its own player needs a script the copy lacks
            PlaySfx("Player_SFX_Land");
            ResetJumpAndDash();
            if (BlitzLanded())
            {
                return;
            }
            var player = Player.i;
            if (plan != null && plan.FaceBack && player != null)
            {
                Face(player.transform.position.x - transform.position.x);
            }
            ToIdle(plan != null ? plan.After : 0.3f, airMoveX != 0 ? "FallToGround_Forward" : "FallToGround");
            // In a rhythm pattern the landing is a beat of its own
            if (!InPattern && !GuardsLanding(false) && !LeavesFree("as he lands"))
            {
                GuardsLanding(true);
            }
        }

        /// <summary>The air state for the ModeName log.</summary>
        private string AirName => (plan != null ? plan.Name : "Air") + (segment != null ? ":" + segmentName : airAction != null ? ":" + airAction : "");

        private static AirPlan Plan(string name, Steer steer, float hold = 1f)
        {
            return new AirPlan { Name = name, Steer = steer, Hold = hold };
        }
    }
}
