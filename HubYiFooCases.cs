using System;
using System.Collections;
using System.Collections.Generic;

namespace NineSolsMemoryPractice
{
    /// <summary>Test cases: Yi's talisman on a player standing still, at each level (FooDamage).</summary>
    internal partial class HubYi
    {
        private static IEnumerable<Case> FooCases()
        {
            for (int i = 1; i <= FooDamage.Length; i++)
            {
                int level = i;
                yield return new Case { Id = "T-01-" + level, Gap = 60f, YiChi = level, NoPursue = true, Input = (boss, player, run) => PalmAtLevel(boss, player, level), Watch = 2.4f, Check = r => Need((r.Has($"talisman explodes lv{level}"), "no explosion at the level"), (r.Has($"LANDED {FooDamage[level - 1]:F0}"), "not the level's damage")) };
            }
        }

        private static IEnumerator PalmAtLevel(HubYi boss, Player player, int level)
        {
            boss.Face(player.transform.position.x - boss.transform.position.x);
            boss.StartFoo(false, level);
            yield break;
        }
    }
}
