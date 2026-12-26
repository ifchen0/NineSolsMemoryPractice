using UnityEngine;

namespace NineSolsMemoryPractice
{
    /// <summary>
    /// Spacing, from the user's recorded boss fights: the player stays 90-150 from the boss, moves in short runs
    /// (0.1-0.4 s) toward or away from it (turning its back to go away), and steps in to 60-80 to attack.
    /// The boss does the same between its moves: it waits in the band, keeps it with short runs, and either
    /// steps in to attack or answers the player coming into range.
    /// </summary>
    internal partial class HubYi
    {
        private const float SpaceNear = 90f;
        private const float SpaceFar = 150f;
        // The player coming closer than this is answered
        private const float SpaceAnswer = 75f;
        private const float StepMin = 0.12f;
        private const float StepMax = 0.35f;
        // After an accurate parry the counter starts this soon, not before the deflect lets it (DeflectMoveAt)
        private const float CounterAfterMin = 0.25f;
        private const float CounterAfterMax = 0.35f;
        // After a late one not before its deflect is over, as the player (PlayerParryState: Done at 0.5 s)
        private const float LateCounterAfter = 0.5f;
        // A late parry is countered too this often
        private const float LateCounterRate = 0.4f;

        private float spaceFor;
        private int stepDir;
        private float stepUntil;
        private bool playerWasNear;
        private float answerAt = -1f;
        private float counterAt;

        /// <summary>Waits in the spacing band for a while.</summary>
        private void StartSpace(float dx, string why)
        {
            Think($"space {why} at {Mathf.Abs(dx):F0}");
            SetMode(Mode.Space);
            spaceFor = YiRandom.Range(0.6f, 1.8f);
            stepDir = 0;
            playerWasNear = Mathf.Abs(dx) < SpaceAnswer;
            answerAt = -1f;
            if (!Running)
            {
                Face(dx);
                RunClip("Idle");
            }
        }

        private void StepSpace(float dx)
        {
            float dist = Mathf.Abs(dx);
            if (ReleaseHoldInReach(dist))
            {
                return;
            }
            if (RollsAwayWhenReady(dist, dx))
            {
                return;
            }
            // The band is inside a full charge's reach: left for as long as one is held
            int back = dx > 0f ? -1 : 1;
            if (InChargeReach(dist) && Time.time >= baitUntil && !(stepDir == back && Time.time < stepUntil))
            {
                if (dist > BehindRollMax && LeavesCharge(dist, dx))
                {
                    if (mode != Mode.Space)
                    {
                        return;
                    }
                }
                else
                {
                    Answer(Read.ChargeHold, dx);
                    if (mode != Mode.Space)
                    {
                        return;
                    }
                }
            }
            // The player stepping in is answered a reaction time later
            bool near = dist < SpaceAnswer;
            if (near && !playerWasNear && answerAt < 0f)
            {
                answerAt = Time.time + YiRandom.Range(ReactMin, ReactMax);
            }
            playerWasNear = near;
            if (answerAt >= 0f && Time.time >= answerAt)
            {
                answerAt = -1f;
                if (dist < SpaceAnswer + 10f)
                {
                    AnswerStepIn(dx);
                    return;
                }
            }
            // A short run: held for its time, then let go to slide to a stop with RunBreak
            if (stepDir != 0 && Time.time >= stepUntil)
            {
                stepDir = 0;
            }
            if (stepDir != 0 || Running || runClip == "RunBreak")
            {
                RunTick(stepDir, Time.deltaTime);
                if (stepDir != 0 || Running)
                {
                    return;
                }
            }
            if (!Running && runClip != "RunBreak")
            {
                Face(dx);
            }
            if (modeTime >= spaceFor)
            {
                // With attack held the wait ends as the held charge says (a step in would drop it for the swings)
                if (HoldDecide(dx))
                {
                    return;
                }
                if (dist < ChargeReach + 60f && ChargeWins(dist))
                {
                    // Decided as a charge, not stepped into
                    ToIdle(0f);
                    return;
                }
                StepIn(dx);
                return;
            }
            // Keep the band with a short run; away turns the back, as the player does. The band is inside a full
            // charge's reach: not walked into while one is held
            int toward = dx > 0f ? 1 : -1;
            if (dist > SpaceFar + 10f && dist < ChargeReach + 60f && ChargeWins(dist))
            {
                return;
            }
            if (dist > SpaceFar + 10f)
            {
                Step(toward, Mathf.Min(StepMax, (dist - SpaceFar) / RunSpeed + StepMin));
            }
            else if (dist < SpaceNear - 10f && !WallWithin(-toward, 60f))
            {
                Step(-toward, YiRandom.Range(StepMin, StepMax));
            }
        }

        private void Step(int dir, float seconds)
        {
            stepDir = dir;
            stepUntil = Time.time + seconds;
        }

        /// <summary>The player came into range: hit first, wait for the swing, or back off.</summary>
        private void AnswerStepIn(float dx)
        {
            float r = YiRandom.Value;
            // Low on health the first hit is mostly left, for the parry
            if (r < 0.4f - 0.25f * Caution)
            {
                Think("answer the step in: hit first");
                Face(dx);
                Combo(YiRandom.Value);
            }
            else if (r < 0.7f)
            {
                Think("answer the step in: parry ready");
                StartParry(dx);
            }
            else
            {
                Think("answer the step in: back off");
                Step(dx > 0f ? -1 : 1, YiRandom.Range(StepMin, StepMax));
            }
        }

        /// <summary>The wait is over: steps in with an attack that reaches from here.</summary>
        private void StepIn(float dx)
        {
            float dist = Mathf.Abs(dx);
            float r = YiRandom.Value;
            Face(dx);
            if (CanFoo && dist > 30f && dist < 80f && r < 0.3f)
            {
                Think("step in: talisman");
                StartFoo(false, PickFooLevel());
            }
            else if (dist < DashAttackReach + 30f && r < 0.45f)
            {
                Think("step in: dash attack");
                DashAttack(dist);
            }
            else if (r < 0.75f)
            {
                Think("step in: run in and slash");
                StartApproach(YiRandom.Range(60f, 80f), Then.Combo);
            }
            else if (r < 0.88f)
            {
                Think("step in: jump attack");
                JumpsIn(JumpAttackPlan(dist), dx);
            }
            else
            {
                Think("step in: kick");
                JumpsIn(KickPlan(dist), dx);
            }
        }

        /// <summary>After a parry, sets when the counter comes: always after an accurate one, sometimes after a late one.</summary>
        private void PlanCounter(bool accurate)
        {
            // In the middle of the player's chain the counter would run into its next swing: mostly answered first
            chainCounter = accurate || testPick == "latecounter" || YiRandom.Value < LateCounterRate;
            counterNext = !PlansChain(accurate) && chainCounter;
            counterAt = accurate ? YiRandom.Range(CounterAfterMin, CounterAfterMax) : LateCounterAfter;
        }
    }
}
