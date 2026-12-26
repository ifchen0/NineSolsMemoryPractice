using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace NineSolsMemoryPractice
{
    /// <summary>
    /// A copy of the player's sprite rig that plays Yi's animator states like the player does, with the player's
    /// scripts removed except the ones that only show effects (FxPlayer emits the slash effects from the pool when
    /// a clip switches its object on) or play sounds. Attack movement comes from the clips' root motion, scaled as
    /// PlayerAttackState does.
    /// </summary>
    internal class YiPuppet : MonoBehaviour
    {
        /// <summary>Script types kept on the copy: effect players only.</summary>
        private static readonly HashSet<string> KeptScripts = new HashSet<string>
        {
            "FxPlayer", "FxPlayerAnimationPlayer", "OnEnableHierarchyInvoker",
            // Sounds: the clips switch on objects whose SoundPlayer plays through the nearest emitter
            "SoundPlayer", "SoundEmitterProvider", "SoundEmitter", "AkGameObj", "SoundAdjuster_DisableStop", "SoundRTPCVariable",
            "SoundTriggerReceiver", "DisableStopSound",
            // Bends the hand talisman's sprite onto the hand's bones
            "SpriteSkin",
        };

        internal Animator Animator;
        internal int Facing = 1;
        internal float MoveScale = 0.55f;
        private float rightSign = 1f;
        private float scaleX = 1f;

        /// <summary>
        /// Builds the puppet at a world position. Returns null when the player is not there.
        /// </summary>
        internal static YiPuppet Create(Vector3 position)
        {
            var player = Player.i;
            if (player == null)
            {
                return null;
            }
            var src = player.animator;
            var holder = new GameObject("YiPuppetHolder");
            holder.SetActive(false);
            var rig = Instantiate(src.gameObject, holder.transform);
            rig.name = "YiPuppetRig";
            var follows = MapFollowers(src.gameObject, rig);
            var removed = new Dictionary<string, int>();
            for (int pass = 0; pass < 3; pass++)
            {
                foreach (var mb in rig.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    string n = mb.GetType().Name;
                    if (KeptScripts.Contains(n))
                    {
                        continue;
                    }
                    try
                    {
                        DestroyImmediate(mb);
                        removed[n] = removed.TryGetValue(n, out var c) ? c + 1 : 1;
                    }
                    catch
                    {
                    }
                }
            }
            foreach (var col in rig.GetComponentsInChildren<Collider2D>(true))
            {
                col.enabled = false;
            }
            // Some effect sprites get their material from a script at run time (a gold glow, a blend mode), and
            // some copy the body's frame each frame; with those scripts gone they would draw in Unity's magenta
            // in a frozen pose. Taken out: the animator may switch a renderer back on, but not a missing one.
            int noMaterial = 0;
            foreach (var r in rig.GetComponentsInChildren<Renderer>(true))
            {
                if (r.sharedMaterial != null)
                {
                    continue;
                }
                noMaterial++;
                if (r is SpriteRenderer)
                {
                    DestroyImmediate(r);
                }
                else
                {
                    r.enabled = false;
                }
            }

            // The effect sprites that keep a material (the green ghost of a drink) would hold the frame the body
            // showed when the copy was made: they follow the copy's body instead, as SpriteFollower did
            int following = 0;
            foreach (var f in follows)
            {
                if (f.Renderer == null)
                {
                    continue;
                }
                var c = f.Renderer.gameObject.AddComponent<Follow>();
                c.Target = f.Target;
                c.Transform = f.Transform;
                c.Scale = f.Scale;
                c.Alpha = f.Alpha;
                following++;
            }

            var root = new GameObject("YiPuppet");
            root.transform.position = position;
            var puppet = root.AddComponent<YiPuppet>();
            puppet.Animator = rig.GetComponent<Animator>();
            puppet.Animator.applyRootMotion = false;
            // Unity computes root motion only when a script on the animator's object handles OnAnimatorMove
            rig.AddComponent<Motion>().Owner = puppet;
            puppet.Animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            puppet.rightSign = Mathf.Sign(src.transform.lossyScale.x) * (player.Facing == Facings.Right ? 1f : -1f);
            puppet.scaleX = Mathf.Abs(src.transform.localScale.x);
            var offset = src.transform.position - player.transform.position;
            rig.transform.SetParent(root.transform, false);
            rig.transform.localPosition = offset;
            Destroy(holder);
            AutoAttributeManager.AutoReferenceAllChildren(rig);
            puppet.SetUpSound(rig);
            // A cutscene switches the player's body off behind its stand-in: the copy keeps its own on
            var body = rig.transform.Find("PlayerSprite");
            if (body != null && !body.gameObject.activeSelf)
            {
                Plugin.Log.LogInfo("[YiPuppet] body was switched off on the player (a cutscene), switched on in the copy");
                body.gameObject.SetActive(true);
            }
            rig.SetActive(true);
            for (int i = 0; i < src.parameterCount; i++)
            {
                var p = src.GetParameter(i);
                if (p.type == AnimatorControllerParameterType.Float)
                {
                    puppet.Animator.SetFloat(p.nameHash, src.GetFloat(p.nameHash));
                }
            }
            Plugin.Log.LogInfo($"[YiPuppet] built at {position}, {noMaterial} renderers without a material taken out, {following} follow the body, kept {rig.GetComponentsInChildren<MonoBehaviour>(true).Length} scripts, removed: "
                + string.Join(", ", removed.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key}x{kv.Value}")));
            puppet.Play("Idle");
            return puppet;
        }

        private class FollowLink
        {
            internal SpriteRenderer Renderer;
            internal SpriteRenderer Target;
            internal bool Transform;
            internal bool Scale;
            internal bool Alpha;
        }

        /// <summary>
        /// Pairs each SpriteFollower of the player's rig with the copy's renderer it sits on and the copy's
        /// renderer its original follows (the body, through the body's instance provider). A copy keeps the
        /// hierarchy, so both rigs list their components in the same order.
        /// </summary>
        private static List<FollowLink> MapFollowers(GameObject src, GameObject rig)
        {
            var links = new List<FollowLink>();
            var srcFollowers = src.GetComponentsInChildren<SpriteFollower>(true);
            var rigFollowers = rig.GetComponentsInChildren<SpriteFollower>(true);
            var srcRenderers = src.GetComponentsInChildren<SpriteRenderer>(true);
            var rigRenderers = rig.GetComponentsInChildren<SpriteRenderer>(true);
            if (srcFollowers.Length != rigFollowers.Length || srcRenderers.Length != rigRenderers.Length)
            {
                Plugin.Log.LogWarning($"[YiPuppet] copy differs from the player's rig: followers {srcFollowers.Length}/{rigFollowers.Length}, renderers {srcRenderers.Length}/{rigRenderers.Length}; effect sprites keep their frame");
                return links;
            }
            int outside = 0;
            for (int i = 0; i < srcFollowers.Length; i++)
            {
                var f = srcFollowers[i];
                int t = System.Array.IndexOf(srcRenderers, f.FollowRenderer);
                if (t < 0)
                {
                    outside++;
                    continue;
                }
                links.Add(new FollowLink
                {
                    Renderer = rigFollowers[i].GetComponent<SpriteRenderer>(),
                    Target = rigRenderers[t],
                    Transform = f.IsFollowTransform,
                    Scale = f.IsFollowScale,
                    Alpha = f.IsFollowAlpha,
                });
            }
            if (outside > 0)
            {
                Plugin.Log.LogInfo($"[YiPuppet] {outside} sprite followers follow nothing inside the player's rig");
            }
            return links;
        }

        /// <summary>
        /// SpriteFollower's frame copy, onto the copy's own body: the same frame, flip, place and, where the
        /// original did, scale and colour. Runs after YiRecolor and copies the game's frame behind the
        /// recoloured one: the recoloured frames are full rectangles, which these materials draw whole.
        /// </summary>
        [DefaultExecutionOrder(100)]
        private class Follow : MonoBehaviour
        {
            internal SpriteRenderer Target;
            internal bool Transform;
            internal bool Scale;
            internal bool Alpha;
            private SpriteRenderer self;

            private void Awake()
            {
                self = GetComponent<SpriteRenderer>();
            }

            private void LateUpdate()
            {
                if (Target == null || self == null)
                {
                    return;
                }
                self.sprite = YiRecolor.Original(Target.sprite);
                bool mirrored = Mathf.Sign(Target.transform.lossyScale.x) != Mathf.Sign(self.transform.lossyScale.x);
                self.flipX = mirrored ? !Target.flipX : Target.flipX;
                // As SpriteFollower: shown and hidden by its object and its colour, never by the renderer
                self.enabled = true;
                if (Transform)
                {
                    self.transform.SetPositionAndRotation(Target.transform.position, Target.transform.rotation);
                }
                if (Scale)
                {
                    self.transform.localScale = Target.transform.localScale;
                }
                if (Alpha)
                {
                    self.color = Target.color;
                }
            }
        }

        /// <summary>The puppet's own Wwise emitter, which moves with it.</summary>
        internal SoundEmitter Emitter;

        /// <summary>
        /// Gives the puppet its own sound emitter and points every copied SoundPlayer at it. The player's
        /// emitter provider sits above the animator, outside the copy, and the copies never get the level-start
        /// reset that lets pooled players sound, so without this the copy is silent.
        /// </summary>
        private void SetUpSound(GameObject rig)
        {
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
            var akType = HarmonyLib.AccessTools.TypeByName("AkGameObj");
            var go = new GameObject("[AudioEmitter]Yi");
            go.transform.SetParent(transform, false);
            var ak = akType != null ? go.AddComponent(akType) : null;
            Emitter = go.AddComponent<SoundEmitter>();
            typeof(SoundEmitter).GetField("akGameObj", flags)?.SetValue(Emitter, ak);
            var provider = gameObject.AddComponent<SoundEmitterProvider>();
            provider.emitter = Emitter;

            var lines = new List<string>();
            HookSound(rig, lines);
            Plugin.Log.LogInfo($"[YiPuppet] sound: ak={(ak != null)} players {lines.Count}");
        }

        /// <summary>
        /// Points the copied SoundPlayers under a root at the puppet's emitter and lets them play, as the level
        /// start does for the player's own.
        /// </summary>
        internal void HookSound(GameObject root, List<string> names = null)
        {
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var fProvider = typeof(SoundPlayer).GetField("emitterProvider", flags);
            var fStarted = typeof(SoundPlayer).GetField("_levelStarted", flags);
            var provider = GetComponent<SoundEmitterProvider>();
            foreach (var sp in root.GetComponentsInChildren<SoundPlayer>(true))
            {
                fProvider?.SetValue(sp, provider);
                fStarted?.SetValue(sp, true);
                names?.Add($"{sp.SoundName}@{sp.gameObject.name}{(sp.playOnEnable ? "" : " (manual)")}{(sp.dontDestroyWhenChangeScene ? " (cross)" : "")}");
                // Cross-scene sounds go to one shared emitter; the boss's must come from where it stands
                sp.dontDestroyWhenChangeScene = false;
            }
        }

        /// <summary>
        /// Copies one of the player's hit effect routers onto the puppet's rig, at the same place relative to the
        /// body, so effects that spawn at and follow their effect player appear on the puppet, and flip with it.
        /// </summary>
        internal EffectReceivedPlayerRouter CopyRouter(EffectReceivedPlayerRouter src)
        {
            if (src == null)
            {
                return null;
            }
            var playerRig = Player.i.animator.transform;
            var go = Instantiate(src.gameObject, Animator.transform);
            go.name = "Yi " + src.name;
            go.transform.localPosition = playerRig.InverseTransformPoint(src.transform.position);
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;
            AutoAttributeManager.AutoReferenceAllChildren(go);
            HookSound(go);
            go.SetActive(true);
            return go.GetComponent<EffectReceivedPlayerRouter>();
        }

        internal void Play(string state)
        {
            int hash = Animator.StringToHash(state);
            if (!Animator.HasState(0, hash))
            {
                Plugin.Log.LogWarning($"[YiPuppet] no state {state}");
                return;
            }
            Animator.Play(hash, 0, 0f);
        }

        /// <summary>The state is playing now, with no cross fade into another one under way.</summary>
        internal bool IsPlaying(string state)
        {
            return !Animator.IsInTransition(0) && Animator.GetCurrentAnimatorStateInfo(0).IsName(state);
        }

        /// <summary>The state playing now has run to its end.</summary>
        internal bool StateDone(string state)
        {
            var info = Animator.GetCurrentAnimatorStateInfo(0);
            return info.IsName(state) && info.normalizedTime >= 1f;
        }

        private void LateUpdate()
        {
            ApplyFacing();
        }

        /// <summary>Turns the rig to Facing now; else it turns at the end of the frame.</summary>
        internal void ApplyFacing()
        {
            if (Animator == null)
            {
                return;
            }
            var t = Animator.transform;
            float parentSign = Mathf.Sign(transform.lossyScale.x);
            t.localScale = new Vector3(scaleX * Facing * rightSign * parentSign, t.localScale.y, t.localScale.z);
        }

        /// <summary>
        /// Moves the puppet by the clip's root motion, as Player.OnRebindAnimatorMove does with the attack
        /// state's scale. The delta is in world space, so it already follows the rig's facing.
        /// </summary>
        private void ApplyMotion(Vector3 delta)
        {
            transform.position += new Vector3(delta.x * MoveScale, 0f, 0f);
        }

        /// <summary>Forwards the animator's root motion from the rig to the puppet root.</summary>
        private class Motion : MonoBehaviour
        {
            internal YiPuppet Owner;
            private Animator animator;

            private void Awake()
            {
                animator = GetComponent<Animator>();
            }

            private void OnAnimatorMove()
            {
                if (Owner != null && animator != null)
                {
                    Owner.ApplyMotion(animator.deltaPosition);
                }
            }
        }
    }
}
