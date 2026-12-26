using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace NineSolsMemoryPractice
{
    /// <summary>
    /// The parry Yi goes into out of a hurt blocks for ParryBlockTime and leaves him open after it: a swing held back
    /// a moment landed just past it (bot fights 2026-12-26: 13 of 59 such parries hit, 0.36-0.49 s in). As it runs
    /// out with the player still at him, he parries again or rolls, at random, or (at ease) stays as he was. The
    /// player's own parry can be pressed again out of itself too (Player.ParryCheck).
    /// </summary>
    internal partial class HubYi
    {
        /// <summary>The follow-up comes somewhere in here, before the block is over.</summary>
        private const float WakeFollowMin = 0.25f, WakeFollowMax = 0.34f;

        /// <summary>The share of parries, the rest rolled; less with the palm possible, which no parry stops.</summary>
        private const float WakeParryRate = 0.55f, WakeParryPalmRate = 0.3f;

        /// <summary>Further than this only a hit on its way is answered.</summary>
        private const float WakeNear = 110f;

        /// <summary>The parry (its parryStart) the follow-up belongs to, and when it comes.</summary>
        private float wakeStart = -1f, wakeAt;

        /// <summary>Parried again already: a roll is all that may follow, so he never stands in one long guard.</summary>
        private bool wakeAgain;

        private void WakeParry(float dx, bool again)
        {
            StartParry(dx);
            // The counter stance for 奉還玉 may have taken the parry's place
            wakeStart = mode == Mode.Parry ? parryStart : -1f;
            wakeAt = YiRandom.Range(WakeFollowMin, WakeFollowMax);
            wakeAgain = again;
        }

        /// <summary>From the parry's step: true when the follow-up was started.</summary>
        private bool StepWakeParry(Player player, float dx)
        {
            if (wakeStart != parryStart || modeTime < wakeAt)
            {
                return false;
            }
            wakeStart = -1f;
            bool forced = testPick != null && testPick.StartsWith("wake:");
            // A charge kept through the parry has its own way on
            if (chargeKept || player == null || testPick == "wake:none" || (!forced && (testGuard.HasValue || testPick != null)))
            {
                return false;
            }
            float dist = Mathf.Abs(dx);
            var ps = player.CurrentStateType;
            // Only a move he has had the time to see: the rest is a guess
            var th = guardOff ? null : ThreatNow();
            if (th != null && Time.time - th.Start < ReactMin)
            {
                th = null;
            }
            bool coming = th != null && GuardHit(Guard.Stay, th, dx) >= 0f;
            // Nothing to fear from a player hurt or drinking
            bool near = dist < WakeNear && ps != PlayerStateType.Hurt && ps != PlayerStateType.LieDown && ps != PlayerStateType.DrinkPotion;
            if ((!coming && !near) || (!forced && YiRandom.Value >= Mathf.Lerp(1f, LeaveEase, Ease)))
            {
                return false;
            }
            bool Safe(Guard g) => !coming || GuardHit(g, th, dx) < 0f;
            // The hit on its way is what the parry is for: the swings that may follow it are the chain's (PlansChain).
            // Counted in, they ruled the parry out nearly every time, and the roll was all he did
            float now = Time.time;
            bool parry = !wakeAgain && (!coming || FirstHit(th, t => new Vector2(transform.position.x, groundY), -1f, -1f, now, now + ParryBlockTime, false, GuardMargin) < 0f);
            bool through = RollCooled && Safe(Guard.RollThrough);
            bool back = RollCooled && !RetreatedRecently && !WallWithin(dx > 0f ? -1 : 1, 80f) && Safe(Guard.RollBack);
            bool rolls = through || back;
            if (!parry && !rolls)
            {
                return false;
            }
            float share = PalmPossible(dist) ? WakeParryPalmRate : WakeParryRate;
            if (parry && (!rolls || (forced ? testPick == "wake:parry" : YiRandom.Value < share)))
            {
                Think($"parry again, the player still at {dist:F0}");
                WakeParry(dx, true);
            }
            else if (through && (!back || YiRandom.Value < 0.5f))
            {
                Think($"roll through out of the parry at {dist:F0}");
                RollThrough(dx);
            }
            else
            {
                BackOff(dx, "the parry's end", false);
            }
            return true;
        }

        // ---- Cases ----

        private static IEnumerable<Case> WakeParryCases()
        {
            // The swing pressed this long into the parry hits 0.1 s later: near the block's end, and past it
            foreach (float at in new[] { 0.27f, 0.34f })
            {
                string tail = at < 0.3f ? "" : "-late";
                yield return new Case { Id = "D-24-parry" + tail, Gap = 50f, Pick = "wake:parry", Input = DelayedSwing(at), Watch = 1.2f, Check = r => Need((r.Has("MARK swing"), "no delayed swing"), (r.Has("parry again, the player still at"), "no second parry"), (r.YiHurt == 1, $"hit {r.YiHurt} times")) };
                yield return new Case { Id = "D-24-roll" + tail, Gap = 50f, Pick = "wake:roll", Input = DelayedSwing(at), Watch = 1.2f, Check = r => Need((r.Has("MARK swing"), "no delayed swing"), (r.Has("out of the parry") || r.Has("the parry's end"), "no roll"), (r.YiHurt == 1, $"hit {r.YiHurt} times")) };
                // The hole itself, with the follow-up left out: the swing lands
                yield return new Case { Id = "D-24-none" + tail, Gap = 50f, Pick = "wake:none", Input = DelayedSwing(at), Watch = 1.2f, Check = r => Need((r.Has("MARK swing"), "no delayed swing"), (r.YiHurt >= 2, "the delayed swing did not land")) };
            }
        }

        private static System.Func<HubYi, Player, CaseRun, IEnumerator> DelayedSwing(float at)
        {
            return (boss, player, run) => DelayedSwingRun(boss, player, at);
        }

        /// <summary>A swing lands, Yi parries out of the hurt, and the next swing is held back.</summary>
        private static IEnumerator DelayedSwingRun(HubYi boss, Player player, float at)
        {
            boss.StartCoroutine(PlayerMoveMeter.Perform("Attack1"));
            float t0 = Time.time;
            while (boss.mode != Mode.Hurt && Time.time - t0 < 0.8f)
            {
                yield return null;
            }
            while (boss.mode == Mode.Hurt && boss.modeTime < HurtCancelAt + 0.02f)
            {
                yield return null;
            }
            boss.WakeParry(player.transform.position.x - boss.transform.position.x, false);
            float from = Time.time;
            // Followed as he is knocked back
            float side = Mathf.Sign(player.transform.position.x - boss.transform.position.x);
            player.transform.position = new Vector3(boss.transform.position.x + side * 45f, player.transform.position.y, player.transform.position.z);
            player.Facing = side > 0f ? Facings.Left : Facings.Right;
            while (Time.time - from < at)
            {
                yield return null;
            }
            Rec("MARK swing");
            yield return PlayerMoveMeter.Perform("Attack1");
        }
    }
}
