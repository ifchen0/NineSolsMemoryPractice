using System.Collections;
using System.Collections.Generic;
using System.Linq;
using InControl;
using UnityEngine;

namespace NineSolsMemoryPractice
{
    /// <summary>
    /// Debug only: makes the real player perform each of their attacks in the hub through simulated button presses
    /// and measures what a boss has to answer: when the player's state changes, when each hit box is live
    /// (counted from the press and from the state the boss would see), and how far in front, behind and above
    /// it reaches, counted from where the player stood at the press.
    /// </summary>
    internal static class PlayerMoveMeter
    {
        internal static bool Enabled;

        private enum Op { Tap, Hold, Release }

        private sealed class Step
        {
            internal float At;
            internal Op Op;
            internal string Action;
        }

        private sealed class Move
        {
            internal string Label;
            internal float Duration;
            internal readonly List<Step> Steps = new List<Step>();

            internal Move At(float t, Op op, string action)
            {
                Steps.Add(new Step { At = t, Op = op, Action = action });
                return this;
            }
        }

        /// <summary>One stretch of time a hit box is live, and the space it covered then.</summary>
        private sealed class Span
        {
            internal float On, Off = -1f;
            internal float MinX = float.MaxValue, MaxX = float.MinValue, MinY = float.MaxValue, MaxY = float.MinValue;
            internal string State;
            internal float PlayerDx;
        }

        private static int stops;

        /// <summary>Lets go of everything, and ends the moves still being played: their later presses and releases would land in the next case.</summary>
        internal static void StopMoves()
        {
            stops++;
            MoveAnalyzer.InputSim.Held.Clear();
            MoveAnalyzer.InputSim.Taps.Clear();
        }

        /// <summary>Plays one move's presses on the player, facing right, without measuring (for the boss tests).</summary>
        internal static IEnumerator Perform(string label)
        {
            var player = Player.i;
            var move = Moves().FirstOrDefault(m => m.Label == label);
            if (player == null || move == null)
            {
                yield break;
            }
            if (Plugin.Instance.gameObject.GetComponent<MoveAnalyzer.InputSim>() == null)
            {
                Plugin.Instance.gameObject.AddComponent<MoveAnalyzer.InputSim>();
            }
            InputManager.SuspendInBackground = false;
            MoveAnalyzer.InputSim.Held.Clear();
            MoveAnalyzer.InputSim.Taps.Clear();
            var pending = move.Steps.OrderBy(s => s.At).ToList();
            float t0 = Time.time;
            int from = stops;
            while (Time.time - t0 < move.Duration)
            {
                float t = Time.time - t0;
                while (pending.Count > 0 && pending[0].At <= t)
                {
                    var st = pending[0];
                    pending.RemoveAt(0);
                    var a = MoveAnalyzer.Action(player, st.Action);
                    if (a == null)
                    {
                        continue;
                    }
                    if (st.Op == Op.Tap)
                    {
                        MoveAnalyzer.InputSim.Taps.Add(a);
                    }
                    else if (st.Op == Op.Hold)
                    {
                        MoveAnalyzer.InputSim.Held.Add(a);
                    }
                    else
                    {
                        MoveAnalyzer.InputSim.Held.Remove(a);
                    }
                }
                yield return null;
                if (stops != from)
                {
                    yield break;
                }
            }
            MoveAnalyzer.InputSim.Held.Clear();
        }

        /// <summary>Holds or lets go of one of the player's buttons until told otherwise (for the boss tests).</summary>
        internal static void SetHeld(string action, bool on)
        {
            var player = Player.i;
            if (player == null)
            {
                return;
            }
            if (Plugin.Instance.gameObject.GetComponent<MoveAnalyzer.InputSim>() == null)
            {
                Plugin.Instance.gameObject.AddComponent<MoveAnalyzer.InputSim>();
            }
            InputManager.SuspendInBackground = false;
            var a = MoveAnalyzer.Action(player, action);
            if (a == null)
            {
                return;
            }
            if (on)
            {
                MoveAnalyzer.InputSim.Held.Add(a);
            }
            else
            {
                MoveAnalyzer.InputSim.Held.Remove(a);
            }
        }

        private static Move M(string label, float duration) => new Move { Label = label, Duration = duration };

        /// <summary>When not empty, only the moves whose label starts with one of these are measured.</summary>
        private static readonly string[] Only = { };

        private static IEnumerable<Move> Moves()
        {
            yield return M("Attack1", 1.0f).At(0f, Op.Tap, "Attack");
            yield return M("Combo3", 1.8f).At(0f, Op.Tap, "Attack").At(0.25f, Op.Tap, "Attack").At(0.5f, Op.Tap, "Attack");
            yield return M("UpAttack", 1.2f).At(0f, Op.Hold, "Up").At(0.05f, Op.Tap, "Attack").At(0.6f, Op.Release, "Up");
            yield return M("Charge", 2.6f).At(0f, Op.Hold, "Attack").At(1.7f, Op.Release, "Attack");
            yield return M("ChargeLong", 3.8f).At(0f, Op.Hold, "Attack").At(3.0f, Op.Release, "Attack");
            yield return M("DashAttack", 1.4f).At(0f, Op.Tap, "Dodge").At(0.15f, Op.Tap, "Attack");
            yield return M("JumpAttack", 1.6f).At(0f, Op.Hold, "Jump").At(0.4f, Op.Release, "Jump").At(0.2f, Op.Tap, "Attack");
            yield return M("AirAttacks", 2.0f).At(0f, Op.Hold, "Jump").At(0.5f, Op.Release, "Jump").At(0.2f, Op.Tap, "Attack").At(0.5f, Op.Tap, "Attack").At(0.8f, Op.Tap, "Attack");
            yield return M("AirAttackUp", 1.8f).At(0f, Op.Hold, "Jump").At(0.5f, Op.Release, "Jump").At(0.2f, Op.Hold, "Up").At(0.3f, Op.Tap, "Attack").At(0.6f, Op.Release, "Up");
            yield return M("AirDownAttack", 2.0f).At(0f, Op.Hold, "Jump").At(0.5f, Op.Release, "Jump").At(0.35f, Op.Hold, "Down").At(0.4f, Op.Tap, "Attack").At(1.2f, Op.Release, "Down");
            // The same with the jump carried forward, as in a fight
            yield return M("FwdJumpAttack", 1.6f).At(0f, Op.Hold, "Right").At(0f, Op.Hold, "Jump").At(0.4f, Op.Release, "Jump").At(0.2f, Op.Tap, "Attack").At(1.0f, Op.Release, "Right");
            yield return M("FwdAirAttacks", 2.0f).At(0f, Op.Hold, "Right").At(0f, Op.Hold, "Jump").At(0.5f, Op.Release, "Jump").At(0.2f, Op.Tap, "Attack").At(0.5f, Op.Tap, "Attack").At(0.8f, Op.Tap, "Attack").At(1.2f, Op.Release, "Right");
            yield return M("FwdAirDownAttack", 2.0f).At(0f, Op.Hold, "Right").At(0f, Op.Hold, "Jump").At(0.5f, Op.Release, "Jump").At(0.35f, Op.Hold, "Down").At(0.4f, Op.Tap, "Attack").At(1.2f, Op.Release, "Down").At(1.2f, Op.Release, "Right");
            yield return M("FwdFooAir", 1.8f).At(0f, Op.Hold, "Right").At(0f, Op.Hold, "Jump").At(0.4f, Op.Release, "Jump").At(0.3f, Op.Tap, "Foo").At(1.0f, Op.Release, "Right");
            yield return M("JumpForwardCharge", 3.0f).At(0f, Op.Hold, "Attack").At(1.6f, Op.Hold, "Jump").At(1.6f, Op.Hold, "Right").At(1.9f, Op.Release, "Jump").At(2.0f, Op.Release, "Attack").At(2.4f, Op.Release, "Right");
            yield return M("FooTap", 1.6f).At(0f, Op.Tap, "Foo");
            yield return M("FooAir", 1.8f).At(0f, Op.Hold, "Jump").At(0.4f, Op.Release, "Jump").At(0.3f, Op.Tap, "Foo");
            yield return M("FooHold", 2.5f).At(0f, Op.Hold, "Foo").At(2.0f, Op.Release, "Foo");
            yield return M("Arrow", 1.8f).At(0f, Op.Tap, "Arrow");
            yield return M("Heal", 1.6f).At(0f, Op.Tap, "Heal");
            yield return M("Combo2", 1.4f).At(0f, Op.Tap, "Attack").At(0.3f, Op.Tap, "Attack");
            // A jump straight up (no jump in read), drifting at the boss after it, the slash on the way
            yield return M("JumpAirSwing", 1.6f).At(0f, Op.Hold, "Jump").At(0.3f, Op.Hold, "Right").At(0.45f, Op.Tap, "Attack").At(0.5f, Op.Release, "Jump").At(0.9f, Op.Release, "Right");
            yield return M("WalkLeft", 1.6f).At(0f, Op.Hold, "Left").At(1.5f, Op.Release, "Left");
            // Shots one after another: the homing arrows stay on screen together
            yield return M("ArrowRapid", 2.6f).At(0f, Op.Tap, "Arrow").At(0.4f, Op.Tap, "Arrow").At(0.8f, Op.Tap, "Arrow").At(1.2f, Op.Tap, "Arrow");
            // A roll at the boss cut into the palm at 0.22 s, as fast as the player's rules allow
            yield return M("RollFoo", 1.8f).At(0f, Op.Hold, "Right").At(0.02f, Op.Tap, "Dodge").At(0.24f, Op.Tap, "Foo").At(0.3f, Op.Release, "Right");
            yield return M("Parry", 1.0f).At(0f, Op.Tap, "Parry");
            yield return M("CounterHold", 2.5f).At(0f, Op.Hold, "Parry").At(0.8f, Op.Release, "Parry");
            yield return M("Roll", 1.0f).At(0f, Op.Hold, "Right").At(0.02f, Op.Tap, "Dodge").At(0.3f, Op.Release, "Right");
            yield return M("WalkRight", 1.0f).At(0f, Op.Hold, "Right").At(0.9f, Op.Release, "Right");
            yield return M("RollLeft", 1.0f).At(0f, Op.Hold, "Left").At(0.02f, Op.Tap, "Dodge").At(0.3f, Op.Release, "Left");
        }

        private static bool Live(EffectDealer d, Collider2D c)
        {
            return d != null && d.isActiveAndEnabled && c != null && c.enabled && c.gameObject.activeInHierarchy;
        }

        internal static IEnumerator Run()
        {
            var player = Player.i;
            if (player == null)
            {
                yield break;
            }
            var sim = Plugin.Instance.gameObject.GetComponent<MoveAnalyzer.InputSim>() ?? Plugin.Instance.gameObject.AddComponent<MoveAnalyzer.InputSim>();
            bool suspend = InputManager.SuspendInBackground;
            InputManager.SuspendInBackground = false;
            var root = player.transform;
            Vector3 start = root.position;
            Plugin.Log.LogInfo($"[Meter] focused={Application.isFocused}");
            foreach (var move in Moves().Where(m => Only.Length == 0 || Only.Any(o => m.Label.StartsWith(o))))
            {
                player.chiContainer.GainFull();
                player.ammo.GainFull();
                MoveAnalyzer.InputSim.Held.Clear();
                MoveAnalyzer.InputSim.Taps.Clear();
                yield return new WaitForSeconds(0.8f);
                if (player.CurrentStateType != PlayerStateType.Normal)
                {
                    yield return new WaitForSeconds(1.0f);
                }
                root.position = start;
                player.Facing = Facings.Right;
                yield return new WaitForSeconds(0.3f);
                // Hit boxes already live now (the scene's own) are not the move's
                var before = new HashSet<EffectDealer>(Object.FindObjectsOfType<EffectDealer>().Where(d => Live(d, d.GetComponent<Collider2D>())));
                var spans = new Dictionary<EffectDealer, List<Span>>();
                var states = new List<string>();
                var stateAt = new Dictionary<string, float>();
                string lastState = "";
                Vector3 p0 = root.position;
                var pending = move.Steps.OrderBy(s => s.At).ToList();
                float t0 = Time.time;
                Plugin.Log.LogInfo($"[Meter] ===== {move.Label}");
                while (Time.time - t0 < move.Duration)
                {
                    float t = Time.time - t0;
                    while (pending.Count > 0 && pending[0].At <= t)
                    {
                        var st = pending[0];
                        pending.RemoveAt(0);
                        var a = MoveAnalyzer.Action(player, st.Action);
                        if (a == null)
                        {
                            continue;
                        }
                        if (st.Op == Op.Tap)
                        {
                            MoveAnalyzer.InputSim.Taps.Add(a);
                        }
                        else if (st.Op == Op.Hold)
                        {
                            MoveAnalyzer.InputSim.Held.Add(a);
                        }
                        else
                        {
                            MoveAnalyzer.InputSim.Held.Remove(a);
                        }
                    }
                    yield return null;
                    t = Time.time - t0;
                    string state = player.CurrentStateType.ToString();
                    if (state != lastState)
                    {
                        states.Add($"{state}@{t:F3}");
                        if (!stateAt.ContainsKey(state))
                        {
                            stateAt[state] = t;
                        }
                        lastState = state;
                    }
                    // FindObjectsOfType skips inactive objects: the ones already seen are checked too, to see them go off
                    foreach (var d in Object.FindObjectsOfType<EffectDealer>().Concat(spans.Keys.ToList()).Distinct())
                    {
                        if (before.Contains(d))
                        {
                            continue;
                        }
                        var c = d.GetComponent<Collider2D>();
                        bool live = Live(d, c);
                        if (!spans.TryGetValue(d, out var list))
                        {
                            if (!live)
                            {
                                continue;
                            }
                            list = new List<Span>();
                            spans[d] = list;
                        }
                        var open = list.Count > 0 && list[list.Count - 1].Off < 0f ? list[list.Count - 1] : null;
                        if (live)
                        {
                            if (open == null)
                            {
                                open = new Span { On = t, State = state, PlayerDx = root.position.x - p0.x };
                                list.Add(open);
                            }
                            var b = c.bounds;
                            open.MinX = Mathf.Min(open.MinX, b.min.x - p0.x);
                            open.MaxX = Mathf.Max(open.MaxX, b.max.x - p0.x);
                            open.MinY = Mathf.Min(open.MinY, b.min.y - p0.y);
                            open.MaxY = Mathf.Max(open.MaxY, b.max.y - p0.y);
                        }
                        else if (open != null)
                        {
                            open.Off = t;
                        }
                    }
                }
                MoveAnalyzer.InputSim.Held.Clear();
                Plugin.Log.LogInfo($"[Meter] {move.Label} states: {string.Join(" ", states)}");
                foreach (var kv in spans.OrderBy(kv => kv.Value[0].On))
                {
                    var d = kv.Key;
                    string path = d != null ? AttackAnalyzer.Path(d.transform, d.transform.root) : "(gone)";
                    string rootName = d != null ? d.transform.root.name : "-";
                    foreach (var s in kv.Value)
                    {
                        float since = stateAt.TryGetValue(s.State, out var st) ? s.On - st : -1f;
                        string off = s.Off >= 0f ? s.Off.ToString("F3") : "end";
                        Plugin.Log.LogInfo($"[Meter] {move.Label} HIT {rootName}/{path} type={(d != null ? d.type.ToString() : "?")} value={(d != null ? d.value : 0f):F0}"
                            + $" on={s.On:F3} off={off} in {s.State} +{since:F3} x=[{s.MinX:F0},{s.MaxX:F0}] y=[{s.MinY:F0},{s.MaxY:F0}] playerDx={s.PlayerDx:F0}");
                    }
                }
                Plugin.Log.LogInfo($"[Meter] {move.Label} end state={player.CurrentStateType} d=({root.position.x - p0.x:F0},{root.position.y - p0.y:F0})");
            }
            MoveAnalyzer.InputSim.Held.Clear();
            InputManager.SuspendInBackground = suspend;
            InputManager.Enabled = Application.isFocused;
            Object.Destroy(sim);
            Plugin.Log.LogInfo("[Meter] done");
        }
    }
}
