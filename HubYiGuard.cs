using System;
using System.Linq;
using UnityEngine;

namespace NineSolsMemoryPractice
{
    /// <summary>
    /// The boss's defence against a predicted move (HubYiPredict): each defence is a path of its body from
    /// now, checked against the move's hit boxes. Out of the move's reach the boss does not defend at all; in
    /// reach it takes the answer table's choice when that one is safe, else a safe one, else the one that is
    /// hit last.
    /// </summary>
    internal partial class HubYi
    {
        private enum Guard { Stay, Parry, RollThrough, RollBack, Jump, Palm }

        // At or above this share of health the boss trades: a hit no guard avoids is taken in the palm (which
        // is not knocked out of, as with 無懼玉) to stick the talisman back
        private const float TradeHp = 0.5f;

        // The ground palm's reach for a trade (the dash stops 23 short of the player, about 145 in)
        private const float TradePalmReach = 120f;

        private bool Trades => hp >= MaxHp * TradeHp;

        /// <summary>
        /// Whether the player can start a palm now, as Player.FooAttackCheck: chi for it, no talisman already
        /// deposited, and the air palm not used yet in this jump.
        /// </summary>
        private static bool PlayerCanPalm(Player p)
        {
            if (p == null || SingletonBehaviour<FooManager>.Instance == null || SingletonBehaviour<FooManager>.Instance.IsAnyDeposit)
            {
                return false;
            }
            if (p.IsAirBorne && p.airFooAttackCount != 0)
            {
                return false;
            }
            var a = p.mainAbilities;
            float need = a.FooExplodeAutoStyle.IsActivated && !a.FooExplodeAutoStyleUpgrade.IsActivated ? 2f : 1f;
            return p.chiContainer.Value >= need;
        }

        // Play 12:20: five of six talisman sticks came the moment Yi was free after his swing was parried (the
        // 0.7 s bounce off an accurate parry, or the next swing of a combo after a parry). The palm hits from
        // 0.01 s and Yi's reaction is 0.15-0.35 s, so it is dodged ahead of time, not once seen.

        /// <summary>The palm's dash reaches about 145; a little more for the player's step before it.</summary>
        private const float PalmFearRange = 160f;

        /// <summary>Closer than this the roll goes through the player (ends behind it); further it goes back.</summary>
        private const float PalmRollThroughMax = 90f;

        /// <summary>
        /// How long after an accurate parry of a swing the next one counts as walking into the palm: the 0.7 s
        /// bounce and a little after it.
        /// </summary>
        private const float ParriedSwingFor = 1f;

        private float lastParriedAt = -99f;

        /// <summary>The last swing the player blocked without the accurate parry's bounce.</summary>
        private float lastBlockedAt = -99f;

        /// <summary>The third swing ends about 0.43 s after it is blocked.</summary>
        private const float ComboBlockedFor = 0.6f;

        /// <summary>Up close, how often the roll after a blocked combo goes back instead of through, so it is not one answer.</summary>
        private const float BlockedRollBackRate = 0.4f;

        /// <summary>The hurt now is the bounce off the player's accurate parry.</summary>
        private bool parriedRecoil;

        /// <summary>The player can palm now, from where it can reach Yi.</summary>
        private bool PalmPossible(float dist)
        {
            var p = Player.i;
            return dist < PalmFearRange && p != null && PlayerCanPalm(p) && !TalismanOnMe;
        }

        /// <summary>
        /// A roll away from the palm the player may throw now (it has the chi and is in reach): through the player
        /// up close, else back. More often at full strength; a roll on its cooldown is not there.
        /// </summary>
        private bool DodgesPalm(float dx, string why, bool mixed = false)
        {
            float dist = Mathf.Abs(dx);
            if (Airborne || !PalmPossible(dist) || !RollCooled || (testPick != "palmdodge" && YiRandom.Value >= Mathf.Lerp(0.85f, 0.5f, Ease)))
            {
                return false;
            }
            queue.Clear();
            if (InPattern)
            {
                EndPattern("the palm feared");
            }
            int back = dx > 0f ? -1 : 1;
            if (WallWithin(back, 80f) || (dist < PalmRollThroughMax && !(mixed && YiRandom.Value < BlockedRollBackRate)))
            {
                Think($"roll through the palm feared {why} at {dist:F0}");
                RollThrough(dx);
            }
            else
            {
                Think($"roll back from the palm feared {why} at {dist:F0}");
                lastRetreatAt = Time.time;
                puppet.Facing = back;
                StartMove("Dash", 1f, 0.15f, true);
            }
            return true;
        }

        /// <summary>How often a jump in that may turn into the palm is parried all the same.</summary>
        private const float JumpPalmParryRate = 0.2f;

        /// <summary>Of the rolls from it, the share that goes back instead of under.</summary>
        private const float JumpPalmBackRate = 0.3f;

        /// <summary>
        /// A jump in not met in the air, from a player who can palm: mostly rolled from. Parried, it met nothing 8
        /// times of 8 (play 2026-12-25), twice with the air palm stuck in the parry.
        /// </summary>
        private bool AvoidsJumpPalm(float dx)
        {
            if (testGuard.HasValue || !RollCooled || !PlayerCanPalm(Player.i) || TalismanOnMe || (testPick != "jumppalm" && YiRandom.Value < JumpPalmParryRate))
            {
                return false;
            }
            int back = dx > 0f ? -1 : 1;
            if (YiRandom.Value < JumpPalmBackRate && !RetreatedRecently && !WallWithin(back, 80f))
            {
                Think($"roll back from the jump in, a palm possible, at {Mathf.Abs(dx):F0}");
                lastRetreatAt = Time.time;
                puppet.Facing = back;
                StartMove("Dash", 1f, 0.15f, true);
            }
            else
            {
                Think($"roll under the jump in, a palm possible, at {Mathf.Abs(dx):F0}");
                RollThrough(dx);
            }
            return true;
        }

        /// <summary>A palm the player is likely to throw: one is possible and the chi is full (about to be spent).</summary>
        private static bool PlayerPalmLikely(Player p)
        {
            return PlayerCanPalm(p) && p.chiContainer.Value >= p.chiContainer.MaxValueInt;
        }

        // Tests: the boss answers only (starts nothing), and the guards from the prediction can be off (the
        // answer table's distance rules alone, as before)
        private static bool defendOnly;
        private static bool guardOff;

        // The recorded roll (YiMoveData "Dash"): its DashRoll part, and with it the invincibility, from its start
        // to 0.284 s, and 0.05 s after (PlayerRollState)
        private const float RollInvFrom = 0f, RollInvTo = 0.334f;

        // The body taken this much wider each side when a guard is checked (a roll that ends just behind a
        // swing's back edge was taken as safe and hit)
        private const float GuardMargin = 8f;

        /// <summary>
        /// The prediction behind a read: the latest move, when it started at most this long ago and some of its
        /// hits are still to come.
        /// </summary>
        private Threat ThreatNow(float maxAge = 0.6f)
        {
            var th = threat;
            if (th == null || Time.time - th.Start > maxAge || th.LastHitAt < Time.time)
            {
                return null;
            }
            return th;
        }

        /// <summary>When a defence started now is first hit by the move (-1: never).</summary>
        private float GuardHit(Guard g, Threat th, float dx)
        {
            float now = Time.time, x = transform.position.x, y = groundY;
            int toward = dx > 0f ? 1 : -1;
            switch (g)
            {
                case Guard.Stay:
                    return FirstHit(th, t => new Vector2(x, y), -1f, -1f, -1f, -1f, true, GuardMargin);
                case Guard.Parry:
                    return FirstHit(th, t => new Vector2(x, y), -1f, -1f, now, now + ParryBlockTime, true, GuardMargin);
                case Guard.RollThrough:
                case Guard.RollBack:
                    {
                        var c = GetCurve("Dash");
                        if (c == null)
                        {
                            return 0f;
                        }
                        // As RollThrough and BackOff scale it
                        float scale = g == Guard.RollThrough ? Mathf.Clamp((Mathf.Abs(dx) + 45f) / 81f, MoveScaleMin, MoveScaleMax) : 1f;
                        int dir = g == Guard.RollThrough ? toward : -toward;
                        return FirstHit(th, t => new Vector2(ClampToArena(x + dir * scale * CurveX(c, t - now)), y), now + RollInvFrom, now + RollInvTo, -1f, -1f, true, GuardMargin);
                    }
                case Guard.Jump:
                    {
                        var st = Air;
                        if (st == null)
                        {
                            return 0f;
                        }
                        return FirstHit(th, t => new Vector2(x, y + JumpHeightAt(st, t - now)), -1f, -1f, -1f, -1f, true, GuardMargin);
                    }
            }
            return 0f;
        }

        private static float CurveX(Curve c, float t)
        {
            if (t <= 0f)
            {
                return 0f;
            }
            for (int i = 1; i < c.T.Length; i++)
            {
                if (c.T[i] >= t)
                {
                    float k = (t - c.T[i - 1]) / Mathf.Max(0.0001f, c.T[i] - c.T[i - 1]);
                    return Mathf.Lerp(c.X[i - 1], c.X[i], k);
                }
            }
            return c.X[c.X.Length - 1];
        }

        /// <summary>
        /// The defence against the predicted move: the table's choice (picked by weight) when safe, else the
        /// safe one with most weight, else the one hit last. Stay is never a choice here: Out of reach is checked
        /// first by the caller.
        /// </summary>
        private Guard PickGuard(Threat th, float dx, params (Guard g, float w)[] table)
        {
            if (!RollCooled)
            {
                table = Array.FindAll(table, e => e.g != Guard.RollThrough && e.g != Guard.RollBack);
                if (table.Length == 0)
                {
                    table = new[] { (Guard.Jump, 1f) };
                }
            }
            // Off the wall the exploding arrow bursts on: not back to it, nor up beside it while there is a roll
            if (Array.Exists(table, e => e.g == Guard.RollThrough))
            {
                bool beside = WallBlast(dx), near = beside || WallBlast(dx, RollLength);
                table = Array.FindAll(table, e => !(near && e.g == Guard.RollBack) && !(beside && e.g == Guard.Jump));
            }
            float total = 0f;
            foreach (var e in table)
            {
                total += e.w;
            }
            float r = YiRandom.Value * total;
            Guard want = table[0].g;
            foreach (var e in table)
            {
                if (r < e.w)
                {
                    want = e.g;
                    break;
                }
                r -= e.w;
            }
            var hits = new float[table.Length];
            for (int i = 0; i < table.Length; i++)
            {
                hits[i] = GuardHit(table[i].g, th, dx);
            }
            string report = string.Join(" ", Array.ConvertAll(table, e => e.g.ToString()).Zip(hits, (n, h) => $"{n}:{(h < 0f ? "safe" : $"hit+{h - Time.time:F2}")}"));
            // Test cases: the forced guard is the one wanted, when the table has it
            if (testGuard.HasValue && Array.Exists(table, e => e.g == testGuard.Value))
            {
                want = testGuard.Value;
            }
            int wantIdx = Array.FindIndex(table, e => e.g == want);
            Guard pick;
            if (hits[wantIdx] < 0f)
            {
                pick = want;
            }
            else
            {
                int best = -1;
                for (int i = 0; i < table.Length; i++)
                {
                    if (hits[i] < 0f && (best < 0 || table[i].w > table[best].w))
                    {
                        best = i;
                    }
                }
                if (best < 0 && Trades && CanFoo && !Airborne && Mathf.Abs(dx) < TradePalmReach)
                {
                    Think($"guard vs {th.Move}: {report} -> Palm (trade at hp {hp / MaxHp:P0})");
                    return Guard.Palm;
                }
                if (best < 0)
                {
                    for (int i = 0; i < table.Length; i++)
                    {
                        if (best < 0 || hits[i] > hits[best])
                        {
                            best = i;
                        }
                    }
                }
                pick = table[best].g;
            }
            Think($"guard vs {th.Move}: {report} -> {pick}{(pick != want ? $" (not {want})" : "")}");
            return pick;
        }

        /// <summary>Whether the predicted move misses the boss standing where it is (the move's own end included).</summary>
        private bool OutOfReach(Threat th, float dx)
        {
            if (GuardHit(Guard.Stay, th, dx) >= 0f)
            {
                return false;
            }
            Think($"{th.Move} out of reach at {Mathf.Abs(dx):F0}: no guard");
            return true;
        }

        /// <summary>
        /// Answers a read from its prediction: nothing when the move misses where the boss stands, else the
        /// answer table's retreat share (when the roll back is safe), else the guard picked from the table.
        /// False when there is no prediction behind the read (the table's own rules answer then).
        /// </summary>
        private bool GuardPredicted(Read s, float dx, params (Guard g, float w)[] table)
        {
            var th = guardOff ? null : ThreatNow();
            if (th == null)
            {
                return false;
            }
            if (OutOfReach(th, dx))
            {
                return true;
            }
            // A homing arrow follows a roll back (test I-05: hit as the roll ended)
            if (!(s == Read.Arrow && shotParriable) && RollCooled && !WallBlast(dx, RollLength) && Retreats(0.2f) && GuardHit(Guard.RollBack, th, dx) < 0f)
            {
                BackOff(dx, $"the {s}", s == Read.Swing || s == Read.AirSwing || s == Read.Other || s == Read.GroundPalm || s == Read.AirPalm);
                return true;
            }
            if (Tanks(dx))
            {
                DoGuard(Guard.Palm, dx, $"{s} on 無懼玉 (hp {hp / MaxHp:P0})");
                return true;
            }
            DoGuard(PickGuard(th, dx, table), dx, s.ToString());
            return true;
        }

        // With health to spare the palm is a choice too, not only the last resort: 無懼玉 keeps the palm from
        // being knocked out of and turns every hit in the detonation into internal injury, so the boss takes
        // the move to stick the talisman. From this share at TradeHp up to the next at full health.
        private const float TankRateLow = 0.12f, TankRateHigh = 0.3f;

        /// <summary>Whether this guard is the palm taken through the move (health over TradeHp, by chance).</summary>
        private bool Tanks(float dx)
        {
            if (!Trades || !CanFoo || Airborne || Mathf.Abs(dx) >= TradePalmReach || (testGuard.HasValue && testGuard != Guard.Palm))
            {
                return false;
            }
            float k = Mathf.InverseLerp(TradeHp, 1f, hp / MaxHp);
            return YiRandom.Value < Mathf.Lerp(TankRateLow, TankRateHigh, k);
        }

        /// <summary>Whether the move just started reaches the boss where it stands (true with no prediction).</summary>
        private bool Reaches(float dx)
        {
            var th = guardOff ? null : ThreatNow(0.1f);
            return th == null || GuardHit(Guard.Stay, th, dx) >= 0f;
        }

        /// <summary>Straight up over a move, then the air slashes at the player once in reach on the way down.</summary>
        private static AirPlan GuardJumpPlan()
        {
            return new AirPlan { Name = "JumpUp", Steer = Steer.None, Hold = 0.6f, Act = AirAct.Attack, ActAt = ActInRange, ActRange = 70f, ActMaxDy = 20f, ActFrom = 0.3f, After = 0.3f };
        }

        /// <summary>Carries out a guard picked against a read.</summary>
        private void DoGuard(Guard g, float dx, string what)
        {
            switch (g)
            {
                case Guard.Parry:
                    Think($"parry the {what}");
                    StartParry(dx);
                    break;
                case Guard.RollThrough:
                    Think($"roll through the {what}");
                    RollThrough(dx);
                    break;
                case Guard.RollBack:
                    BackOff(dx, $"the {what}", false);
                    break;
                case Guard.Palm:
                    Think($"palm through the {what}, taking the hit");
                    Face(dx);
                    StartFoo(false, PickFooLevel());
                    break;
                case Guard.Jump:
                    // Up over the move, then the air slashes at the player once in reach on the way down
                    Think($"jump the {what}");
                    Face(dx);
                    var up = GuardJumpPlan();
                    if (WallBlast(dx))
                    {
                        up.Steer = Steer.Toward;
                    }
                    StartAir(up);
                    break;
            }
        }
    }
}
