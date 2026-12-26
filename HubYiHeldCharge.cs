using UnityEngine;

namespace NineSolsMemoryPractice
{
    /// <summary>
    /// A charge kept through parries, as the player holds attack while parrying: once the charge glows, an
    /// attack at Yi is parried and the charge stays; after the parry it is full again and waits for its moment
    /// (the player in reach, or open after a parry or a whiff), at most HeldChargeMax past full.
    /// </summary>
    internal partial class HubYi
    {
        /// <summary>Longest a full charge waits for its moment, past the time it is full.</summary>
        private const float HeldChargeMax = 1.5f;

        /// <summary>A parry is made with the charge kept: once it is over, the charge goes on.</summary>
        private bool chargeKept;

        /// <summary>Whether a read is parried with the charge kept (a glowing charge, an attack that a parry stops).</summary>
        private bool ParryKeepingCharge(Read s, float dx)
        {
            if (mode != Mode.ChargeUp || chargeStage < 2 || chargeAir)
            {
                return false;
            }
            bool parriable = s == Read.Swing || s == Read.AirSwing || s == Read.DashIn || s == Read.Other || s == Read.ChargeRelease;
            if (!(parriable && Mathf.Abs(dx) < 130f) && !(s == Read.Arrow && shotParriable))
            {
                return false;
            }
            Think($"parry the {s} keeping the charge");
            chargeKept = true;
            StartParry(dx);
            return true;
        }

        /// <summary>The parry with the charge kept is over, and its recoil if it met something: full again, waiting for its moment.</summary>
        private bool ResumeKeptCharge()
        {
            if (!chargeKept)
            {
                return false;
            }
            chargeKept = false;
            SetMode(Mode.ChargeUp);
            modeTime = ChargedAt;
            chargeStage = 3;
            chargeAir = false;
            chargeRelease = ChargedAt;
            puppet.MoveScale = 0f;
            puppet.Play("Idle");
            ChargeFx(false, true);
            Think("charge kept after the parry");
            return true;
        }

        /// <summary>The reach of the charged attack Yi would let go now: the big sword's with the chi for it.</summary>
        private float HeldChargeReach => chi >= BigSwordChi ? BigChargeReach : PlainChargeReach;

        /// <summary>
        /// A full charge at its release time, any charge on the ground and not only one kept through a parry:
        /// let go now when the player is in reach and not parrying, or it has waited long enough; else held on
        /// (out of reach the swing would miss, open or not).
        /// </summary>
        private bool HeldChargeGoes(Player player, float dx)
        {
            if (modeTime >= ChargedAt + HeldChargeMax || player == null)
            {
                return true;
            }
            // At full strength, where the player will be at the hit: one backing off leaves the reach, one coming
            // in walks into it
            float at = Ease <= 0f ? Mathf.Abs(PredictPlayerX(ChargedHitLead) - transform.position.x) - ChargedLungeAtHit : Mathf.Abs(dx);
            return at <= HeldChargeReach && player.CurrentStateType != PlayerStateType.Parry;
        }

        /// <summary>From the release of Yi's ground charged slash to its hit (bot logs: 0.22-0.27 s).</summary>
        private const float ChargedHitLead = 0.24f;

        /// <summary>How far the charged slash has slid Yi in by its hit.</summary>
        private const float ChargedLungeAtHit = 15f;

        /// <summary>The player's roll is invincible this long from its start (as RollRoot in HubYiPredict).</summary>
        private const float PlayerRollInv = 0.33f;

        /// <summary>Why the release waited the last time (logged once per reason).</summary>
        private string chargeWaitWhy;

        /// <summary>
        /// Whether a ground charged slash let go now would meet the player: null when it would, else why it
        /// waits. Bot tests: 6 of 29 releases were broken by the player's own move landing first, and 3 missed a
        /// player that walked or rolled through to Yi's back by the hit.
        /// </summary>
        private string ChargeHitBlock(Player p, float dx, out Threat first)
        {
            first = null;
            if (PlayerDown(p))
            {
                return "the player is down";
            }
            float now = Time.time, hitAt = now + ChargedHitLead;
            var th = ThreatNow();
            if (th != null)
            {
                float x = transform.position.x, y = groundY;
                float hit = FirstHit(th, t => new Vector2(x, y), -1f, -1f, -1f, -1f, false, GuardMargin);
                if (hit >= 0f && hit <= hitAt + 0.02f)
                {
                    first = th;
                    return $"the {th.Move} hits first at +{hit - now:F2}";
                }
            }
            if (p.CurrentStateType == PlayerStateType.Roll && playerRollAt + PlayerRollInv > hitAt)
            {
                return "the roll is still invincible at the hit";
            }
            float pdx = PredictPlayerX(ChargedHitLead) - transform.position.x;
            if (Mathf.Abs(dx) > 1f && Mathf.Sign(pdx) != Mathf.Sign(dx) && Mathf.Abs(pdx) > 10f)
            {
                return $"the player passes to {pdx:F0}";
            }
            return null;
        }

        /// <summary>The read a predicted move is answered as.</summary>
        private static Read ReadOf(PMove m)
        {
            switch (m)
            {
                case PMove.Swing1:
                case PMove.Swing2:
                case PMove.Swing3:
                    return Read.Swing;
                case PMove.AirSwing:
                    return Read.AirSwing;
                case PMove.Charged:
                case PMove.AirCharged:
                    return Read.ChargeRelease;
                case PMove.GroundPalm:
                    return Read.GroundPalm;
                case PMove.AirPalm:
                    return Read.AirPalm;
                case PMove.Arrow:
                    return Read.Arrow;
                case PMove.Roll:
                case PMove.AirRoll:
                    return Read.DashIn;
                default:
                    return Read.Other;
            }
        }

        /// <summary>
        /// The full charge at its release, held back: the player's move would land first, so it is parried with
        /// the charge kept (hold, parry, let go, as players do), or dodged when no parry stops it (the charge is
        /// held on through the dodge, BlitzModeChange); else Yi waits for the player to come round or out of
        /// its roll. Full strength only.
        /// </summary>
        private bool ChargeWaits(Player p, float dx)
        {
            if (Ease > 0f || p == null)
            {
                return false;
            }
            string why = ChargeHitBlock(p, dx, out var th);
            if (why == null)
            {
                chargeWaitWhy = null;
                return false;
            }
            if (why != chargeWaitWhy)
            {
                chargeWaitWhy = why;
                Think($"charge waits: {why}");
            }
            if (th == null)
            {
                return true;
            }
            bool blockable = th.Wins.TrueForAll(w => !w.Unblockable);
            if (blockable && (th.Move != PMove.Arrow || shotParriable))
            {
                Think($"parry the {th.Move} keeping the charge");
                chargeKept = true;
                StartParry(dx);
            }
            else
            {
                Answer(ReadOf(th.Move), dx);
            }
            return true;
        }
    }
}
