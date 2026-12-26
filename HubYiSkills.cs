using System.Linq;
using UnityEngine;

namespace NineSolsMemoryPractice
{
    /// <summary>
    /// The third batch of the player's moves: the spin kick in the air (PlayerJumpKickState), the parry counter
    /// stance (PlayerCounterPrepareState, ParryCounterDefenseState, PlayerCounterAttackState) and the potion
    /// (PlayerDrinkPotionState). Times are the clips' animation events.
    /// </summary>
    internal partial class HubYi
    {
        private enum CounterPhase { Parry, Prepare, Defense }

        // JumpSpinKick: the clip's own hit box; a kick that lands bounces up at the jump speed
        private const string KickClip = "JumpSpinKick";
        private const string KickHitClip = "JumpSpinKickNormalHitted";
        private const float KickDamage = 30f;
        // Parry_1 runs into the stance after this long held (Player.ParryCounterCheck, 0.333 s)
        private const float CounterEnterAt = 0.333f;
        // ParryCounterPrepare: ShowEffect (prepared) at 0.167, CanMove (release locked) at 1.333, Done at 1.5
        private const float PreparedAt = 0.167f;
        private const float PrepareLockAt = 1.333f;
        private const float PrepareDone = 1.5f;
        // ParryCounterDefense: the window ends at CanMove 0.333, Done at 0.667
        private const float DefenseWindow = 0.333f;
        private const float DefenseDone = 0.667f;
        // ParryCounterDeflectAttack plays out in the hurt slide
        private const float CounterKnock = 120f;
        // Heal: Done at 0.833 drinks
        private const float HealDone = 0.833f;
        // 速藥玉 (PlayerDrinkPotionState.SpeedUpHealJade): the drink clip plays at this speed, so it is done at 0.5 s
        private const float QuickHealSpeed = 1.66666f;
        // As many as the player's full set of potions
        private const int Potions = 8;

        private CounterPhase counterPhase;
        private float counterPhaseAt;
        /// <summary>Seconds into the stance to let go when the player has not attacked.</summary>
        private float counterHoldFor;
        /// <summary>Seconds into the stance to let go, set when the player starts an attack.</summary>
        private float counterReleaseAt = -1f;
        private GameObject kickDealer;
        private int potions = Potions;

        private float PhaseTime => modeTime - counterPhaseAt;

        private void BuildSkills(Transform rig)
        {
            kickDealer = AddDealer(rig, "HitBoxManager/JumpSpinKick", KickDamage);
            if (kickDealer != null)
            {
                kickDealer.name = "YiKick";
            }
            Plugin.Log.LogInfo($"[HubYi] skills: kick={kickDealer != null} potions={potions} heal={HealAmount:F0} counterChi={CounterChi} counterInjury={CounterInjury:F1} transferCap={TransferCap:F0}");
        }

        // ---- Spin kick ----

        /// <summary>The spin kick: the clip plays while the jump physics go on, as PlayerJumpKickState does.</summary>
        private void Kick()
        {
            // The kick is down + attack: attack cannot be held through it
            DropHold("kick");
            airAction = KickClip;
            // The real kick has no drift of its own: the jump physics alone move it
            puppet.MoveScale = 0f;
            SetAttackDir();
            puppet.Play(airAction);
        }

        /// <summary>The kick met the player: bounce up at the jump speed with the hit clip (PlayerJumpKickState.monsterHitted).</summary>
        private void KickLanded()
        {
            if (mode != Mode.Air || airAction != KickClip)
            {
                return;
            }
            Plugin.Log.LogInfo($"[HubYi] {Time.time:F2} kick landed, bounce");
            vel.y = Air != null ? Air.JumpSpeed : 255f;
            jumpPhase = JumpPhase.Falling;
            airAction = KickHitClip;
            puppet.Play(airAction);
        }

        // ---- Parry counter ----

        /// <summary>
        /// Holds parry into the counter stance; it lets go when the player starts an attack, or after a while.
        /// The first 0.333 s are an ordinary parry.
        /// </summary>
        private void StartCounter()
        {
            SetMode(Mode.Counter);
            counterPhase = CounterPhase.Parry;
            counterPhaseAt = 0f;
            counterReleaseAt = -1f;
            counterHoldFor = YiRandom.Range(0.5f, 1.2f);
            puppet.MoveScale = 0f;
            puppet.Play("Parry_1");
            parryStart = Time.time;
            parryRoll = null;
        }

        /// <summary>The player started an attack: let go of the stance a moment later.</summary>
        private void CounterSeesAttack()
        {
            if (counterPhase == CounterPhase.Prepare && counterReleaseAt < 0f)
            {
                // A swing from close hits 0.10 s after it starts: let go before (test I-09: 0.02-0.1 s was hit half the time)
                counterReleaseAt = PhaseTime + YiRandom.Range(0f, 0.04f);
            }
        }

        // ---- The counter against arrows ----

        /// <summary>
        /// 穿雲箭 hits 0.33 s after the shot starts, at any distance (test arrowcounter). The stance takes 0.5 s to
        /// form, so it is taken ahead, and let go this long into the shot for the 0.333 s window to hold the hit.
        /// </summary>
        private const float ArrowReleaseDelay = 0.1f;

        /// <summary>From the shot's start to 穿雲箭's hit.</summary>
        private const float ArrowHitAfter = 0.33f;

        /// <summary>Not closer: the shot comes from a distance, and near by the swing is what to wait for.</summary>
        private const float ArrowStanceMin = 150f;

        /// <summary>A player shooting this recently is one who keeps away to shoot.</summary>
        private const float ArrowStanceMemory = 5f;

        private const float ArrowStanceRate = 0.5f;

        /// <summary>
        /// A shot this recent is still on its way: too late for a stance, which is left to the shot's ordinary
        /// answer (test: a stance dropped for an early shot was taken again in the same frame, and hit).
        /// </summary>
        private const float ArrowInFlight = 0.6f;

        private float lastPlayerArrowAt = -99f;

        /// <summary>
        /// The player keeps shooting from afar: the counter stance waits for the next arrow. Not with a charge
        /// glowing: the slash can come before the 0.5 s the stance needs (play 2026-12-25: hit 0.43 s in).
        /// </summary>
        private bool ArrowStance(float dx)
        {
            var p = Player.i;
            float dist = Mathf.Abs(dx);
            bool facingBoss = p != null && (p.Facing == Facings.Right ? 1f : -1f) == -Mathf.Sign(dx);
            if (p == null || Airborne || Holding || dist < ArrowStanceMin || ChargeShows(p) || !PiercingInHand || p.ammo.Value <= 0
                || Time.time - lastPlayerArrowAt > ArrowStanceMemory || Time.time - lastPlayerArrowAt < ArrowInFlight || !facingBoss || (testPick != "stance" && YiRandom.Value >= ArrowStanceRate))
            {
                return false;
            }
            queue.Clear();
            Face(dx);
            Think($"counter stance for the arrow at {dist:F0}");
            StartCounter();
            // Kept for the shot, not always as long as it can be: the player waited the full 1.85 s out
            counterHoldFor = YiRandom.Range(0.6f, 1.25f);
            return true;
        }

        /// <summary>
        /// 穿雲箭 shot at the stance: let go for the window to meet the arrow. False when the window cannot meet it:
        /// shot too early in the stance (it lands before the window can open; bot: a shot 0.13 s in hit him), or
        /// too late (the stance can no longer be let go).
        /// </summary>
        private bool CounterSeesArrow(float dist)
        {
            if (counterReleaseAt >= 0f)
            {
                return true;
            }
            // Still in the parry it starts with: the time is counted into the prepare that follows
            if (counterPhase == CounterPhase.Prepare)
            {
                if (PhaseTime + ArrowReleaseDelay >= PrepareLockAt)
                {
                    return false;
                }
                counterReleaseAt = Mathf.Max(PreparedAt, PhaseTime + ArrowReleaseDelay);
            }
            else if (counterPhase == CounterPhase.Parry)
            {
                if (modeTime + ArrowHitAfter < CounterEnterAt + PreparedAt)
                {
                    return false;
                }
                counterReleaseAt = Mathf.Max(0f, modeTime + ArrowReleaseDelay - CounterEnterAt);
            }
            else
            {
                return true;
            }
            Think($"let the counter go for the arrow at {dist:F0}");
            return true;
        }

        /// <summary>
        /// A shot the stance cannot take (the exploding arrow, or 穿雲箭 out of the window's time): the stance is
        /// dropped and the shot rolled from at once, as the arrow's own answer rolls.
        /// </summary>
        private void CounterRollsFromArrow(float dx, string why)
        {
            Think($"drop the counter stance and roll: {why}");
            ToIdle(0f);
            if (GuardPredicted(Read.Arrow, dx, (Guard.RollThrough, 1f), (Guard.RollBack, 0.5f), (Guard.Jump, 0.3f)))
            {
                return;
            }
            if (Mathf.Abs(dx) < 150f)
            {
                RollThrough(dx);
            }
            else
            {
                Face(dx);
                StartMove("Dash", 1f, 0.1f);
            }
        }

        private void StepCounter(float dx)
        {
            switch (counterPhase)
            {
                case CounterPhase.Parry:
                    if (modeTime >= CounterEnterAt)
                    {
                        CounterTo(CounterPhase.Prepare, "ParryCounterPrepare");
                    }
                    break;
                case CounterPhase.Prepare:
                    {
                        float t = PhaseTime;
                        if (counterReleaseAt < 0f && t >= PreparedAt && t < PrepareLockAt && LeavesStance(t, dx))
                        {
                            break;
                        }
                        bool letGo = counterReleaseAt >= 0f ? t >= counterReleaseAt : t >= StanceHoldFor(dx);
                        // A release after CanMove does nothing; the stance runs out at Done
                        if (letGo && t >= PreparedAt && t < PrepareLockAt)
                        {
                            Rec("let go of the stance");
                            Face(dx);
                            CounterTo(CounterPhase.Defense, "ParryCounterDefense");
                        }
                        else if (t >= PrepareDone)
                        {
                            ToIdle(0.1f);
                        }
                    }
                    break;
                case CounterPhase.Defense:
                    if (PhaseTime >= DefenseDone)
                    {
                        ToIdle(0.1f);
                    }
                    break;
            }
        }

        /// <summary>The share of stances nothing came at that end in the counter let go all the same.</summary>
        private const float StanceBluffRate = 0.2f;

        /// <summary>A charge glowing within the slash's reach, while he stands in the stance.</summary>
        private static bool ChargeAtStance(float dx)
        {
            return Player.i != null && ChargeShows(Player.i) && Mathf.Abs(dx) < ChargeReach;
        }

        /// <summary>
        /// How long the prepared stance is held with nothing coming at it: to the last moment for a charge in reach
        /// (let go before that, the counter ends ahead of the slash).
        /// </summary>
        private float StanceHoldFor(float dx)
        {
            return ChargeAtStance(dx) ? Mathf.Max(counterHoldFor, PrepareLockAt - 0.1f) : counterHoldFor;
        }

        /// <summary>
        /// Nothing came at the stance: out of it by an attack or a roll, as PlayerCounterPrepareState lets the
        /// player once prepared, and only now and then by the counter, whose empty end is open to a hit. A charge
        /// glowing in reach is what the stance is for: waited for to the last moment, then rolled from.
        /// </summary>
        private bool LeavesStance(float t, float dx)
        {
            float dist = Mathf.Abs(dx);
            bool charge = ChargeAtStance(dx);
            if (t < StanceHoldFor(dx))
            {
                return false;
            }
            if (!charge && (testPick == "bluff" || (testPick != "leave" && YiRandom.Value < StanceBluffRate)))
            {
                return false;
            }
            bool hits = !charge && dist < DashAttackReach + 30f;
            if (!hits && !RollCooled)
            {
                return false;
            }
            Think($"leaves the stance at {dist:F0}: {(hits ? "attack" : "roll")}{(charge ? " (a charge in reach)" : "")}");
            Face(dx);
            if (!hits)
            {
                RollThrough(dx);
            }
            else if (dist < ComboRange + 10f)
            {
                Combo(YiRandom.Value);
            }
            else
            {
                DashAttack(dist);
            }
            return true;
        }

        /// <summary>Test hook: the counter let go at once, its window open.</summary>
        internal void CounterWindowNow()
        {
            SetMode(Mode.Counter);
            puppet.MoveScale = 0f;
            CounterTo(CounterPhase.Defense, "ParryCounterDefense");
        }

        private void CounterTo(CounterPhase phase, string clip)
        {
            counterPhase = phase;
            counterPhaseAt = modeTime;
            puppet.Play(clip);
        }

        private bool InCounterWindow => mode == Mode.Counter && counterPhase == CounterPhase.Defense && PhaseTime <= DefenseWindow;

        /// <summary>
        /// The player's sword meets the counter window, as ParryCounterDefenseState.Parried: an accurate parry,
        /// chi, a knock back with the counter clip, and the attacker takes the counter as internal injury
        /// (chargeParryDealer, scaled 0.75 for an attack that could be parried).
        /// </summary>
        private void Countered(EffectHitData data)
        {
            PlayRouter(accurateRouter, data);
            GainChi(CounterChi);
            ResetJumpAndDash();
            var player = Player.i;
            // An arrow countered from afar is answered as a swing is: the counter injury and 奉還玉 reach the
            // shooter too (only what cannot be blocked, the talisman and blasts, goes past the counter)
            bool afar = FromAfar(data.dealer);
            float injury = CounterInjury;
            float moved = TransferOnCounter();
            injury += moved;
            if (moved > 0f)
            {
                Rec($"TRANSFER moved {moved:F0}");
            }
            if (afar)
            {
                Plugin.Log.LogInfo($"[HubYi] {Time.time:F2} COUNTER from afar: {data.dealer.name} at {Mathf.Abs(player != null ? player.transform.position.x - transform.position.x : 0f):F0}");
            }
            if (player != null && injury > 0f && !player.health.IsDead)
            {
                player.health.ReceiveRecoverableDamage(injury);
            }
            Rec(afar ? "COUNTER afar" : "COUNTER");
            counteredAt = Time.time;
            counteredAnim = player != null ? player.animator.GetCurrentAnimatorStateInfo(0).shortNameHash : 0;
            Plugin.Log.LogInfo($"[HubYi] {Time.time:F2} COUNTER injury={injury:F1} (奉還玉 moved {moved:F0}, Yi hp={hp:F0} internal={internalInjury:F0}) player hp={player?.health.CurrentHealthValue:F0} chi={chi}");
            KnockBack(CounterKnock, 0f, "ParryCounterDeflectAttack");
            multiCounter = true;
        }

        private int CounterChi
        {
            get
            {
                var st = Player.i != null ? Player.i.FindState(PlayerStateType.ParryCounterDefense) as ParryCounterDefenseState : null;
                return st != null && st.parryCounterGainPower != null ? (int)st.parryCounterGainPower.Value : 1;
            }
        }

        private float CounterInjury
        {
            get
            {
                var dealer = Player.i != null ? Player.i.chargeParryDealer : null;
                return dealer != null ? dealer.FinalValue * 0.75f : 0f;
            }
        }

        // ---- Heal ----

        /// <summary>The player's potion heal as a share of the player's health, applied to ScaleHp.</summary>
        private float HealAmount
        {
            get
            {
                var player = Player.i;
                if (player == null || player.potion == null)
                {
                    return 0f;
                }
                return player.potion.healAmountData.Value / player.health.maxHealth.Value * ScaleHp;
            }
        }

        private bool CanHeal => potions > 0 && hp < MaxHp * 0.5f;

        // One break away to drink per potion: a boss that keeps running to drink is no fight
        private bool healEscapeUsed;

        /// <summary>Far enough to drink at once (play: a coin toss here let him close in again and never drink).</summary>
        private const float HealFar = 180f;

        /// <summary>After the break away made for it, the drink needs only this much room (the escape ends near 160).</summary>
        private const float HealAfterEscapeMin = 120f;

        /// <summary>The break away was made to drink: the next decision drinks if it can.</summary>
        private bool healAfterEscape;

        /// <summary>Drinks when there is room: far from the player, or right after breaking away for it; never into an attack.</summary>
        private bool HealsNow(float dist, float dx, PlayerStateType ps)
        {
            bool after = healAfterEscape;
            healAfterEscape = false;
            if (!CanHeal || IsThreat(ps) || dist < (after ? HealAfterEscapeMin : HealFar))
            {
                return false;
            }
            if (HomingOut)
            {
                healAfterEscape = after;
                return WaitsForHoming(dist);
            }
            // A charge held near: out of the slash's reach first, then the drink
            if (ChargeNearDrink(dist))
            {
                healAfterEscape = after;
                Think($"no drink at {dist:F0}: the charge first");
                return ClearsCharge(dist, dx, DrinkChargeSafe);
            }
            // The blast on its way would cut the drink (play 2026-12-25: begun 0.29 s before it)
            float blastIn = detonateFrom + DetonateBlastAt - Time.time;
            if (TalismanOnMe && blastIn > 0f && blastIn < HealDone / QuickHealSpeed + 0.05f)
            {
                healAfterEscape = after;
                Think($"no drink: the blast comes in {blastIn:F2}");
                return false;
            }
            Think($"drink at {dist:F0}{(after ? " after the break away" : "")}");
            StartHeal();
            return true;
        }

        private void StartHeal()
        {
            SetMode(Mode.Heal);
            puppet.MoveScale = 0f;
            puppet.Animator.speed = QuickHealSpeed;
            puppet.Play("Heal");
        }

        /// <summary>Drinks at the clip's Done, as PlayerDrinkPotionState; a hit before that keeps the potion.</summary>
        private void StepHeal()
        {
            if (modeTime < HealDone / QuickHealSpeed)
            {
                return;
            }
            potions--;
            healEscapeUsed = false;
            float amount = HealAmount;
            // PlayerHealth.TakeHeal: the heal clears internal injury first
            internalInjury = Mathf.Max(0f, internalInjury - amount);
            hp = Mathf.Min(MaxHp, hp + amount);
            // PlayerHealth.TakeHeal plays the heal glow on the second animator layer
            if (puppet.Animator.layerCount > 1)
            {
                puppet.Animator.Play("PlayerEffect Healing", 1, 0f);
            }
            Plugin.Log.LogInfo($"[HubYi] {Time.time:F2} HEAL +{amount:F0} hp={hp:F0} potions={potions}");
            ToIdle(0.1f);
        }
    }
}
