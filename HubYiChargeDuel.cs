using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using B = NineSolsMemoryPractice.FakePlayer.Button;

namespace NineSolsMemoryPractice
{
    /// <summary>
    /// Both with a charge. Yi let his go for being full and in reach, whatever the player held: the player rolled
    /// through it or let go as well. Bot fights 2026-12-26, health lost in the 1.5 s after (Yi, player): from 150 out
    /// 142 and 20, closer 69 and 55, at a player not charging 3 and 42; a charge only begun at a charging player 35 and 0.
    /// From 150 out he keeps it and leaves the slash's reach, closer he trades half the time, and none is begun there.
    /// </summary>
    internal partial class HubYi
    {
        /// <summary>The player's charge full this soon is full before his own slash is over.</summary>
        private const float DuelFullSoon = 0.4f;

        /// <summary>In the break band, how often his full charge is let go at the player's all the same.</summary>
        private const float DuelTradeRate = 0.5f;

        /// <summary>Asked again within this time, the answer stands (the spacing asks every frame).</summary>
        private const float DuelAskGap = 0.6f;

        private float duelAskedAt = -99f;
        private bool duelGoes;

        private static bool DuelFree => testPick == null || testPick.StartsWith("duel");

        /// <summary>The player holds a charge that is full, or will be before his own slash is over.</summary>
        private static bool DuelLost(Player p) => p != null && ChargeShows(p) && ChargeFullIn(p) <= DuelFullSoon;

        /// <summary>His full charge is not let go at the player's: always from 150 out, half the time closer.</summary>
        private bool KeepsFromDuel(float dist)
        {
            if (!DuelFree || forceJades || dist >= ChargeSafe || !DuelLost(Player.i))
            {
                return false;
            }
            if (dist >= OutrangeFrom)
            {
                return true;
            }
            if (Time.time - duelAskedAt > DuelAskGap)
            {
                duelGoes = testPick == "duel:go" || (testPick != "duel:keep" && YiRandom.Value < DuelTradeRate);
            }
            duelAskedAt = Time.time;
            return !duelGoes;
        }

        /// <summary>Out of the slash's reach, his own charge kept. False with a wall behind.</summary>
        private bool LeavesDuel(float dist, float dx)
        {
            if (!ClearsCharge(dist, dx, ChargeSafe))
            {
                return false;
            }
            Think($"keeps his charge from the player's at {dist:F0}");
            return true;
        }

        /// <summary>
        /// The same from the ChargeUp mode, as the charge would be let go: one held but not full yet is filled there
        /// (OutrangeCharge, HoldDecide), and the player's fills meanwhile. Bot fights 2026-12-26: 128, 128 and 232.
        /// </summary>
        private bool LeavesDuelAtRelease(float dx)
        {
            float dist = Mathf.Abs(dx);
            return KeepsFromDuel(dist) && LeavesDuel(dist, dx);
        }

        /// <summary>
        /// From StartCharge: none begun within reach of a player charging, or with the slash just let go (no reaction
        /// time: the glow was seen long before). The charge is answered instead.
        /// </summary>
        private bool NoChargeAtCharge()
        {
            var p = Player.i;
            if (p == null || !DuelFree || forceJades || Airborne)
            {
                return false;
            }
            float dx = p.transform.position.x - transform.position.x;
            float dist = Mathf.Abs(dx);
            bool slash = ThreatNow()?.Move == PMove.Charged;
            if (dist >= ChargeSafe || (!slash && !ChargeShows(p)))
            {
                return false;
            }
            Think($"no charge of his own at {dist:F0}: the player's {(slash ? "let go" : "glows")}");
            if (slash)
            {
                // Left to the guards
                ToIdle(0.05f);
            }
            else if (dist < OutrangeFrom || !ClearsCharge(dist, dx, ChargeSafe))
            {
                BreakCharge(dist, dx);
            }
            return true;
        }

        // ---- Cases ----

        private static IEnumerable<Case> DuelCases()
        {
            // A charge asked for with the player's held full; and begun all the same (the control)
            yield return new Case { Id = "A-60", Gap = 170f, NoPursue = true, Pick = "duel:keep", Setup = ChargeHeldOn, Input = StartsAtCharge, Watch = 2f, Check = r => Need((r.Has("MARK let go"), "no slash"), (r.Has("no charge of his own"), "not held back"), (!r.Has("-> ChargeUp"), "charged up"), (r.YiClean, "Yi hurt")) };
            yield return new Case { Id = "A-60-none", Gap = 170f, NoPursue = true, Pick = "nobreak", Setup = ChargeHeldOn, Input = StartsAtCharge, Watch = 2f, Check = r => Need((r.Has("MARK let go"), "no slash"), (r.Has("-> ChargeUp"), "no charge"), (!r.YiClean, "the slash did not land")) };
            // Both full: kept from far, and by the pick closer
            foreach (var (id, gap, pick, goes) in new[] { ("far", 165f, "duel:go", false), ("keep", 130f, "duel:keep", false), ("go", 130f, "duel:go", true) })
            {
                yield return new Case { Id = "A-61-" + id, Gap = gap, YiChi = 1, Free = true, NoPursue = true, Pick = pick, Setup = BothFull, Input = LetsGoLate, Watch = 1.6f, Check = r => goes
                    ? Need((r.Has("lets the held charge go"), "kept"), (r.PlayerHit, "player not hit"))
                    : Need((!r.Before("lets the held charge go", "MARK let go"), "let go at the player's"), (r.Has("keeps his charge"), "not kept"), (r.YiClean, "Yi hurt")) };
            }
            // Held but not full from far, full in the ChargeUp mode with the player's
            yield return new Case { Id = "A-61-fills", Gap = 165f, YiChi = 1, NoPursue = true, Pick = "duel:go", Setup = ChargeHeldOn, Input = FillsAtCharge, Watch = 1.6f, Check = r => Need((!r.Before("-> Attack", "MARK let go"), "let go at the player's"), (r.Has("keeps his charge"), "not kept"), (r.YiClean, "Yi hurt")) };
            // From past the swings' reach, run in and swung at instead of the dash attack
            yield return new Case { Id = "A-62", NoPursue = true, Gap = 120f, Move = "Charge", Break = "step", Watch = 2.2f, Check = r => Need((r.Has(": step"), "no step in"), (r.PlayerHit, "player not hit"), (r.YiClean, "Yi hurt")) };
        }

        private static IEnumerator StartsAtCharge(HubYi boss, Player player, CaseRun run)
        {
            boss.Face(player.transform.position.x - boss.transform.position.x);
            boss.StartCharge(false);
            yield return new WaitForSeconds(0.6f);
            Rec("MARK let go");
            FakePlayer.Set(B.Attack, false);
        }

        private static IEnumerator BothFull(HubYi boss, Player player, CaseRun run)
        {
            yield return ChargeHeldOn(boss, player, run);
            yield return FullHold(boss, player, run);
        }

        private static IEnumerator FillsAtCharge(HubYi boss, Player player, CaseRun run)
        {
            boss.Face(player.transform.position.x - boss.transform.position.x);
            boss.holdT = ChargedAt - 0.4f;
            boss.holdFx = -1;
            boss.HoldFx();
            boss.ReleaseHold("case", true);
            yield return new WaitForSeconds(1f);
            Rec("MARK let go");
            FakePlayer.Set(B.Attack, false);
        }

        private static IEnumerator LetsGoLate(HubYi boss, Player player, CaseRun run)
        {
            yield return new WaitForSeconds(0.7f);
            Rec("MARK let go");
            FakePlayer.Set(B.Attack, false);
        }
    }
}
