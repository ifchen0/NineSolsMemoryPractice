using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace NineSolsMemoryPractice
{
    /// <summary>
    /// The exploding arrow's blast stays on the ground for about 1.7 s, 90 around, and hits every 0.17 s. Each hit
    /// starts the hurt again, so a way out that opens later than that never comes: the player's own roll out of a
    /// hurt opens at 0.1 s (the Break event of its clips), and Yi's out of a blast does too.
    /// </summary>
    internal partial class HubYi
    {
        /// <summary>The hurt clips' Break event: HurtNotMove 0.083 s, HurtOnGroundKnockBack 0.1 s.</summary>
        private const float HurtRollAt = 0.1f;

        /// <summary>
        /// The same of HurtInAirKnockBack, 10/60 s, and a hair less: the blast's next hit comes at about the same
        /// time, so a frame lost to rounding is the way out lost.
        /// </summary>
        private const float HurtAirRollAt = 0.165f;

        /// <summary>The CanMove event of HurtNotMove, from which the palm is let go too; the in-air clip has none.</summary>
        private const float HurtPalmAt = 0.1f;

        /// <summary>The roll is waited for rather than the palm when it is ready within this.</summary>
        private const float RollSoon = 0.1f;

        /// <summary>A blast that hit within this is one Yi is still in (it hits every 0.17 s; bounced up by it, up to 0.26 s).</summary>
        private const float BlastFresh = 0.3f;

        /// <summary>The ground the roll covers at its own length.</summary>
        private const float RollLength = 102f;

        /// <summary>Past the blast's edge: half the hurtbox, and a little more.</summary>
        private const float BlastClear = 10f;

        /// <summary>A blast on the wall reaches a body this far from it: 90 around, and half the hurtbox.</summary>
        private const float WallBlastReach = 100f;

        /// <summary>
        /// An exploding arrow on its way that goes on past him to a wall close behind, where its blast reaches him; the
        /// prediction has only the arrow (test I-04@450: jumped clear of it and hit by the blast, 9 of 9).
        /// </summary>
        /// <param name="carried">How far the move asked about takes him towards that wall.</param>
        private bool WallBlast(float dx, float carried = 0f)
        {
            var th = guardOff || !shotExploding || testPick == "wallblast:none" ? null : ThreatNow();
            return th != null && th.Move == PMove.Arrow && WallWithin(dx > 0f ? -1 : 1, WallBlastReach + carried);
        }

        private struct BlastZone
        {
            internal float Left, Right, LastHit;
        }

        private readonly Dictionary<int, BlastZone> blasts = new Dictionary<int, BlastZone>();
        private float lastBlastAt = -99f;
        private float blastSeenAt;

        /// <summary>A blast's hit: where it reaches to, and when Yi first finds himself in it.</summary>
        private void NoteBlast(EffectDealer d)
        {
            float x = d.transform.position.x, half = 90f;
            var col = d.GetComponentInChildren<Collider2D>();
            if (col != null && col.enabled)
            {
                x = col.bounds.center.x;
                half = col.bounds.extents.x;
            }
            if (Time.time - lastBlastAt > BlastFresh)
            {
                blasts.Clear();
                blastSeenAt = Time.time + YiRandom.Range(ReactMin, ReactMax) + EaseReact * Ease;
            }
            lastBlastAt = Time.time;
            blasts[d.GetInstanceID()] = new BlastZone { Left = x - half, Right = x + half, LastHit = Time.time };
        }

        /// <summary>
        /// Hurt in a blast: rolled out of by the shorter way, or the other one with a wall there. False while the
        /// hurt or the roll's cooldown holds him, as they would the player. In the air too, once until he lands:
        /// each hit there lifts him again, so waiting for the ground he never got out (test D-07-free). With the
        /// roll on its cooldown the palm carries him out, taking the blast's hits on 無懼玉 without the hurt.
        /// </summary>
        private bool LeavesBlast()
        {
            if (Time.time - lastBlastAt > BlastFresh || Time.time < blastSeenAt)
            {
                return false;
            }
            float t = modeTime - hurtAnimAt;
            bool rolls = RollCooled && (Airborne ? !airRolled && t >= HurtAirRollAt : t >= (InDeflect ? DeflectOutAt : HurtRollAt));
            bool palms = !rolls && !Airborne && CanFoo && hurtAnim == "HurtNotMove" && t >= HurtPalmAt && yiRollReadyAt - Time.time > RollSoon;
            if (!rolls && !palms)
            {
                return false;
            }
            var live = blasts.Values.Where(b => Time.time - b.LastHit <= BlastFresh).ToList();
            float x = transform.position.x;
            float left = x - live.Min(b => b.Left) + BlastClear, right = live.Max(b => b.Right) - x + BlastClear;
            // Knocked out of it by its own last hit: the roll is kept
            if (left <= 0f || right <= 0f)
            {
                return false;
            }
            int dir = left < right ? -1 : 1;
            float way = Mathf.Min(left, right);
            if (WallWithin(dir, way))
            {
                dir = -dir;
                way = Mathf.Max(left, right);
            }
            if (palms)
            {
                Think($"palm {(dir < 0 ? "left" : "right")} out of the blast on 無懼玉, {way:F0} to go");
                hurtVel = 0f;
                puppet.Facing = dir;
                StartFoo(false, PickFooLevel());
                return true;
            }
            Think($"{(Airborne ? "air " : "")}roll {(dir < 0 ? "left" : "right")} out of the blast, {way:F0} to go");
            if (Airborne)
            {
                AirRollOutOfHurt(dir);
                return true;
            }
            puppet.Facing = dir;
            StartMove("Dash", Mathf.Clamp(way / RollLength, 1f, MoveScaleMax), 0.1f, true);
            return true;
        }

        // ---- lying down ----

        /// <summary>The hit is this near: a roll that is safe from only its first part is still taken.</summary>
        private const float LieLastMoment = 0.06f;

        private Threat lieThreat;
        private bool lieThreatLet;
        private float lieSeenAt;

        /// <summary>
        /// Lying down or getting up, the player's move is watched and the roll timed to it: PlayerLieDownState
        /// lets the dodge go before anything else. A roll too early ends in its recovery with the hit still to
        /// come, so it waits, frame by frame, until the prediction has it clear of every hit; with none clear,
        /// it goes just before the first one. The homing arrow is left out: it comes back after a roll.
        /// </summary>
        private bool RollsLying(float dx)
        {
            var th = guardOff ? null : ThreatNow();
            if (th == null || !RollCooled || (th.Move == PMove.Arrow && shotParriable))
            {
                return false;
            }
            if (th != lieThreat)
            {
                lieThreat = th;
                lieSeenAt = th.Start + YiRandom.Range(ReactMin, ReactMax) + EaseReact * Ease;
                lieThreatLet = EaseSkips(EaseSkipGuard, $"lets the {th.Move} come lying down");
            }
            if (lieThreatLet || Time.time < lieSeenAt)
            {
                return false;
            }
            float stay = GuardHit(Guard.Stay, th, dx);
            if (stay < 0f)
            {
                return false;
            }
            float through = GuardHit(Guard.RollThrough, th, dx), back = GuardHit(Guard.RollBack, th, dx);
            if (through >= 0f && back >= 0f && stay - Time.time > LieLastMoment)
            {
                return false;
            }
            bool goThrough = WallBlast(dx, RollLength) || through < 0f || (back >= 0f && through >= back);
            Think($"roll {(goThrough ? "through" : "back from")} the {th.Move} {(lie == Lie.Up ? "getting up" : "lying down")} at {Mathf.Abs(dx):F0}, hit in {stay - Time.time:F2}{((goThrough ? through : back) < 0f ? "" : ", not clear")}");
            lie = Lie.None;
            // Answered here: the read of it, kept while he was down, would have him roll again once up, with the
            // next arrow landing in that roll's end (test D-07)
            seen = Read.None;
            if (goThrough)
            {
                RollThrough(dx);
            }
            else
            {
                puppet.Facing = dx > 0f ? -1 : 1;
                StartMove("Dash", 1f, 0f, true);
            }
            return true;
        }
    }
}
