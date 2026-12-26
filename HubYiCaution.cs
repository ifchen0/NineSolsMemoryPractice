using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace NineSolsMemoryPractice
{
    /// <summary>
    /// Low on health Yi plays as a careful player does: he starts less of his own close in and stands ready to
    /// parry, or rolls past; cuts some combos short, and spends the chi the parries gave him in the counter. He does not run away
    /// for it (found tiresome in play), and goes on attacking now and then, so that he is no wall to wait out.
    /// </summary>
    internal partial class HubYi
    {
        /// <summary>The care begins under this share of health and is full at the lower one.</summary>
        private const float CautionFrom = 0.45f, CautionFull = 0.25f;

        /// <summary>At full caution: how often his own move is left for a guard, and a combo cut by a swing.</summary>
        private const float CautionHoldRate = 0.6f, CautionCutRate = 0.3f;

        /// <summary>At full caution, how often the counter after a parry spends chi.</summary>
        private const float CautionChiCounterRate = 0.85f;

        /// <summary>So many careful choices in a row at most, then a move of his own.</summary>
        private const int CautionTurns = 2;

        private int carefulTurns;

        /// <summary>Arena tests: fights without the caution, to compare with.</summary>
        private static bool careless;

        /// <summary>0 from CautionFrom up, 1 at CautionFull and under. Test cases have it only when they ask for it.</summary>
        private float Caution
        {
            get
            {
                if (careless)
                {
                    return 0f;
                }
                if (testPick != null && testPick.StartsWith("careful"))
                {
                    return 1f;
                }
                return caseEvents != null ? 0f : Mathf.Clamp01((CautionFrom - hp / MaxHp) / (CautionFrom - CautionFull));
            }
        }

        /// <summary>
        /// From Decide, before a move of his own, close in: ready to parry, or a roll past the player. Not a wait at a
        /// distance, which gave the player room to charge (bot fights 2026-12-26, health lost in the 3 s after: wait 52,
        /// guard 2, roll 3), nor a stand in front of a charge, which no parry stops.
        /// </summary>
        private bool StaysCareful(float dist, float dx)
        {
            float c = Caution;
            bool forced = testPick != null && testPick.StartsWith("careful:");
            if (c <= 0f || dist >= WakeNear || ChargeShows(Player.i) || (!forced && (carefulTurns >= CautionTurns || YiRandom.Value >= c * CautionHoldRate)))
            {
                carefulTurns = 0;
                return false;
            }
            carefulTurns++;
            var ways = new List<string>();
            // The palm goes through a parry
            if (!PalmPossible(dist))
            {
                ways.Add("guard");
                ways.Add("guard");
                if (dist > 40f && dist < 100f)
                {
                    ways.Add("stance");
                }
            }
            if (RollCooled && dist < PalmRollThroughMax)
            {
                ways.Add("roll");
            }
            if (forced)
            {
                ways.RemoveAll(w => w != testPick.Substring(8));
            }
            if (ways.Count == 0)
            {
                return false;
            }
            string way = ways[YiRandom.Range(0, ways.Count)];
            Think($"careful at hp {hp:F0}: {way} at {dist:F0}");
            switch (way)
            {
                case "guard":
                    WakeParry(dx, false);
                    break;
                case "stance":
                    StartCounter();
                    break;
                default:
                    RollThrough(dx);
                    break;
            }
            return true;
        }

        /// <summary>The counter after a parry, with chi in hand: the talisman, or the full combo with the sword wave.</summary>
        private bool CountersWithChi(float dx)
        {
            float dist = Mathf.Abs(dx);
            bool forced = testPick == "careful:chi";
            if (Caution <= 0f || chi < 1f || (!forced && YiRandom.Value >= Caution * CautionChiCounterRate))
            {
                return false;
            }
            var ways = new List<string>();
            if (CanFoo && dist < PalmFrom)
            {
                ways.Add("palm");
            }
            if (chi >= SwordWaveChi && dist < ComboRange + 20f)
            {
                ways.Add("wave");
            }
            if (ways.Count == 0)
            {
                return false;
            }
            string way = ways[YiRandom.Range(0, ways.Count)];
            Think($"counter with the chi of the parries (chi {chi:F0}): {way} at {dist:F0}");
            Face(dx);
            if (way == "palm")
            {
                StartFoo(false, PickFooLevel());
            }
            else
            {
                Combo(1f);
            }
            return true;
        }

        /// <summary>One swing less for a combo at a player who is not open: no greed.</summary>
        private bool CutsCombo => Caution > 0f && !TalismanOnMe && Player.i != null && !IsOpen(Player.i.CurrentStateType)
            && YiRandom.Value < Caution * CautionCutRate;

        /// <summary>
        /// An accurate parry gives internal injury back, as PlayerParryState with AccParryRecoverInternalInjury: half
        /// of what a late one would have cost.
        /// </summary>
        private void RecoverOnParry(float dmg)
        {
            float back = Mathf.Min(internalInjury, dmg * ChipRatio() / 2f);
            if (back <= 0f)
            {
                return;
            }
            internalInjury -= back;
            hp = Mathf.Min(MaxHp, hp + back);
            Rec("RECOVER on the parry");
        }

        // ---- Cases ----

        private static IEnumerable<Case> CautionCases()
        {
            // Low on health, Yi deciding freely
            foreach (string way in new[] { "guard", "roll" })
            {
                yield return new Case { Id = "L-01-" + way, Gap = 60f, YiHp = 0.2f, NoPotion = true, Free = true, Pick = "careful:" + way, Input = StandsBy, Watch = 1f, Check = r => Need((r.Has("careful at hp"), "not careful"), (r.Has(": " + way + " at"), "not the way asked for")) };
            }
            // The player in a charge: no stand in front of it
            yield return new Case { Id = "L-04", Gap = 60f, YiHp = 0.2f, NoPotion = true, Free = true, Pick = "careful:guard", Setup = ChargeFirst, Watch = 1f, Check = r => Need((!r.Has("careful at hp"), "stood in front of the charge")) };
            // A swing into the guard: met, and with chi in hand the counter is the talisman or the wave
            yield return new Case { Id = "L-02", Gap = 60f, YiHp = 0.2f, YiChi = 2, NoPotion = true, Pick = "careful:chi", Guess = 1, Move = "Attack1", Watch = 2.6f, Check = r => Need((r.Has("PARRY"), "the parry met nothing"), (r.Has("counter with the chi"), "no chi counter"), (r.YiClean, "Yi hurt")) };
            // Injury in the bar and an accurate parry
            yield return new Case { Id = "L-03", Gap = 60f, YiHp = 0.2f, NoPotion = true, Injured = true, Pick = "accurate", Guess = 1, Move = "Attack1", Watch = 1f, Check = r => Need((r.Has("PARRY accurate"), "no accurate parry"), (r.Has("RECOVER on the parry"), "nothing given back")) };
        }

        private static IEnumerator StandsBy(HubYi boss, Player player, CaseRun run)
        {
            yield return new WaitForSeconds(0.5f);
        }
    }
}
