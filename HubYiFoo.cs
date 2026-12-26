using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace NineSolsMemoryPractice
{
    /// <summary>
    /// The talisman in the charge style (收放自如), by PlayerFooAttackState and PlayerFooExplodeState: a palm dash
    /// (on the ground) or palm (in the air) needs one chi; a palm that lands sticks a talisman on the player, and
    /// holding on charges it one level at each of the charge clip's commit events, up to the chi there is. Letting
    /// go detonates it at that level (an explosion the player cannot parry); letting go before the first level,
    /// or being interrupted, drops the talisman and spends one chi; holding through the whole clip loses all chi.
    /// The boss stands still while it charges: hitting it then knocks the talisman off. A player who closes in
    /// and swings while it charges makes it let go at the level it has.
    /// Chi comes from parries, one each, up to the player's own limit.
    /// </summary>
    internal partial class HubYi
    {
        private enum FooPhase { Dash, Hit, Charge, Release, Recovery }

        // Animation event times of the clips (AnimationDone tags: 0 Done, 1 Break, 4 CanMove, 5 Committed)
        private const float InitDashDone = 0.333f;
        private const float HitBreak = 0.333f;
        private const float HitDone = 0.5f;
        private const float AirPalmBreak = 0.5f;
        // The real player's palm dash goes on after its long hit box touches and sticks its talisman 23 short of
        // the boss (talisman test, frame log): the boss's dash stops there, so it neither sticks from on top of
        // the player (its sticking comes three frames after the touch) nor runs into a player it missed
        private const float PalmStopGap = 23f;
        private const float AirPalmDone = 0.583f;
        // FooCharging: a level at each Committed event, Done at the end; FooChargeExplodeAll: Break
        private static readonly float[] ChargeCommits = { 0.25f, 0.45f, 0.65f, 0.85f, 1.05f };
        private const float ChargeClipEnd = 1.583f;
        private const float ReleaseBreak = 0.067f;
        /// <summary>
        /// The explosion by level. The player's own numbers (80, 160, 256, 320, 512) are made for bosses with
        /// thousands of health. Eigong's talisman hits for about 115 (55 x 1.2 in the memories x 1.75) after 1.33 s
        /// or more of wind-up; Yi's palm comes in 0.33 s, holds the player 0.5 s and always goes off once it sticks,
        /// so only the fifth level is as strong as hers. The first is a swing's: the charged slash (80) takes 1.5 s to
        /// hold, the palm nothing. Each chi more adds 20, as the sword wave's two add 40.
        /// </summary>
        private static readonly float[] FooDamage = { 40f, 60f, 80f, 100f, 120f };
        private const float RecoveryLength = 0.2f;
        /// <summary>A player this close who swings makes the charge let go early.</summary>
        private const float EarlyReleaseRange = 110f;

        private FooPhase fooPhase;
        private bool fooAir;
        /// <summary>The level the boss means to release at; 0 lets go of the button after the palm.</summary>
        private int fooLevel;
        private int chargeCount;
        private bool fooExploding;
        private float fooPhaseAt;
        private float chi;
        private GameObject talisman;
        private GameObject[] chiDots;
        private SoundPlayer fooChargeSfx;
        private Animator talismanAnim;
        /// <summary>The talisman in the hand during the palm (PlayerSprite/Effect_Foo/FOO).</summary>
        private GameObject fooHand;
        private readonly System.Collections.Generic.List<GameObject> palmDealers = new System.Collections.Generic.List<GameObject>();

        /// <summary>Test runs take screenshots of the talisman sticking and exploding.</summary>
        internal static bool TestShots;

        private float ChiMax => Player.i != null ? Player.i.chiContainer.MaxValueInt : 5f;

        /// <summary>A talisman is out: the palm, its charge or its explosion is not over.</summary>
        internal bool FooPending => mode == Mode.Foo || talisman != null;

        /// <summary>Talisman parts: the palm's dealer on the clip-toggled Foo hit boxes, the hand talisman, the chi
        /// dots and the charge sound.</summary>
        private void BuildFoo(Transform rig)
        {
            // The dash on the ground switches on FooInit, the palm in the air Foo
            foreach (var path in new[] { "HitBoxManager/FooInit", "HitBoxManager/Foo" })
            {
                // The talisman palm cannot be parried, only dodged or rolled from
                var d = AddDealer(rig, path, 0f, false);
                if (d != null)
                {
                    d.name = "YiPalm";
                    palmDealers.Add(d);
                }
            }
            fooHandAnimated = rig.Find("PlayerSprite/Effect_Foo/FOO")?.gameObject;
            fooHand = CopyHand(fooHandAnimated);
            gameObject.AddComponent<HandBeforeSkin>().Owner = this;
            chiDots = new[] { "D1", "D2", "D3", "D4", "D5" }.Select(n => rig.Find("PlayerSprite/Effect_Foo/FooDots/" + n)?.gameObject).ToArray();
            fooChargeSfx = rig.GetComponentsInChildren<SoundPlayer>(true).FirstOrDefault(sp => sp.SoundName == "Player_SFX_FooCharge");
            Plugin.Log.LogInfo($"[HubYi] talisman: palms={palmDealers.Count} hand={fooHand != null} dots={chiDots.Count(d => d != null)} chargeSfx={fooChargeSfx != null}");
        }

        /// <summary>A parry, accurate or late, gives one chi (PlayerParryState).</summary>
        private void GainChi(float amount = 1f)
        {
            chi = Mathf.Min(ChiMax, chi + amount);
        }

        private bool CanFoo => chi >= 1f && talisman == null;

        /// <summary>The level a palm of his own choosing means to release at, up to the chi there is: one that sticks always goes off.</summary>
        private int PickFooLevel()
        {
            return YiRandom.Range(1, (int)chi + 1);
        }

        /// <summary>Starts the palm; level = the charge to release a talisman that sticks at, 0 for none.</summary>
        private void StartFoo(bool air, int level)
        {
            fooAir = air;
            airPalmed |= air;
            fooLevel = level;
            fooExploding = false;
            fooPhase = FooPhase.Dash;
            queue.Clear();
            ClearAttack();
            SetMode(Mode.Foo);
            fooPhaseAt = 0f;
            // The clips' own movement, as PlayerFooAttackState lets the animation move the player
            puppet.MoveScale = 1f;
            SetAttackDir();
            puppet.Play(air ? "FooAttack" : "FooAttackInitDash");
            ShowHand(true);
            Plugin.Log.LogInfo($"[HubYi] {Time.time:F2} talisman palm {(air ? "air" : "dash")} level={level} chi={chi:F0}");
        }

        private void StepFoo(float dx)
        {
            float t = modeTime - fooPhaseAt;
            switch (fooPhase)
            {
                case FooPhase.Dash:
                    if (fooAir)
                    {
                        if (t >= AirPalmBreak && talisman != null && fooLevel > 0 && chi > 0f)
                        {
                            StartCharge();
                        }
                        else if (t >= AirPalmDone)
                        {
                            EndFoo();
                        }
                    }
                    else
                    {
                        var pl = Player.i;
                        float ahead = pl != null ? (pl.transform.position.x - transform.position.x) * puppet.Facing : -1f;
                        if (puppet.MoveScale > 0f && ahead >= 0f && ahead < PalmStopGap)
                        {
                            HoldPalm($"at {ahead:F0}");
                        }
                        if (t >= InitDashDone)
                        {
                            EndFoo();
                        }
                    }
                    break;
                case FooPhase.Hit:
                    if (t >= HitBreak && fooLevel > 0 && chi > 0f && talisman != null)
                    {
                        StartCharge();
                    }
                    else if (t >= HitDone)
                    {
                        EndFoo();
                    }
                    break;
                case FooPhase.Charge:
                    while (chargeCount < ChargeCommits.Length && t >= ChargeCommits[chargeCount])
                    {
                        chargeCount++;
                        ShowDots(Mathf.Min(chargeCount, (int)chi));
                    }
                    if (t >= ChargeClipEnd)
                    {
                        // Held through the whole clip: all the chi is lost
                        chi = 0f;
                        EndFoo();
                    }
                    else if (chargeCount >= Mathf.Min(fooLevel, (int)chi) && chargeCount > 0)
                    {
                        Release();
                    }
                    // 無懼玉: a swing cannot interrupt the charge, so it is no reason to let go early
                    else if (!EndureJade && chargeCount > 0 && Mathf.Abs(dx) < EarlyReleaseRange && IsThreat(Player.i.CurrentStateType))
                    {
                        Think($"talisman: early release at level {chargeCount}");
                        Release();
                    }
                    break;
                case FooPhase.Release:
                    if (t >= ReleaseBreak)
                    {
                        Detonate();
                        fooPhase = FooPhase.Recovery;
                        fooPhaseAt = modeTime;
                        puppet.Play(Airborne ? "FooExplodeRecoveryInAir" : "FooExplodeRecovery");
                    }
                    break;
                case FooPhase.Recovery:
                    if (t >= RecoveryLength)
                    {
                        EndFoo();
                    }
                    break;
            }
        }

        /// <summary>PlayerFooExplodeState in the charge style: the charge clip, with the chi shown as dots.</summary>
        private void StartCharge()
        {
            fooPhase = FooPhase.Charge;
            fooPhaseAt = modeTime;
            chargeCount = 0;
            puppet.MoveScale = 1f;
            puppet.Play("FooCharging");
            fooChargeSfx?.Play();
            ShowDots(0);
        }

        /// <summary>The button let go after a level: the release clip, then the detonation at its Break.</summary>
        private void Release()
        {
            fooPhase = FooPhase.Release;
            fooPhaseAt = modeTime;
            fooChargeSfx?.Stop(0.2f);
            puppet.Play("FooChargeExplodeAll");
        }

        private void ShowDots(int n)
        {
            if (chiDots == null)
            {
                return;
            }
            for (int i = 0; i < chiDots.Length; i++)
            {
                chiDots[i]?.SetActive(i < n);
            }
        }

        private bool handShown;
        private GameObject fooHandAnimated;
        private SpriteRenderer handFrom, handTo;

        /// <summary>The hand talisman's copy, skinned to the animated talisman's bones (null: no talisman).</summary>
        private GameObject CopyHand(GameObject animated)
        {
            if (animated == null)
            {
                return null;
            }
            animated.SetActive(false);
            var copy = Instantiate(animated, animated.transform.parent);
            copy.name = "YiHandTalisman";
            var skin = copy.GetComponents<MonoBehaviour>().FirstOrDefault(m => m.GetType().Name == "SpriteSkin");
            var src = animated.GetComponents<MonoBehaviour>().FirstOrDefault(m => m.GetType().Name == "SpriteSkin");
            if (skin != null && src != null)
            {
                var s = Traverse.Create(src);
                var d = Traverse.Create(skin);
                d.Field("m_RootBone").SetValue(s.Field("m_RootBone").GetValue());
                d.Field("m_BoneTransforms").SetValue(s.Field("m_BoneTransforms").GetValue());
            }
            handFrom = animated.GetComponent<SpriteRenderer>();
            handTo = copy.GetComponent<SpriteRenderer>();
            return copy;
        }

        /// <summary>
        /// Gives the hand talisman its frame after the body's animation but before the game bends the sprites
        /// (SpriteSkinUpdateHelper, order -1). Set after it, the new frame would be drawn with the vertices bent
        /// for the old one: huge white beams across the screen, for a single frame.
        /// </summary>
        [DefaultExecutionOrder(-10)]
        private class HandBeforeSkin : MonoBehaviour
        {
            internal HubYi Owner;

            private void LateUpdate()
            {
                Owner?.KeepHand();
            }
        }

        /// <summary>The shown talisman takes the animated one's frame (called by HandBeforeSkin).</summary>
        private void KeepHand()
        {
            if (handShown && handFrom != null && handTo != null)
            {
                handTo.sprite = handFrom.sprite;
                handTo.color = handFrom.color;
            }
        }

        /// <summary>
        /// The hand talisman: the player shows it from the palm to the next idle. On the boss's copy the body's
        /// animation switches it off every frame (what keeps it on for the player is not in the clips), and
        /// switched back on each frame its SpriteSkin never bends it onto the hand: it sits at the feet behind
        /// the body. So the palm shows a copy the animation does not know by name, bent by the same bones, which
        /// KeepHand gives the animated talisman's frame each frame.
        /// </summary>
        private void ShowHand(bool on)
        {
            handShown = on;
            if (fooHand == null)
            {
                return;
            }
            fooHand.SetActive(on);
            if (on)
            {
                foreach (var ps in fooHand.GetComponentsInChildren<ParticleSystem>(true))
                {
                    ps.Play(false);
                }
            }
        }

        /// <summary>
        /// The ground palm dash stops where it is, just short of the player: the talisman sticks there or not
        /// (after the parry check), as the real player's does.
        /// </summary>
        private void HoldPalm(string why)
        {
            if (mode != Mode.Foo || fooPhase != FooPhase.Dash || fooAir || talisman != null || puppet.MoveScale == 0f)
            {
                return;
            }
            puppet.MoveScale = 0f;
            Think($"palm dash held {why}");
        }

        /// <summary>The palm met the player and the hit was not parried or dodged: the talisman sticks.</summary>
        private void PalmLanded()
        {
            if (mode != Mode.Foo || fooPhase != FooPhase.Dash || talisman != null)
            {
                return;
            }
            StickTalisman();
            // 定身玉
            FreezeOnStick();
            // The hit clip carries on past the player, as the real player's does
            puppet.MoveScale = 1f;
            if (pattern == Pattern.RollPunish)
            {
                patternFooLanded = true;
            }
            if (!fooAir)
            {
                // PlayerFooAttackState.InitDashHitEnemy: the dash stops into the hit clip
                fooPhase = FooPhase.Hit;
                fooPhaseAt = modeTime;
                puppet.Play("FooAttackHit");
            }
        }

        /// <summary>
        /// PlayerFooExplodeState.ExplodeCharge: the charged levels, no more than the chi, are spent and set the
        /// level; the explosion hits where the talisman is with Yi's own damage for that level (FooDamage), and
        /// nothing can parry it.
        /// </summary>
        private void Detonate()
        {
            int level = Mathf.Min(chargeCount, (int)chi);
            if (level <= 0 || talisman == null)
            {
                return;
            }
            fooExploding = true;
            Rec($"talisman explodes lv{level}");
            chi -= level;
            float dmg = FooDamage[level - 1];
            bool ultimate = Player.i != null && Player.i.mainAbilities.FooExplodeConsecutiveStyleUpgrade.IsActivated;
            // FooDeposit.Explode: the fifth level's look needs the upgrade, else the fourth's
            int look = level == 5 && !ultimate ? 4 : level;
            var pos = talisman.transform.position;
            var prefab = DepositPrefab();
            if (prefab != null && prefab.explodeEffectPlayer != null && prefab.explodeEffectPlayer.EmitPoolObject != null)
            {
                var fx = Instantiate(prefab.explodeEffectPlayer.EmitPoolObject.gameObject, pos, Quaternion.identity);
                // Its sounds play through the boss's emitter
                puppet.HookSound(fx);
                fx.SetActive(true);
                fx.GetComponent<Animator>()?.Play("Lv" + look, 0, 0f);
                Destroy(fx, 4f);
            }
            var go = new GameObject("YiFooExplode");
            go.SetActive(false);
            go.layer = LayerMask.NameToLayer("EffectDealer");
            go.transform.SetParent(transform, true);
            go.transform.position = pos;
            var box = go.AddComponent<BoxCollider2D>();
            box.size = new Vector2(60f, 60f);
            box.isTrigger = true;
            MakeDealer(go, box, dmg, false);
            go.SetActive(true);
            Destroy(go, 0.15f);
            StartCoroutine(OpenRollingPlayer(0.15f));
            if (TestShots)
            {
                StartCoroutine(ShotLater("hubyi_foo_explode", 0.1f));
            }
            Plugin.Log.LogInfo($"[HubYi] {Time.time:F2} talisman explodes lv{level} dmg={dmg:F0} chi left={chi:F0}");
            RemoveTalisman(false);
        }

        private static readonly AccessTools.FieldRef<Health, EffectReceiver[]> HealthReceivers =
            AccessTools.FieldRefAccess<Health, EffectReceiver[]>("receivers");

        /// <summary>
        /// The detonation is not rolled away from (only breaking the move that sets it off stops it): while the
        /// blast is out, a player in its roll (PlayerRollState switches the receivers off) has them switched back
        /// on, and off again after if still in the roll. A swing of Yi's landing in that 0.15 s lands too.
        /// </summary>
        private IEnumerator OpenRollingPlayer(float time)
        {
            var p = Player.i;
            var all = p != null && p.health != null ? HealthReceivers(p.health) : null;
            if (all == null)
            {
                yield break;
            }
            var opened = new List<EffectReceiver>();
            for (float until = Time.time + time; Time.time < until; )
            {
                if (p.IsDodgeAttack)
                {
                    foreach (var r in all)
                    {
                        if (r != null && r.CanDisable && !r.enabled)
                        {
                            r.enabled = true;
                            opened.Add(r);
                            Plugin.Log.LogInfo($"[HubYi] {Time.time:F2} the blast opens the rolling player ({r.name})");
                        }
                    }
                }
                yield return null;
            }
            if (p.IsDodgeAttack)
            {
                foreach (var r in opened)
                {
                    if (r != null)
                    {
                        r.enabled = false;
                    }
                }
            }
        }

        private void EndFoo()
        {
            LeaveFoo();
            if (fooAir && Airborne)
            {
                ResumeFall();
            }
            else
            {
                ToIdle(0.3f, fooPhase == FooPhase.Dash ? "RunBreak" : "Idle");
            }
        }

        /// <summary>PlayerFooAttackState.OnStateExit, also when a hit interrupts: without a detonation the palm's
        /// chi is spent and the talisman drops off.</summary>
        private void LeaveFoo()
        {
            if (!fooExploding)
            {
                chi = Mathf.Max(0f, chi - 1f);
                Plugin.Log.LogInfo($"[HubYi] {Time.time:F2} talisman let go without exploding, chi left={chi:F0}");
            }
            fooExploding = true;
            RemoveTalisman(true);
            fooChargeSfx?.Stop(0.2f);
            ShowDots(0);
            ShowHand(false);
        }

        /// <summary>Back to falling after an air palm, as the jump goes on from there.</summary>
        private void ResumeFall()
        {
            SetMode(Mode.Air);
            vel = Vector2.zero;
            jumpPhase = JumpPhase.Falling;
            acted = true;
            airAction = null;
            segment = null;
            moveHash = 0;
            puppet.MoveScale = 0f;
            puppet.Play("Fall");
        }

        private static FooDeposit depositPrefab;

        private static FooDeposit DepositPrefab()
        {
            if (depositPrefab == null)
            {
                depositPrefab = Resources.FindObjectsOfTypeAll<FooDeposit>().FirstOrDefault(d => !d.gameObject.scene.IsValid());
            }
            return depositPrefab;
        }

        /// <summary>A copy of the game's talisman, without its scripts, stuck on the player's body.</summary>
        private void StickTalisman()
        {
            var prefab = DepositPrefab();
            var player = Player.i;
            if (prefab == null || player == null)
            {
                Plugin.Log.LogWarning("[HubYi] no talisman prefab");
                return;
            }
            var anchor = player.CenterAnchor != null ? player.CenterAnchor : player.transform;
            talisman = Instantiate(prefab.gameObject);
            talisman.SetActive(false);
            foreach (var mb in talisman.GetComponentsInChildren<MonoBehaviour>(true).Where(m => m is FooDeposit || m is PoolObject))
            {
                DestroyImmediate(mb);
            }
            talisman.name = "YiTalisman";
            talisman.transform.SetParent(anchor, false);
            talisman.transform.localPosition = Vector3.zero;
            talisman.SetActive(true);
            talismanAnim = talisman.GetComponentInChildren<Animator>(true);
            if (talismanAnim != null)
            {
                talismanAnim.gameObject.SetActive(true);
                talismanAnim.Play("FoocharmSprite_stick", 0, 0f);
            }
            // The game's sound for a talisman stuck on the player, from the boss who does it in the story
            PlaySfx("EnemySFX_YiGong_FooAttached");
            Plugin.Log.LogInfo($"[HubYi] {Time.time:F2} talisman sticks on the player");
            if (TestShots)
            {
                StartCoroutine(ShotLater("hubyi_foo_stick", 0.15f));
            }
        }

        private void RemoveTalisman(bool expire)
        {
            if (talisman == null)
            {
                return;
            }
            if (expire && talismanAnim != null && talismanAnim.isActiveAndEnabled)
            {
                talismanAnim.Play("FoocharmSprite_remove", 0, 0f);
                Destroy(talisman, 0.3f);
            }
            else
            {
                Destroy(talisman);
            }
            talisman = null;
            talismanAnim = null;
        }

        /// <summary>A hit the palm or the kick made: DamageReceiver applies it after its parry and facing checks.</summary>
        [HarmonyPatch(typeof(DamageReceiver), nameof(DamageReceiver.ApplyDelayDamage))]
        private static class PalmPatch
        {
            private static void Postfix(DamageDealer damageDealer, bool __result)
            {
                var boss = Current;
                if (!__result || boss == null || damageDealer == null)
                {
                    return;
                }
                // The kick bounces off whatever it met (the damage it did has made the player invincible by now)
                if (damageDealer.gameObject == boss.kickDealer)
                {
                    boss.KickLanded();
                    return;
                }
                var player = Player.i;
                if (!boss.palmDealers.Contains(damageDealer.gameObject) || player == null || player.health.IsInvincible || player.health.IsDead)
                {
                    return;
                }
                boss.PalmLanded();
            }
        }
    }
}
