using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using B = NineSolsMemoryPractice.FakePlayer.Button;

namespace NineSolsMemoryPractice
{
    /// <summary>
    /// Yi came down beside the player and stood there: one landing in four was hit within 0.45 s, mostly by a charge
    /// the player had held up for it (bot fights 2026-12-26: 47 of 181). Coming down within the player's reach he now
    /// changes where he lands (an air jump or an air roll, when he has one left), or parries or rolls as he lands,
    /// picked at random; sometimes, and more often at ease, he lands as before.
    /// </summary>
    internal partial class HubYi
    {
        /// <summary>The change of the landing point is decided this long before the landing.</summary>
        private const float LandLookMin = 0.14f, LandLookMax = 0.26f;

        /// <summary>
        /// How often the landing point is changed, the rest left for the landing itself; always for a charge, let go before
        /// he is down (bot fights 2026-12-26: hit falling 16 of 186 unanswered, 1 of 64 answered).
        /// </summary>
        private const float LandAirRate = 0.4f;

        /// <summary>With nothing on its way yet, only a player close by, how often he does anything about it.</summary>
        private const float LandNearRate = 0.5f;

        /// <summary>The player's swing reaches this far (its box, its step and Yi's body).</summary>
        private const float LandNear = 90f;

        /// <summary>A charge full this soon after the landing counts as waiting for it.</summary>
        private const float LandChargeSlack = 0.2f;

        /// <summary>The air roll with the glide after it carries him about this far.</summary>
        private const float AirRollReach = 120f;

        /// <summary>Over a held charge, how often the air jump is kept for the fall, so that the landing is not timed.</summary>
        private const float OverSaveRate = 0.5f;

        /// <summary>So close to a full charge no slash on the way up: it was parried, and the charge hit the stagger.</summary>
        private const float OverSlashFrom = 60f;

        private enum LandRisk { None, Near, Swing, Charge }

        private float landLook;
        private bool landLooked;

        /// <summary>From BeginAir, and for the air jump of an answer: one look a fall.</summary>
        private void ResetLanding()
        {
            landLooked = false;
            landLook = YiRandom.Range(LandLookMin, LandLookMax);
        }

        /// <summary>The jump over a player with the charge held; the air jump on the way up, or kept for the fall.</summary>
        private static AirPlan OverChargePlan(bool? save = null)
        {
            bool late = save ?? YiRandom.Value < OverSaveRate;
            return new AirPlan { Name = "JumpOver", Steer = Steer.Over, AirJumpAt = late ? -1f : 0.35f, FaceBack = true, After = 0.15f };
        }

        /// <summary>From the slash added to a jump over: only on the way down when it starts next to a full charge.</summary>
        private void NoSlashUpAtCharge(AirPlan p)
        {
            var player = Player.i;
            if (p.Name != "JumpOver" || player == null || !ChargeShows(player) || Mathf.Abs(player.transform.position.x - transform.position.x) >= OverSlashFrom)
            {
                return;
            }
            p.ActFrom = p.AirJumpAt >= 0f ? 0.76f : 0.5f;
            Think("no slash on the way up, a full charge below");
        }

        /// <summary>The answers are on: in play and in their own tests.</summary>
        private static bool LandForced => testPick != null && testPick.StartsWith("land:");

        private bool LandingFree => !InPattern && !chargeKept && testPick != "land:none" && (LandForced || (testPick == null && !testGuard.HasValue))
            && plan != null && !plan.Name.StartsWith("Blitz");

        /// <summary>Seconds until he is down, falling as he is now.</summary>
        private float FallTime()
        {
            var st = Air;
            float y = transform.position.y - groundY, v = vel.y, t = 0f;
            const float dt = 1f / 60f;
            while (y > 0f && t < 1f)
            {
                v = Approach(v, st.MaxFall, st.Gravity * dt);
                y += v * dt;
                t += dt;
            }
            return t;
        }

        /// <summary>
        /// What waits for him where he lands. A charge counts while it is held up, and once let go without a reaction
        /// time: it was seen long before. A swing counts once he has had the time to see it.
        /// </summary>
        private LandRisk RiskAt(Player p, float landX, float fall, out Threat th)
        {
            th = guardOff ? null : ThreatNow();
            float dist = Mathf.Abs(p.transform.position.x - landX);
            bool slash = th != null && (th.Move == PMove.Charged || th.Move == PMove.AirCharged);
            if (slash || (ChargeShows(p) && ChargeFullIn(p) < fall + LandChargeSlack))
            {
                return dist < ChargeSafe ? LandRisk.Charge : LandRisk.None;
            }
            if (th != null && Time.time - th.Start < ReactMin)
            {
                th = null;
            }
            if (th != null)
            {
                float now = Time.time, x = transform.position.x, y = transform.position.y;
                float hit = FirstHit(th, t =>
                {
                    float k = fall <= 0f ? 1f : Mathf.Clamp01((t - now) / fall);
                    return new Vector2(Mathf.Lerp(x, landX, k), Mathf.Lerp(y, groundY, k));
                }, -1f, -1f, -1f, -1f, true, GuardMargin);
                if (hit >= 0f)
                {
                    return LandRisk.Swing;
                }
            }
            return dist < LandNear && !IsOpen(p.CurrentStateType) && !PlayerDown(p) ? LandRisk.Near : LandRisk.None;
        }

        /// <summary>Whether he does something about it this time.</summary>
        private bool MindsLanding(LandRisk risk)
        {
            return risk != LandRisk.None && (LandForced || YiRandom.Value < Mathf.Lerp(1f, LeaveEase, Ease) * (risk == LandRisk.Near ? LandNearRate : 1f));
        }

        /// <summary>From the fall, once each: another landing point, by the air jump or the air roll he has left.</summary>
        private void LooksAtLanding()
        {
            var p = Player.i;
            if (landLooked || p == null || vel.y >= 0f || jumpPhase == JumpPhase.Jumping || airAction != null || airJumpDelay >= 0f || !LandingFree)
            {
                return;
            }
            float fall = FallTime();
            if (fall > landLook)
            {
                return;
            }
            landLooked = true;
            float x = transform.position.x;
            float landX = ClampToArena(x + vel.x * fall);
            var risk = RiskAt(p, landX, fall, out var th);
            if (!MindsLanding(risk) || (!LandForced && risk != LandRisk.Charge && YiRandom.Value >= LandAirRate))
            {
                return;
            }
            float dx = p.transform.position.x - x;
            float dist = Mathf.Abs(dx);
            int toward = dx > 0f ? 1 : -1;
            // Away from a charge only where that gets him out of its reach
            bool away = !WallWithin(-toward, 80f) && !WallBlast(dx, AirRollReach) && !RetreatedRecently && (risk != LandRisk.Charge || dist + AirRollReach >= ChargeSafe);
            bool past = dist <= BehindRollMax;
            float now = Time.time;
            bool RollSafe(int dir) => th == null || FirstHit(th, t => new Vector2(ClampToArena(x + dir * AirRollReach * Mathf.Clamp01((t - now) / RollInvTo)), groundY), now + RollInvFrom, now + RollInvTo, -1f, -1f, true, GuardMargin) < 0f;
            var ways = new List<string>();
            if (!airRolled && RollCooled)
            {
                if (away && RollSafe(-toward))
                {
                    ways.Add("air roll away");
                }
                if (past && RollSafe(toward))
                {
                    ways.Add("air roll past");
                }
            }
            // Up again in time: the jump comes after its delay, and he is still falling until then
            if (!airJumpUsed && fall > Air.AirJumpDelay + 0.05f && AirJumpSafe(th, now))
            {
                ways.Add("air jump");
            }
            if (LandForced)
            {
                ways.RemoveAll(w => !w.StartsWith(testPick.Substring(5)));
            }
            if (ways.Count == 0)
            {
                return;
            }
            string way = ways[YiRandom.Range(0, ways.Count)];
            Think($"{way} before the landing, {risk} at {dist:F0}, down in {fall:F2}s");
            acted = true;
            switch (way)
            {
                case "air jump":
                    steerSide = toward;
                    plan.Steer = dist < 140f || !away ? Steer.Over : Steer.Away;
                    plan.AirJumpAt = airTime;
                    plan.FaceBack = true;
                    // The second fall is looked at again: the charge was held on for it (bot fights 2026-12-26)
                    ResetLanding();
                    break;
                default:
                    if (way == "air roll away")
                    {
                        lastRetreatAt = Time.time;
                    }
                    plan.Steer = Steer.None;
                    plan.FaceBack = true;
                    puppet.Facing = way == "air roll away" ? -toward : toward;
                    StartSegment("AirDash");
                    break;
            }
        }

        /// <summary>Up again before the slash on its way comes through where he falls.</summary>
        private bool AirJumpSafe(Threat th, float now)
        {
            var st = Air;
            float x = transform.position.x, y = transform.position.y;
            float low = Mathf.Max(groundY, y + vel.y * st.AirJumpDelay);
            return th == null || FirstHit(th, t =>
            {
                float s = t - now;
                float up = s < st.AirJumpDelay ? Mathf.Lerp(y, low, s / st.AirJumpDelay) : low + st.AirJumpSpeed * (s - st.AirJumpDelay);
                return new Vector2(x + vel.x * s, up);
            }, -1f, -1f, -1f, -1f, true, GuardMargin) < 0f;
        }

        /// <summary>
        /// On the landing frame, the roll just back (Player.ResetJumpAndDash): a parry or a roll. With only a player
        /// close by (nothing on its way), nearOnly; a palm possible is LeavesFree's.
        /// </summary>
        private bool GuardsLanding(bool nearOnly)
        {
            var p = Player.i;
            if (p == null || !LandingFree)
            {
                return false;
            }
            float dx = p.transform.position.x - transform.position.x;
            float dist = Mathf.Abs(dx);
            var risk = RiskAt(p, transform.position.x, 0f, out var th);
            if ((risk == LandRisk.Near) != nearOnly || (nearOnly && PalmPossible(dist)) || !MindsLanding(risk))
            {
                return false;
            }
            bool charge = risk == LandRisk.Charge;
            bool Safe(Guard g) => th == null || GuardHit(g, th, dx) < 0f;
            bool room = !WallWithin(dx > 0f ? -1 : 1, 80f);
            float now = Time.time;
            var ways = new List<string>();
            // The big sword goes through a parry; the swings after the one on its way are the chain's, as in StepWakeParry
            if (!charge && (th == null || FirstHit(th, t => new Vector2(transform.position.x, groundY), -1f, -1f, now, now + ParryBlockTime, false, GuardMargin) < 0f))
            {
                ways.Add("parry");
                ways.Add("parry");
            }
            if (RollCooled && (!charge || dist < ChargedUnderMax || !room) && Safe(Guard.RollThrough))
            {
                ways.Add("through");
            }
            if (RollCooled && room && (charge ? dist >= ChargedUnderMax : !RetreatedRecently) && Safe(Guard.RollBack))
            {
                ways.Add("back");
            }
            // Still held: over it is open too. Let go already, he would not be up in time
            if (charge && th == null && dist < ChargedUnderMax)
            {
                ways.Add("over");
            }
            if (LandForced)
            {
                ways.RemoveAll(w => w != testPick.Substring(5));
            }
            if (ways.Count == 0)
            {
                return false;
            }
            string way = ways[YiRandom.Range(0, ways.Count)];
            Think($"{way} as he lands, {risk} at {dist:F0}");
            queue.Clear();
            switch (way)
            {
                case "parry":
                    // A roll may follow it as it runs out, not one more parry
                    WakeParry(dx, true);
                    break;
                case "through":
                    RollThrough(dx);
                    break;
                case "back":
                    BackOff(dx, "the landing", false);
                    break;
                default:
                    Face(dx);
                    StartAir(OverChargePlan());
                    break;
            }
            return true;
        }

        // ---- Cases ----

        private static IEnumerable<Case> LandingCases()
        {
            // A swing let go so that it comes just as he is down; and the same with nothing done about it
            foreach (string way in new[] { "parry", "through", "back", "air roll", "air jump" })
            {
                string say = way.StartsWith("air") ? "before the landing" : "as he lands, ";
                yield return new Case { Id = "D-25-" + way.Replace(" ", ""), Gap = 55f, NoPursue = true, Pick = "land:" + way, Input = HitsLanding("Attack1", 0.03f), Watch = 1.8f, Check = r => Need((r.Has("MARK let go"), "no swing"), (r.Has(say), "nothing done about the landing"), (r.YiClean, "Yi hurt")) };
            }
            yield return new Case { Id = "D-25-none", Gap = 55f, NoPursue = true, Pick = "land:none", Input = HitsLanding("Attack1", 0.03f), Watch = 1.8f, Check = r => Need((r.Has("MARK let go"), "no swing"), (!r.YiClean, "the swing did not land")) };
            // The full charge held up for the landing
            foreach (string way in new[] { "through", "air roll", "air jump" })
            {
                string say = way.StartsWith("air") ? "before the landing, Charge" : "as he lands, Charge";
                yield return new Case { Id = "D-26-" + way.Replace(" ", ""), Gap = 70f, NoPursue = true, Pick = "land:" + way, Setup = ChargeHeldOn, Input = HitsLanding(null, 0.08f), Watch = 1.8f, Check = r => Need((r.Has("MARK let go"), "no slash"), (r.Has(say), "nothing done about the landing"), (r.YiClean, "Yi hurt")) };
            }
            yield return new Case { Id = "D-26-back", Gap = 140f, NoPursue = true, Pick = "land:back", Setup = ChargeHeldOn, Input = HitsLanding(null, 0.08f), Watch = 1.8f, Check = r => Need((r.Has("MARK let go"), "no slash"), (r.Has("as he lands, Charge"), "nothing done about the landing"), (r.YiClean, "Yi hurt")) };
            yield return new Case { Id = "D-26-none", Gap = 70f, NoPursue = true, Pick = "land:none", Setup = ChargeHeldOn, Input = HitsLanding(null, 0.08f), Watch = 1.8f, Check = r => Need((r.Has("MARK let go"), "no slash"), (!r.YiClean, "the slash did not land")) };
            // Over the full charge, the slash let go while he is still falling: the air roll with the air jump gone, the
            // air jump kept for it, whichever there is, and nothing done (the control)
            foreach (var (id, way, save) in new[] { ("airroll", "land:air roll", false), ("airjump", "land:air jump", true), ("any", "land:air", true), ("none", "land:none", false) })
            {
                bool none = id == "none";
                yield return new Case { Id = "D-28-" + id, Gap = 220f, NoPursue = true, Pick = way, Setup = ChargeHeldOn, Input = OverCharge(save, 0.2f), Watch = 2f, Check = r => Need((r.Has("MARK let go"), "no slash"), (none || r.Has("before the landing, Charge"), "nothing done about the landing"), (r.YiClean != none, none ? "the slash did not land" : "Yi hurt")) };
            }
            // The charge held on through the air jump, for the second fall
            yield return new Case { Id = "D-28-again", Gap = 220f, NoPursue = true, Pick = "land:air", Setup = ChargeHeldOn, Input = OverChargeTwice, Watch = 2.4f, Check = r => Need((r.Has("MARK let go"), "no slash"), (r.Has("before the landing, Charge"), "nothing done about the landing"), (r.YiClean, "Yi hurt")) };
            // Next to the full charge the slash of the jump waits for the way down
            yield return new Case { Id = "D-29", Gap = 50f, NoPursue = true, Pick = "land:none", Setup = ChargeHeldOn, Input = OverSlashes, Watch = 1.2f, Check = r => Need((r.Has("no slash on the way up"), "not held back"), (!r.Has("MARK slash going up"), "slashed on the way up"), (!r.Has("PARRIED"), "parried")) };
        }

        /// <summary>Yi jumps over the held charge; it is let go this long before he is down.</summary>
        private static Func<HubYi, Player, CaseRun, IEnumerator> OverCharge(bool save, float before)
        {
            return (boss, player, run) => HitsLandingRun(boss, player, null, before, () =>
            {
                string was = forceFollow;
                forceFollow = "none";
                boss.Face(player.transform.position.x - boss.transform.position.x);
                boss.StartAir(OverChargePlan(save));
                forceFollow = was;
            });
        }

        /// <summary>Over the held charge, the first answer the air jump; the slash is let go in the fall after it.</summary>
        private static IEnumerator OverChargeTwice(HubYi boss, Player player, CaseRun run)
        {
            forceFollow = "none";
            boss.Face(player.transform.position.x - boss.transform.position.x);
            boss.StartAir(OverChargePlan(true));
            forceFollow = null;
            // No roll for the first answer
            boss.airRolled = true;
            for (float t0 = Time.time; Time.time - t0 < 2f && !boss.airJumpUsed;)
            {
                yield return null;
            }
            boss.airRolled = false;
            for (float t0 = Time.time; Time.time - t0 < 2f && (boss.vel.y >= 0f || boss.airJumpDelay >= 0f || boss.FallTime() > 0.2f);)
            {
                yield return null;
            }
            Rec("MARK let go");
            FakePlayer.Set(B.Attack, false);
        }

        /// <summary>The jump over with the slash added; marks a slash begun before the top.</summary>
        private static IEnumerator OverSlashes(HubYi boss, Player player, CaseRun run)
        {
            forceFollow = "attack";
            boss.Face(player.transform.position.x - boss.transform.position.x);
            boss.StartAir(OverChargePlan(false));
            forceFollow = null;
            while (boss.mode == Mode.Air && boss.vel.y > 0f)
            {
                if (boss.airHits > 0)
                {
                    Rec("MARK slash going up");
                    yield break;
                }
                yield return null;
            }
        }

        /// <summary>Yi jumps straight up; the move is started this long before he is down (null: the held charge is let go).</summary>
        private static Func<HubYi, Player, CaseRun, IEnumerator> HitsLanding(string move, float before)
        {
            return (boss, player, run) => HitsLandingRun(boss, player, move, before);
        }

        private static IEnumerator HitsLandingRun(HubYi boss, Player player, string move, float before, Action jump = null)
        {
            (jump ?? boss.YiJumpsUp)();
            float t0 = Time.time, due = -1f;
            // Timed on the landing he was heading for, whatever he does about it
            while (Time.time - t0 < 2f && (due < 0f || Time.time < due))
            {
                if (due < 0f && boss.mode == Mode.Air && boss.vel.y < 0f && boss.jumpPhase != JumpPhase.Jumping && boss.FallTime() < 0.3f)
                {
                    due = Time.time + boss.FallTime() - before;
                }
                yield return null;
            }
            Rec("MARK let go");
            if (move == null)
            {
                FakePlayer.Set(B.Attack, false);
                yield break;
            }
            yield return PlayerMoveMeter.Perform(move);
        }
    }
}
