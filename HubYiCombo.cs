using UnityEngine;

namespace NineSolsMemoryPractice
{
    /// <summary>
    /// Rhythm combos, after the bosses' fixed move chains: hits on an even beat the player defends one after
    /// another, each aimed at where the player will be when it lands (slid back by a parry, or landed from a
    /// roll). Yi follows the player's rules, so an accurate parry knocks Yi back 200; the beat after it closes
    /// that gap with a dash instead of being dropped.
    /// - Press (三拍壓制): three swings on an even beat, as Eigong's double cut (0.67 s apart).
    /// - Delay (延遲一閃): a swing, then the held attack released after a varying charge, then two quick swings,
    ///   as Eigong's delayed thrust breaks a beat the player has caught.
    /// - RollPunish (逼滾落點斬): a talisman stuck and blown up (nothing parries it) makes the player roll; the
    ///   strike goes where the roll lands, as Eigong's down attack is followed by the thrust on the roll's end.
    /// - OverTop (越頂下壓): a jump kick down from above the player, then the combo where the player went, as
    ///   Eigong's teleport to the top, down attack and thrust.
    /// - Lure (後撤誘敵突進): a dash away, then the dash attack timed to meet a player who follows, as Eigong's
    ///   jump back into the teleport dash (the chain seen most in the user's fight).
    /// - TurnQuick (轉身快招): not chosen but answered: a roll through the boss is met on its landing, as Eigong's
    ///   turn around into the quick talisman.
    /// - FooFinish (符咒收尾): two swings, then the talisman palm, as Eigong's finishers.
    /// Which patterns come, how often and how close together follow the boss's health (UnlockedAt, PatternOdds).
    /// </summary>
    internal partial class HubYi
    {
        private enum Pattern { None, Press, Delay, RollPunish, OverTop, Lure, TurnQuick, FooFinish }

        // Hit to hit within a pattern
        private const float BeatEvery = 0.6f;
        // From the start of a move to its hit: a swing (the player's swing hits 0.10 s in), the recorded dash
        // attack (Attack1 at 0.25 s of 0.6), a dash (0.46 s) and the swing after it
        private const float SwingLead = 0.1f;
        private const float DashAttackLead = 0.35f;
        private const float DashAttackDistance = 100.5f;
        private const float DashDistance = 102f;
        // A swing hits from up to SwingReach; a run in stops at SwingStand. The swing itself moves only as its
        // clip does (6-7), as the player's
        private const float SwingStand = ComboRange * 0.7f;
        private const float SwingReach = ComboRange + 5f;
        // The run's start up to full speed, roughly
        private const float RunStartLead = 0.08f;
        // The dash attack (a roll into Attack1, 100 long) is kept near its recorded length: 0.8-1.1 of it, so
        // it is used from 95 to 160; a dash (102) likewise, then the rest is closed again
        private const float DashAttackMin = 95f;
        private const float DashAttackMax = 160f;
        private const float MoveScaleMin = 0.8f;
        private const float MoveScaleMax = 1.1f;
        private const float DashTime = 0.46f;
        // Further than this a queued swing is given up
        private const float CloseInMax = 320f;

        /// <summary>A swing this recent makes the next one part of the same combo.</summary>
        private const float ComboChaseFor = 0.8f;

        /// <summary>How far a combo goes after the player at full strength (the held charge takes over beyond).</summary>
        private const float ComboChaseMax = 130f;

        private float lastSwingAt = -99f;
        // The player's roll (fight records: the Roll state lasts 0.22-0.28 s; MoveAnalyzer: dash 85-102)
        private const float PlayerRollTime = 0.25f;
        private const float PlayerRollDistance = 95f;
        // Health thresholds (share of MaxHp) from which a pattern can come; its weight among those unlocked
        private static float UnlockedAt(Pattern p)
        {
            switch (p)
            {
                case Pattern.RollPunish:
                case Pattern.Lure:
                    return 0.75f;
                case Pattern.OverTop:
                case Pattern.FooFinish:
                    return 0.5f;
                default:
                    return 1f;
            }
        }

        private static readonly (Pattern p, float weight)[] PatternWeights =
        {
            (Pattern.Press, 3f), (Pattern.Delay, 2f), (Pattern.RollPunish, 2f), (Pattern.Lure, 2f), (Pattern.OverTop, 2f), (Pattern.FooFinish, 2f),
        };

        // From 80 % health to half: the chance a decision becomes a pattern, the gap between patterns, and the
        // chance a roll through the boss is met by a turn around
        private const float PatternOddsFull = 0.3f;
        private const float PatternOddsLow = 0.55f;
        private const float PatternGapFull = 5f;
        private const float PatternGapLow = 2.5f;
        private const float TurnQuickOdds = 0.6f;
        // The palm reaches about this far (its dash and long hit box); further, a dash comes first
        private const float PalmFrom = 110f;
        // How long the lure waits for the player to follow
        private const float LureWait = 0.9f;
        // Test hook: every chance a pattern has is taken
        internal static bool ForcePatterns;
        // A beat this late (the boss was kept busy) ends the pattern
        private const float BeatLate = 0.8f;

        private Pattern pattern;
        private int beat;
        // When the next beat's hit is to land; below 0: as soon as the boss can move again
        private float beatHitAt;
        private float patternFrom;
        private float patternReadyAt;
        private int chargeTries;
        // Close ins for the swing at the head of the queue, so a player who keeps going away is not chased forever
        private int closeIns;
        // After the delayed charged attack, the two quick swings
        private bool delayFollow;
        private bool patternFooLanded;
        // Set while a beat starts its move, so the move's mode does not end the pattern
        private bool patternLaunching;
        private float lureUntil = -1f;
        private float playerRollAt = -9f;
        private float playerRollLandX;

        private bool InPattern => pattern != Pattern.None;

        /// <summary>
        /// Rolls only to get about (not to dodge or chase) are spaced out: a roll moving like this not this soon
        /// after the last one, so it is never spammed.
        /// </summary>
        private const float MoveRollGap = 3f;
        private float lastMoveRollAt = -99f;
        // At full strength the player's own rule instead: the roll cooldown (cleared on landing)
        private bool MoveRollReady => RollCooled && (Ease <= 0f || Time.time - lastMoveRollAt >= MoveRollGap);
        private void MoveRolled() => lastMoveRollAt = Time.time;

        /// <summary>
        /// 0 from 80 % health up, 1 from half down: how far the health based behaviour has gone. It starts early
        /// so most players see it before the boss falls. Lower still the pressing gives way to care (Caution).
        /// </summary>
        private float Pressure => Mathf.Clamp01((0.8f - hp / MaxHp) / 0.3f) * (1f - Caution);

        /// <summary>
        /// From Decide: now and then, from close enough, a pattern starts instead of a single move; which ones can
        /// come depends on the boss's health.
        /// </summary>
        private bool TryStartPattern(float dx)
        {
            float dist = Mathf.Abs(dx);
            float odds = ForcePatterns ? 1f : Mathf.Lerp(PatternOddsFull, PatternOddsLow, Pressure);
            // At full strength the held charge comes first: the swing patterns half as often
            if (Ease <= 0f && !ForcePatterns)
            {
                odds *= 0.5f;
            }
            if (Time.time < patternReadyAt || dist > 200f || YiRandom.Value > odds)
            {
                return false;
            }
            float share = hp / MaxHp;
            float total = 0f;
            var open = new System.Collections.Generic.List<(Pattern p, float weight)>();
            foreach (var (p, weight) in PatternWeights)
            {
                if (share <= UnlockedAt(p) + 0.001f && PatternFits(p, dist))
                {
                    open.Add((p, weight));
                    total += weight;
                }
            }
            if (open.Count == 0)
            {
                return false;
            }
            float r = YiRandom.Value * total;
            foreach (var (p, weight) in open)
            {
                r -= weight;
                if (r <= 0f)
                {
                    StartPattern(p);
                    return true;
                }
            }
            StartPattern(open[open.Count - 1].p);
            return true;
        }

        /// <summary>Whether a pattern can start from this far, with what the boss has.</summary>
        private bool PatternFits(Pattern p, float dist)
        {
            switch (p)
            {
                case Pattern.Press:
                case Pattern.Delay:
                    return dist <= 170f;
                case Pattern.RollPunish:
                    return CanFoo && dist < PalmFrom;
                case Pattern.FooFinish:
                    return CanFoo && dist <= 170f;
                case Pattern.Lure:
                    return dist <= 130f && !WallWithin(PlayerDx() > 0f ? -1 : 1, 120f);
                case Pattern.OverTop:
                    return dist >= 60f && dist <= 200f;
                default:
                    return false;
            }
        }

        private float PlayerDx()
        {
            var p = Player.i;
            return p != null ? p.transform.position.x - transform.position.x : puppet.Facing;
        }

        /// <summary>
        /// A roll through the boss (seen as it starts): met on its landing with a turn around, if the boss is free.
        /// </summary>
        private void MaybeTurnQuick(Player p)
        {
            if (InPattern || !(mode == Mode.Idle || mode == Mode.Space || mode == Mode.Approach) || Time.time < patternReadyAt)
            {
                return;
            }
            float x = transform.position.x;
            float px = p.transform.position.x;
            if (Mathf.Sign(playerRollLandX - x) == Mathf.Sign(px - x) || Mathf.Abs(playerRollLandX - x) > 140f)
            {
                return;
            }
            if (!ForcePatterns && YiRandom.Value > TurnQuickOdds)
            {
                return;
            }
            // Its beat is driven from the stand
            ToIdle(0f);
            StartPattern(Pattern.TurnQuick);
        }

        private void StartPattern(Pattern p)
        {
            pattern = p;
            beat = 0;
            beatHitAt = -1f;
            patternFrom = Time.time;
            chargeTries = 0;
            patternFooLanded = false;
            delayFollow = false;
            lureUntil = -1f;
            Think($"rhythm {p} starts at hp {hp / MaxHp:P0}");
            var pl = Player.i;
            if (pl != null)
            {
                PatternTick(pl.transform.position.x - transform.position.x);
            }
        }

        private void EndPattern(string why)
        {
            if (!InPattern)
            {
                return;
            }
            Think($"rhythm {pattern} ends: {why}");
            pattern = Pattern.None;
            float gap = Mathf.Lerp(PatternGapFull, PatternGapLow, Pressure);
            patternReadyAt = Time.time + YiRandom.Range(gap, gap * 1.6f);
        }

        /// <summary>Called by Sense on every new player state: a roll's landing is noted for the predictions.</summary>
        private void NoteRoll(Player p, PlayerStateType ps)
        {
            if (ps != PlayerStateType.Roll)
            {
                return;
            }
            playerRollAt = Time.time;
            float dir = p.Facing == Facings.Right ? 1f : -1f;
            playerRollLandX = ClampToArena(p.transform.position.x + dir * PlayerRollDistance);
            MaybeTurnQuick(p);
        }

        private static float ClampToArena(float x)
        {
            return YiArena.HasBounds ? Mathf.Clamp(x, YiArena.MinX + BodyHalfWidth, YiArena.MaxX - BodyHalfWidth) : x;
        }

        /// <summary>
        /// Where the player will be in lead seconds: the landing of a roll the boss has seen (a reaction time
        /// after it started), else carried on at the present speed (the slide of a parry, a run).
        /// </summary>
        private float PredictPlayerX(float lead)
        {
            var p = Player.i;
            float x = p.transform.position.x;
            float sinceRoll = Time.time - playerRollAt;
            if (sinceRoll >= ReactMin && sinceRoll < PlayerRollTime + 0.15f)
            {
                return playerRollLandX;
            }
            return ClampToArena(x + Mathf.Clamp(p.Velocity.x, -250f, 250f) * Mathf.Min(lead, 0.4f));
        }

        /// <summary>The time from a beat's start to its hit, for a hit that has this far to go (as CloseIn goes).</summary>
        private float LeadFor(float gap)
        {
            if (gap <= SwingReach)
            {
                return SwingLead;
            }
            if (gap < DashAttackMin || (gap <= DashAttackMax && !RollCooled))
            {
                return RunStartLead + (gap - SwingStand - 5f) / RunSpeed + SwingLead;
            }
            if (gap <= DashAttackMax)
            {
                return DashAttackLead;
            }
            return DashTime + LeadFor(gap - DashDistance * DashScale(gap));
        }

        private static float DashScale(float gap)
        {
            return Mathf.Clamp((gap - 110f) / DashDistance, MoveScaleMin, MoveScaleMax);
        }

        /// <summary>
        /// Before the swing at the head of the queue: when the player is out of its reach, closes in the way the
        /// player does (a short run, the dash attack, or a dash), the queue going on after it. False: swing now.
        /// </summary>
        private bool CloseIn()
        {
            var p = Player.i;
            if (p == null)
            {
                return false;
            }
            float x = transform.position.x;
            float target = PredictPlayerX(SwingLead);
            float gap = Mathf.Abs(target - x);
            Face(target - x);
            if (gap <= SwingReach || closeIns >= 3)
            {
                return false;
            }
            if (WaveAtFleeing(gap))
            {
                return false;
            }
            // Into a charge that is full before the swing lands; or after a player who blocked the last one
            float dx = p.transform.position.x - x;
            if (gap < DashAttackMin || (gap <= DashAttackMax && !RollCooled) ? ChargeBeatsRun(gap, dx, SwingStand + 5f) : gap < ChargeSafe && !HoldFull && ChargeWins(gap))
            {
                StopsSwings(Mathf.Abs(dx), dx);
                return true;
            }
            if (closeIns == 0 && LetsBlockedGo(dx))
            {
                return true;
            }
            closeIns++;
            if (gap > CloseInMax)
            {
                Think($"swings dropped: player at {gap:F0}");
                queue.Clear();
                ToIdle(Rhythm());
                return true;
            }
            if (gap < DashAttackMin)
            {
                Think($"run in {gap:F0} for {queue.Peek()}");
                StartApproach(SwingStand + 5f, Then.Queue);
                return true;
            }
            // Mid combo, the player only pushed out of reach by the last hit: the run or dash attack follows it
            // at full strength too (play: the quick swings stopped at every push to about 100)
            bool chasing = Time.time - lastSwingAt < ComboChaseFor && gap <= ComboChaseMax;
            if (Ease <= 0f && !chasing)
            {
                // Full strength: swings are for close fighting; from further the held charge closes the gap
                // instead (Decide starts one), not a dash in for a swing
                Think($"swings dropped at full strength: player at {gap:F0}");
                queue.Clear();
                ToIdle(Rhythm());
                return true;
            }
            if (gap <= DashAttackMax && !RollCooled)
            {
                Think($"run in {gap:F0} for {queue.Peek()}, no roll for {yiRollReadyAt - Time.time:F2}s more");
                StartApproach(SwingStand + 5f, Then.Queue);
                return true;
            }
            if (gap <= DashAttackMax)
            {
                // The dash attack's own Attack1 takes the place of the swing waiting
                Think($"dash attack in {gap:F0} for {queue.Peek()}");
                queue.Dequeue();
                var rest = queue.ToArray();
                StartMove("DashAttack", Mathf.Clamp((gap - SwingStand) / DashAttackDistance, MoveScaleMin, MoveScaleMax), 0.3f);
                foreach (var c in rest)
                {
                    queue.Enqueue(c);
                }
                return true;
            }
            if (!MoveRollReady)
            {
                // A roll to get there not long ago: a run to the dash attack's range, then the check again
                Think($"run in {gap:F0} for {queue.Peek()}");
                StartApproach(DashAttackMax - 10f, Then.Queue);
                return true;
            }
            MoveRolled();
            Think($"dash in {gap:F0} for {queue.Peek()}");
            var all = queue.ToArray();
            StartMove("Dash", DashScale(gap), 0.1f);
            foreach (var c in all)
            {
                queue.Enqueue(c);
            }
            return true;
        }

        /// <summary>
        /// The pattern's turn while the boss stands between beats: waits for the moment that lands the hit on the
        /// beat, then starts the move that reaches where the player will be.
        /// </summary>
        private void PatternTick(float dx)
        {
            var p = Player.i;
            if (p == null)
            {
                EndPattern("no player");
                return;
            }
            Face(dx);
            string clip = BeatClip();
            if (clip == null)
            {
                EndPattern("done");
                ToIdle(Rhythm());
                return;
            }
            float x = transform.position.x;
            float lead = LeadFor(Mathf.Abs(PredictPlayerX(SwingLead) - x));
            float target = PredictPlayerX(lead);
            lead = LeadFor(Mathf.Abs(target - x));
            if (beatHitAt < 0f)
            {
                // First beat, or the first after a knock back: at once, with a breath after the knock back
                beatHitAt = Time.time + lead + (beat > 0 ? 0.1f : 0f);
            }
            bool goNow = false;
            if (pattern == Pattern.Lure && beat == 1)
            {
                // Waits for the player to follow: the dash attack goes when it meets the player at its hit
                if (lureUntil < 0f)
                {
                    lureUntil = Time.time + LureWait;
                }
                float toward = -Mathf.Sign(dx) * p.Velocity.x;
                float meet = Mathf.Abs(PredictPlayerX(DashAttackLead) - x);
                if (Time.time < lureUntil && !(toward > 60f && meet <= DashAttackMax) && Mathf.Abs(dx) > SwingReach)
                {
                    return;
                }
                Think($"rhythm Lure goes: player {(toward > 60f ? "follows" : "stays")} at {Mathf.Abs(dx):F0}");
                beatHitAt = Time.time + lead;
                goNow = true;
            }
            if (Time.time > beatHitAt + BeatLate)
            {
                EndPattern($"beat {beat} came {Time.time - beatHitAt:F2}s late");
                ToIdle(Rhythm());
                return;
            }
            if (((pattern == Pattern.RollPunish && beat == 1 && playerRollAt > patternFrom) || (pattern == Pattern.TurnQuick && beat == 0)) && playerRollAt >= patternFrom - 0.01f)
            {
                // The strike meets the roll's end, when its invincibility is over
                beatHitAt = Mathf.Max(beatHitAt, playerRollAt + PlayerRollTime + 0.05f);
            }
            if (!goNow && Time.time < beatHitAt - lead)
            {
                return;
            }
            float gap = Mathf.Abs(target - x);
            if (gap > CloseInMax)
            {
                EndPattern($"player out of reach at {gap:F0}");
                Pursue(dx, "out of the pattern");
                return;
            }
            // The beat after an accurate parry walks into the palm as a combo's next swing does (play 13:12: the
            // pattern's third swing went on and the talisman stuck)
            if (Time.time - lastParriedAt < ParriedSwingFor && DodgesPalm(dx, "before the pattern's next beat"))
            {
                return;
            }
            Think($"rhythm {pattern} beat {beat} {clip} target {target - x:F0} (player at {p.transform.position.x - x:F0}) lead {lead:F2}");
            LaunchBeat(clip, target);
            // The talisman takes as long as its charge: the strike after it is timed from its end
            beatHitAt = clip == "Foo" || clip == "Kick" || clip == "Away" ? -1f : Time.time + lead + BeatEvery;
        }

        /// <summary>The move of the coming beat, or null when the pattern is over.</summary>
        private string BeatClip()
        {
            switch (pattern)
            {
                case Pattern.Press:
                    return beat < 3 ? new[] { "Attack1", "Attack2", "Attack3" }[beat] : null;
                case Pattern.Delay:
                    return beat == 0 ? "Attack1" : beat <= 2 ? "Charge" : null;
                case Pattern.RollPunish:
                    if (beat == 0)
                    {
                        return CanFoo ? "Foo" : null;
                    }
                    return beat == 1 && patternFooLanded ? "Attack1" : null;
                case Pattern.OverTop:
                    return beat == 0 ? "Kick" : beat == 1 ? "Attack1" : null;
                case Pattern.Lure:
                    return beat == 0 ? "Away" : beat == 1 ? "Attack1" : null;
                case Pattern.TurnQuick:
                    return beat == 0 ? "Attack1" : null;
                case Pattern.FooFinish:
                    return beat < 2 ? new[] { "Attack1", "Attack2" }[beat] : beat == 2 ? "Foo" : null;
            }
            return null;
        }

        private void LaunchBeat(string clip, float target)
        {
            float x = transform.position.x;
            float gap = Mathf.Abs(target - x);
            Face(target - x);
            beat++;
            patternLaunching = true;
            try
            {
                LaunchMove(clip, gap, target);
            }
            finally
            {
                patternLaunching = false;
            }
        }

        private void LaunchMove(string clip, float gap, float target)
        {
            if (clip == "Foo")
            {
                if (!CanFoo)
                {
                    EndPattern("no chi for the palm");
                    ToIdle(Rhythm());
                    return;
                }
                if (gap > PalmFrom && chargeTries < 1)
                {
                    // Out of the palm's reach: a dash (or a run, after a recent one) first, the palm on the next turn
                    chargeTries++;
                    beat--;
                    if (MoveRollReady)
                    {
                        MoveRolled();
                        StartMove("Dash", DashScale(gap), 0f);
                    }
                    else
                    {
                        StartApproach(PalmFrom - 10f, Then.Queue);
                    }
                    beatHitAt = -1f;
                    return;
                }
                StartFoo(false, Mathf.Clamp((int)chi, 1, 3));
                if (pattern == Pattern.FooFinish)
                {
                    EndPattern("palm out");
                }
                return;
            }
            if (clip == "Kick")
            {
                StartAir(KickPlan(gap));
                return;
            }
            if (clip == "Away")
            {
                // A dash away from the player, turning back to it at the end; not counted as a roll to get about,
                // so the chase after it can still dash in
                if (!RollCooled)
                {
                    StartAir(new AirPlan { Name = "JumpBack", Steer = Steer.Away, AirJumpAt = 0.3f, FaceBack = true, After = 0f });
                    return;
                }
                puppet.Facing = target > transform.position.x ? -1 : 1;
                StartMove("Dash", 1f, 0f, true);
                return;
            }
            if (clip == "Charge")
            {
                // The held attack does not step in: from too far the beat is a swing that closes in, and the
                // charge comes on the next one
                if (gap > ComboRange + 10f && chargeTries < 1)
                {
                    chargeTries++;
                    beat--;
                    clip = "Attack2";
                }
                else
                {
                    delayFollow = true;
                    StartCharge(false);
                    // A charge held for a different time each round, past the full glow
                    chargeRelease = ChargedAt + YiRandom.Range(0.1f, 0.9f);
                    EndPattern("charging");
                    return;
                }
            }
            bool last = BeatClipAfter() == null;
            queue.Clear();
            queue.Enqueue(clip);
            if (pattern == Pattern.RollPunish || pattern == Pattern.OverTop)
            {
                // The strike on the landing goes on into the whole combo
                queue.Enqueue("Attack2");
                queue.Enqueue("Attack3");
            }
            else if (pattern == Pattern.Lure || pattern == Pattern.TurnQuick)
            {
                queue.Enqueue("Attack2");
            }
            closeIns = 0;
            NextAttack();
            if (last)
            {
                EndPattern("last beat");
            }
        }

        /// <summary>The move of the beat after the one being started (beat already counted).</summary>
        private string BeatClipAfter()
        {
            return BeatClip();
        }

        /// <summary>Test hook: starts a pattern by name.</summary>
        internal void DemoPattern(string name)
        {
            patternReadyAt = 0f;
            if (name == "RollPunish")
            {
                chi = Mathf.Max(chi, 2f);
            }
            if (name == "FooFinish")
            {
                chi = Mathf.Max(chi, 2f);
            }
            StartPattern((Pattern)System.Enum.Parse(typeof(Pattern), name));
        }

        internal string PatternName => pattern.ToString();
    }
}
