using HarmonyLib;
using UnityEngine;

namespace NineSolsMemoryPractice
{
    /// <summary>
    /// The player's talisman on the boss, by the game's own rules: as MonsterDecreasePostureReceiver does, a
    /// talisman receiver on the body is bound with FooAttachable.BindFooHitEvent, so the palm sticks a FooDeposit
    /// that FooManager explodes in whatever style the player uses. As MonsterBase.OnDeposit and OnExplode, the
    /// stick hits with the player's palm dealer and the explosion with the explode dealer.
    /// </summary>
    internal partial class HubYi
    {
        private FooAttachable playerFoo;
        private FxPlayer playerFooFx;
        // The talisman sits at the body's middle, as on the player (CenterAnchor)
        private Transform playerFooAnchor;
        private Collider2D playerFooBody;

        private void BuildPlayerFoo(Transform rig, string path)
        {
            var node = rig.Find(path);
            var deposit = DepositPrefab();
            var pool = deposit != null ? deposit.GetComponent<PoolObject>() : null;
            if (node == null || pool == null)
            {
                Plugin.Log.LogWarning($"[HubYi] player talisman not bound: body={node != null} deposit={pool != null}");
                return;
            }
            var go = new GameObject("YiFooReceiver");
            go.SetActive(false);
            go.layer = LayerMask.NameToLayer("EffectReceiver");
            go.transform.SetParent(node, false);
            var col = CopyShape(node.GetComponent<Collider2D>(), go);
            TrackShape(node.GetComponent<Collider2D>(), col);
            var er = go.AddComponent<EffectReceiver>();
            er.effectType = EffectType.FooEffect;
            er.groupTag = "";
            er.facingRule = FacingDetectionRule.IgnoreFacing;
            er.Owner = this;
            InitEvents(er);
            AccessTools.Field(typeof(EffectReceiver), "myCollider2D").SetValue(er, col);

            playerFooBody = col;
            playerFooAnchor = new GameObject("YiFooAnchor").transform;
            playerFooAnchor.SetParent(go.transform, false);
            SyncPlayerFooAnchor();

            // The talisman's emitter, as a monster's: emits the talisman prefab, which then follows the body.
            // Switched off, so it emits only when the palm sticks: FxPlayer.OnEnable would emit one at once
            var fxGo = new GameObject("YiFooFX");
            fxGo.SetActive(false);
            fxGo.transform.SetParent(go.transform, false);
            playerFooFx = fxGo.AddComponent<FxPlayer>();
            playerFooFx.enabled = false;
            playerFooFx.EmitPoolObject = pool;
            playerFooFx.clearFXPlayer = new System.Collections.Generic.List<FxPlayer>();
            playerFooFx.setPositionConstraint = playerFooAnchor;
            fxGo.SetActive(true);

            playerFoo = go.AddComponent<FooAttachable>();
            playerFoo.fooFXPlayer = playerFooFx;
            playerFoo.events = new FooAttachableEvents
            {
                depositEvent = new UnityEngine.Events.UnityEvent<EffectHitData>(),
                explodeEvent = new UnityEngine.Events.UnityEvent<ExplodeData>(),
                expiredEvent = new UnityEngine.Events.UnityEvent(),
            };
            playerFoo.BindFooHitEvent(er, er, d => mode != Mode.Dead && Time.time >= dodgeUntil && !ShieldStopsTalisman(d));
            playerFoo.events.depositEvent.AddListener(d =>
            {
                Plugin.Log.LogInfo($"[HubYi] {Time.time:F2} player talisman stuck");
                tradeAsked = false;
                TakeHit(new EffectHitData(Player.i.fooEffectDealer, er), true);
            });
            playerFoo.events.explodeEvent.AddListener(d =>
            {
                Plugin.Log.LogInfo($"[HubYi] {Time.time:F2} player talisman exploded lv{d._level}");
                // A roll keeps a talisman from sticking, never from going off
                TakeHit(new EffectHitData(d._dealer, d._receiver), true, true);
            });
            go.SetActive(true);
            parts.Add(go);
            Plugin.Log.LogInfo($"[HubYi] player talisman bound, emits {pool.name} canBePlayByFXplayer={pool.canBePlayByFXplayer}");
        }

        /// <summary>Keeps the talisman anchor at the middle of the body box, which the clips move.</summary>
        private void SyncPlayerFooAnchor()
        {
            if (playerFooAnchor != null && playerFooBody != null)
            {
                playerFooAnchor.localPosition = playerFooBody.offset;
            }
        }

        /// <summary>Health share under which a detonation of a talisman on the boss is answered.</summary>
        private const float DetonateHp = 0.4f;

        /// <summary>
        /// From the player entering the detonation to the blast: 0.75 s with real pad input (palm, then the
        /// talisman button held; holding it longer did not delay it).
        /// </summary>
        private const float DetonateBlastAt = 0.75f;

        /// <summary>When the player entered the detonation.</summary>
        private float detonateFrom = -9f;

        /// <summary>A talisman of the player's is stuck on the boss.</summary>
        /// <summary>The player's talisman palm (its ground or air box, HitBoxManager/FooInit or Foo).</summary>
        private static bool IsPlayerPalm(EffectDealer d)
        {
            var p = Player.i;
            return p != null && d != null && (d.name == "Foo" || d.name == "FooInit" || d == p.fooEffectDealer) && d.transform.IsChildOf(p.transform);
        }

        private bool TalismanOnMe => playerFoo != null && playerFoo.bindingFoo != null;

        /// <summary>
        /// The player sets off the talisman on a low boss. Nothing gets away from the blast, not even a roll: only
        /// a hit on the player before it cancels it (PlayerHurtState clears the talismans), and not with 無懼玉,
        /// which takes hits during the detonation as internal injury (PlayerHealth.ReceiveDamage). So without
        /// 無懼玉 and close enough to land a hit first, the hit; else the blast is taken.
        /// </summary>
        private void AnswerDetonate(float dx)
        {
            float dist = Mathf.Abs(dx);
            var p = Player.i;
            bool endures = p != null && p.mainAbilities.EndureFooExplodeJade.IsActivated;
            float left = detonateFrom + DetonateBlastAt - Time.time;
            // The hit has to land before the blast: the swing from close, the dash attack from further, each
            // only with the time for it (a jump attack or a kick is too slow)
            if (!endures && dist < DashAttackMax && LeadFor(dist) + 0.05f < left)
            {
                Think($"break the detonation at {dist:F0} ({left:F2}s left)");
                Face(dx);
                if (dist < ComboRange + 10f)
                {
                    Combo(1f);
                }
                else
                {
                    DashAttack(dist);
                }
                return;
            }
            Think($"the detonation cannot be broken{(endures ? " (無懼玉)" : "")} at {dist:F0} ({left:F2}s left)");
        }

        /// <summary>How often Yi stays and swings with a talisman just stuck on him, instead of getting away.</summary>
        private const float TradeBlastRate = 0.6f;

        /// <summary>From further the combo would not get to the player in time.</summary>
        private const float TradeBlastRange = 110f;

        /// <summary>The choice was made for the talisman on him: once each (the game uses one talisman object again).</summary>
        private bool tradeAsked;

        /// <summary>
        /// Out of the hurt of the palm that stuck: the blast comes whatever he does, about 0.9 s later, and the
        /// player stands there charging it. The combo takes that time (without 無懼玉 it even cancels the blast);
        /// always rolling away gave the player the full charge for free (play 2026-12-25: 10 of 11). Asked as he comes
        /// free of the hurt, whether or not the palm was read: only the read asked before, and coming too late it had him
        /// dodge the palm that was on him already (bot fights 2026-12-26: stayed 11 of 39).
        /// </summary>
        private bool TradesForBlast(float dx)
        {
            float dist = Mathf.Abs(dx);
            if (!TalismanOnMe || tradeAsked || Airborne || dist > TradeBlastRange || testGuard.HasValue)
            {
                return false;
            }
            tradeAsked = true;
            if (testPick == "notrade" || (testPick != "trade" && YiRandom.Value >= TradeBlastRate))
            {
                return false;
            }
            // The palm is answered with this
            if (seen == Read.GroundPalm || seen == Read.AirPalm)
            {
                seen = Read.None;
            }
            Think($"stays with the talisman on and swings at {dist:F0}");
            Face(dx);
            Combo(1f);
            return true;
        }

        /// <summary>A talisman of the player's still on the boss comes off with it.</summary>
        private void ExpirePlayerFoo()
        {
            if (playerFoo != null && playerFoo.bindingFoo != null)
            {
                playerFoo.bindingFoo.FooExpired();
            }
        }
    }
}
