using System.Collections.Generic;
using RCGFSM.Projectiles;
using UnityEngine;

namespace NineSolsMemoryPractice
{
    internal partial class HubYi
    {
        // ---- Homing arrows on their way ----
        //
        // A 追蹤箭 Lv3 arrow circles back at Yi after each hit, about once a second (test A-28: one arrow, hits at
        // 0.1, 0.9 and 1.9 s), and shots fired one after another stay on screen together. The shot is read once,
        // when the player starts it; the returns came in unseen, and the shot's end was read as a whiff and run
        // at. Each arrow that chases Yi is now watched as it comes.

        /// <summary>Homing arrows that took Yi as their target (ArrowFollowPatch).</summary>
        private static readonly List<PlayerArrowProjectileFollower> chasingArrows = new List<PlayerArrowProjectileFollower>();

        private readonly Dictionary<PlayerArrowProjectileFollower, Vector3> arrowLastPos = new Dictionary<PlayerArrowProjectileFollower, Vector3>();

        /// <summary>Each chasing arrow's velocity, from its last two frames (kept apart from the position, which a later look in the same frame overwrites).</summary>
        private readonly Dictionary<PlayerArrowProjectileFollower, Vector3> arrowVel = new Dictionary<PlayerArrowProjectileFollower, Vector3>();

        /// <summary>
        /// An arrow is taken as coming from the side it flies in from while it flies across at least this
        /// share of its speed; one falling nearly straight down comes from the side it is on.
        /// </summary>
        private const float CrossFlightShare = 0.3f;

        /// <summary>
        /// The parry is started this long before the arrow's hit: inside the accurate window (0.133 s), and
        /// early enough for the frame steps (the arrow flies near 950 a second).
        /// </summary>
        private const float HomingParryLead = 0.12f;

        /// <summary>
        /// Arrows from both sides within this of each other are met with one air parry, which takes every side
        /// and blocks for 0.35 s (from the first arrow's parry the second still lands in it). Further apart, the
        /// ground parry turns to each in its turn (it starts 0.12 s ahead, after the first one's deflect).
        /// </summary>
        private const float CrossfireGap = 0.2f;

        /// <summary>How soon the first of the two arrows is looked at for the jump: the jump plus the parry lead.</summary>
        private const float CrossfireLook = 0.25f;

        /// <summary>A homing shot this recent may not be chasing yet (the read comes as the shot starts).</summary>
        private const float HomingShotFresh = 1f;

        /// <summary>Homing arrows still chasing Yi.</summary>
        private bool ArrowsChasing
        {
            get
            {
                PruneArrows();
                return chasingArrows.Count > 0;
            }
        }

        /// <summary>When a homing arrow was last in the air without a target yet: still on its way to Yi.</summary>
        private static float looseHomingAt = -99f;

        /// <summary>
        /// A homing arrow in the air, chasing or about to, whatever bow the player holds by now: it is back about
        /// every 0.6 s, sooner than a drink (0.5 s and the way back to the stand) or the shield (0.8 s) is through.
        /// </summary>
        private bool HomingOut => ArrowsChasing || Time.time - looseHomingAt < 0.1f;

        /// <summary>The longest wait for the arrows to end before a drink (one lives about 2.8 s); then on with the fight.</summary>
        private const float HomingWaitMax = 3f;

        private float homingWaitFrom = -99f;
        private float homingWaitAt = -99f;

        /// <summary>
        /// Room to drink, but a homing arrow is still out: stands ready to parry it instead (play 2026-12-25: three
        /// drinks in a row broken by the one arrow). False once waited out: shots kept coming.
        /// </summary>
        private bool WaitsForHoming(float dist)
        {
            if (Time.time - homingWaitAt > 1f)
            {
                homingWaitFrom = Time.time;
                Think($"no drink at {dist:F0}: a homing arrow is out");
            }
            homingWaitAt = Time.time;
            if (Time.time - homingWaitFrom > HomingWaitMax)
            {
                return false;
            }
            ToIdle(0.1f);
            return true;
        }

        private void PruneArrows()
        {
            var target = arrowTarget;
            for (int i = chasingArrows.Count - 1; i >= 0; i--)
            {
                var a = chasingArrows[i];
                if (a == null || !a.isActiveAndEnabled || target == null || a.FollowTarget != target)
                {
                    Plugin.Log.LogInfo($"[HubYi] {Time.time:F2} homing arrow dropped: {(a == null ? "gone" : !a.isActiveAndEnabled ? "inactive" : target == null ? "no target" : $"follows {(a.FollowTarget != null ? a.FollowTarget.name : "nothing")}{(a.FollowActor != null ? $" actor {a.FollowActor.name}" : "")}")}");
                    if (a != null)
                    {
                        arrowLastPos.Remove(a);
                        arrowVel.Remove(a);
                    }
                    chasingArrows.RemoveAt(i);
                }
            }
        }

        /// <summary>
        /// Every frame: the homing arrow about to hit is parried, from wherever it comes (Yi turns to it: the
        /// ground parry faces one way), in the air with the air parry.
        /// </summary>
        private void ParryHomingArrows()
        {
            if (!ArrowsChasing || mode == Mode.Dead)
            {
                return;
            }
            var target = arrowTarget;
            PlayerArrowProjectileFollower soonest = null;
            float soonestEta = float.MaxValue;
            var etas = new List<(float eta, float side)>();
            foreach (var a in chasingArrows)
            {
                var pos = a.transform.position;
                bool seen = arrowLastPos.TryGetValue(a, out var last);
                arrowLastPos[a] = pos;
                if (!seen || Time.deltaTime <= 0f)
                {
                    continue;
                }
                var d = target.position - pos;
                d.z = 0f;
                var v = (pos - last) / Time.deltaTime;
                v.z = 0f;
                arrowVel[a] = v;
                float closing = d.sqrMagnitude > 0.01f ? Vector3.Dot(v, d.normalized) : 0f;
                if (closing <= 1f)
                {
                    continue;
                }
                float eta = d.magnitude / closing;
                etas.Add((eta, ArrowFrom(a)));
                if (eta < soonestEta)
                {
                    soonestEta = eta;
                    soonest = a;
                }
            }
            if (soonest == null || IsBlocking)
            {
                return;
            }
            float side = ArrowFrom(soonest);
            if (!Airborne && soonestEta <= CrossfireLook && HomingParryFree && Crossfire(etas, soonestEta, side))
            {
                Think($"air parry the homing arrows from both sides ({soonestEta:F2}s off)");
                Plugin.Log.LogInfo($"[HubYi] {Time.time:F2} homing crossfire: {string.Join(", ", etas.ConvertAll(e => $"{e.eta:F2}s at {e.side:F0}"))}");
                hurtVel = 0f;
                Face(side);
                float parryAt = soonestEta - HomingParryLead;
                // A tap: he falls on through the parry, and the ground's own parry is there again once he is down
                StartAir(new AirPlan { Name = "AirParry", Steer = Steer.None, Hold = 0f, Act = AirAct.Parry, ActAt = Mathf.Max(0.02f, parryAt) });
                if (parryAt <= 0f)
                {
                    // Inside the lead already (seen out of a parry's deflect, test A-28-rapid: 0.03 s left): the
                    // parry goes up with the jump, in this frame; a frame later the jump had dropped the guard
                    acted = true;
                    AirParry();
                }
                return;
            }
            if (soonestEta > HomingParryLead)
            {
                return;
            }
            if (Airborne)
            {
                if (mode == Mode.Air && segment == null && airAction == null && AirParryReady)
                {
                    Think($"air parry the homing arrow ({soonestEta:F2}s off)");
                    Face(side);
                    AirParry();
                }
                return;
            }
            if (!HomingParryFree)
            {
                return;
            }
            Think($"parry the homing arrow from the {(Mathf.Sign(side) == puppet.Facing ? "front" : "back")} ({soonestEta:F2}s off)");
            Plugin.Log.LogInfo($"[HubYi] {Time.time:F2} homing parry: {chasingArrows.Count} chasing, soonest {HomingArrowWhere(soonest)}");
            hurtVel = 0f;
            StartParry(side);
        }
        /// <summary>
        /// The side a homing arrow comes at Yi from: against its flight across (an arrow passing through him is
        /// still in front once past his middle, as it hits again on the way out), or where it is when it falls
        /// nearly straight; a far side stands for the flight one.
        /// </summary>
        private float ArrowFrom(PlayerArrowProjectileFollower a)
        {
            float at = a.transform.position.x - transform.position.x;
            if (arrowVel.TryGetValue(a, out var v) && v.sqrMagnitude > 1f && Mathf.Abs(v.x) >= CrossFlightShare * v.magnitude)
            {
                return v.x > 0f ? -50f : 50f;
            }
            return at;
        }

        /// <summary>
        /// The side a projectile hit comes from: a homing arrow's flight (ArrowFrom); the player's other arrows
        /// fly straight from the player; anything else, where it is.
        /// </summary>
        private float ProjectileFrom(EffectDealer d)
        {
            var a = d.GetComponentInParent<PlayerArrowProjectileFollower>();
            if (a != null)
            {
                return ArrowFrom(a);
            }
            var player = Player.i;
            if (player != null && IsPlayerArrow(d))
            {
                return player.transform.position.x - transform.position.x;
            }
            return d.transform.position.x - transform.position.x;
        }

        /// <summary>On the ground, free to parry a homing arrow.</summary>
        private bool HomingParryFree => mode == Mode.Idle || mode == Mode.Approach || mode == Mode.Space || mode == Mode.Parry
            // A parry's own deflect is parried out of at once, as the player parries again from it
            || (mode == Mode.Hurt && lie == Lie.None && (modeTime >= HurtCancelAt || InDeflect));

        /// <summary>Another arrow coming from the other side soon after the first.</summary>
        private static bool Crossfire(List<(float eta, float side)> etas, float firstEta, float firstSide)
        {
            foreach (var (eta, side) in etas)
            {
                if (Mathf.Abs(side) >= FrontSlack && Mathf.Sign(side) != Mathf.Sign(firstSide) && eta - firstEta <= CrossfireGap)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Log: which homing arrow, where it is from Yi and which way it flies (facing and the arrow's step this frame).</summary>
        private string HomingArrowWhere(Component c)
        {
            var a = c != null ? c.GetComponentInParent<PlayerArrowProjectileFollower>() : null;
            if (a == null)
            {
                return "arrow ?";
            }
            var pos = a.transform.position;
            string step = arrowLastPos.TryGetValue(a, out var last) && Time.deltaTime > 0f ? $"{(pos.x - last.x) / Time.deltaTime:F0},{(pos.y - last.y) / Time.deltaTime:F0}" : "?";
            return $"arrow #{a.GetInstanceID()} at {pos.x - transform.position.x:F0},{pos.y - transform.position.y:F0} v {step} from {(ArrowFrom(a) > 0f ? "right" : "left")} facing {puppet.Facing}";
        }
    }
}
