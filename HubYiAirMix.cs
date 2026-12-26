using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace NineSolsMemoryPractice
{
    /// <summary>
    /// Yi's jumps carry his moves, as the player's do: a jump that only moves him (forward, over the player,
    /// back) now and then ends in an air move fitting where it goes; a player jumping in may be met by a jump
    /// slash; and a full charge is held for the landing of a player who jumps in.
    /// </summary>
    internal partial class HubYi
    {
        /// <summary>Share of the moving jumps that carry a move.</summary>
        private const float FollowUpRate = 0.5f;

        /// <summary>Share of the back jumps that turn into a palm back in (with the chi): a retreat stays mostly a retreat.</summary>
        private const float BackFollowUpRate = 0.35f;

        /// <summary>Share of the answers to a jump in (past the retreats) that jump to meet it with the air slashes; more at low health.</summary>
        private float MeetJumpRate => Mathf.Lerp(0.5f, 0.65f, Pressure);

        /// <summary>How soon after the player's take off the boss decides on a jump in: a little reaction time, so not every jump is stopped.</summary>
        private const float JumpReactMin = 0.1f;
        private const float JumpReactMax = 0.15f;

        // The meet: the slash's hit comes about this long after it starts; it reaches this far ahead and this
        // far up or down (feet to feet); the boss steers to stand this far short of the player
        private const float AirSwingLead = 0.1f;
        private const float MeetReach = 60f;
        private const float MeetMaxDy = 35f;
        private const float MeetStand = 40f;
        // The earliest slash, so the boss is plainly off the ground (about 55 up), and the latest
        private const float MeetFirst = 0.2f;
        private const float MeetLast = 0.6f;

        /// <summary>
        /// The air slashes and the air palm only go once Yi is about level with the player: from higher up they
        /// pass over its head (the first runs missed from the top of each jump).
        /// </summary>
        private const float FollowUpMaxDy = 40f;

        /// <summary>How close a jump in has to be for a full charge to be held for its landing.</summary>
        private const float AirChargeMeetRange = 200f;

        /// <summary>Longest a full charge is held past its release for a player in the air.</summary>
        private const float LandingHoldMax = 1f;

        /// <summary>Test runs: the follow up to take (a key of <see cref="FollowUps"/>), or null for a random one.</summary>
        private static string forceFollow;

        /// <summary>Test runs: answer a jump in by meeting it.</summary>
        private static bool forceMeet;

        /// <summary>
        /// Auto test phase "air": each moving jump with each move it can end in, against a player standing
        /// still; then the player jumps in at Yi standing, and at Yi holding a full charge. The log tells what Yi
        /// did and what hit.
        /// </summary>
        private static IEnumerator AirMixTest(HubYi boss, Player player, PlayerParryState parry)
        {
            Plugin.Log.LogInfo("[HubYi] ===== test phase air");
            bool oldAuto = parry != null && parry.AutoParry;
            if (parry != null)
            {
                parry.AutoParry = false;
            }
            var cases = new (string what, string demo, string follow, float gap)[]
            {
                ("ForwardAttack", "JumpForward", "attack", 240f),
                ("ForwardDash", "JumpForward", "dash", 240f),
                ("OverAttack", "JumpOver", "attack", 60f), ("OverPalm", "JumpOver", "palm", 60f),
                ("BackPalm", "JumpBack", "palm", 60f), ("MeetJump", null, null, 150f), ("MeetJumpNear", null, null, 100f),
                ("MeetJumpFar", null, null, 220f), ("MeetJumpSwing", null, null, 150f), ("ChargeAtJump", "Charge", null, 150f),
                ("GuardJump", "GuardJump", null, 40f),
            };
            // Each case from where the player started: a case that carried the player to a wall left the next
            // one's boss placed in the wall
            var home = player.transform.position;
            try
            {
                foreach (var c in cases)
                {
                    if (Current != boss)
                    {
                        break;
                    }
                    standStill = true;
                    if (boss.InPattern)
                    {
                        boss.EndPattern("test case");
                    }
                    boss.ToIdle(999f);
                    float w = Time.time;
                    while ((player.CurrentStateType != PlayerStateType.Normal || !player.IsOnGround || boss.FooPending || boss.mode != Mode.Idle) && Time.time - w < 4f)
                    {
                        yield return null;
                    }
                    yield return new WaitForSeconds(0.3f);
                    player.health.GainFull();
                    boss.hp = MaxHp;
                    boss.chi = boss.ChiMax;
                    player.transform.position = home;
                    player.Facing = Facings.Right;
                    boss.transform.position = new Vector3(player.transform.position.x + c.gap, boss.groundY, boss.transform.position.z);
                    yield return null;
                    float hp0 = player.health.currentValue;
                    Plugin.Log.LogInfo($"[HubYi] air test {c.what} start: gap {c.gap:F0}");
                    forceFollow = c.follow;
                    forceMeet = c.what.StartsWith("MeetJump");
                    standStill = c.what == "ChargeAtJump";
                    if (c.demo != null)
                    {
                        boss.Demo(c.demo);
                    }
                    forceFollow = null;
                    float t0 = Time.time;
                    if (c.what == "ChargeAtJump")
                    {
                        // Full charge first, then the jump in
                        while (Current == boss && boss.mode == Mode.ChargeUp && boss.chargeStage < 3 && Time.time - t0 < 3f)
                        {
                            yield return null;
                        }
                        standStill = false;
                        Plugin.Log.LogInfo($"[HubYi] air test: charge stage {boss.chargeStage}, the player jumps in");
                    }
                    if (c.demo == null || c.what == "ChargeAtJump")
                    {
                        // One frame read with the player on the ground first: held still, the boss read nothing,
                        // so the take off would not show as one
                        yield return null;
                        // A full jump at Yi, jump held for the variable jump time
                        player.GroundJump();
                        float j0 = Time.time;
                        float jumpSpeed = player.statData.JumpSpeedStat.Value;
                        float next = 0f;
                        bool swung = false;
                        while (Time.time - j0 < 0.9f && Current == boss)
                        {
                            // The player swings first, before Yi's slash
                            if (c.what == "MeetJumpSwing" && !swung && Time.time - j0 >= 0.22f)
                            {
                                swung = true;
                                player.ChangeState(PlayerStateType.Attack, true);
                                Plugin.Log.LogInfo($"[HubYi] air test player swings at {Time.time - j0:F2}");
                            }
                            if (Time.time - j0 < 0.35f)
                            {
                                player.VelX = 200f;
                            }
                            if (Time.time - j0 < player.statData.VariableJumpTime)
                            {
                                player.VelY = jumpSpeed;
                            }
                            if (Time.time >= next)
                            {
                                next = Time.time + 0.1f;
                                Plugin.Log.LogInfo($"[HubYi] air test {Time.time - j0:F2} player at ({player.transform.position.x:F0},{player.transform.position.y:F0}) Yi at ({boss.transform.position.x:F0},{boss.transform.position.y:F0}) {boss.ModeName}");
                            }
                            yield return null;
                        }
                    }
                    bool shot = false;
                    bool acted = false;
                    while (Current == boss && Time.time - t0 < 4f)
                    {
                        if (boss.mode != Mode.Idle)
                        {
                            acted = true;
                            if (!shot && boss.mode == Mode.Air && Time.time - t0 > 0.4f)
                            {
                                shot = true;
                                boss.StartCoroutine(ShotLater($"hubyi_air_{c.what}", 0f));
                            }
                        }
                        else if (acted)
                        {
                            break;
                        }
                        yield return null;
                    }
                    forceMeet = false;
                    standStill = true;
                    Plugin.Log.LogInfo($"[HubYi] air test {c.what} end: player hp {hp0:F0} -> {player.health.currentValue:F0}, chi={boss.chi}");
                }
            }
            finally
            {
                standStill = false;
                forceFollow = null;
                forceMeet = false;
                if (parry != null)
                {
                    parry.AutoParry = oldAuto;
                }
                boss.hp = MaxHp;
                player.health.GainFull();
            }
        }

        /// <summary>Gives a jump that only moves an air move at the end of it; a jump with a move of its own is kept as it is.</summary>
        private void AddFollowUp(AirPlan p)
        {
            if (p.Act != AirAct.None)
            {
                return;
            }
            var picks = FollowUps(p.Name);
            if (picks.Count == 0)
            {
                return;
            }
            float rate = p.Name == "JumpBack" ? BackFollowUpRate : FollowUpRate;
            string pick = forceFollow;
            if (pick == null)
            {
                if (YiRandom.Value >= rate)
                {
                    return;
                }
                pick = picks[YiRandom.Range(0, picks.Count)];
            }
            else if (!picks.Contains(pick))
            {
                return;
            }
            switch (pick)
            {
                case "attack":
                    // The slashes once close and level with the player: forward, or on the way down past it, turned back
                    p.Act = AirAct.Attack;
                    p.ActAt = ActInRange;
                    p.ActRange = 70f;
                    p.ActMaxDy = FollowUpMaxDy;
                    p.After = Mathf.Max(p.After, 0.5f);
                    NoSlashUpAtCharge(p);
                    break;
                case "dash":
                    // The air roll at the top, on at the player
                    MoveRolled();
                    p.Act = AirAct.Dash;
                    p.ActAt = ActAtApex;
                    break;
                case "palm":
                    p.Act = AirAct.Foo;
                    p.ActAt = ActInRange;
                    p.ActRange = 110f;
                    p.ActMaxDy = FollowUpMaxDy;
                    break;
            }
            p.Name += "+" + pick;
            Think($"{p.Name}");
        }

        /// <summary>The moves a moving jump can end in, by where it goes; the palm only with the chi for it.</summary>
        private List<string> FollowUps(string jump)
        {
            var picks = new List<string>();
            switch (jump)
            {
                case "JumpForward":
                    // No kick: a forward jump lands short of the player, out of the kick's 18; no palm: from that
                    // far the air palm went past the player
                    picks.Add("attack");
                    // The air roll moves only: spaced out like the other rolls that get about
                    if (MoveRollReady)
                    {
                        picks.Add("dash");
                    }
                    return picks;
                case "JumpOver":
                    picks.Add("attack");
                    break;
                case "JumpBack":
                    break;
                default:
                    return picks;
            }
            if (CanFoo)
            {
                picks.Add("palm");
            }
            return picks;
        }

        /// <summary>The jump in met in the air: a jump at the player that slashes once close, high, where it is.</summary>
        private bool MeetJump(float dx)
        {
            var p = Player.i;
            var st = Air;
            if (p == null || st == null || p.IsOnGround)
            {
                return false;
            }
            // Where the player's jump goes (its speed now, then the jump's own rules) against where the boss's
            // own full jump is: the first slash time at which the two are level and the boss can get in reach
            float yiX = transform.position.x;
            for (float ts = MeetFirst; ts <= MeetLast; ts += 1f / 60f)
            {
                float th = ts + AirSwingLead;
                Vector2 pp = PlayerAirAt(p, st, th);
                if (pp.y - groundY < 10f)
                {
                    // Down already: no longer on its arc
                    break;
                }
                float dy = Mathf.Abs(JumpHeightAt(st, th) - (pp.y - groundY));
                float gap = Mathf.Abs(pp.x - yiX);
                if (dy > MeetMaxDy || gap > st.MaxRun * th + MeetReach)
                {
                    continue;
                }
                int side = pp.x >= yiX ? 1 : -1;
                float target = ClampToArena(pp.x - side * MeetStand);
                if (Mathf.Abs(target - yiX) > st.MaxRun * th)
                {
                    target = yiX + side * st.MaxRun * th;
                }
                Think($"meet the jump: slash at {ts:F2}s, player then at {pp.x - yiX:F0},{pp.y - groundY:F0} (now {dx:F0}), Yi {JumpHeightAt(st, th):F0} up, steer to {target - yiX:F0}");
                Face(dx);
                StartAir(new AirPlan { Name = "JumpMeet", Steer = Steer.Point, TargetX = target, Act = AirAct.Attack, ActAt = ts, After = 0.4f, AirJumpFollow = Ease <= 0f });
                return true;
            }
            Think($"no meeting point on the jump from {dx:F0}");
            return false;
        }

        /// <summary>
        /// From NextAttack, before a ground swing: one at a player still up in the air at its hit passes under it
        /// (bot test: Yi started 31 ground swings at a player 30 or more up and only 3 jumps; 16 swings missed).
        /// The swings are dropped for a jump that meets the player's arc (at full strength most of the time,
        /// less at ease), a held charge is kept for the air (HoldDecide), else the landing is waited for.
        /// </summary>
        private bool SwingUnderAir()
        {
            var p = Player.i;
            if (p == null || p.IsOnGround || Airborne)
            {
                return false;
            }
            float gap = Mathf.Abs(PredictPlayerX(SwingLead) - transform.position.x);
            float lead = Mathf.Min(LeadFor(gap), 0.5f);
            if (!PlayerHighFor(lead))
            {
                return false;
            }
            float dx = p.transform.position.x - transform.position.x;
            queue.Clear();
            if (InPattern)
            {
                EndPattern("player up in the air");
            }
            if (Holding)
            {
                Think($"swing dropped: player up in the air at {dx:F0}, the charge kept for it");
                ToIdle(0.05f);
                return true;
            }
            // Bot test: meeting jumps hit 7 of 26 (the player turns in the air after the take off), waits for
            // the landing 10 of 20: both, so neither is a habit to read
            float meet = Mathf.Lerp(0.6f, 0.3f, Ease);
            if (YiRandom.Value < meet && MeetJump(dx))
            {
                return true;
            }
            Think($"swing dropped: player up in the air at {dx:F0}, waits for the landing");
            punishLandingUntil = Time.time + 1.2f;
            ToIdle(0.1f);
            return true;
        }

        /// <summary>The boss's own jump, jump held: its height t seconds in (StepAir's rules, without the air jump).</summary>
        private static float JumpHeightAt(AirStats st, float t)
        {
            const float dt = 1f / 120f;
            float y = 0f, vy = st.JumpSpeed, time = 0f;
            bool rising = true;
            while (time < t)
            {
                if (rising && time >= st.VarJumpTime && y > 36f)
                {
                    rising = false;
                }
                if (!rising)
                {
                    vy = Approach(vy, st.MaxFall, st.Gravity * dt);
                }
                y += vy * dt;
                time += dt;
            }
            return Mathf.Max(0f, y);
        }

        /// <summary>
        /// Where the player in the air is t seconds from now: its speed now kept across (the arena holds it),
        /// its rise kept to the end of the jump's held time, then falling as the jump does.
        /// </summary>
        private Vector2 PlayerAirAt(Player p, AirStats st, float t)
        {
            const float dt = 1f / 120f;
            Vector2 v = p.Velocity;
            float x = p.transform.position.x, y = p.transform.position.y;
            float riseLeft = v.y > 0f ? Mathf.Max(0f, st.VarJumpTime - (Time.time - playerAirFrom)) : 0f;
            float vx = Mathf.Clamp(v.x, -250f, 250f);
            for (float time = 0f; time < t; time += dt)
            {
                if (time >= riseLeft)
                {
                    v.y = Approach(v.y, st.MaxFall, st.Gravity * dt);
                }
                y += v.y * dt;
                x += vx * dt;
                if (y <= groundY)
                {
                    y = groundY;
                    break;
                }
            }
            return new Vector2(ClampToArena(x), y);
        }

        /// <summary>The meet jump before its slash: the player swinging first is parried in the air, then the slash answers.</summary>
        private bool MeetingInAir => mode == Mode.Air && plan != null && plan.Name == "JumpMeet" && !acted;

        /// <summary>
        /// A full charge held as the player jumps in: kept, not dropped for a parry or a roll, to be let go as
        /// the player comes down (a release in the air missed: Yi rises too late to meet the jump's height, and
        /// the swing reaches 51 to 116 ahead, past a player coming down on him).
        /// </summary>
        private bool KeepChargeAtJump(float dx)
        {
            if (mode != Mode.ChargeUp || chargeStage < 3 || chargeAir || Mathf.Abs(dx) > AirChargeMeetRange)
            {
                return false;
            }
            Think($"hold the charge for the landing from {Mathf.Abs(dx):F0}");
            return true;
        }

        /// <summary>At the release: the player up in the air close by keeps the charge held, up to <see cref="LandingHoldMax"/> more.</summary>
        private bool HoldsChargeForLanding(Player player, float dx)
        {
            return player != null && !player.IsOnGround && Mathf.Abs(dx) < AirChargeMeetRange && modeTime < chargeRelease + LandingHoldMax;
        }

    }
}
