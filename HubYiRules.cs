using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using B = NineSolsMemoryPractice.FakePlayer.Button;

namespace NineSolsMemoryPractice
{
    /// <summary>
    /// The player's own cooldowns, kept by Yi (audit of 105 bot fights, 2026-12-26): a roll 1 s after the last one's
    /// start (7.3 % of his came sooner), no second air parry 0.5 s after one that met nothing, the recoil of a met
    /// parry before anything but another parry, a charge kept through it included; and what a met parry gives back.
    /// </summary>
    internal partial class HubYi
    {
        // ---- the roll ----

        private static bool IsRoll(string move) => move == "Dash" || move == "DashAttack";

        /// <summary>
        /// Player.ResetJumpAndDash, called by the landing and by a met parry: the roll, the air parry and the air's own
        /// roll, palm and second jump are all back.
        /// </summary>
        private void ResetJumpAndDash()
        {
            yiRollReadyAt = 0f;
            airParryReadyAt = 0f;
            airRolled = false;
            airPalmed = false;
            if (airJumpUsed && plan != null)
            {
                // Back for the landing's own choice (LooksAtLanding), not for the jump's plan to do over
                plan.AirJumpAt = -1f;
                plan.AirJumpFollow = false;
                airJumpUsed = false;
            }
        }

        /// <summary>
        /// A roll asked for on its cooldown: from a predicted hit the guards that need none, else the parry where one
        /// may stop what comes, else up over it.
        /// </summary>
        private void WithoutRoll(float dx, bool parriable)
        {
            Think($"no roll for {yiRollReadyAt - Time.time:F2}s more, at {Mathf.Abs(dx):F0}");
            var th = guardOff ? null : ThreatNow();
            if (th != null && GuardHit(Guard.Stay, th, dx) >= 0f)
            {
                DoGuard(PickGuard(th, dx, (Guard.Parry, 0.7f), (Guard.Jump, 0.3f)), dx, th.Move.ToString());
            }
            else if (parriable || TalismanOnMe)
            {
                StartParry(dx);
            }
            else
            {
                Face(dx);
                StartAir(GuardJumpPlan());
            }
        }

        // ---- the air parry ----

        private const string AirParryAction = "AirParry";

        /// <summary>The parry's clip in the air, as recorded.</summary>
        private const float AirParryTime = 0.35f;

        private float airParryReadyAt;
        private float airParryCooldown = -1f;

        private float AirParryCooldown
        {
            get
            {
                if (airParryCooldown < 0f && Player.i != null)
                {
                    airParryCooldown = Player.i.statData.ParryAirCoolDownTime;
                    Plugin.Log.LogInfo($"[HubYi] air parry cooldown {airParryCooldown:F2}");
                }
                return airParryCooldown < 0f ? 0.5f : airParryCooldown;
            }
        }

        private bool AirParryReady => Time.time >= airParryReadyAt;

        /// <summary>
        /// The parry in the air: he falls on through it as the player does, and one that met nothing is not there
        /// again until its cooldown is over or he has landed. False when it is not ready.
        /// </summary>
        private bool AirParry()
        {
            if (!AirParryReady)
            {
                Think($"no air parry for {airParryReadyAt - Time.time:F2}s more");
                return false;
            }
            airAction = AirParryAction;
            moveHash = ParryAirHash;
            puppet.MoveScale = 0f;
            puppet.Play("ParryAir");
            parryStart = Time.time;
            parryRoll = null;
            // From its end, however it ends; a met one gives it back (ResetJumpAndDash)
            airParryReadyAt = Time.time + AirParryTime + AirParryCooldown;
            return true;
        }

        /// <summary>From AirAnimation: true while the air parry goes on.</summary>
        private bool StepAirParry()
        {
            if (airAction != AirParryAction)
            {
                return false;
            }
            if (Time.time - parryStart >= AirParryTime)
            {
                airAction = null;
                moveHash = 0;
            }
            return airAction != null;
        }

        // ---- the recoil of a met parry ----

        // PlayerParryState's deflect: after an accurate parry anything goes from CanMove, after a late one from Done. It
        // does not hold back another parry: ParriableAttackEffect.PlayerParriedCheck asks only for a press not used yet,
        // in the parry's own state and in a hurt too (bot fights: the player's parries came down to 0.15 s apart)
        private const float DeflectMoveAt = 0.25f, DeflectDoneAt = LateCounterAfter;

        /// <summary>The last parry met was a late one.</summary>
        private bool deflectLate;

        private bool InDeflect => mode == Mode.Hurt && lie == Lie.None && hurtAnim != null && hurtAnim.StartsWith("ParryDeflect");

        /// <summary>From when a met parry's recoil lets him do anything.</summary>
        private float DeflectOutAt => deflectLate ? DeflectDoneAt : DeflectMoveAt;

        /// <summary>In a met parry's recoil: only another parry goes yet.</summary>
        private bool OnlyParryYet => InDeflect && modeTime < DeflectOutAt;

        /// <summary>From the hurt's step: the charge kept through the parry goes on once the recoil lets it.</summary>
        private bool StepKeptCharge()
        {
            if (!chargeKept)
            {
                return false;
            }
            if (InDeflect && !Airborne && modeTime >= DeflectOutAt)
            {
                hurtVel = 0f;
                ResumeKeptCharge();
                return true;
            }
            return false;
        }

        // ---- Cases ----

        private static IEnumerable<Case> RuleCases()
        {
            // A roll asked for on its cooldown
            yield return new Case { Id = "K-01", Gap = 150f, NoPursue = true, Input = DashAttackTooSoon, Watch = 0.8f, Check = r => Need((r.Has("think: run in from"), "no run in"), (!r.Has("-> Move"), "rolled on the cooldown")) };
            yield return new Case { Id = "K-02", Gap = 150f, NoPursue = true, Force = Guard.RollThrough, Setup = RollJustUsed, Move = "DashAttack", Watch = 1.2f, Check = r => Need((!r.Has("-> Move"), "rolled on the cooldown"), (r.Has("think: parry") || r.Has("think: jump"), "neither parried nor jumped")) };
            yield return new Case { Id = "K-02-palm", Gap = 125f, PlayerChi = true, NoPursue = true, Force = Guard.RollThrough, Setup = RollJustUsed, Move = "FooTap", Watch = 1.2f, Check = r => Need((!r.Has("-> Move"), "rolled on the cooldown")) };
            // Out of a roll, a palm on its way that no parry stops
            yield return new Case { Id = "K-03", Gap = 60f, PlayerChi = true, NoPursue = true, Input = PalmAtRollEnd, Watch = 1.2f, Check = r => Need((r.Count("-> Move") == 1, "not one move"), (r.Has("MARK rolls 1"), "rolled out of the roll")) };
            // What a met parry gives back
            yield return new Case { Id = "K-04", Gap = 50f, NoPursue = true, Setup = RollJustUsed, Input = RecoilTimed(true, Read.None), Watch = 0.8f, Check = r => Need((r.Has("PARRY accurate"), "no parry"), (r.Has("MARK roll back"), "the roll still on its cooldown")) };
            // The air parry that meets nothing: falls on, and no second one
            yield return new Case { Id = "K-05", Gap = 250f, NoPursue = true, Input = AirParryTwice, Watch = 0.5f, Check = r => Need((r.Has("MARK second refused"), "a second air parry at once"), (r.Has("MARK falls on"), "it kept him up"), (r.Has("MARK back on the ground"), "not back after the landing")) };
            // The recoil: only another parry before 0.25 s, after a late parry before 0.5 s
            yield return new Case { Id = "K-06-accurate-palm", Gap = 50f, NoPursue = true, Input = RecoilTimed(true, Read.GroundPalm), Watch = 1f, Check = r => Need((r.Has("PARRY accurate"), "no parry"), (r.Has("MARK out in 0.25-0.35"), "not out at its time")) };
            yield return new Case { Id = "K-06-late", Gap = 50f, NoPursue = true, Input = RecoilTimed(false, Read.Swing), Watch = 1f, Check = r => Need((r.Has("PARRY late"), "no parry"), (r.Between("PARRY late", "MARK out", "-> Parry"), "no parry out of the recoil")) };
            yield return new Case { Id = "K-06-late-palm", Gap = 50f, NoPursue = true, Input = RecoilTimed(false, Read.GroundPalm), Watch = 1f, Check = r => Need((r.Has("PARRY late"), "no parry"), (r.Has("MARK out in 0.5"), "not held to the end")) };
            // A hit knocks the player away from him and turns it to him, also when he turned on the frame he swung: out of a
            // roll through, at the player's back
            yield return new Case { Id = "K-08-turn", Gap = 45f, NoPursue = true, Pick = "rollout:attack", Input = HitsKnock(true), Watch = 1f, Check = r => Need((r.Has("attack from behind"), "no attack out of the roll"), (r.PlayerHit, "not hit"), (r.Has("MARK knocked away"), "pulled towards him"), (r.Has("facing him"), "turned away from him")) };
            yield return new Case { Id = "K-08-straight", Gap = 45f, NoPursue = true, Input = HitsKnock(false), Watch = 1f, Check = r => Need((r.PlayerHit, "not hit"), (r.Has("MARK knocked away"), "pulled towards him"), (r.Has("facing him"), "turned away from him")) };
            // The same swing against a parry: it has to face him (the side was reversed with the knock back)
            yield return new Case { Id = "K-09-facing", Gap = 45f, NoPursue = true, AutoParry = true, Pick = "rollout:attack", Input = ParriesTurned(true), Watch = 0.4f, Check = r => Need((r.Has("attack from behind"), "no attack out of the roll"), (r.Has("PARRIED"), "the parry facing him did not stop it"), (!r.PlayerHit, "hit")) };
            yield return new Case { Id = "K-09-back", Gap = 45f, NoPursue = true, AutoParry = true, Pick = "rollout:attack", Input = ParriesTurned(false), Watch = 0.4f, Check = r => Need((r.Has("attack from behind"), "no attack out of the roll"), (r.PlayerHit, "parried with the back turned")) };
            // The charge kept through a parry goes on after the recoil
            yield return new Case { Id = "K-07-accurate", Gap = 60f, NoPursue = true, Input = KeptChargeTimed(true), Watch = 1f, Check = r => Need((r.Has("PARRY accurate"), "no parry"), (r.Has("charge kept after the parry"), "the charge lost"), (r.Has("MARK out in 0.25-0.35"), "not out at its time")) };
            yield return new Case { Id = "K-07-late", Gap = 60f, NoPursue = true, Input = KeptChargeTimed(false), Watch = 1f, Check = r => Need((r.Has("PARRY late"), "no parry"), (r.Has("charge kept after the parry"), "the charge lost"), (r.Has("MARK out in 0.5"), "not held to the end")) };
        }

        private static IEnumerator RollJustUsed(HubYi boss, Player player, CaseRun run)
        {
            boss.yiRollReadyAt = Time.time + 3f;
            yield break;
        }

        private static IEnumerator DashAttackTooSoon(HubYi boss, Player player, CaseRun run)
        {
            boss.yiRollReadyAt = Time.time + 1f;
            boss.DashAttack(Mathf.Abs(player.transform.position.x - boss.transform.position.x));
            yield return new WaitForSeconds(0.8f);
        }

        /// <summary>Yi rolls through; the player palms where he comes out.</summary>
        private static IEnumerator PalmAtRollEnd(HubYi boss, Player player, CaseRun run)
        {
            int rolls = 0;
            float ready = boss.yiRollReadyAt;
            boss.RollThrough(player.transform.position.x - boss.transform.position.x);
            float t0 = Time.time;
            bool pressed = false;
            while (Time.time - t0 < 0.9f)
            {
                if (boss.yiRollReadyAt > ready)
                {
                    rolls++;
                }
                ready = boss.yiRollReadyAt;
                if (!pressed && Time.time - t0 >= 0.12f)
                {
                    pressed = true;
                    FakePlayer.Stick(boss.transform.position.x > player.transform.position.x ? 1f : -1f);
                    boss.StartCoroutine(FakePlayer.Press(B.Foo));
                }
                yield return null;
            }
            FakePlayer.Stick(0f);
            Rec($"MARK rolls {rolls}");
        }

        /// <summary>The time a recoil held Yi, with what the cases check it for.</summary>
        private static void RecOut(float held)
        {
            Rec($"MARK out in {(held < DeflectMoveAt - 0.02f ? "too short" : held <= 0.35f ? "0.25-0.35" : held < DeflectDoneAt - 0.02f ? "between" : "0.5")}: {held:F2}s");
        }

        private static System.Func<HubYi, Player, CaseRun, IEnumerator> RecoilTimed(bool accurate, Read next)
        {
            return (boss, player, run) => RecoilTime(boss, player, accurate, next);
        }

        /// <summary>One swing met by Yi's parry, and the next read asked of him every frame of the recoil.</summary>
        private static IEnumerator RecoilTime(HubYi boss, Player player, bool accurate, Read next)
        {
            yield return MeetSwing(boss, player, accurate, false);
            if (boss.RollCooled)
            {
                Rec("MARK roll back");
            }
            boss.counterNext = false;
            boss.chainPlan = ChainPlan.None;
            float met = Time.time;
            while (boss.InDeflect && Time.time - met < 1.5f)
            {
                if (next != Read.None)
                {
                    // Only this read, not the one of the swing just met
                    boss.seen = Read.None;
                    boss.OnSeen(next, player.transform.position.x - boss.transform.position.x);
                }
                yield return null;
            }
            RecOut(Time.time - met);
        }

        private static System.Func<HubYi, Player, CaseRun, IEnumerator> KeptChargeTimed(bool accurate)
        {
            return (boss, player, run) => KeptChargeTime(boss, player, accurate);
        }

        private static IEnumerator KeptChargeTime(HubYi boss, Player player, bool accurate)
        {
            boss.StartCharge(false);
            float t0 = Time.time;
            while (boss.mode == Mode.ChargeUp && boss.chargeStage < 2 && Time.time - t0 < 2f)
            {
                yield return null;
            }
            yield return MeetSwing(boss, player, accurate, true);
            float met = Time.time;
            while (boss.InDeflect && Time.time - met < 1.5f)
            {
                yield return null;
            }
            RecOut(Time.time - met);
            yield return new WaitForSeconds(0.2f);
        }

        /// <summary>The player's swing, parried by Yi as it comes; back at the frame it is met.</summary>
        private static IEnumerator MeetSwing(HubYi boss, Player player, bool accurate, bool keep)
        {
            int from = swingSeq;
            boss.StartCoroutine(FakePlayer.Press(B.Attack));
            float t0 = Time.time;
            while (swingSeq == from && Time.time - t0 < 0.5f)
            {
                yield return null;
            }
            boss.chargeKept = keep;
            boss.StartParry(player.transform.position.x - boss.transform.position.x);
            boss.parryRoll = accurate;
            while (boss.mode == Mode.Parry)
            {
                yield return null;
            }
        }

        /// <summary>Yi's swing where he stands, or out of a roll through; which way the player goes, and faces.</summary>
        private static Func<HubYi, Player, CaseRun, IEnumerator> HitsKnock(bool roll)
        {
            return (boss, player, run) => HitKnock(boss, player, roll);
        }

        private static IEnumerator HitKnock(HubYi boss, Player player, bool roll)
        {
            float dx = player.transform.position.x - boss.transform.position.x;
            if (roll)
            {
                boss.RollThrough(dx);
            }
            else
            {
                boss.Combo(0f);
            }
            for (float t0 = Time.time; player.CurrentStateType != PlayerStateType.Hurt && Time.time - t0 < 1f; )
            {
                yield return null;
            }
            float side = Mathf.Sign(boss.transform.position.x - player.transform.position.x);
            Rec($"MARK knocked {(player.Velocity.x * side < 0f ? "away" : "towards him")} at {player.Velocity.x:F0}, {((int)player.Facing * side > 0f ? "facing him" : "back turned")}");
        }

        /// <summary>Yi rolls to the player's back and swings; the player turns to him or not.</summary>
        private static Func<HubYi, Player, CaseRun, IEnumerator> ParriesTurned(bool turns)
        {
            return (boss, player, run) => ParryTurned(boss, player, turns);
        }

        private static IEnumerator ParryTurned(HubYi boss, Player player, bool turns)
        {
            boss.RollThrough(player.transform.position.x - boss.transform.position.x);
            for (float t0 = Time.time; boss.mode == Mode.Move && Time.time - t0 < 0.6f; )
            {
                yield return null;
            }
            if (turns)
            {
                FakePlayer.Stick(Mathf.Sign(boss.transform.position.x - player.transform.position.x));
                yield return new WaitForSeconds(0.05f);
                FakePlayer.Stick(0f);
            }
            yield return new WaitForSeconds(0.2f);
        }

        /// <summary>The same jump twice, the second with an air parry in it, and one more asked for in the same jump.</summary>
        private static IEnumerator AirParryTwice(HubYi boss, Player player, CaseRun run)
        {
            float plain = 0f;
            foreach (bool parry in new[] { false, true })
            {
                boss.StartAir(new AirPlan { Name = "JumpUp", Steer = Steer.None, Hold = 0.6f, After = 0.3f });
                float t0 = Time.time;
                bool first = false, second = false;
                while (boss.mode == Mode.Air && Time.time - t0 < 3f)
                {
                    float t = Time.time - t0;
                    if (parry && !first && t >= 0.25f)
                    {
                        first = true;
                        boss.AirParry();
                    }
                    if (parry && !second && t >= 0.25f + AirParryTime + 0.03f)
                    {
                        second = true;
                        Rec(boss.airAction == null && !boss.AirParry() ? "MARK second refused" : "MARK second taken");
                    }
                    yield return null;
                }
                float time = Time.time - t0;
                if (!parry)
                {
                    plain = time;
                }
                else
                {
                    Rec($"MARK {(Mathf.Abs(time - plain) < 0.05f ? "falls on" : "hangs")}: {time:F2}s in the air, {plain:F2}s without the parry");
                    Rec(boss.AirParryReady ? "MARK back on the ground" : "MARK still on its cooldown");
                }
                yield return new WaitForSeconds(0.3f);
            }
        }
    }
}
