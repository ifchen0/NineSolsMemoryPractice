using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using B = NineSolsMemoryPractice.FakePlayer.Button;

namespace NineSolsMemoryPractice
{
    /// <summary>
    /// Getting away ahead of two things that come too fast to be answered once seen (play 2026-12-25, 14 fights):
    /// the palm right after a swing of Yi's landed (9 of 22 talismans) or as he comes free of a hurt or a landing
    /// (7 of 22), and the full charge carried after him when he backs away from it (6 of 18 slashes). The way out
    /// is picked at random each time, and sometimes he stays, so that it is no habit to read.
    /// </summary>
    internal partial class HubYi
    {
        /// <summary>How often he leaves after a landed swing: with more swings to come, before the third, at the combo's end.</summary>
        private const float LeaveMidRate = 0.35f, LeaveThirdRate = 0.6f, LeaveEndRate = 0.7f;

        /// <summary>How often he leaves, or hits first, as he comes free of a hurt, the getting up or a landing.</summary>
        private const float LeaveFreeRate = 0.65f;

        /// <summary>At full ease the rates above are this much of themselves.</summary>
        private const float LeaveEase = 0.6f;

        /// <summary>From further the palm is seen coming, and the ordinary answer does.</summary>
        private const float LeaveRange = 130f;

        /// <summary>Coming free again this soon after leaving he does not leave again: no running away in a chain.</summary>
        private const float LeaveGap = 1.5f;

        /// <summary>A landed swing counts for this long (the third lands 0.35 s before its end).</summary>
        private const float LandedFor = 0.6f;

        private float landedAt = -99f;
        private float leftAt = -99f;

        /// <summary>A swing of his landed just now, and he has not decided on it yet.</summary>
        private bool JustLanded => Time.time - landedAt < LandedFor;

        /// <summary>The Break event of each swing's clip (seconds): from it on the player may roll, jump or palm out of the swing.</summary>
        private static readonly Dictionary<AnimationClip, float> breakTimes = new Dictionary<AnimationClip, float>();

        /// <summary>The swing playing is past its Break event (PlayerAttackState.CanDoMove).</summary>
        private bool SwingBreaks
        {
            get
            {
                var infos = puppet.Animator.GetCurrentAnimatorClipInfo(0);
                if (infos.Length == 0 || infos[0].clip == null || !puppet.IsPlaying(playing))
                {
                    return false;
                }
                var clip = infos[0].clip;
                if (!breakTimes.TryGetValue(clip, out float at))
                {
                    var e = clip.events.FirstOrDefault(x => (PlayerAnimationEventTag)x.intParameter == PlayerAnimationEventTag.Break);
                    at = e != null ? e.time : clip.length;
                    breakTimes[clip] = at;
                    Plugin.Log.LogInfo($"[HubYi] {playing} breaks at {at:F3} of {clip.length:F3}: " + string.Join(",", clip.events.Select(x => $"{x.functionName}:{x.time:F3}:{x.intParameter}")));
                }
                return puppet.Animator.GetCurrentAnimatorStateInfo(0).normalizedTime * clip.length >= at;
            }
        }

        /// <summary>From NextAttack and out of a combo's last swing: a swing landed, and the palm may answer it.</summary>
        private bool LeavesLanded()
        {
            if (!JustLanded || Player.i == null)
            {
                return false;
            }
            landedAt = -99f;
            float rate = queue.Count == 0 ? LeaveEndRate : queue.Peek() == "Attack3" ? LeaveThirdRate : LeaveMidRate;
            return LeavesPalm(Player.i.transform.position.x - transform.position.x, "after the landed swing", rate, false);
        }

        /// <summary>As he comes free of a hurt, the getting up or a landing, close to a player who can palm.</summary>
        private bool LeavesFree(string why)
        {
            if (Player.i == null || Time.time - leftAt < LeaveGap)
            {
                return false;
            }
            return LeavesPalm(Player.i.transform.position.x - transform.position.x, why, LeaveFreeRate, true);
        }

        /// <summary>
        /// Away from the palm the player may throw now, one of the ways that fit: a roll through or back, a jump
        /// back or over, or (coming free) a swing first. False when he stays, or something else is to be answered.
        /// </summary>
        private bool LeavesPalm(float dx, string why, float rate, bool maySwing)
        {
            float dist = Mathf.Abs(dx);
            // Tests: "palm" always leaves, "palm:way" that way
            bool forced = testPick != null && testPick.StartsWith("palm") && testPick != "palmdodge";
            if (Airborne || dist >= LeaveRange || !PalmPossible(dist) || PlayerDown(Player.i) || ArrowsChasing || healAfterEscape
                || (seen != Read.None && seen != Read.Open && seen != Read.Whiff) || testGuard.HasValue || (testPick != null && !forced)
                || (!forced && YiRandom.Value >= rate * Mathf.Lerp(1f, LeaveEase, Ease)))
            {
                return false;
            }
            int back = dx > 0f ? -1 : 1;
            bool room = !WallWithin(back, 80f) && !RetreatedRecently;
            var ways = new List<string>();
            if (RollCooled && dist < PalmRollThroughMax)
            {
                ways.Add("roll through");
            }
            if (RollCooled && room)
            {
                ways.Add("roll back");
            }
            if (room)
            {
                ways.Add("jump back");
            }
            if (dist < 100f)
            {
                ways.Add("jump over");
            }
            if (maySwing && dist < ComboRange + 10f)
            {
                ways.Add("swing first");
            }
            if (forced && testPick.StartsWith("palm:"))
            {
                ways.RemoveAll(w => w != testPick.Substring(5));
            }
            if (ways.Count == 0)
            {
                return false;
            }
            string way = ways[YiRandom.Range(0, ways.Count)];
            leftAt = Time.time;
            queue.Clear();
            if (InPattern)
            {
                EndPattern("the palm feared");
            }
            Think($"{way} {why}, a palm possible, at {dist:F0}");
            Face(dx);
            switch (way)
            {
                case "roll through":
                    RollThrough(dx);
                    break;
                case "roll back":
                    lastRetreatAt = Time.time;
                    puppet.Facing = back;
                    StartMove("Dash", 1f, 0.15f, true);
                    break;
                case "jump back":
                    lastRetreatAt = Time.time;
                    StartAir(new AirPlan { Name = "JumpBack", Steer = Steer.Away, AirJumpAt = 0.3f, FaceBack = true, After = 0.15f });
                    break;
                case "jump over":
                    StartAir(new AirPlan { Name = "JumpOver", Steer = Steer.Over, AirJumpAt = 0.35f, FaceBack = true, After = 0.15f });
                    break;
                default:
                    Combo(0.3f + YiRandom.Value * 0.7f);
                    break;
            }
            return true;
        }

        // ---- The full charge carried after him ----

        /// <summary>Seconds between two decisions on the same charge coming after him.</summary>
        private const float MeetChargeGap = 0.4f;

        private float meetChargeAt = -99f;

        /// <summary>The answers by the charge's timing are on: in play, and in the tests of the charge coming after him.</summary>
        private static bool ChargePickFree => testPick == null || testPick.StartsWith("meet");

        /// <summary>
        /// Backing away from a full charge with the player coming after him: walking is slower than the player's
        /// run, jump or roll, and the roll back was kept from him for 2 s after the last one though its cooldown is
        /// 1 s. A second roll back when it is ready, over the player, the kick into him, or, with none of them open,
        /// getting clear (GetsClear). Hit by the big sword from a run or a jump (test A-44): rolling back 0 of 14, over 0 of 7, the kick
        /// 0 of 7, walking 4 of 14; a parry held up for it 10 of 14, so there is none.
        /// </summary>
        private bool MeetsCharge(float dist, float dx)
        {
            var p = Player.i;
            bool forced = testPick != null && testPick.StartsWith("meet");
            float toward = -Mathf.Sign(dx) * p.Velocity.x;
            if (Airborne || dist >= ChargeSafe || (testPick != null && !forced) || toward < 60f || !ChargeShows(p) || ChargeFullIn(p) > 0.15f
                || Time.time - meetChargeAt < MeetChargeGap)
            {
                return false;
            }
            meetChargeAt = Time.time;
            var ways = new List<string>();
            if (RollCooled)
            {
                // At a wall the roll back turns into a parry, which the big sword goes through (test A-44: 10 of 14)
                if (!WallWithin(dx > 0f ? -1 : 1, 80f))
                {
                    ways.Add("roll back");
                    ways.Add("roll back");
                }
                if (dist <= BehindRollMax + 20f)
                {
                    ways.Add("roll through");
                }
            }
            // In the air only at a player on the ground: jumping in with it, the slash landed first (test A-44: over 5
            // of 5, the kick 8 of 11; at one running in neither was hit)
            if (p.IsOnGround)
            {
                ways.Add("jump over");
                ways.Add("jump over");
            }
            if (dist > 60f && dist < 170f && p.IsOnGround)
            {
                ways.Add("kick");
                ways.Add("kick");
            }
            // The run is slower than the player's (play 2026-12-25: hit 4 of 7): with nothing else left only
            if (ways.Count == 0 || testPick == "meet:get clear")
            {
                ways.Add("get clear");
            }
            if (forced && testPick.StartsWith("meet:"))
            {
                ways.RemoveAll(w => w != testPick.Substring(5));
                if (ways.Count == 0)
                {
                    return false;
                }
            }
            string way = ways[YiRandom.Range(0, ways.Count)];
            Think($"{way} from the full charge coming after him at {dist:F0}");
            switch (way)
            {
                case "roll back":
                    BackOff(dx, "the full charge", false);
                    return true;
                case "roll through":
                    RollThrough(dx);
                    return true;
                case "jump over":
                    Face(dx);
                    StartAir(OverChargePlan());
                    return true;
                case "kick":
                    Face(dx);
                    StartAir(KickPlan(dist));
                    return true;
                default:
                    // Begun here: handed back undone, the caller swung at the full charge instead (5 times in three plays)
                    if (WallWithin(dx > 0f ? -1 : 1, 80f))
                    {
                        return false;
                    }
                    GetsClear(dist, dx, ChargeSafe);
                    rollAwayUntil = Time.time + 0.8f;
                    return true;
            }
        }

        // ---- Cases ----

        private static IEnumerable<Case> LeaveCases()
        {
            // The palm right after a swing of his landed, and as he comes free
            yield return new Case { Id = "D-15", Gap = 60f, PlayerChi = true, Pick = "palm", Input = PalmAfterLanded, Watch = 2f, Check = r => Need((r.Has("after the landed swing"), "went on after the landed swing"), (!r.Stuck, "talisman stuck")) };
            yield return new Case { Id = "D-16", Gap = 60f, PlayerChi = true, Pick = "palm", Input = PalmAsFree("hurt"), Watch = 2f, Check = r => Need((r.Has("out of the hurt, a palm"), "stood there out of the hurt"), (!r.Stuck, "talisman stuck")) };
            yield return new Case { Id = "D-17", Gap = 60f, PlayerChi = true, Pick = "palm", Input = PalmAsFree("down"), Watch = 2.5f, Check = r => Need((r.Has("up from the knock down, a palm") || r.Has("roll out of the knock down"), "stood there once up"), (!r.Stuck, "talisman stuck")) };
            yield return new Case { Id = "D-18", Gap = 60f, PlayerChi = true, Pick = "palm", Input = PalmAsFree("landing"), Watch = 2f, Check = r => Need((r.Has("as he lands, a palm"), "stood there once landed"), (!r.Stuck, "talisman stuck")) };
            // A full charge carried after him just after his roll back, by a run or a jump: the answer picked at
            // random (getting clear among them, which may be hit), and each of the others clear of the slash
            foreach (var (id, way, jump) in new[] { ("run", "", false), ("jump", "", true), ("back-run", ":roll back", false), ("back-jump", ":roll back", true), ("over", ":jump over", false), ("kick", ":kick", false) })
            {
                yield return new Case { Id = "A-44-" + id, Gap = 210f, PlayerChi = true, Pick = "meet" + way, Ease = true, Setup = ChargeHeldOn, Input = (b, p, r) => ChargeAfter(b, p, r, jump), Watch = 2f, Check = r => Need((r.Has("MARK slash"), "no slash"), (r.Has("from the full charge coming"), "not minded"), ((way == "" && jump) || r.YiClean, "Yi hurt"), (id != "run" || !r.Has("get clear"), "went clear with a better way open")) };
            }
            // The same with a wall just behind him: no roll back, which would be a parry there
            yield return new Case { Id = "A-49", Gap = 210f, PlayerChi = true, Pick = "meet", Ease = true, Setup = ChargeHeldOnAtWall, Input = ChargeAtWall, Watch = 2f, Check = r => Need((r.Has("MARK slash"), "no slash"), (r.Has("from the full charge coming"), "not minded"), (!r.Has("at the wall"), "parried at the wall"), (r.YiClean, "Yi hurt")) };
            // Getting clear is what he does then, not a swing at the full charge in the same moment
            yield return new Case { Id = "A-46", Gap = 190f, PlayerChi = true, Pick = "meet:get clear", Setup = ChargeHeldOn, Input = FullChargeSeen, Watch = 1f, Check = r => Need((r.Has("get clear from the full charge"), "not minded"), (!r.Has("break the charge"), "swung at it instead"), (r.Has("jump back clear"), "did not get away")) };
            // A charge not full yet, maybe a bait: how often the swing is the answer, without chi
            yield return new Case { Id = "A-47", Gap = 55f, NoPursue = true, Pick = "bait", Input = DrawsAtBait, Watch = 0.5f, Check = r => Need((r.Has("MARK swing share"), "not drawn"), (!r.Has("MARK swing share high"), "the swing too often"), (!r.Has("MARK swing share low"), "the swing too seldom")) };
            // Waiting near it, or rolling back: clear of the slash let go as soon as it is full
            foreach (string way in new[] { "wait", "back" })
            {
                yield return new Case { Id = "A-48-" + way, Gap = 95f, NoPursue = true, Break = way, Input = ChargesUp, Watch = 1.5f, Check = r => Need((r.Has("break the charge at") && r.Has(": " + way), "not the answer asked for"), (r.Has("MARK slash"), "no slash"), (r.YiClean, "Yi hurt")) };
            }
        }

        /// <summary>The player runs at Yi with the full charge as he decides on it.</summary>
        private static IEnumerator FullChargeSeen(HubYi boss, Player player, CaseRun run)
        {
            standStill = true;
            float t0 = Time.time;
            FakePlayer.Stick(1f);
            while (Time.time - t0 < 1f && boss.transform.position.x - player.transform.position.x > 130f)
            {
                yield return null;
            }
            boss.meetChargeAt = -99f;
            standStill = false;
            boss.ToIdle(0f);
            boss.Answer(Read.ChargeHold, player.transform.position.x - boss.transform.position.x);
            yield return new WaitForSeconds(0.2f);
            FakePlayer.Set(B.Attack, false);
            FakePlayer.Stick(0f);
        }

        private static IEnumerator DrawsAtBait(HubYi boss, Player player, CaseRun run)
        {
            foreach (float dist in new[] { 55f, 100f })
            {
                int swings = 0;
                const int draws = 1000;
                for (int i = 0; i < draws; i++)
                {
                    swings += boss.PickBreak(dist, player.transform.position.x - boss.transform.position.x) == "swing" ? 1 : 0;
                }
                float share = swings / (float)draws;
                Rec($"MARK swing share {(share > (dist < DashAttackMin ? 0.45f : 0.2f) ? "high" : share < (dist < DashAttackMin ? 0.15f : 0.02f) ? "low" : "fits")} at {dist:F0}: {share:P0}");
            }
            yield return null;
        }

        /// <summary>The charge held until it is full, and let go at once.</summary>
        private static IEnumerator ChargesUp(HubYi boss, Player player, CaseRun run)
        {
            FakePlayer.Set(B.Attack, true);
            float t0 = Time.time;
            while (player.AttackChargedTimer < 999f && Time.time - t0 < 2.6f && boss.mode != Mode.Hurt)
            {
                yield return null;
            }
            Rec($"MARK slash at {Mathf.Abs(boss.transform.position.x - player.transform.position.x):F0}");
            FakePlayer.Set(B.Attack, false);
            yield return new WaitForSeconds(0.6f);
        }

        /// <summary>Yi's combo at a player standing there, the palm as soon as the first swing's hurt lets it.</summary>
        private static IEnumerator PalmAfterLanded(HubYi boss, Player player, CaseRun run)
        {
            boss.Face(player.transform.position.x - boss.transform.position.x);
            boss.Combo(1f);
            float t0 = Time.time;
            while (!run.Has("LANDED") && Time.time - t0 < 1.5f)
            {
                yield return null;
            }
            yield return new WaitForSeconds(0.2f);
            yield return PlayerMoveMeter.Perform("FooTap");
        }

        /// <summary>The palm 0.08 s after Yi comes free of a hurt, a knock down or a landing.</summary>
        private static Func<HubYi, Player, CaseRun, IEnumerator> PalmAsFree(string from)
        {
            return (boss, player, run) => PalmAsFreeRun(boss, player, run, from);
        }

        private static IEnumerator PalmAsFreeRun(HubYi boss, Player player, CaseRun run, string from)
        {
            if (from == "landing")
            {
                boss.YiJumpsUp();
            }
            else if (from == "down")
            {
                boss.HurtLarge();
            }
            else
            {
                boss.KnockBack(40f, 0f, "HurtOnGroundKnockBack");
            }
            float t0 = Time.time;
            var held = from == "landing" ? Mode.Air : Mode.Hurt;
            while (boss.mode == held && !run.Has("a palm possible") && Time.time - t0 < 3f)
            {
                // Kept close by while he is carried away
                player.transform.position = new Vector3(boss.transform.position.x - 60f, player.transform.position.y, player.transform.position.z);
                yield return null;
            }
            yield return new WaitForSeconds(0.08f);
            yield return PlayerMoveMeter.Perform("FooTap");
        }

        /// <summary>The player's charge full and still held as the case starts; let go by the case's input.</summary>
        private static IEnumerator ChargeHeldOn(HubYi boss, Player player, CaseRun run)
        {
            boss.transform.position = new Vector3(player.transform.position.x + 330f, boss.groundY, boss.transform.position.z);
            float t0 = Time.time;
            while (ChargeShows(player) && Time.time - t0 < 3f)
            {
                yield return null;
            }
            FakePlayer.Set(B.Attack, true);
            t0 = Time.time;
            while (player.AttackChargedTimer < 999f && Time.time - t0 < 2.6f)
            {
                yield return null;
            }
            if (player.AttackChargedTimer < 999f)
            {
                run.Events.Add("SETUP the charge never got full");
            }
            boss.transform.position = new Vector3(player.transform.position.x + run.Gap, boss.groundY, boss.transform.position.z);
        }

        private static IEnumerator ChargeHeldOnAtWall(HubYi boss, Player player, CaseRun run)
        {
            yield return ChargeHeldOn(boss, player, run);
            yield return WallBehindYi(boss, player, run);
            player.transform.position = new Vector3(boss.transform.position.x - run.Gap, player.transform.position.y, player.transform.position.z);
        }

        /// <summary>The player runs at Yi at the wall with the full charge, Yi's roll ready.</summary>
        private static IEnumerator ChargeAtWall(HubYi boss, Player player, CaseRun run)
        {
            standStill = true;
            float t0 = Time.time;
            FakePlayer.Stick(1f);
            while (Time.time - t0 < 1f && boss.transform.position.x - player.transform.position.x > 155f)
            {
                yield return null;
            }
            boss.yiRollReadyAt = 0f;
            boss.meetChargeAt = -99f;
            standStill = false;
            boss.ToIdle(0f);
            boss.Answer(Read.ChargeHold, player.transform.position.x - boss.transform.position.x);
            yield return new WaitForSeconds(YiRandom.Range(0.2f, 0.4f));
            Rec($"MARK slash at {Mathf.Abs(boss.transform.position.x - player.transform.position.x):F0}");
            FakePlayer.Set(B.Attack, false);
            FakePlayer.Stick(0f);
            yield return new WaitForSeconds(0.3f);
        }

        /// <summary>The player runs, or jumps, at Yi with the full charge and lets it go once close; Yi has just rolled back.</summary>
        private static IEnumerator ChargeAfter(HubYi boss, Player player, CaseRun run, bool jump)
        {
            float t0 = Time.time;
            standStill = true;
            FakePlayer.Stick(1f);
            if (jump)
            {
                yield return new WaitForSeconds(0.1f);
                boss.StartCoroutine(FakePlayer.Press(B.Jump, 0.3f));
            }
            // At full speed by the time Yi, out of his roll, is to do something about it
            while (Time.time - t0 < 1f && boss.transform.position.x - player.transform.position.x > 155f)
            {
                yield return null;
            }
            boss.lastRetreatAt = Time.time - 0.6f;
            boss.yiRollReadyAt = testPick == "meet:roll back" ? 0f : Time.time + YiRandom.Range(0f, 0.5f);
            boss.meetChargeAt = -99f;
            standStill = false;
            boss.StartSpace(player.transform.position.x - boss.transform.position.x, "for the test");
            // As in play: let go 0.2 to 0.4 s after that
            float until = Time.time + YiRandom.Range(0.2f, 0.4f);
            while (Time.time < until)
            {
                FakePlayer.Stick(boss.transform.position.x > player.transform.position.x ? 1f : -1f);
                yield return null;
            }
            Rec($"MARK slash at {Mathf.Abs(boss.transform.position.x - player.transform.position.x):F0}");
            FakePlayer.Set(B.Attack, false);
            FakePlayer.Stick(0f);
            yield return new WaitForSeconds(0.3f);
        }
    }
}
