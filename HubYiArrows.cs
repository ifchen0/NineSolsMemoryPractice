using System.Collections;
using System.Linq;
using HarmonyLib;
using RCGFSM.Projectiles;
using UnityEngine;

namespace NineSolsMemoryPractice
{
    /// <summary>
    /// The player's homing arrow (追蹤箭) chases Yi. In the game its "Monster Sensor" (a circle of 200 around the
    /// arrow, on PhysicsBody) hands each Actor it meets to PlayerArrowProjectileFollower.ChaseMonsterTarget, which
    /// takes only a MonsterBase: Yi is neither, so the arrow is pointed at him here, under the same rule.
    /// </summary>
    internal partial class HubYi
    {
        /// <summary>
        /// The sensor's radius on the 追蹤箭 Lv3, as measured. The sensor is not a child of the arrow, so the
        /// circle is taken around the arrow itself.
        /// </summary>
        private const float ArrowSenseRadius = 200f;

        private Transform arrowTarget;

        /// <summary>
        /// Whether the arrow the player shoots now is stopped by a parry: only the homing one (追蹤箭) is; the
        /// first two (穿雲箭 and the exploding arrow) go through it, as in the game. This is the bow in hand: an
        /// arrow that hits is judged by itself (IsHomingArrow), as the bow may have been changed since.
        /// </summary>
        private static bool ArrowParriable
        {
            get
            {
                var w = Player.i != null && Player.i.weaponDataCollection != null ? Player.i.weaponDataCollection.currentWeapon : null;
                return w != null && w.name.Contains("追蹤");
            }
        }

        /// <summary>
        /// Whether a parry stops the last arrow shot: by the bow in hand as it leaves, which may have been changed
        /// since. The bow can be changed in the shot too, and until the arrow leaves it is the new bow's.
        /// </summary>
        private bool shotParriable;

        /// <summary>The same for the exploding arrow, whose blast stays where it ends.</summary>
        private bool shotExploding;

        /// <summary>From the shot's start to the arrow leaving the bow.</summary>
        private const float ArrowLeavesAt = 0.3f;

        /// <summary>Each frame of a shot until its arrow leaves: the bow in hand, for the answers and the prediction.</summary>
        private void NoteBow()
        {
            shotParriable = ArrowParriable;
            shotExploding = !shotParriable && !PiercingInHand;
            if (threat == null || threat.Move != PMove.Arrow)
            {
                return;
            }
            for (int i = 0; i < threat.Wins.Count; i++)
            {
                var w = threat.Wins[i];
                w.Unblockable = !shotParriable;
                threat.Wins[i] = w;
            }
        }

        /// <summary>
        /// 穿雲箭 in hand: the counter stance is taken ahead for it. It hits 0.33 s after the shot starts from 150 as
        /// from 450 (test arrowcounter), so a fixed release meets it. The counter stops 追蹤箭 too, as every direct
        /// attack but the talisman, but that one flies 0.47-0.94 s and in a spread: an ordinary parry as it comes
        /// takes it. The exploding arrow hurts as the ground does (its blast) and nothing stops it.
        /// </summary>
        private static bool PiercingInHand
        {
            get
            {
                var w = Player.i != null && Player.i.weaponDataCollection != null ? Player.i.weaponDataCollection.currentWeapon : null;
                return w != null && w.name.Contains("穿雲");
            }
        }

        /// <summary>The exploding arrow's paralysing blast: environment damage, never parried nor countered.</summary>
        private static bool IsArrowBlast(EffectDealer d)
        {
            return d != null && (d.type & EffectType.BlueArrowParalyze) != 0;
        }

        /// <summary>A hit that came from afar: a projectile, or one of the player's arrows.</summary>
        private static bool FromAfar(EffectDealer d)
        {
            return d != null && (d.detailType == EffectDetailType.Ranged || IsPlayerArrow(d) || IsArrowBlast(d));
        }

        /// <summary>A hit of a 追蹤箭: the arrow that hit, whatever bow is in hand by now.</summary>
        private static bool IsHomingArrow(EffectDealer d)
        {
            return d != null && d.GetComponentInParent<PlayerArrowProjectileFollower>(true) != null;
        }

        /// <summary>A hit of 穿雲箭 (its shot's object is named for it).</summary>
        private static bool IsPiercingArrow(EffectDealer d)
        {
            for (var t = d.transform; t != null; t = t.parent)
            {
                if (t.name.Contains("穿雲"))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>A hit from one of the player's arrows (the arrow itself, or what it sets off).</summary>
        private static bool IsPlayerArrow(EffectDealer d)
        {
            if (d.detailType == EffectDetailType.PlayerArrow)
            {
                return true;
            }
            for (var t = d.transform; t != null; t = t.parent)
            {
                if (t.name.IndexOf("Arrow", System.StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return Player.i == null || !d.transform.IsChildOf(Player.i.transform);
                }
            }
            return false;
        }

        /// <summary>The middle of Yi's body, where the arrow flies to: the hurtbox's centre, kept while it is off.</summary>
        private Transform ArrowTarget
        {
            get
            {
                if (arrowTarget == null && hurtCol != null)
                {
                    var go = new GameObject("YiArrowTarget");
                    go.transform.SetParent(hurtCol.transform, false);
                    go.transform.localPosition = hurtCol.offset;
                    parts.Add(go);
                    arrowTarget = go.transform;
                }
                return arrowTarget;
            }
        }

        /// <summary>
        /// Auto test phase "arrows": each of the player's arrows shot at Yi; the homing one also facing away and
        /// from out of the sensor's reach. The log tells where the arrow went and what it hit.
        /// </summary>
        private static IEnumerator ArrowTest(HubYi boss, Player player)
        {
            Plugin.Log.LogInfo("[HubYi] ===== test phase arrows");
            var weapons = player.weaponDataCollection;
            var saved = weapons.current;
            var cases = new System.Collections.Generic.List<(PlayerAbilityData, string, float, bool)>();
            foreach (var w in weapons.currentAcquiredList.Where(w => w != null))
            {
                string tag = new string(w.name.Where(c => char.IsLetterOrDigit(c) && c < 128).ToArray());
                cases.Add((w, tag + "_toward", 150f, false));
                // Yi parrying as it comes: only the homing arrow is stopped
                cases.Add((w, tag + "_parry", 150f, false));
                if (w.name.Contains("追蹤"))
                {
                    cases.Add((w, tag + "_away", 150f, true));
                    cases.Add((w, tag + "_far", 400f, false));
                }
            }
            standStill = true;
            try
            {
                foreach (var (weapon, what, gap, away) in cases)
                {
                    weapons.SetCurrent(weapon);
                    if (Current != boss)
                    {
                        break;
                    }
                    boss.ToIdle(999f);
                    float w = Time.time;
                    while (player.CurrentStateType != PlayerStateType.Normal && Time.time - w < 3f)
                    {
                        yield return null;
                    }
                    yield return new WaitForSeconds(0.3f);
                    boss.hp = MaxHp;
                    boss.transform.position = new Vector3(player.transform.position.x + gap, boss.groundY, boss.transform.position.z);
                    player.Facing = away ? Facings.Left : Facings.Right;
                    for (int i = 0; i < 20 && player.ammo.Value < player.ammo.MaxValue; i++)
                    {
                        player.ammo.Gain();
                    }
                    yield return null;
                    Plugin.Log.LogInfo($"[HubYi] arrow test {what} start: Yi {gap:F0} away, player facing {(away ? "away" : "him")}");
                    float hp0 = boss.hp;
                    player.ChangeState(PlayerStateType.ShootArrow, true);
                    if (what.EndsWith("_parry"))
                    {
                        yield return new WaitForSeconds(0.2f);
                        boss.StartParry(player.transform.position.x - boss.transform.position.x);
                    }
                    boss.StartCoroutine(ShotLater($"hubyi_arrow_{what}", 0.6f));
                    yield return new WaitForSeconds(2.5f);
                    Plugin.Log.LogInfo($"[HubYi] arrow test {what} end: Yi hp {hp0:F0} -> {boss.hp:F0}");
                }
            }
            finally
            {
                standStill = false;
                if (saved != null)
                {
                    weapons.SetCurrent(saved);
                }
                boss.hp = MaxHp;
            }
        }

        /// <summary>Test runs: the boss neither reads the player nor picks moves, so a shot lands as it is aimed.</summary>
        private static bool standStill;

        [HarmonyPatch(typeof(PlayerArrowProjectileFollower), "Update")]
        private static class ArrowFollowPatch
        {
            private static void Prefix(PlayerArrowProjectileFollower __instance)
            {
                var yi = Current;
                if (yi == null)
                {
                    return;
                }
                var target = yi.ArrowTarget;
                if (target == null)
                {
                    return;
                }
                if (yi.mode == Mode.Dead)
                {
                    // Nothing left to chase: the arrow flies on as one that lost its monster
                    if (__instance.FollowTarget == target)
                    {
                        __instance.FollowTarget = null;
                    }
                    return;
                }
                if (__instance.FollowTarget != null || __instance.FollowActor != null)
                {
                    return;
                }
                var d = target.position - __instance.transform.position;
                d.z = 0f;
                if (d.sqrMagnitude <= ArrowSenseRadius * ArrowSenseRadius)
                {
                    __instance.FollowTarget = target;
                    if (!chasingArrows.Contains(__instance))
                    {
                        chasingArrows.Add(__instance);
                    }
                    Plugin.Log.LogInfo($"[HubYi] {Time.time:F2} homing arrow {__instance.name} chases Yi from {d.magnitude:F0}");
                }
                else
                {
                    looseHomingAt = Time.time;
                }
            }
        }
    }
}
