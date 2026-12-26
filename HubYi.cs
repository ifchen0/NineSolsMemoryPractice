using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Events;
using Random = UnityEngine.Random;

namespace NineSolsMemoryPractice
{
    /// <summary>
    /// Prototype: a Yi boss spawned in the Battle Memories hub, built from scratch on a YiPuppet. The game's own
    /// damage parts are added to the puppet: damage dealers on the hit box objects the attack clips switch on (so
    /// hits land on the clips' own frames), a parriable attack effect owned by this boss (so the player's parry
    /// works as against a monster), and an effect receiver on the body for the player's sword.
    /// </summary>
    internal partial class HubYi : MonoBehaviour, IEffectOwner, IParriableOwner
    {
        internal static bool Enabled;
        internal static KeyCode SpawnKey = KeyCode.F9;
        internal static HubYi Current;
        internal const string HubScene = "VR_Challenge_Hub";

        /// <summary>
        /// From the memory fights' own bosses: about 5470 a phase, 11600 a fight on average (5100 to 21000). With
        /// the revive (1250) and eight potions (775 each) Yi has at most about 12450.
        /// </summary>
        private const float MaxHp = 5000f;

        /// <summary>
        /// What the player's amounts are scaled to Yi by (the potion, 奉還玉, 快攻玉, internal injury's recovery):
        /// not MaxHp, as the player's damage is not scaled either. By MaxHp a potion would undo 2580 damage.
        /// </summary>
        private const float ScaleHp = 1500f;

        // Measured on the real player by MoveAnalyzer: run speed, and the charge timeline of a held attack
        // (Attack1, glow from 0.5 s, fully charged from 1.5 s)
        private const float RunSpeed = 145f;
        private const float ChargeGlowAt = 0.5f;
        private const float ChargedAt = 1.5f;
        private const float ComboRange = 60f;
        private const float DashAttackReach = 100f;
        // The player's accurate parry window (PlayerParryState.spamDatas[0]) and how long a parry blocks
        private const float AccurateWindow = 2f / 15f;
        private const float ParryBlockTime = 0.35f;
        private const float Gravity = 900f;
        private const float MaxFall = 420f;
        // PushAwayEffect: a blocked attack knocks its owner back 200 (and up 0.3 of that)
        private const float ParriedKnock = 200f;

        private enum Mode { Idle, Approach, Attack, ChargeUp, Move, Air, Parry, Foo, Counter, Heal, Shield, Hurt, Space, Dead }

        /// <summary>What an approach does when it reaches its goal.</summary>
        private enum Then { Decide, Combo, DashAttack, Queue, Wave }

        /// <summary>A recorded move: per frame the time, offset from the start (facing right) and state hash.</summary>
        private class Curve
        {
            internal float[] T, X, Y;
            internal int[] H;
            internal float Length => T[T.Length - 1];
        }

        private static Dictionary<string, Curve> curves;
        private static readonly int AirChargeHash = Animator.StringToHash("AirChargeAttack");
        private static readonly int ParryAirHash = Animator.StringToHash("ParryAir");

        private YiPuppet puppet;

        /// <summary>The copied slide back sound, played by code on the player (PlayerParryState.playerSlideSFX).</summary>
        private SoundPlayer slideSfx;

        private EffectReceivedPlayerRouter hurtRouter;
        private EffectReceivedPlayerRouter accurateRouter;
        private EffectReceivedPlayerRouter lateRouter;

        /// <summary>Plays a sound from the boss's own emitter.</summary>
        private void PlaySfx(string name)
        {
            if (puppet.Emitter != null)
            {
                SingletonBehaviour<ApplicationCore>.Instance.soundManager.PlaySound(name, puppet.Emitter.gameObject);
            }
        }
        private Animator chargeFx;
        private readonly List<GameObject> parts = new List<GameObject>();
        private ParriableAttackEffect parriable;
        private Mode mode = Mode.Idle;
        private float modeTime;
        private float idleFor = 1f;
        private readonly Queue<string> queue = new Queue<string>();
        private string playing = "";
        private float hp = MaxHp;
        private UIBossHP hpUi;
        private float shownHp = MaxHp;
        private float hurtVel;
        private float hurtVelY;
        private string hurtAnim = "HurtNotMove";
        private float hurtAnimAt;
        private float groundY;
        private float internalInjury;
        private float approachGoal = ComboRange;
        private Then approachThen;
        private string move = "";
        private Curve curve;
        private float moveXScale = 1f;
        private Vector3 moveOrigin;
        /// <summary>
        /// The facing the move set off with: its path is mirrored by this, not by the facing now, so a turn in
        /// the middle of it (to the player behind at the roll's end) turns him round without throwing him to
        /// the mirrored spot (play: he jumped back to where the roll started).
        /// </summary>
        private int moveFacing = 1;
        private int moveIdx;
        private int moveHash;
        private float moveAfter = 0.3f;
        private bool turnBack;
        private float parryStart = -10f;
        private bool counterNext;
        private bool chargeAir;
        private float chargeRelease;
        private int chargeStage;
        private PlayerStateType lastPlayerState;

        public AllianceType allianceType => AllianceType.Enemy;
        public ParriableAttackEffect GetParriable => StrongHitNow ? strongParriable : parriable;
        public MonsterBase BindMonster => null;

        internal string ModeName => mode == Mode.Attack ? playing : mode == Mode.Move ? "Move:" + move : mode == Mode.Air ? "Air:" + AirName : mode.ToString();
        internal float Hp => hp;
        internal bool IsDead => mode == Mode.Dead;
        internal UIBossHP HpUi => hpUi;

        /// <summary>Standing still through the arena's intro: no reading of the player, no decisions, no health bar.</summary>
        internal bool Held { get; private set; }

        /// <summary>The intro is over: the health bar comes up and the fight starts.</summary>
        internal void EndIntro()
        {
            if (!Held)
            {
                return;
            }
            Held = false;
            ShowHpBar();
            ToIdle(0.3f);
        }

        /// <summary>Auto test: ends the fight at once.</summary>
        internal void TestKill()
        {
            if (mode != Mode.Dead)
            {
                hp = 0f;
                Die();
            }
        }

        /// <summary>Spawns the boss at a world position, replacing the one already there.</summary>
        /// <summary>The bank of Eigong's fight, kept loaded (counted with the game's own loads) while a Yi is up.</summary>
        private const string YiGongBank = "A11_Boss_YiGong";
        private bool bankLoaded;

        internal static HubYi Spawn(Vector3 position, bool held = false)
        {
            if (Current != null)
            {
                Destroy(Current.gameObject);
                Current = null;
            }
            var puppet = YiPuppet.Create(position);
            if (puppet == null)
            {
                return null;
            }
            puppet.gameObject.name = "HubYi";
            var boss = puppet.gameObject.AddComponent<HubYi>();
            boss.Held = held;
            // Eigong's own sounds (the talisman stuck on the player) are only in his fight's bank
            AkBankManager.LoadBank(YiGongBank, false, false, boss);
            // The monster shield's raising sound is in the shield totems' bank
            AkBankManager.LoadBank(ShieldBank, false, false, boss);
            boss.bankLoaded = true;
            boss.Build(puppet);
            Current = boss;
            return boss;
        }

        private void Build(YiPuppet p)
        {
            puppet = p;
            var rig = puppet.Animator.transform;
            puppet.MoveScale = 0f;
            slideSfx = rig.GetComponentsInChildren<SoundPlayer>(true).FirstOrDefault(sp => sp.SoundName == "Player_SFX_Slideback" && !sp.playOnEnable);
            // Copies of the player's hit effect routers: the hurt blood and sound, and the parry sparks and sounds
            hurtRouter = puppet.CopyRouter(Player.i.GetComponentsInChildren<EffectReceivedPlayerRouter>(true)
                .FirstOrDefault(r => r.transform.parent != null && r.transform.parent.name == "DamageReceiver"));
            if (hurtRouter != null)
            {
                // Keep the blood but not the player's own hurt voice: a table that only plays the empty sound
                var silent = ScriptableObject.CreateInstance<SoundTable>();
                silent.addtionSound = new[] { SingletonBehaviour<ApplicationCore>.Instance.soundManager.EmptySoundSO.SoundName };
                silent.onlyAddtionSound = true;
                hurtRouter.soundTable = silent;
            }
            var parryState = Player.i.FindState(PlayerStateType.Parry) as PlayerParryState;
            if (parryState != null)
            {
                accurateRouter = puppet.CopyRouter(parryState.AccurateParryEffectPlayer);
                lateRouter = puppet.CopyRouter(parryState.NonAccurateParryEffectPlayer);
            }
            Plugin.Log.LogInfo($"[HubYi] effect routers: hurt={hurtRouter != null} accurate={accurateRouter != null} late={lateRouter != null}");

            var parryGo = new GameObject("YiParriable");
            parryGo.SetActive(false);
            parryGo.transform.SetParent(transform, false);
            parriable = parryGo.AddComponent<ParriableAttackEffect>();
            InitEvents(parriable);
            AccessTools.Field(typeof(ParriableAttackEffect), "_parriableOwner").SetValue(parriable, this);
            parryGo.SetActive(true);
            parts.Add(parryGo);

            AddDealer(rig, "HitBoxManager/AttackFront", 40f);
            AddDealer(rig, "HitBoxManager/Third Attack", ThirdDamage);
            AddDealer(rig, "HitBoxManager/ChargedAttackFront/Posture Decrease", ChargedDamage);
            AddHurtbox(rig, "Health(Don'tKey)");
            BuildPlayerFoo(rig, "Health(Don'tKey)");
            BuildFoo(rig);
            BuildSkills(rig);
            BuildJades(rig);
            BuildShield(rig);
            BuildShadow(rig);
            if (SpriteWatchOn)
            {
                gameObject.AddComponent<SpriteWatch>().Init(this, rig);
            }

            var player = Player.i;
            if (player != null && player.chargeAttackParticleAnim != null)
            {
                string path = RelPath(player.chargeAttackParticleAnim.transform, player.animator.transform);
                chargeFx = path == null ? null : rig.Find(path)?.GetComponent<Animator>();
                Plugin.Log.LogInfo($"[HubYi] charge effect animator {path ?? "(not under the sprite rig)"} found={chargeFx != null}");
            }
            var sprite = rig.Find("PlayerSprite");
            // The body is one drawn sprite per frame: only its yellow robe is recoloured
            if (sprite != null && sprite.GetComponent<SpriteRenderer>() != null)
            {
                // The copy shares the player's material instance, which the player's hurt flash tints: give the
                // boss its own
                var sr = sprite.GetComponent<SpriteRenderer>();
                if (sr.sharedMaterial != null)
                {
                    sr.material = new Material(sr.sharedMaterial) { name = sr.sharedMaterial.name + " (Yi)" };
                    // Copied mid tint (the player's own hurt or heal look at that moment), it would keep the tint
                    // until Yi's first flash faded it: started from no tint instead (play: odd colours as the
                    // second fight began)
                    SetTint(sr.material, new Color(0f, 0f, 0f, 1f));
                }
                YiRecolor.Preload();
                sprite.gameObject.AddComponent<YiRecolor>();
            }
            groundY = transform.position.y;
            if (!Held)
            {
                ShowHpBar();
            }
            Plugin.Log.LogInfo($"[HubYi] spawned at {transform.position} hp={hp}");
            ToIdle(1.0f);
        }

        /// <summary>
        /// A damage dealer that follows a hit box object of the rig: the attack clips switch that object on and
        /// off, so the dealer is live exactly on the clip's hit frames. Its collider copies the hit box's shape.
        /// </summary>
        private GameObject AddDealer(Transform rig, string path, float damage, bool canParry = true)
        {
            var node = rig.Find(path);
            if (node == null)
            {
                Plugin.Log.LogWarning($"[HubYi] no hit box {path}");
                return null;
            }
            var go = new GameObject("YiDamage");
            go.SetActive(false);
            go.layer = LayerMask.NameToLayer("EffectDealer");
            go.transform.SetParent(node, false);
            var col = CopyShape(node.GetComponent<Collider2D>(), go);
            TrackShape(node.GetComponent<Collider2D>(), col);
            MakeDealer(go, col, damage, canParry);
            go.SetActive(true);
            parts.Add(go);
            Plugin.Log.LogInfo($"[HubYi] dealer on {path}: {Shape(col)} dmg={damage}{(canParry ? "" : " (not parriable)")}");
            return go;
        }

        /// <summary>
        /// Makes an inactive object an enemy attack on the player: a damage dealer, parriable through the boss or
        /// not parriable at all (no parry binding, as DamageReceiver.IsHitDamageNotParried reads it).
        /// </summary>
        private void MakeDealer(GameObject go, Collider2D col, float damage, bool canParry)
        {
            MakeDealer(go, col, damage, canParry ? parriable : null, canParry ? this : null);
        }

        /// <summary>The same, parried through another owner (null: not parriable).</summary>
        private void MakeDealer(GameObject go, Collider2D col, float damage, ParriableAttackEffect parry, IParriableOwner owner)
        {
            bool canParry = parry != null;
            AddBody(go);
            var ed = go.AddComponent<EffectDealer>();
            ed.type = EffectType.EnemyAttack;
            ed.groupTag = "";
            var dd = go.AddComponent<DamageDealer>();
            dd.damageAmount = damage;
            dd.type = DamageType.MonsterAttack;
            dd.parriable = canParry;
            dd.bindingParry = parry;
            // As every boss body attack and projectile in the game: a ground parry must face the hit (or hold
            // toward it). The field's default, IgnoreFacing, let a parry with the back to Yi block too.
            dd.facingDetectionRule = FacingDetectionRule.FaceToFace;
            dd.effectDealer = ed;
            var td = go.AddComponent<TriggerDetector>();
            InitEvents(ed);
            InitEvents(dd);
            InitEvents(td);
            AccessTools.Field(typeof(EffectDealer), "_myCollider").SetValue(ed, col);
            // ICustomEffectDealer is internal to the game: build the array from the field's own type
            var customField = AccessTools.Field(typeof(EffectDealer), "customDealers");
            var custom = Array.CreateInstance(customField.FieldType.GetElementType(), 1);
            custom.SetValue(dd, 0);
            customField.SetValue(ed, custom);
            AccessTools.Field(typeof(EffectDealer), "valueProvider").SetValue(ed, dd);
            AccessTools.Field(typeof(EffectDealer), "fxTimingOverrider").SetValue(ed, dd);
            if (canParry)
            {
                AccessTools.Field(typeof(DamageDealer), "_parriableOwner").SetValue(dd, owner);
            }
            AccessTools.Field(typeof(TriggerDetector), "myCollider").SetValue(td, col);
            AccessTools.Field(typeof(AbstractEmitter), "effectDealers").SetValue(td, new[] { ed });
        }

        private Collider2D hurtCol;

        /// <summary>The body's receiver for the player's sword (posture decrease effects).</summary>
        private void AddHurtbox(Transform rig, string path)
        {
            var node = rig.Find(path);
            if (node == null)
            {
                Plugin.Log.LogWarning($"[HubYi] no body collider {path}");
                return;
            }
            var go = new GameObject("YiHurtbox");
            go.SetActive(false);
            go.layer = LayerMask.NameToLayer("EffectReceiver");
            go.transform.SetParent(node, false);
            var col = CopyShape(node.GetComponent<Collider2D>(), go);
            TrackShape(node.GetComponent<Collider2D>(), col);
            AddBody(go);
            var er = go.AddComponent<EffectReceiver>();
            er.effectType = EffectType.PostureDecreaseEffect;
            er.groupTag = "";
            er.facingRule = FacingDetectionRule.IgnoreFacing;
            er.Owner = this;
            InitEvents(er);
            AccessTools.Field(typeof(EffectReceiver), "myCollider2D").SetValue(er, col);
            er.OnHitEnterEvent.AddListener(OnSwordHit);
            hurtCol = col;
            go.SetActive(true);
            parts.Add(go);
            Plugin.Log.LogInfo($"[HubYi] hurtbox on {path}: {Shape(col)}");
        }

        private static Collider2D CopyShape(Collider2D src, GameObject go)
        {
            if (src is PolygonCollider2D poly)
            {
                var c = go.AddComponent<PolygonCollider2D>();
                c.offset = poly.offset;
                c.pathCount = poly.pathCount;
                for (int i = 0; i < poly.pathCount; i++)
                {
                    c.SetPath(i, poly.GetPath(i));
                }
                c.isTrigger = true;
                return c;
            }
            if (src is CircleCollider2D circle)
            {
                var cc = go.AddComponent<CircleCollider2D>();
                cc.radius = circle.radius;
                cc.offset = circle.offset;
                cc.isTrigger = true;
                return cc;
            }
            var box = go.AddComponent<BoxCollider2D>();
            if (src is BoxCollider2D b)
            {
                box.size = b.size;
                box.offset = b.offset;
            }
            else
            {
                box.size = new Vector2(30f, 60f);
                box.offset = new Vector2(0f, 30f);
            }
            box.isTrigger = true;
            return box;
        }

        /// <summary>The rig's hit boxes whose shape the boss's copies follow.</summary>
        private readonly List<KeyValuePair<Collider2D, Collider2D>> shapes = new List<KeyValuePair<Collider2D, Collider2D>>();

        private void TrackShape(Collider2D src, Collider2D copy)
        {
            if (src != null && copy != null)
            {
                shapes.Add(new KeyValuePair<Collider2D, Collider2D>(src, copy));
            }
        }

        /// <summary>
        /// The clips animate the hit boxes' shape (the palm's box moves out from the body as it widens), and the
        /// copies were cut from the shape at build time: they follow the original every frame.
        /// </summary>
        private void SyncShapes()
        {
            foreach (var kv in shapes)
            {
                var src = kv.Key;
                var copy = kv.Value;
                if (src == null || copy == null)
                {
                    continue;
                }
                if (src is BoxCollider2D sb && copy is BoxCollider2D cb)
                {
                    if (cb.size != sb.size)
                    {
                        cb.size = sb.size;
                    }
                    if (cb.offset != sb.offset)
                    {
                        cb.offset = sb.offset;
                    }
                }
                else if (src is CircleCollider2D sc && copy is CircleCollider2D cc)
                {
                    if (cc.radius != sc.radius)
                    {
                        cc.radius = sc.radius;
                    }
                    if (cc.offset != sc.offset)
                    {
                        cc.offset = sc.offset;
                    }
                }
                else if (copy.offset != src.offset)
                {
                    copy.offset = src.offset;
                }
            }
        }

        private static void AddBody(GameObject go)
        {
            var rb = go.AddComponent<Rigidbody2D>();
            rb.bodyType = RigidbodyType2D.Kinematic;
            rb.useFullKinematicContacts = true;
            rb.simulated = true;
        }

        /// <summary>Components made by AddComponent can have null UnityEvent fields; the game expects them set.</summary>
        private static void InitEvents(Component c)
        {
            for (var t = c.GetType(); t != null && t != typeof(MonoBehaviour); t = t.BaseType)
            {
                foreach (var f in t.GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly))
                {
                    if (typeof(UnityEventBase).IsAssignableFrom(f.FieldType) && !f.IsInitOnly && f.GetValue(c) == null && !f.FieldType.IsAbstract)
                    {
                        f.SetValue(c, Activator.CreateInstance(f.FieldType));
                    }
                }
            }
        }

        private void OnSwordHit(EffectHitData data)
        {
            TakeHit(data, false);
        }

        /// <summary>
        /// A hit from the player; an unblockable one (a talisman palm or explosion) goes past parries, an
        /// undodgeable one (the talisman's detonation: only breaking the move that sets it off stops it) past rolls.
        /// </summary>
        private void TakeHit(EffectHitData data, bool unblockable, bool undodgeable = false)
        {
            if (mode == Mode.Dead || data == null || data.dealer == null)
            {
                return;
            }
            // PlayerRollState turns the receivers off for the whole roll and 0.05 s after it
            if (!undodgeable && Time.time < dodgeUntil)
            {
                Plugin.Log.LogInfo($"[HubYi] {Time.time:F2} DODGED {data.dealer.name} in {ModeName}");
                Rec("DODGED " + data.dealer.name);
                return;
            }
            if (Time.time < reviveUntil)
            {
                Plugin.Log.LogInfo($"[HubYi] {Time.time:F2} REVIVE INVINCIBLE {data.dealer.name}");
                return;
            }
            // The shield: a hit that came round it to the body is still the shield's; the breaking attack's
            // other hit boxes were taken with the break
            if (TakenAsBreak(data.dealer))
            {
                return;
            }
            float dmg = data.dealer.FinalValue;
            // The talisman palm is never parried (in the game only a dodge or a roll gets away from it)
            unblockable |= IsPlayerPalm(data.dealer);
            // So are the first two arrows (穿雲箭, the exploding one); the homing one is parried
            bool arrow = IsPlayerArrow(data.dealer);
            bool homing = arrow && IsHomingArrow(data.dealer);
            if (arrow)
            {
                Plugin.Log.LogInfo($"[HubYi] {Time.time:F2} arrow hit {data.dealer.name} detail={data.dealer.detailType} parriable={homing} blocking={IsBlocking} {HomingArrowWhere(data.dealer)}");
            }
            // The exploding arrow's blast hurts as the ground does: nothing stops it
            if (IsArrowBlast(data.dealer))
            {
                unblockable = true;
                NoteBlast(data.dealer);
            }
            // The counter takes every direct attack but the talisman: 穿雲箭 too, which a parry does not stop
            bool counterable = !unblockable && (!arrow || homing || IsPiercingArrow(data.dealer));
            unblockable |= arrow && !homing;
            if (counterable && InCounterWindow && !GuardsFrom(data.dealer))
            {
                Rec("BEHIND counter");
                Plugin.Log.LogInfo($"[HubYi] {Time.time:F2} {data.dealer.name} from behind: past the counter");
            }
            else if (counterable && InCounterWindow)
            {
                NoteGuarded(data.dealer);
                Countered(data);
                return;
            }
            if (!unblockable && IsBlocking && !GuardsFrom(data.dealer))
            {
                Rec("BEHIND parry");
                Plugin.Log.LogInfo($"[HubYi] {Time.time:F2} {data.dealer.name} from behind: past the parry");
            }
            else if (!unblockable && IsBlocking)
            {
                NoteGuarded(data.dealer);
                Deflect(dmg, data);
                return;
            }
            // Past the guard, the shield takes it: a clink, or the break for a breaking attack
            if (shieldUp)
            {
                OnShieldHit(data);
                return;
            }
            CountHit();
            if (hpUi != null)
            {
                hpUi.animator.Play("Hurt", 0, 0f);
            }
            PlayRouter(hurtRouter, data);
            HitSound(data.dealer);
            // 無懼玉: the talisman's charge takes the whole hit as internal injury, and goes on
            if (EnduresAll)
            {
                TakeInternal(dmg);
                Rec("ENDURED " + data.dealer.name);
                Plugin.Log.LogInfo($"[HubYi] {Time.time:F2} ENDURED {data.dealer.name} value={dmg:F1} hp={hp:F0} internal={internalInjury:F0} in {ModeName}");
                return;
            }
            // A real hit loses the internal injury for good, as PlayerHealth.ReceiveDamage does; 化傷玉 then
            // takes part of it as new internal injury
            internalInjury = 0f;
            TakeInternal(dmg * HurtInternalRatio);
            hp = Mathf.Max(0f, hp - dmg * (1f - HurtInternalRatio));
            Rec("HURT " + data.dealer.name);
            Plugin.Log.LogInfo($"[HubYi] {Time.time:F2} HURT by {data.dealer.name} type={data.dealer.type} value={dmg:F1} hp={hp:F0}/{MaxHp:F0} internal={internalInjury:F0} in {ModeName}");
            if (hp <= 0f)
            {
                if (TryRevive())
                {
                    Hurt(data.dealer);
                    return;
                }
                Die();
                return;
            }
            // 無懼玉: the palm is not knocked out of
            if (EnduresKnock)
            {
                return;
            }
            // The talisman's blast and 穿雲箭 throw him down, as they do the player; so does the player's big
            // sword, a strong attack as Yi's own is (StrongHitNow)
            if (undodgeable || IsPiercingArrow(data.dealer) || IsPlayerBigSword(data.dealer))
            {
                HurtLarge();
                return;
            }
            Hurt(data.dealer);
        }

        /// <summary>Where Yi is in a knock down (Player HurtType.HurtLarge, then PlayerLieDownState).</summary>
        private enum Lie { None, Flip, Down, Up }

        private Lie lie;
        private bool lieChosen;

        /// <summary>
        /// Player.OnTakeDamage with HurtType.HurtLarge: knocked back 320 and lifted 100 in HurtLargeBackflip,
        /// then down (PlayerLieDownState). From the ground he gets up, or rolls out once he can move.
        /// </summary>
        private void HurtLarge()
        {
            counterNext = false;
            EndPattern("knocked down");
            KnockBack(320f, 100f, "HurtLargeBackflip");
            lie = Lie.Flip;
            lieChosen = false;
            Think("knocked down");
        }

        /// <summary>
        /// The clips' events: HurtLargeBackflip goes to PlayerLieDownState at 0.58 s (ShowEffect); in LieDown he
        /// can move from 0.17 s (CanMove), and gets up by himself at its end (1 s, Done).
        /// </summary>
        private const float LieFrom = 0.58f;
        private const float LieCanMove = 0.17f;

        /// <summary>The knock down in the hurt mode; true while it holds him.</summary>
        private bool UpdateLie(float dx)
        {
            if (lie == Lie.None || Airborne)
            {
                return lie != Lie.None;
            }
            switch (lie)
            {
                case Lie.Flip:
                    if (modeTime - hurtAnimAt >= LieFrom)
                    {
                        // PlayerLieDownState.OnStateEnter: stopped where he lies
                        hurtVel = 0f;
                        lie = Lie.Down;
                        hurtAnim = "LieDown";
                        hurtAnimAt = modeTime;
                        puppet.Play(hurtAnim);
                        if (TestShots)
                        {
                            StartCoroutine(ShotLater("hubyi_liedown", 0.1f));
                        }
                    }
                    return true;
                case Lie.Down:
                    if (RollsLying(dx))
                    {
                        return true;
                    }
                    if (!lieChosen && modeTime - hurtAnimAt >= LieCanMove)
                    {
                        // With no hit on its way (RollsLying) a roll is a guess, whose recovery can be punished
                        // and whose cooldown the next hit finds running: now and then from close by, else kept
                        lieChosen = true;
                        float dist = Mathf.Abs(dx);
                        float r = YiRandom.Value;
                        if (forceStayDown)
                        {
                            r = 1f;
                        }
                        if (dist < LieNear && r < LieGuessRoll && RollCooled)
                        {
                            RollOutOfLie(dx, "");
                            return true;
                        }
                        if (dist < LieNear || (r < 0.7f && !forceStayDown))
                        {
                            GetUp(dist);
                            return true;
                        }
                        Think($"stay down at {dist:F0}");
                    }
                    // Staying down: a player coming close gets him up, or rolled away from
                    if (lieChosen && Mathf.Abs(dx) < LieNear)
                    {
                        if (YiRandom.Value < LieGuessRoll && RollCooled)
                        {
                            RollOutOfLie(dx, ", the player came close");
                        }
                        else
                        {
                            GetUp(Mathf.Abs(dx));
                        }
                        return true;
                    }
                    if (lieChosen && ClipOver(hurtAnim))
                    {
                        GetUp(Mathf.Abs(dx));
                    }
                    return true;
                case Lie.Up:
                    if (RollsLying(dx))
                    {
                        return true;
                    }
                    if (ClipOver(hurtAnim))
                    {
                        lie = Lie.None;
                        ToIdle(0.1f);
                        LeavesFree("up from the knock down");
                    }
                    return true;
            }
            return false;
        }

        /// <summary>Test: a knock down far from the player is always stayed in (to see the roll when it comes close).</summary>
        private static bool forceStayDown;

        /// <summary>A player this close to Yi lying down: he rolls out or gets up, never stays down.</summary>
        private const float LieNear = 140f;

        /// <summary>How often he rolls out from a player close by that is not attacking.</summary>
        private const float LieGuessRoll = 0.25f;

        /// <summary>Out of the knock down with a roll away from the player (past it with a wall behind).</summary>
        private void RollOutOfLie(float dx, string why)
        {
            lie = Lie.None;
            int back = dx > 0f ? -1 : 1;
            puppet.Facing = WallWithin(back, 110f) ? -back : back;
            Think($"roll out of the knock down at {Mathf.Abs(dx):F0}{why}");
            StartMove("Dash", 1f, 0.15f, true);
        }

        private void GetUp(float dist)
        {
            Think($"get up at {dist:F0}");
            lie = Lie.Up;
            hurtAnim = "GetUp";
            hurtAnimAt = modeTime;
            puppet.Play(hurtAnim);
        }

        /// <summary>
        /// As Player.OnTakeDamage and PlayerHurtState: any hit interrupts, knocks back (120, or 200 for heavy
        /// attacks) and plays the hurt clip that fits the knock back speed; the speed then slides down with the
        /// player's ground friction, and the hurt ends when its clip is done and the slide has nearly stopped.
        /// </summary>
        private void Hurt(EffectDealer dealer)
        {
            float knock = (dealer.type & EffectType.HeavyAttack) != 0 ? 200f : 120f;
            var stat = SingletonBehaviour<GameCore>.Instance.gameStat;
            string anim = knock >= stat.playerKnockBackLarge ? "HurtLargeBackflip" : knock >= stat.playerKnockBackMedium ? "HurtOnGroundKnockBack" : "HurtNotMove";
            // Hit in the air: the in-air hurt clip while falling, then the landing
            counterNext = false;
            EndPattern("hit");
            // Player.OnTakeDamage: a hit in the air lifts at least 100, so the in-air hurt clip pops up first
            KnockBack(knock, Airborne ? 100f : 0f, Airborne ? "HurtInAirKnockBack" : anim);
            chainExpected = true;
        }

        private bool Airborne => transform.position.y > groundY + 1f;

        /// <summary>Stops what the boss is doing and slides it away from the player with a clip.</summary>
        private void KnockBack(float knock, float up, string anim)
        {
            parriedRecoil = false;
            chainExpected = false;
            if (!anim.StartsWith("ParryDeflect"))
            {
                chainPlan = ChainPlan.None;
            }
            var player = Player.i;
            float dir = player != null ? Mathf.Sign(transform.position.x - player.transform.position.x) : -puppet.Facing;
            if (mode == Mode.Foo)
            {
                LeaveFoo();
            }
            hurtVel = dir * knock;
            hurtVelY = up;
            multiCounter = false;
            segment = null;
            airAction = null;
            moveHash = 0;
            queue.Clear();
            delayFollow = false;
            ChargeFx(false, false);
            ClearAttack();
            hurtAnim = anim;
            lie = Lie.None;
            SetMode(Mode.Hurt);
            hurtAnimAt = 0f;
            puppet.MoveScale = 1f;
            puppet.Play(hurtAnim);
        }

        /// <summary>
        /// The clip has run to its end, or the controller has already moved on from it (some clips, like the
        /// landing, go on to Idle by themselves). Checked from a few frames after the clip was played.
        /// </summary>
        private bool ClipOver(string state)
        {
            if (modeTime - hurtAnimAt < 0.1f)
            {
                return false;
            }
            var info = puppet.Animator.GetCurrentAnimatorStateInfo(0);
            return !info.IsName(state) || info.normalizedTime >= 1f;
        }

        /// <summary>Within a parry's blocking time, on the ground or in the air.</summary>
        /// <summary>Within this of Yi's middle a hit counts as from the front (the two bodies overlap).</summary>
        private const float FrontSlack = 8f;

        /// <summary>
        /// Whether Yi's guard covers the side a hit comes from: the ground parry and the counter stance face one
        /// way (a hit from behind lands), the air parry takes every side. The side of a melee hit is the
        /// player's; of a projectile, the one it flies in from (ProjectileFrom).
        /// </summary>
        private bool GuardsFrom(EffectDealer d)
        {
            if ((mode == Mode.Move || mode == Mode.Air) && moveHash == ParryAirHash)
            {
                return true;
            }
            var player = Player.i;
            float side = player != null && d.GetComponentInParent<Player>() != null ? player.transform.position.x - transform.position.x : ProjectileFrom(d);
            return Mathf.Abs(side) < FrontSlack || Mathf.Sign(side) == puppet.Facing;
        }

        private bool IsBlocking => Time.time - parryStart <= ParryBlockTime && (mode == Mode.Parry || (mode == Mode.Counter && counterPhase == CounterPhase.Parry) || ((mode == Mode.Move || mode == Mode.Air) && moveHash == ParryAirHash));

        /// <summary>
        /// The player's sword meets the boss's parry, as PlayerParryState.Parried: within the accurate window
        /// nothing is lost, otherwise the damage times the chip ratio is taken as internal injury. On the ground
        /// the boss slides back with a deflect clip; an accurate parry is followed by a counter.
        /// </summary>
        private void Deflect(float dmg, EffectHitData data)
        {
            bool accurate = parryRoll ?? Time.time - parryStart <= AccurateWindow;
            // The parry spark and sound, from the boss's copies of the player's parry effect players
            PlayRouter(accurate ? accurateRouter : lateRouter, data);
            if (!accurate)
            {
                TakeInternal(dmg * ChipRatio());
            }
            else
            {
                ReflectOnParry(data);
                RecoverOnParry(dmg);
            }
            GainChi();
            ResetJumpAndDash();
            deflectLate = !accurate;
            Rec(accurate ? "PARRY accurate" : "PARRY late");
            Plugin.Log.LogInfo($"[HubYi] {Time.time:F2} PARRY {(accurate ? "accurate" : "late")} after {Time.time - parryStart:F3}s hp={hp:F0} internal={internalInjury:F0} in {ModeName}");
            if (mode == Mode.Move || mode == Mode.Air)
            {
                return;
            }
            // A parry made keeping the charge: the full charge is the counter, once the recoil is over (StepKeptCharge)
            bool kept = chargeKept;
            if (kept)
            {
                counterNext = false;
                chainPlan = ChainPlan.None;
            }
            // An arrow parried from afar: the shooter is out of the counter's reach
            else if (!FromAfar(data.dealer))
            {
                PlanCounter(accurate);
            }
            KnockBack(120f, 0f, "ParryDeflect_" + YiRandom.Range(0, 3));
            if (kept)
            {
                chargeKept = true;
                ChargeFx(false, true);
            }
            // PlayerParryState plays the slide back sound when the parry pushes the player along the ground
            if (!Airborne)
            {
                slideSfx?.Play();
            }
        }

        /// <summary>
        /// The struck sound of a humanoid enemy: SoundTable.FindSound joins the receiver's tag, the table's tag and
        /// the sword's tag (NormalHit, FullHit, ...), as for the soldiers.
        /// </summary>
        private void HitSound(EffectDealer dealer)
        {
            string kind = dealer.SoundMaterialTag != null && !string.IsNullOrEmpty(dealer.SoundMaterialTag.SoundTagName) ? dealer.SoundMaterialTag.SoundTagName : "NormalHit";
            if (puppet.Emitter == null)
            {
                return;
            }
            var sm = SingletonBehaviour<ApplicationCore>.Instance.soundManager;
            if (sm.PlaySound("Enemy_SFX_Soldier_Hurt_" + kind, puppet.Emitter.gameObject) == 0)
            {
                sm.PlaySound("Enemy_SFX_Soldier_Hurt_NormalHit", puppet.Emitter.gameObject);
            }
        }

        /// <summary>Plays one of the player's hit effect routers for a hit on the boss.</summary>
        private static void PlayRouter(EffectReceivedPlayerRouter router, EffectHitData data)
        {
            if (router == null)
            {
                return;
            }
            if (!router.isActiveAndEnabled)
            {
                Plugin.Log.LogWarning($"[HubYi] effect router {router.name} is off");
                return;
            }
            router.ReceivingEffect(data);
        }

        private static float ChipRatio()
        {
            var parry = Player.i != null ? Player.i.FindState(PlayerStateType.Parry) as PlayerParryState : null;
            return parry != null && parry.ChipDamageRatio != null ? parry.ChipDamageRatio.Value : 0.5f;
        }

        /// <summary>The hit boxes are to go off once this frame's animation has run.</summary>
        private bool clearBoxes;

        /// <summary>
        /// Hit boxes and slash effects of an interrupted attack go off, as Player.ClearAttackFxs does. The boxes
        /// wait for LateUpdate: switched off here, the attack's clip still drives this frame's animation and
        /// switches them on again, and a box switched on forgets whom it has hit (EffectDealer.OnEnable): the
        /// same swing landed twice on a player no hit staggers (無懼玉, setting off a talisman).
        /// </summary>
        private void ClearAttack()
        {
            clearBoxes = true;
            var fx = puppet.Animator.transform.Find("Effect_Attack");
            if (fx != null)
            {
                foreach (var f in fx.GetComponentsInChildren<FxPlayer>(true))
                {
                    f.ReturnAllEffect();
                }
            }
        }

        /// <summary>The hit boxes ClearAttack asked off, after the animation (LateUpdate).</summary>
        private void ClearBoxesLate()
        {
            if (!clearBoxes)
            {
                return;
            }
            clearBoxes = false;
            var rig = puppet.Animator.transform;
            foreach (var path in new[] { "HitBoxManager/AttackFront", "HitBoxManager/[Warning]AttackFront", "HitBoxManager/Third Attack", "HitBoxManager/ChargedAttackFront", "HitBoxManager/JumpSpinKick" })
            {
                var t = rig.Find(path);
                if (t != null)
                {
                    t.gameObject.SetActive(false);
                }
            }
        }

        /// <summary>
        /// An accurate parry by the player knocks the attacking boss away as a blocked player attack is
        /// (PushAwayEffect: knock back 200, not for a charged attack).
        /// </summary>
        public void ParriedByPlayer(ParryResultData parryResult)
        {
            bool charged = (mode == Mode.Attack && playing == "AttackCharged") || ((mode == Mode.Move || mode == Mode.Air) && moveHash == AirChargeHash);
            Rec($"PARRIED accurate={parryResult.isAccurate}");
            Plugin.Log.LogInfo($"[HubYi] {Time.time:F2} PARRIED accurate={parryResult.isAccurate} countered={parryResult.isCountered} in {ModeName}{(charged ? " (charged, kept)" : "")}");
            // Only the accurate parry (the bounce) opens the palm's window: a swing blocked without it goes on, as
            // the player's does (play 13:12: 24 of 34 palm dodges came after plain blocks and broke the combos)
            if (mode == Mode.Attack && parryResult.isAccurate)
            {
                lastParriedAt = Time.time;
            }
            else if (mode == Mode.Attack)
            {
                lastBlockedAt = Time.time;
            }
            if (!parryResult.isAccurate || charged || (mode != Mode.Attack && mode != Mode.Move && mode != Mode.Air && mode != Mode.ChargeUp && mode != Mode.Foo))
            {
                return;
            }
            bool air = Airborne;
            KnockBack(ParriedKnock, air ? ParriedKnock * 0.3f : 0f, air ? "ParriedKnockbackInAir" : "ParriedKnockback");
            parriedRecoil = true;
            if (InPattern)
            {
                // A rhythm pattern goes on: its next beat closes the knock back as soon as the boss can move
                beatHitAt = -1f;
            }
        }

        private void Die()
        {
            DropShield(false);
            if (mode == Mode.Foo)
            {
                LeaveFoo();
            }
            // A talisman still out goes with the boss
            RemoveTalisman(true);
            Unfreeze(Player.i);
            SetMode(Mode.Dead);
            ExpirePlayerFoo();
            queue.Clear();
            ChargeFx(false, false);
            ClearAttack();
            puppet.MoveScale = 1f;
            transform.position = new Vector3(transform.position.x, groundY, transform.position.z);
            puppet.Play("Die");
            foreach (var go in parts)
            {
                if (go != null)
                {
                    go.SetActive(false);
                }
            }
            if (hpUi != null)
            {
                hpUi.PlayHideHPAnimation();
                StartCoroutine(ReturnHpBar(hpUi, 1.5f));
                hpUi = null;
            }
            Plugin.Log.LogInfo($"[HubYi] {Time.time:F2} defeated");
        }

        private void SetMode(Mode m)
        {
            BlitzModeChange(m);
            // The charge kept through a parry is lost to anything but the parry and the charge itself (a hurt)
            if (m != Mode.Parry && m != Mode.ChargeUp)
            {
                chargeKept = false;
            }
            if (m != mode)
            {
                Plugin.Log.LogInfo($"[HubYi] {Time.time:F2} {ModeName} -> {(m == Mode.Attack ? "Attack" : m.ToString())}");
                Rec("-> " + m);
            }
            if (mode == Mode.Heal && m != Mode.Heal)
            {
                // PlayerDrinkPotionState.OnStateExit: the clip speed back to normal (速藥玉)
                puppet.Animator.speed = 1f;
            }
            if (mode == Mode.Foo && m != Mode.Foo)
            {
                // However the talisman is left, it is let go of (LeaveFoo does nothing the second time)
                LeaveFoo();
            }
            // A move of the boss's own choosing (a parry, a jump away, ...) breaks a rhythm pattern
            if (InPattern && !patternLaunching && (m == Mode.Parry || m == Mode.Counter || m == Mode.Heal || m == Mode.Shield || m == Mode.Space || (m == Mode.Approach && approachThen != Then.Queue) || m == Mode.Air))
            {
                EndPattern($"left for {m}");
            }
            mode = m;
            modeTime = 0f;
            jumpParryWaits = false;
            // Running carries over only between the approach and the spacing; a jump took its speed already
            if (m != Mode.Approach && m != Mode.Space)
            {
                StopRun();
            }
        }

        private void ToIdle(float wait, string anim = "Idle")
        {
            SetMode(Mode.Idle);
            idleFor = wait;
            puppet.MoveScale = anim == "Idle" ? 0f : 1f;
            // A short wait that runs into another one keeps the looping Idle going: started again from its first
            // frame every 0.2 s, the clothes only ever swing through the clip's opening third
            if (anim != "Idle" || !puppet.IsPlaying(anim))
            {
                puppet.Play(anim);
            }
        }

        /// <summary>A running clip, which only RunTick should be showing.</summary>
        private static bool RunClipOn(AnimatorStateInfo info)
        {
            return info.IsName("Run") || info.IsName("RunStart") || info.IsName("TurnAround");
        }

        private void Face(float dx)
        {
            if (Mathf.Abs(dx) > 1f)
            {
                puppet.Facing = dx > 0f ? 1 : -1;
            }
        }

        /// <summary>Picks the next action from the distance to the player.</summary>
        private void Decide(float dx)
        {
            float dist = Mathf.Abs(dx);
            float r = YiRandom.Value;
            Face(dx);
            // Test: the boss only answers the player's moves (and punishes), it starts nothing of its own
            if (defendOnly)
            {
                // A charge carried as held is still let go (an answer of the outrange kind ends in one)
                if (!HoldDecide(dx))
                {
                    ToIdle(0.1f);
                }
                return;
            }
            // A rhythm pattern runs its beats from the stand (an approach that arrives mid pattern called this)
            if (InPattern)
            {
                ToIdle(0f);
                return;
            }
            var ps = Player.i != null ? Player.i.CurrentStateType : PlayerStateType.Normal;
            // A detonation or an arrow seen but not yet acted on (the reaction time): nothing else is started meanwhile.
            // A charge begun then held him in its swing until the arrow was there (bot fights 2026-12-26: hit 5 of 5)
            if (seen == Read.Detonate || (seen == Read.Arrow && testPick != "arrowblind"))
            {
                ToIdle(Mathf.Max(0.02f, seenAt - Time.time));
                return;
            }
            if (WaitsForGetUp(dx))
            {
                return;
            }
            if (IsOpen(ps) && Pursue(dx, ps.ToString()))
            {
                return;
            }
            // Never starts a move into an attack it has already seen: answers it instead
            if (UnderAttack(ps, dist))
            {
                Answer(ReadOf(Player.i, ps, ps), dx);
                if (mode != Mode.Idle)
                {
                    return;
                }
            }
            // A potion when there is room for it, ahead of any move that would close the gap again
            if (HealsNow(dist, dx, ps))
            {
                return;
            }
            // Room to drink but no need to: the shield
            if (RaisesShield(dist, ps))
            {
                return;
            }
            // Internal injury to move over (奉還玉): the counter stance waits for the player's next attack
            if (CounterStanceForTransfer(dx, CounterStanceRateDecide, "at the decision"))
            {
                return;
            }
            // A player keeping away to shoot: the counter stance waits for the arrow
            if (ArrowStance(dx))
            {
                return;
            }
            // Attack held (full strength): let go in reach, else closed in on
            if (HoldDecide(dx))
            {
                return;
            }
            // A charge glowing: kept out of its reach, or broken from close by; just outside it, waited out
            if (Player.i != null && ChargeShows(Player.i))
            {
                if (dist < ChargeReach)
                {
                    Answer(Read.ChargeHold, dx);
                    if (mode != Mode.Idle)
                    {
                        return;
                    }
                }
                else if (dist < ChargeReach + 120f)
                {
                    if (!WaveAtCharge(dist, dx))
                    {
                        ToIdle(0.2f);
                    }
                    return;
                }
            }
            // Pinned against a wall: get out over the player
            if (dist < 100f && WallWithin(dx > 0f ? -1 : 1, 80f) && YiRandom.Value < 0.5f)
            {
                Escape(dx, "the wall");
                return;
            }
            // Low on health with a potion: make room to drink it, once a potion
            if (CanHeal && !HomingOut && !healEscapeUsed && dist < HealFar && !RetreatedRecently && (testPick == "healescape" || YiRandom.Value < 0.3f))
            {
                healEscapeUsed = true;
                healAfterEscape = true;
                Escape(dx, "to heal", true);
                return;
            }
            // Low on health: mostly no move of his own
            if (StaysCareful(dist, dx))
            {
                return;
            }
            // Full strength: a charge held from beyond close range, a blitz from far
            if (FullStrengthDecide(dx))
            {
                return;
            }
            if (TryStartPattern(dx))
            {
                return;
            }
            if (chi >= 1f && YiRandom.Value < ChiMoveRate && ChiMove(dx))
            {
                return;
            }
            if (dist > 40f && dist < 100f && !PalmPossible(dist) && YiRandom.Value < (InternalHigh ? CounterStanceRateInjured : 0.08f))
            {
                StartCounter();
                return;
            }
            if (CanFoo && dist > 30f && dist < 80f && YiRandom.Value < Mathf.Lerp(0.25f, 0.4f, Pressure))
            {
                StartFoo(false, PickFooLevel());
                return;
            }
            if (dist > 220f)
            {
                // Far: back into the spacing band; a roll or an air roll to get there only now and then
                if (r < 0.5f || (r >= 0.7f && !MoveRollReady))
                {
                    StartApproach(YiRandom.Range(SpaceNear + 10f, SpaceFar - 10f), Then.Decide);
                }
                else if (r < 0.7f)
                {
                    StartAir(JumpForwardPlan(dist));
                }
                else if (r < 0.85f)
                {
                    MoveRolled();
                    StartMove("Dash", 1f, 0.1f);
                }
                else
                {
                    MoveRolled();
                    StartAir(new AirPlan { Name = "AirDash", Steer = Steer.Toward, Act = AirAct.Dash, ActAt = ActAtApex, After = 0.2f });
                }
            }
            else if (dist > ComboRange + 20f)
            {
                // The spacing band and around it: mostly wait in it, sometimes step in at once; at low health it
                // waits less and steps in more
                float wait = Mathf.Lerp(0.3f, 0.15f, Pressure);
                if (r < wait)
                {
                    StartSpace(dx, "mid range");
                    return;
                }
                r = 0.55f + (r - wait) / (1f - wait) * 0.45f;
                if (r < 0.65f)
                {
                    StepIn(dx);
                }
                else if (r < 0.8f)
                {
                    JumpsIn(dist > 100f && dist < 170f ? KickPlan(dist) : JumpAttackPlan(dist), dx);
                }
                else if (r < 0.9f)
                {
                    bool air = YiRandom.Value < 0.5f;
                    if (air || ChargeFits(dist))
                    {
                        StartCharge(air);
                    }
                    else
                    {
                        StepIn(dx);
                    }
                }
                else
                {
                    // The air combo carried at the player, as the player's forward jump slashes reach 126 to 234
                    JumpsIn(new AirPlan { Name = "AirAttacks", Steer = Steer.Toward, Act = AirAct.Attack, ActAt = 0.2f, After = 0.5f }, dx);
                }
            }
            else if (r < 0.45f)
            {
                Combo(YiRandom.Value);
            }
            else if (r < 0.6f)
            {
                // Too close: now and then back out to the band, mostly keep pressing (more so at low health)
                if (YiRandom.Value < Mathf.Lerp(0.3f, 0.1f, Pressure))
                {
                    StartSpace(dx, "too close");
                }
                else
                {
                    Combo(YiRandom.Value);
                }
            }
            else if (r < 0.7f)
            {
                // Jump over the player
                StartAir(new AirPlan { Name = "JumpOver", Steer = Steer.Over, AirJumpAt = YiRandom.Value < 0.5f ? 0.35f : -1f, FaceBack = true });
            }
            else if (r < 0.8f)
            {
                // Up and the air slashes at the player from close
                StartAir(JumpAttackPlan(dist));
            }
            else if (r < 0.9f)
            {
                StartCharge(YiRandom.Value < 0.5f);
            }
            else
            {
                Combo(YiRandom.Value);
            }
        }

        /// <summary>Test hook: starts one action by name, facing the player.</summary>
        internal void Demo(string what)
        {
            var p = Player.i;
            float dx = p != null ? p.transform.position.x - transform.position.x : puppet.Facing;
            Face(dx);
            yiRollReadyAt = 0f;
            switch (what)
            {
                case "Run":
                    StartApproach(ComboRange, Then.Decide);
                    break;
                case "Charge":
                    StartCharge(false);
                    break;
                case "AirCharge":
                    StartCharge(true);
                    break;
                case "Parry":
                    SetMode(Mode.Parry);
                    puppet.MoveScale = 0f;
                    puppet.Play("Parry_1");
                    parryStart = Time.time;
                    parryRoll = null;
                    break;
                case "Combo":
                    Combo(0.9f);
                    break;
                case "ChargeFar":
                    // The mid range charged attack as Decide picks it
                    if (ChargeFits(Mathf.Abs(dx)))
                    {
                        StartCharge(false);
                    }
                    else
                    {
                        Think($"no charge from {Mathf.Abs(dx):F0}");
                    }
                    break;
                case "Third":
                    // The third swing where the boss stands, without closing in first
                    queue.Clear();
                    playing = ThirdSwing("Attack3");
                    SetMode(Mode.Attack);
                    puppet.MoveScale = 0.55f;
                    SetAttackDir();
                    puppet.Play(playing);
                    break;
                case "Foo":
                    chi = ChiMax;
                    StartFoo(false, 3);
                    break;
                case "Kick":
                    StartAir(KickPlan(Mathf.Abs(dx)));
                    break;
                case "Counter":
                    StartCounter();
                    break;
                case "Heal":
                    hp = Mathf.Min(hp, MaxHp * 0.4f);
                    StartHeal();
                    break;
                case "GuardJump":
                    StartAir(GuardJumpPlan());
                    break;
                case "AirFoo":
                    chi = ChiMax;
                    StartAir(new AirPlan { Name = "AirFoo", Steer = Steer.Toward, Act = AirAct.Foo, ActAt = 0.3f });
                    break;
                // The recorded input scripts of MoveAnalyzer, to compare the jump model with the real player
                case "V:JumpTap":
                    StartAir(new AirPlan { Name = what, Steer = Steer.None, Hold = 0f });
                    break;
                case "V:JumpHold":
                    StartAir(new AirPlan { Name = what, Steer = Steer.None, Hold = 0.6f });
                    break;
                case "V:JumpForward":
                    StartAir(new AirPlan { Name = what, Steer = Steer.Forward, Hold = 0.6f, MoveFor = 1.2f });
                    break;
                case "V:DoubleJump":
                    StartAir(new AirPlan { Name = what, Steer = Steer.None, Hold = 0.3f, AirJumpAt = 0.45f, AirJumpHold = 0.45f });
                    break;
                case "JumpForward":
                    StartAir(JumpForwardPlan(Mathf.Abs(dx)));
                    break;
                case "JumpAttack":
                    StartAir(JumpAttackPlan(Mathf.Abs(dx)));
                    break;
                case "JumpOver":
                    StartAir(new AirPlan { Name = "JumpOver", Steer = Steer.Over, AirJumpAt = 0.35f, FaceBack = true });
                    break;
                case "JumpBack":
                    StartAir(new AirPlan { Name = "JumpBack", Steer = Steer.Away, AirJumpAt = 0.3f, FaceBack = true });
                    break;
                case "AirAttacks":
                    StartAir(new AirPlan { Name = "AirAttacks", Steer = Steer.Toward, Act = AirAct.Attack, ActAt = 0.2f });
                    break;
                case "AirDash":
                    StartAir(new AirPlan { Name = "AirDash", Steer = Steer.Toward, Act = AirAct.Dash, ActAt = ActAtApex });
                    break;
                case "AirParry":
                    StartAir(new AirPlan { Name = "AirParry", Steer = Steer.None, Hold = 0.4f, Act = AirAct.Parry, ActAt = 0.3f });
                    break;
                default:
                    StartMove(what, 1f, 0.3f);
                    break;
            }
        }

        /// <summary>A jump at the player, with the air jump when it is far.</summary>
        private static AirPlan JumpForwardPlan(float dist)
        {
            return new AirPlan { Name = "JumpForward", Steer = Steer.Toward, AirJumpAt = dist > 230f ? 0.4f : -1f, After = 0.2f };
        }

        /// <summary>A jump at the player that kicks down once over it.</summary>
        private static AirPlan KickPlan(float dist)
        {
            return new AirPlan { Name = "JumpKick", Steer = Steer.Toward, Act = AirAct.Kick, ActAt = ActInRange, ActRange = 18f, AirJumpAt = dist > 170f ? 0.4f : -1f, After = 0.3f };
        }

        /// <summary>A jump at the player that slashes twice once close.</summary>
        private static AirPlan JumpAttackPlan(float dist)
        {
            return new AirPlan { Name = "JumpAttack", Steer = Steer.Toward, Act = AirAct.Attack, ActAt = ActInRange, ActRange = 70f, AirJumpAt = dist > 190f ? 0.4f : -1f, After = 0.5f };
        }

        private void Combo(float r)
        {
            // At low health the full three hit combo comes more often
            r = Mathf.Lerp(r, 1f, 0.4f * Pressure);
            int hits = r < 0.2f ? 1 : r < 0.5f ? 2 : 3;
            // Combo(1f) is asked for whole (the sword wave comes off its third swing)
            if (r < 1f && hits > 1 && CutsCombo)
            {
                hits--;
            }
            queue.Clear();
            foreach (var s in new[] { "Attack1", "Attack2", "Attack3" }.Take(hits))
            {
                queue.Enqueue(s);
            }
            NextAttack();
        }

        private void DashAttack(float dist)
        {
            if (dist < DashAttackMin)
            {
                // Too short for the roll's own length: the combo runs in instead
                Combo(YiRandom.Value);
                return;
            }
            if (!RollCooled)
            {
                Think($"run in from {dist:F0}, no roll for {yiRollReadyAt - Time.time:F2}s more");
                StartApproach(ComboRange, Then.Combo);
                return;
            }
            StartMove("DashAttack", Mathf.Clamp((dist - SwingStand) / DashAttackDistance, MoveScaleMin, MoveScaleMax), 0.5f);
            // The dash attack is Attack1 out of a roll, so the combo can go on
            float r = YiRandom.Value;
            if (r < 0.5f)
            {
                queue.Enqueue("Attack2");
                if (r < 0.25f)
                {
                    queue.Enqueue("Attack3");
                }
            }
        }

        private void StartApproach(float goal, Then then)
        {
            approachGoal = goal;
            approachThen = then;
            SetMode(Mode.Approach);
            if (!Running)
            {
                runClip = "";
            }
        }

        /// <summary>
        /// A held attack as the real player does it: Attack1 swings, then the charge glows from 0.5 s and is
        /// full from 1.5 s; the release is the charged attack, on the ground or after a jump.
        /// </summary>
        private void StartCharge(bool air)
        {
            if (ChargeAlreadyHeld() || (!air && NoChargeAtCharge()))
            {
                return;
            }
            chargeFromHold = false;
            SetMode(Mode.ChargeUp);
            chargeAir = air;
            chargeStage = 0;
            chargeRelease = ChargedAt + YiRandom.Range(0.1f, 0.4f);
            queue.Clear();
            playing = "Attack1";
            puppet.MoveScale = 0.55f;
            SetAttackDir();
            puppet.Play(playing);
        }

        private void SetAttackDir()
        {
            // The dealer keeps the direction against its own scale: set on the frame he turned, before the rig had,
            // it came out reversed, and the hit pulled the player to him with its back turned (test K-08-turn)
            puppet.ApplyFacing();
            foreach (var dd in GetComponentsInChildren<DamageDealer>(true))
            {
                dd.GlobalAttackDir = puppet.Facing;
            }
        }

        /// <summary>
        /// Plays a move recorded from the real player: position and animator states follow the recording,
        /// mirrored to the boss's facing, its distance scaled by xScale. Hit boxes come from the clips.
        /// </summary>
        /// <returns>False when it did not start: a roll still on its cooldown (WithoutRoll answers instead).</returns>
        private bool StartMove(string name, float xScale, float after, bool faceBack = false)
        {
            bool roll = IsRoll(name);
            if (roll && !RollCooled)
            {
                WithoutRoll(Player.i != null ? Player.i.transform.position.x - transform.position.x : puppet.Facing, false);
                return false;
            }
            string asked = name;
            name = DashAttackWhileHolding(name);
            var c = GetCurve(name);
            if (c == null)
            {
                ToIdle(0.5f);
                return false;
            }
            if (roll)
            {
                // From the roll's start, a roll out of another move too
                yiRollReadyAt = Time.time + RollCooldown;
            }
            curve = c;
            move = name;
            moveXScale = xScale;
            // At ease he rests after his dash attack too
            moveAfter = name == "DashAttack" ? after + EaseRecover * Ease : after;
            turnBack = faceBack;
            moveOrigin = new Vector3(transform.position.x, groundY, transform.position.z);
            moveFacing = puppet.Facing;
            rollThenAttack = false;
            moveIdx = 0;
            moveHash = 0;
            queue.Clear();
            puppet.MoveScale = 0f;
            SetAttackDir();
            SetMode(Mode.Move);
            AfterDashForHold(asked);
            StepMove();
            DodgesFromStart(c);
            return true;
        }

        private void StepMove()
        {
            float t = modeTime;
            var c = curve;
            while (moveIdx + 1 < c.T.Length && c.T[moveIdx + 1] <= t)
            {
                moveIdx++;
            }
            int i = moveIdx;
            float x = c.X[i], y = c.Y[i];
            if (i + 1 < c.T.Length)
            {
                float f = Mathf.Clamp01((t - c.T[i]) / Mathf.Max(0.001f, c.T[i + 1] - c.T[i]));
                x = Mathf.Lerp(x, c.X[i + 1], f);
                y = Mathf.Lerp(y, c.Y[i + 1], f);
            }
            transform.position = new Vector3(moveOrigin.x + moveFacing * moveXScale * x, moveOrigin.y + y, moveOrigin.z);
            if (c.H[i] != moveHash)
            {
                moveHash = c.H[i];
                puppet.Animator.Play(moveHash, 0, 0f);
                if (moveHash == AirChargeHash)
                {
                    ChargeFx(false, false);
                }
                else if (moveHash == ParryAirHash)
                {
                    parryStart = Time.time;
                    parryRoll = null;
                }
            }
            // A blitz roll is cut into its next step
            if (BlitzRollTick(t))
            {
                return;
            }
            // Through the player: the roll's recovery is cut by an attack on its back, as the player cancels one
            if (rollThenAttack && t >= RollCutAt)
            {
                rollThenAttack = false;
                var pl = Player.i;
                // The player's next move would hit first (a chain's next swing, turned round): parried instead
                var next = guardOff ? null : ThreatNow();
                float nextHit = next != null && pl != null ? GuardHit(Guard.Stay, next, pl.transform.position.x - transform.position.x) : -1f;
                if (pl != null && nextHit >= 0f && nextHit - Time.time < 0.3f)
                {
                    float pdx = pl.transform.position.x - transform.position.x;
                    // A parry only where it stops the move (not a talisman palm, nor the first two arrows)
                    if (GuardHit(Guard.Parry, next, pdx) < 0f)
                    {
                        Think($"{next.Move} would hit in {nextHit - Time.time:F2}s: parry out of the roll");
                        StartParry(pdx);
                    }
                    else
                    {
                        Think($"{next.Move} would hit in {nextHit - Time.time:F2}s, past a parry: over it out of the roll");
                        DoGuard(PickGuard(next, pdx, (Guard.Jump, 1f), (Guard.Parry, 0f)), pdx, next.Move.ToString());
                    }
                    return;
                }
                if (pl != null)
                {
                    float ddx = pl.transform.position.x - transform.position.x;
                    // Not the attack every time: the player waited for it
                    if (RollsOutOtherwise(ddx))
                    {
                        return;
                    }
                    if (Mathf.Sign(ddx) == puppet.Facing && Mathf.Abs(ddx) < ComboRange + 15f)
                    {
                        // The roll ended short of the player: the attack goes forward
                        Think($"attack ahead out of the roll at {Mathf.Abs(ddx):F0}");
                        Combo(0.3f + YiRandom.Value * 0.7f);
                        if (mode != Mode.Move)
                        {
                            return;
                        }
                    }
                    else if (Mathf.Sign(ddx) != puppet.Facing)
                    {
                        Think($"attack from behind at {Mathf.Abs(ddx):F0}");
                        Face(ddx);
                        if (Mathf.Abs(ddx) < ComboRange + 15f)
                        {
                            Combo(0.3f + YiRandom.Value * 0.7f);
                        }
                        else
                        {
                            Pursue(ddx, "from behind");
                        }
                        if (mode != Mode.Move)
                        {
                            return;
                        }
                    }
                }
            }
            if (t >= c.Length)
            {
                transform.position = new Vector3(transform.position.x, groundY, transform.position.z);
                var p = Player.i;
                if (turnBack && p != null)
                {
                    Face(p.transform.position.x - transform.position.x);
                }
                if (queue.Count > 0)
                {
                    NextAttack();
                }
                else
                {
                    ToIdle(moveAfter);
                }
            }
        }

        private static readonly int DashRollHash = Animator.StringToHash("DashRoll");

        /// <summary>
        /// A move that begins with a roll dodges from this frame, as PlayerRollState.OnStateEnter switches the
        /// receivers off. Waiting for the clip to show in the animator left the first 0.03-0.05 s open (play
        /// 2026-12-25: two arrows and two palms landed in it).
        /// </summary>
        private void DodgesFromStart(Curve c)
        {
            if (c.H[0] == DashRollHash || (c.H.Length > 1 && c.H[1] == DashRollHash))
            {
                dodgeUntil = Time.time + 0.05f;
                SyncReceivers();
            }
        }

        /// <summary>Yi's receivers, the talisman's too, are off while he dodges.</summary>
        private void SyncReceivers()
        {
            bool open = Time.time >= dodgeUntil;
            if (hurtCol != null && hurtCol.enabled != open)
            {
                hurtCol.enabled = open;
                if (playerFooBody != null)
                {
                    playerFooBody.enabled = open;
                }
            }
        }

        private static Curve GetCurve(string name)
        {
            if (curves == null)
            {
                curves = new Dictionary<string, Curve>();
                foreach (var kv in YiMoveData.Moves)
                {
                    var frames = kv.Value.Split(';');
                    var c = new Curve { T = new float[frames.Length], X = new float[frames.Length], Y = new float[frames.Length], H = new int[frames.Length] };
                    for (int i = 0; i < frames.Length; i++)
                    {
                        var f = frames[i].Split(':');
                        c.T[i] = float.Parse(f[0], System.Globalization.CultureInfo.InvariantCulture);
                        c.X[i] = float.Parse(f[1], System.Globalization.CultureInfo.InvariantCulture);
                        c.Y[i] = float.Parse(f[2], System.Globalization.CultureInfo.InvariantCulture);
                        c.H[i] = int.Parse(f[3], System.Globalization.CultureInfo.InvariantCulture);
                    }
                    curves[kv.Key] = c;
                }
                foreach (var kv in YiMoveData.Segments)
                {
                    var frames = kv.Value.Split(';');
                    var c = new Curve { T = new float[frames.Length], X = new float[frames.Length], Y = new float[frames.Length], H = new int[frames.Length] };
                    for (int i = 0; i < frames.Length; i++)
                    {
                        var f = frames[i].Split(':');
                        c.T[i] = float.Parse(f[0], System.Globalization.CultureInfo.InvariantCulture);
                        c.X[i] = float.Parse(f[1], System.Globalization.CultureInfo.InvariantCulture);
                        c.Y[i] = float.Parse(f[2], System.Globalization.CultureInfo.InvariantCulture);
                        c.H[i] = int.Parse(f[3], System.Globalization.CultureInfo.InvariantCulture);
                    }
                    curves["Seg:" + kv.Key] = c;
                }
            }
            if (!curves.TryGetValue(name, out var curve))
            {
                Plugin.Log.LogWarning($"[HubYi] no recorded move {name}");
                return null;
            }
            return curve;
        }

        private void NextAttack()
        {
            // Blocked with the charge still held: the slash comes next, not the rest of the combo
            if (Time.time - lastBlockedAt < ComboBlockedFor && Player.i != null && LeavesBlockedCharge(Player.i.transform.position.x - transform.position.x, "after the blocked swing"))
            {
                return;
            }
            // It landed: the player's palm comes as his hurt lets it, into the rest of the combo
            if (LeavesLanded())
            {
                return;
            }
            if (queue.Count == 0)
            {
                closeIns = 0;
                // The combo's last swing blocked: the player palms as he stands (play 2026-12-25: 6 of 9 stuck).
                // Only here, not after a block in mid combo, which goes on
                if (Player.i != null && Time.time - lastBlockedAt < ComboBlockedFor && DodgesPalm(Player.i.transform.position.x - transform.position.x, "after the blocked combo", true))
                {
                    return;
                }
                // The swings ran the injury up (快攻玉): the combo ends in the counter stance (奉還玉)
                if (Player.i != null && CounterStanceForTransfer(Player.i.transform.position.x - transform.position.x, CounterStanceRateAfterCombo, "after the combo"))
                {
                    return;
                }
                // At ease he rests after his combo: the player's window to hit back
                ToIdle(Rhythm() + EaseRecover * Ease);
                return;
            }
            // Attack held: the swing is the charged attack when it is full
            if (queue.Peek() != "AttackCharged" && SwingWhileHolding())
            {
                return;
            }
            // A player knocked down is not hit on the ground
            if (queue.Peek() != "AttackCharged" && Player.i != null && WaitsForGetUp(Player.i.transform.position.x - transform.position.x))
            {
                return;
            }
            // A ground swing at a player up in the air passes under it: met in the air or the landing waited for
            if (queue.Peek() != "AttackCharged" && SwingUnderAir())
            {
                return;
            }
            // The last swing parried: the player is free to palm now, and the next swing walks into it
            if (Time.time - lastParriedAt < ParriedSwingFor && DodgesPalm(Player.i != null ? Player.i.transform.position.x - transform.position.x : 0f, "after the parried swing"))
            {
                return;
            }
            // A swing only moves as far as its clip does: out of reach, the player's own run or dash closes in
            if (queue.Peek() != "AttackCharged" && CloseIn())
            {
                return;
            }
            closeIns = 0;
            playing = ThirdSwing(queue.Dequeue());
            if (playing == "AttackCharged")
            {
                PickBigSword();
            }
            SetMode(Mode.Attack);
            if (playing != "AttackCharged")
            {
                QuickSwingPaid();
                lastSwingAt = Time.time;
            }
            if (!string.IsNullOrEmpty(TestOnly))
            {
                Plugin.Log.LogInfo($"[HubYi] {Time.time:F2} swing {playing} internal={internalInjury:F0} hp={hp:F0}");
            }
            // As PlayerAttackState scales the clips' root motion: standing attacks 0.55, charged attack 1
            puppet.MoveScale = playing == "AttackCharged" ? 1f : 0.55f;
            SetAttackDir();
            puppet.Play(playing);
        }

        private void ChargeFx(bool charging, bool charged)
        {
            if (chargeFx == null)
            {
                return;
            }
            chargeFx.speed = 1f;
            chargeFx.SetBool("Charging", charging);
            chargeFx.SetBool("Charged", charged);
            chargeFx.SetBool("Released", !charging && !charged);
        }

        private void Update()
        {
            var player = Player.i;
            if (player == null || puppet == null || mode == Mode.Dead)
            {
                return;
            }
            modeTime += Time.deltaTime;
            RecoverInternal(Time.deltaTime);
            UpdateFlash();
            if ((mode == Mode.Move || mode == Mode.Air) && (moveHash == DashRollHash || puppet.Animator.GetCurrentAnimatorStateInfo(0).IsName("DashRoll")))
            {
                dodgeUntil = Time.time + 0.05f;
            }
            BlitzUpdate(Time.deltaTime);
            // PlayerRollState switches the receivers off for the roll: nothing lands, a talisman neither
            SyncReceivers();
            ShieldTick();
            float dx = player.transform.position.x - transform.position.x;
            // The player's moves are predicted as they start, even while the boss is held still (the tests)
            var watchedNow = player.CurrentStateType;
            WatchMoves(player, watchedNow, watchedNow != watchedState);
            watchedState = watchedNow;
            if (!standStill && !Held)
            {
                Sense(player, dx);
                ParryHomingArrows();
            }
            if (mode == Mode.Dead)
            {
                return;
            }
            switch (mode)
            {
                case Mode.Idle:
                    {
                        var info = puppet.Animator.GetCurrentAnimatorStateInfo(0);
                        // The copied controller goes on from a landing (FallToGround_Forward) into Run by itself,
                        // where the player's state picks the clip each frame: standing, that is a run on the spot
                        // (play: after a forward landing, up to one Run loop)
                        if ((!info.IsName("Idle") && info.normalizedTime >= 1f) || RunClipOn(info)
                            || (puppet.Animator.IsInTransition(0) && RunClipOn(puppet.Animator.GetNextAnimatorStateInfo(0))))
                        {
                            puppet.MoveScale = 0f;
                            puppet.Play("Idle");
                        }
                        Face(dx);
                        if (InPattern)
                        {
                            PatternTick(dx);
                        }
                        else if (WaitsForJumpIn(player, dx))
                        {
                        }
                        else if (modeTime >= idleFor && !standStill && !Held)
                        {
                            Decide(dx);
                        }
                    }
                    break;
                case Mode.Approach:
                    {
                        float dist = Mathf.Abs(dx);
                        if (StopsForCharge(dist, dx))
                        {
                            break;
                        }
                        if (dist <= approachGoal)
                        {
                            Face(dx);
                            if (approachThen == Then.DashAttack)
                            {
                                DashAttack(dist);
                            }
                            else if (approachThen == Then.Queue)
                            {
                                // Run in for the swings waiting in the queue
                                NextAttack();
                            }
                            else if (approachThen == Then.Combo)
                            {
                                Combo(YiRandom.Value);
                            }
                            else if (approachThen == Then.Wave && !WaveTooLate(Mathf.Abs(dx)))
                            {
                                WaveInPlace();
                            }
                            else
                            {
                                Decide(dx);
                            }
                            break;
                        }
                        if (modeTime > 3f)
                        {
                            // Let go and slide to a stop in the spacing; swings waiting for the run are dropped
                            queue.Clear();
                            StartSpace(dx, "after a long run");
                            break;
                        }
                        RunTick(dx > 0f ? 1 : -1, Time.deltaTime);
                    }
                    break;
                case Mode.ChargeUp:
                    if (chargeStage == 0 && (puppet.StateDone("Attack1") || modeTime > 0.6f))
                    {
                        chargeStage = 1;
                        puppet.MoveScale = 0f;
                        puppet.Play("Idle");
                        // Full strength: the charge is held on the move from here
                        if (MayTakeHold())
                        {
                            break;
                        }
                    }
                    if (chargeStage >= 1)
                    {
                        Face(dx);
                    }
                    if (chargeStage == 1 && modeTime >= ChargeGlowAt)
                    {
                        chargeStage = 2;
                        ChargeFx(true, false);
                    }
                    if (chargeStage == 2 && modeTime >= ChargedAt)
                    {
                        chargeStage = 3;
                        ChargeFx(false, true);
                    }
                    if (chargeStage == 3 && modeTime >= chargeRelease)
                    {
                        if (BackToHold())
                        {
                            break;
                        }
                        if (chargeAir)
                        {
                            StartAir(new AirPlan { Name = "AirCharge", Steer = Steer.Toward, Act = AirAct.Charge, ActAt = ActAtApex, After = 0.6f });
                        }
                        else if (LeavesDuelAtRelease(dx))
                        {
                            // Full only now, or waited for its moment, with the player's full too
                        }
                        else if (HoldsChargeForLanding(player, dx))
                        {
                            if (!chargeWaitLogged)
                            {
                                chargeWaitLogged = true;
                                Think($"charge waits for the player's landing (dy {player.transform.position.y - transform.position.y:F0})");
                            }
                            // The player is up in the air close by: the swing waits for it to come down
                        }
                        else if (ChargeWaits(player, dx))
                        {
                            // The player's move lands first, or it passes or rolls through: held a moment
                        }
                        else if (!HeldChargeGoes(player, dx))
                        {
                            if (!chargeWaitLogged)
                            {
                                chargeWaitLogged = true;
                                Think($"charge waits: player at {Mathf.Abs(dx):F0} in {player.CurrentStateType}");
                            }
                            // Out of reach: the full charge is held for its moment
                        }
                        else
                        {
                            ChargeFx(false, false);
                            queue.Enqueue("AttackCharged");
                            if (delayFollow)
                            {
                                // The delayed release of a rhythm pattern goes on with two quick swings
                                delayFollow = false;
                                queue.Enqueue("Attack2");
                                queue.Enqueue("Attack3");
                            }
                            NextAttack();
                        }
                    }
                    break;
                case Mode.Attack:
                    if (puppet.StateDone(playing) || modeTime > 2f || QuickChainReady)
                    {
                        NextAttack();
                    }
                    else if (queue.Count == 0 && playing != "AttackCharged" && JustLanded && SwingBreaks)
                    {
                        // The combo's last swing landed: out of the rest of it, as the player may
                        LeavesLanded();
                    }
                    break;
                case Mode.Move:
                    StepMove();
                    break;
                case Mode.Air:
                    StepAir(Time.deltaTime);
                    break;
                case Mode.Foo:
                    StepFoo(dx);
                    break;
                case Mode.Counter:
                    StepCounter(dx);
                    break;
                case Mode.Heal:
                    StepHeal();
                    break;
                case Mode.Shield:
                    StepShield();
                    break;
                case Mode.Space:
                    StepSpace(dx);
                    break;
                case Mode.Parry:
                    if (StepWakeParry(player, dx))
                    {
                        break;
                    }
                    if (puppet.StateDone("Parry_1") || modeTime > 0.6f)
                    {
                        if (!ResumeKeptCharge())
                        {
                            ToIdle(0.1f);
                        }
                    }
                    break;
                case Mode.Hurt:
                    {
                        if (StepKeptCharge())
                        {
                            break;
                        }
                        // 神手玉: the counter's deflect goes back into the counter window
                        if (MultiCounterCheck(player, dx))
                        {
                            break;
                        }
                        if (StepChain(dx))
                        {
                            break;
                        }
                        // The counter after a parry comes as soon as the user's own does
                        if (counterNext && modeTime >= counterAt && !Airborne)
                        {
                            counterNext = false;
                            if (!CountersWithChi(dx))
                            {
                                Pursue(dx, "counter after the parry");
                            }
                            if (mode != Mode.Hurt)
                            {
                                break;
                            }
                        }
                        var stat = player.statData;
                        // PlayerHurtState: the slide slows half as fast in the air
                        hurtVel = Mathf.MoveTowards(hurtVel, 0f, stat.RunReduce.Value / (Airborne ? 20f : 10f) * stat.GroundAttackSlidingFriction * Time.deltaTime);
                        var pos = transform.position + new Vector3(hurtVel * Time.deltaTime, 0f, 0f);
                        if (pos.y > groundY || hurtVelY > 0f)
                        {
                            float g = Air != null ? Air.Gravity : Gravity;
                            float maxFall = Air != null ? Air.MaxFall : -MaxFall;
                            hurtVelY = Approach(hurtVelY, maxFall, g * Time.deltaTime);
                            pos.y += hurtVelY * Time.deltaTime;
                            if (pos.y <= groundY)
                            {
                                pos.y = groundY;
                                hurtVelY = 0f;
                                // PlayerHurtState lands the in-air hurt in HurtNotMove; a knock down goes on
                                // in its own clip
                                if (lie == Lie.None)
                                {
                                    hurtAnim = hurtAnim == "HurtInAirKnockBack" ? "HurtNotMove" : "FallToGround";
                                    hurtAnimAt = modeTime;
                                    puppet.Play(hurtAnim);
                                }
                            }
                        }
                        transform.position = pos;
                        if (UpdateLie(dx))
                        {
                            break;
                        }
                        if (LeavesBlast())
                        {
                            break;
                        }
                        if (chargeKept)
                        {
                            break;
                        }
                        if (!Airborne && (ClipOver(hurtAnim) || modeTime > 3f) && Mathf.Abs(hurtVel) < 20f)
                        {
                            if (counterNext)
                            {
                                counterNext = false;
                                Face(dx);
                                Combo(YiRandom.Value);
                            }
                            else if (TradesForBlast(dx))
                            {
                            }
                            else if (parriedRecoil && LeavesBlockedCharge(dx, "out of the parried swing"))
                            {
                            }
                            else if (parriedRecoil && DodgesPalm(dx, "out of the parried swing"))
                            {
                            }
                            // Out of an accurately parried swing that was already asked; the roll on its cooldown was not
                            else if (!(parriedRecoil && RollCooled) && LeavesFree("out of the hurt"))
                            {
                            }
                            else if (InPattern || !EscapeAfterHurt(dx))
                            {
                                ToIdle(0.15f);
                            }
                        }
                    }
                    break;
            }
        }

        private void LateUpdate()
        {
            ClearBoxesLate();
            StopAtWalls();
            SyncShapes();
            SyncPlayerFooAnchor();
            ShieldLate();
            UpdateHpBar();
            if (TestShots)
            {
                CheckNoMaterial();
            }
        }

        private readonly HashSet<string> noMaterialSeen = new HashSet<string>();

        /// <summary>Test check: a renderer on Yi that draws with no material shows in Unity's magenta; logged once per object and move.</summary>
        private void CheckNoMaterial()
        {
            foreach (var r in GetComponentsInChildren<Renderer>(false))
            {
                if (!r.enabled || r.sharedMaterial != null)
                {
                    continue;
                }
                var sr = r as SpriteRenderer;
                if (sr != null && (sr.sprite == null || sr.color.a <= 0.01f))
                {
                    continue;
                }
                string path = RelPath(r.transform, puppet.Animator.transform) ?? r.name;
                if (noMaterialSeen.Add(path + "@" + ModeName))
                {
                    Plugin.Log.LogWarning($"[HubYi] NOMAT {Time.time:F2} mode={ModeName} {path} {r.GetType().Name} sprite={(sr != null ? sr.sprite.name : "-")}");
                }
            }
        }

        // Walls: the body stops this far short of a wall, and the ray runs this high above the feet
        private const float BodyHalfWidth = 20f;
        private const float WallRayHeight = 24f;
        private Vector3 lastPos;
        private bool hasLastPos;
        private bool againstWall;

        /// <summary>
        /// Every move sets the position by code, past the physics: a ray from last frame's position to this
        /// one's, on the terrain layer, keeps the body on its side of a wall whatever the move was.
        /// </summary>
        private void StopAtWalls()
        {
            var p = Player.i;
            var pos = transform.position;
            bool blocked = false;
            if (p != null && hasLastPos && mode != Mode.Dead)
            {
                float dx = pos.x - lastPos.x;
                if (Mathf.Abs(dx) > 0.01f)
                {
                    float dir = Mathf.Sign(dx);
                    var hit = Physics2D.Raycast(new Vector2(lastPos.x, lastPos.y + WallRayHeight), new Vector2(dir, 0f), Mathf.Abs(dx) + BodyHalfWidth, p.solid_layer);
                    // A ray starting inside a collider hits at 0: no side to keep, so let it go
                    if (hit.collider != null && hit.distance > 0f)
                    {
                        pos.x = lastPos.x + dir * Mathf.Max(0f, hit.distance - BodyHalfWidth);
                        transform.position = pos;
                        blocked = true;
                        if (!againstWall)
                        {
                            Plugin.Log.LogInfo($"[HubYi] {Time.time:F2} wall stop at x={pos.x:F0} wall={hit.point.x:F0} ({hit.collider.name}) mode={ModeName}");
                        }
                    }
                }
            }
            // The arena's push-away walls only push the player: hold Yi inside them too
            if (YiArena.HasBounds && mode != Mode.Dead)
            {
                float x = Mathf.Clamp(pos.x, YiArena.MinX + BodyHalfWidth, YiArena.MaxX - BodyHalfWidth);
                if (x != pos.x)
                {
                    pos.x = x;
                    transform.position = pos;
                    if (!againstWall)
                    {
                        Plugin.Log.LogInfo($"[HubYi] {Time.time:F2} arena edge at x={pos.x:F0} mode={ModeName}");
                    }
                    blocked = true;
                }
            }
            againstWall = blocked;
            lastPos = pos;
            hasLastPos = true;
        }

        /// <summary>
        /// Shows the game's own boss health bar. UIBossHP reads a monster's posture system, which this boss does
        /// not have, so it is left unbound and its bar widths, name and animations are driven from here.
        /// </summary>
        private void ShowHpBar()
        {
            try
            {
                var mgr = SingletonBehaviour<GameCore>.Instance.monsterHpUI;
                var po = SingletonBehaviour<PoolManager>.Instance.BorrowOrInstantiate(mgr.bossHP_Prefab, default(Vector3), default(Quaternion), mgr.bossHPRoot);
                po.transform.localPosition = Vector3.zero;
                hpUi = po.GetComponent<UIBossHP>();
                AccessTools.Field(typeof(UIBossHP), "CurrentBarWidth").SetValue(hpUi, hpUi.BarWidth);
                var nameText = AccessTools.Field(typeof(UIBossHP), "bossNameText").GetValue(hpUi);
                if (nameText != null)
                {
                    string lang = I2.Loc.LocalizationManager.CurrentLanguage ?? "";
                    AccessTools.Property(nameText.GetType(), "text").SetValue(nameText, lang.Contains("Chinese") ? "羿" : "Yi");
                }
                if (hpUi.LifeCircleList != null)
                {
                    foreach (var a in hpUi.LifeCircleList)
                    {
                        a.gameObject.SetActive(false);
                    }
                }
                shownHp = hp;
                UpdateHpBar();
                hpUi.PlayShowHPAnimation();
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"[HubYi] boss health bar not shown: {e.Message}");
                hpUi = null;
            }
        }

        private void UpdateHpBar()
        {
            if (hpUi == null)
            {
                return;
            }
            // The lost part shows a moment longer, as the game's bar does
            shownHp = Mathf.MoveTowards(shownHp, hp, MaxHp * 0.6f * Time.deltaTime);
            float w = hpUi.BarWidth;
            hpUi.bossSpriteRenderer.Width = hp / MaxHp * w;
            hpUi.internalInjurySpriteRenderer.Width = (hp + internalInjury) / MaxHp * w;
            hpUi.decreasingHPSpriteRenderer.Width = shownHp / MaxHp * w;
        }

        private static IEnumerator ReturnHpBar(UIBossHP ui, float delay)
        {
            yield return new WaitForSeconds(delay);
            if (ui != null)
            {
                ui.GetComponent<PoolObject>()?.ReturnToPool();
            }
        }

        private void OnDestroy()
        {
            if (Current == this)
            {
                Current = null;
            }
            yiFx.Clear();
            if (bankLoaded)
            {
                bankLoaded = false;
                AkBankManager.UnloadBank(YiGongBank, this);
                AkBankManager.UnloadBank(ShieldBank, this);
            }
            RemoveTalisman(false);
            ExpirePlayerFoo();
            Unfreeze(Player.i);
            if (hpUi != null)
            {
                hpUi.GetComponent<PoolObject>()?.ReturnToPool();
                hpUi = null;
            }
        }

        private static string RelPath(Transform t, Transform root)
        {
            var names = new List<string>();
            for (var x = t; x != null; x = x.parent)
            {
                if (x == root)
                {
                    names.Reverse();
                    return string.Join("/", names);
                }
                names.Add(x.name);
            }
            return null;
        }

        private static string Shape(Collider2D c)
        {
            var s = c.transform.lossyScale;
            if (c is BoxCollider2D b)
            {
                return $"box size={b.size} offset={b.offset} lossyScale=({s.x:F2},{s.y:F2})";
            }
            return $"{c.GetType().Name} offset={c.offset} lossyScale=({s.x:F2},{s.y:F2})";
        }

        /// <summary>Spawns the boss with a key in the hub.</summary>
        internal class Spawner : MonoBehaviour
        {
            [System.Runtime.InteropServices.DllImport("user32.dll")]
            internal static extern short GetAsyncKeyState(int vKey);

            private bool wasDown;

            private void Start()
            {
                Plugin.Log.LogInfo($"[HubYi] spawner ready, key {SpawnKey}");
            }

            private void Update()
            {
                bool unityDown = false;
                try
                {
                    unityDown = Input.GetKeyDown(SpawnKey);
                }
                catch (Exception e)
                {
                    Plugin.Log.LogWarning($"[HubYi] Unity input: {e.Message}");
                    enabled = false;
                    return;
                }
                // Fallback on the keyboard state itself, in case the game's input setup hides the key from Unity
                bool down = Application.isFocused && (GetAsyncKeyState(VirtualKey(SpawnKey)) & 0x8000) != 0;
                bool pressed = unityDown || (down && !wasDown);
                wasDown = down;
                if (!pressed)
                {
                    return;
                }
                bool core = SingletonBehaviour<GameCore>.IsAvailable();
                string scene = core && SingletonBehaviour<GameCore>.Instance.gameLevel != null ? SingletonBehaviour<GameCore>.Instance.gameLevel.gameObject.scene.name : "-";
                Plugin.Log.LogInfo($"[HubYi] {SpawnKey} pressed (unity={unityDown}) scene={scene} player={(Player.i != null)}");
                if (!InHub())
                {
                    return;
                }
                var player = Player.i;
                Spawn(player.transform.position + new Vector3(200f * (player.Facing == Facings.Left ? -1f : 1f), 0f, 0f));
            }

            /// <summary>Windows virtual key code of a Unity key code (function keys, letters, digits).</summary>
            internal static int VirtualKey(KeyCode k)
            {
                if (k >= KeyCode.F1 && k <= KeyCode.F15)
                {
                    return 0x70 + (k - KeyCode.F1);
                }
                if (k >= KeyCode.A && k <= KeyCode.Z)
                {
                    return 0x41 + (k - KeyCode.A);
                }
                if (k >= KeyCode.Alpha0 && k <= KeyCode.Alpha9)
                {
                    return 0x30 + (k - KeyCode.Alpha0);
                }
                return 0x78;
            }
        }

        internal static bool InHub()
        {
            return SingletonBehaviour<GameCore>.IsAvailable()
                && SingletonBehaviour<GameCore>.Instance.gameLevel != null
                && SingletonBehaviour<GameCore>.Instance.gameLevel.gameObject.scene.name == HubScene
                && Player.i != null;
        }

        /// <summary>Set while one of Yi's own FxPlayers borrows its effect from the pool.</summary>
        private static bool yiEmitting;

        /// <summary>Effects Yi emitted lately, and when: pooled, so the player's own use of one later is told
        /// apart by the time.</summary>
        private static readonly Dictionary<GameObject, float> yiFx = new Dictionary<GameObject, float>();
        private const float YiFxMemory = 1.5f;

        /// <summary>A dealer of Yi's: on his rig, or on a chi blade he shot.</summary>
        private static bool YiDealer(DamageDealer d)
        {
            return d != null && Current != null && (d.transform.IsChildOf(Current.transform) || d.GetComponentInParent<YiBlade>() != null);
        }

        [HarmonyPatch(typeof(FxPlayer), nameof(FxPlayer.PlayCustomAt), typeof(Vector3), typeof(Vector3), typeof(Transform))]
        private static class YiEmitPatch
        {
            private static void Prefix(FxPlayer __instance, out bool __state)
            {
                __state = yiEmitting;
                // The player's talisman stuck on the boss is the player's own: its jades count
                yiEmitting = Current != null && __instance != Current.playerFooFx && __instance.transform.IsChildOf(Current.transform);
            }

            /// <summary>
            /// Effects Yi emits are remembered a moment; a projectile one of them shoots in that time (the sword
            /// wave's chi blade) is turned on the player.
            /// </summary>
            private static void Postfix(FxPlayer __instance, GameObject __result)
            {
                if (__result == null || Current == null)
                {
                    return;
                }
                if (yiEmitting)
                {
                    yiFx[__result] = Time.time;
                    return;
                }
                if (__result.GetComponent<Projectile>() == null)
                {
                    return;
                }
                for (var t = __instance.transform; t != null; t = t.parent)
                {
                    if (yiFx.TryGetValue(t.gameObject, out float at) && Time.time - at < YiFxMemory)
                    {
                        Current.TakeBlade(__result);
                        return;
                    }
                }
            }

            private static void Finalizer(bool __state)
            {
                yiEmitting = __state;
            }
        }

        /// <summary>
        /// Effects Yi emits are the player's own prefabs, whose jade nodes read the player's jades and chi.
        /// The charged attack's big sword (ChargeAttack Wave jade) would show on Yi and take the player's chi,
        /// so on Yi's effects these nodes stay off until Yi has jades of his own.
        /// </summary>
        [HarmonyPatch(typeof(AbilityActivateChecker), nameof(AbilityActivateChecker.OnBorrowFromPoolOnEnable))]
        private static class YiJadeFxPatch
        {
            private static bool Prefix(AbilityActivateChecker __instance)
            {
                if (!yiEmitting)
                {
                    return true;
                }
                if (YiBigSwordNode(__instance))
                {
                    return false;
                }
                if (__instance.childNode != null)
                {
                    __instance.childNode.SetActive(false);
                }
                Plugin.Log.LogInfo($"[HubYi] jade fx off: {__instance.name} ({(__instance.abilityData != null ? __instance.abilityData.name : "-")}) chi={Player.i.chiContainer.Value}");
                return false;
            }
        }

        [HarmonyPatch(typeof(PlayerHealth), nameof(PlayerHealth.ReceiveDamage))]
        private static class ReceiveDamagePatch
        {
            private static string hitWas = "";

            /// <summary>The game applies damage a few frames after the hit; none lands once the boss is down.</summary>
            private static bool Prefix(PlayerHealth __instance, DamageDealer damageDealer, out float __state, ref bool __result)
            {
                __state = __instance.currentValue;
                if (YiDealer(damageDealer) && Player.i != null)
                {
                    // Before the hit turns the player: a parry with the back to Yi stops nothing
                    float side = Current.transform.position.x - Player.i.transform.position.x;
                    hitWas = $"{Player.i.CurrentStateType} {(side * (int)Player.i.Facing >= 0f ? "facing" : "back turned")} dx={side:F0}";
                }
                if (YiDealer(damageDealer) && Current.mode == Mode.Dead)
                {
                    __result = false;
                    return false;
                }
                // Test runs go on through every phase: a hit that would kill the player is logged and skipped
                if (TestShots && YiDealer(damageDealer)
                    && damageDealer.Value >= __instance.currentValue)
                {
                    Plugin.Log.LogInfo($"[HubYi] {Time.time:F2} lethal hit skipped (test): dmg={damageDealer.Value:F0} hp={__instance.currentValue:F0}/{__instance.maxHealth.Value:F0} in {Current.ModeName}");
                    __result = true;
                    return false;
                }
                return true;
            }

            private static void Postfix(PlayerHealth __instance, DamageDealer damageDealer, bool __result, float __state)
            {
                if (!YiDealer(damageDealer))
                {
                    return;
                }
                Plugin.Log.LogInfo($"[HubYi] {Time.time:F2} HIT player dmg={__state - __instance.currentValue:F0} taken={__result} by {damageDealer.name} in {Current.ModeName} pstate={Player.i.CurrentStateType} was={hitWas}");
                Rec($"LANDED {__state - __instance.currentValue:F0}");
                if (__result)
                {
                    Current.OnPlayerHit(damageDealer);
                }
            }
        }

        /// <summary>
        /// Auto test: the boss fights an idle player, then a player who parries everything, then a player who
        /// keeps attacking (and parrying), with the log and a few screenshots.
        /// </summary>
        internal static string TestOnly = "";

        private static bool Phase(string name)
        {
            return string.IsNullOrEmpty(TestOnly) || TestOnly.Split(',').Any(x => x.Trim() == name);
        }

        internal static IEnumerator RunTest(UnityEngine.Object invincibleVoter)
        {
            var player = Player.i;
            if (player == null)
            {
                yield break;
            }
            SoundLog.On = true;
            TestShots = true;
            NoShield = true;
            SkillProbe.HitSound();
            var boss = Spawn(player.transform.position + new Vector3(200f, 0f, 0f));
            if (boss == null)
            {
                yield break;
            }
            var parry = player.FindState(PlayerStateType.Parry) as PlayerParryState;
            bool oldAuto = parry != null && parry.AutoParry;
            player.health.RemoveInvincible(invincibleVoter);
            int shots = 0;
            string lastMode = "";
            // Every action once, against a player standing still
            Plugin.Log.LogInfo("[HubYi] ===== test phase moves");
            foreach (var what in !Phase("moves") ? new string[0] : new[] { "V:JumpTap", "V:JumpHold", "V:JumpForward", "V:DoubleJump", "Run", "Dash", "DashAttack", "JumpForward", "JumpAttack", "JumpOver", "JumpBack", "AirAttacks", "AirDash", "AirParry", "Parry", "Charge", "AirCharge", "Foo", "AirFoo", "Kick", "Counter", "Heal" })
            {
                if (Current != boss)
                {
                    yield break;
                }
                // Start from 150 away, facing the player
                // Every demo starts at full health, so a run of hits never ends the test early
                player.health.GainFull();
                // The talisman palm only reaches about 100
                boss.transform.position = new Vector3(player.transform.position.x + (what.Contains("Foo") ? 80f : what == "Kick" ? 130f : what == "Counter" ? 45f : 150f), boss.groundY, boss.transform.position.z);
                boss.Demo(what);
                boss.idleFor = 999f;
                float t0 = Time.time;
                bool shot = false;
                if (what == "Charge")
                {
                    // With chi the player's jade nodes in the charge effect would wake up: checks they stay off on Yi
                    player.chiContainer.GainFull();
                }
                while (Current == boss && boss.mode != Mode.Idle && Time.time - t0 < 5f)
                {
                    if (!shot && Time.time - t0 > (what.Contains("Charge") ? 1.9f : 0.3f))
                    {
                        shot = true;
                        AttackAnalyzer.Shot($"hubyi_move_{what}");
                    }
                    // The counter stance answers a swing of the player's
                    if (what == "Counter" && boss.mode == Mode.Counter && boss.counterPhase == CounterPhase.Prepare && boss.PhaseTime > 0.3f && player.CurrentStateType == PlayerStateType.Normal)
                    {
                        player.Facing = boss.transform.position.x >= player.transform.position.x ? Facings.Right : Facings.Left;
                        player.ChangeState(PlayerStateType.Attack, true);
                    }
                    Plugin.Log.LogInfo($"[HubYi] demo {what} {Time.time - t0:F2} {boss.ModeName} pos=({boss.transform.position.x - player.transform.position.x:F0},{boss.transform.position.y - boss.groundY:F0}) anim={AnimName(boss)}");
                    yield return null;
                }
                boss.idleFor = 999f;
                // A talisman out is charged and goes off, or drops, before the next demo
                while (Current == boss && boss.FooPending)
                {
                    yield return null;
                }
                yield return new WaitForSeconds(0.4f);
            }
            // Moves that carry the boss past the player, with a wall just behind the player: the boss stops at it
            if (Current == boss && Phase("wall"))
            {
                Plugin.Log.LogInfo("[HubYi] ===== test phase wall");
                Vector2 eye = new Vector2(player.transform.position.x, player.transform.position.y + WallRayHeight);
                var right = Physics2D.Raycast(eye, Vector2.right, 2000f, player.solid_layer);
                var left = Physics2D.Raycast(eye, Vector2.left, 2000f, player.solid_layer);
                RaycastHit2D wall = right.collider == null || (left.collider != null && left.distance < right.distance) ? left : right;
                if (wall.collider == null)
                {
                    Plugin.Log.LogInfo("[HubYi] wall test: no wall within 2000");
                }
                else
                {
                    float side = Mathf.Sign(wall.point.x - player.transform.position.x);
                    Plugin.Log.LogInfo($"[HubYi] wall test: wall {wall.collider.name} at x={wall.point.x:F0} side={side}");
                    foreach (var what in new[] { "JumpOver", "DashAttack", "Dash", "AirDash" })
                    {
                        if (Current != boss)
                        {
                            yield break;
                        }
                        player.health.GainFull();
                        player.transform.position = new Vector3(wall.point.x - side * 60f, player.transform.position.y, player.transform.position.z);
                        boss.transform.position = new Vector3(player.transform.position.x - side * 150f, boss.groundY, boss.transform.position.z);
                        yield return null;
                        boss.Demo(what);
                        boss.idleFor = 999f;
                        float t0 = Time.time;
                        float far = float.MinValue;
                        while (Current == boss && boss.mode != Mode.Idle && Time.time - t0 < 5f)
                        {
                            far = Mathf.Max(far, side * (boss.transform.position.x - wall.point.x));
                            yield return null;
                        }
                        Plugin.Log.LogInfo($"[HubYi] wall test {what}: furthest {far:F0} past the wall (<= {-BodyHalfWidth:F0} is held) end x={boss.transform.position.x:F0}");
                        boss.idleFor = 999f;
                        yield return new WaitForSeconds(0.4f);
                    }
                }
            }
            // The player's talisman on a boss standing still: sticks, then explodes in the player's own style
            if (Current == boss && Phase("talisman"))
            {
                Plugin.Log.LogInfo("[HubYi] ===== test phase player talisman");
                boss.ToIdle(999f);
                boss.transform.position = new Vector3(player.transform.position.x + 60f, boss.groundY, boss.transform.position.z);
                player.Facing = Facings.Right;
                player.chiContainer.GainFull();
                float hp0 = boss.hp;
                player.ChangeState(PlayerStateType.FooAttack);
                boss.StartCoroutine(ShotLater("hubyi_player_foo", 0.6f));
                // The real player's palm dash and hit clip, frame by frame: how far it carries the player
                float tp = Time.time;
                while (Time.time - tp < 1.2f)
                {
                    var info = player.animator.GetCurrentAnimatorStateInfo(0);
                    Plugin.Log.LogInfo($"[HubYi] player palm {Time.time - tp:F2} dx={player.transform.position.x - boss.transform.position.x:F0} state={player.CurrentStateType} anim={info.shortNameHash} t={info.normalizedTime:F2}");
                    yield return null;
                }
                yield return new WaitForSeconds(2.3f);
                Plugin.Log.LogInfo($"[HubYi] player talisman test: hp {hp0:F0} -> {boss.hp:F0} stuck={boss.playerFoo != null && boss.playerFoo.HasFoo()}");
                boss.ExpirePlayerFoo();
                boss.hp = MaxHp;
            }
            // The virtual pad: the player driven by button presses, the boss held still; the log shows whether
            // each press gives the player's own move
            if (Current == boss && TestOnly.Split(',').Any(x => x.Trim() == "pad"))
            {
                yield return PadSmokeTest(boss, player);
            }
            if (Current == boss && TestOnly.Split(',').Any(x => x.Trim() == "heldcharge"))
            {
                yield return PadHeldChargeTest(boss, player, parry);
            }
            // The predictions of the player's moves against what hits the boss standing still
            if (Current == boss && TestOnly.Split(',').Any(x => x.Trim().StartsWith("predict")))
            {
                yield return PredictTest(boss, player, false);
            }
            // The same moves at a boss that answers them, with its guards from the prediction and without
            if (Current == boss && TestOnly.Split(',').Any(x => x.Trim().StartsWith("react")))
            {
                yield return PredictTest(boss, player, true);
            }
            // Every player combo through the pad, measured (docs/player-combos.md); "combos=Ja|G+" picks by id start
            if (Current == boss && TestOnly.Split(',').Any(x => x.Trim().StartsWith("combos")))
            {
                yield return PlayerComboTest(boss, player);
            }
            // Movement chains (roll, jump, roll, palm / charged attack) through the pad; "chains=+R+h+R" picks one
            if (Current == boss && TestOnly.Split(',').Any(x => x.Trim().StartsWith("chains")))
            {
                yield return PlayerChainTest(boss, player);
            }
            // A talisman on a low boss set off by the player through the pad (palm, then the talisman button
            // held): without 無懼玉 the boss breaks it, with it he takes the blast
            if (Current == boss && TestOnly.Split(',').Any(x => x.Trim() == "detonate"))
            {
                yield return PadDetonateTest(boss, player);
            }
            if (Current == boss && TestOnly.Split(',').Any(x => x.Trim() == "knockdown"))
            {
                yield return KnockDownTest(boss, player);
            }
            // Yi's own detonation on a player rolling: it lands
            if (Current == boss && TestOnly.Split(',').Any(x => x.Trim() == "yiblast"))
            {
                yield return PadYiBlastTest(boss, player);
            }
            // The player's own moves, pressed as the user would, from where they start in a fight: how the boss
            // answers each, and whether it is hit
            if (Current == boss && Phase("answers"))
            {
                Plugin.Log.LogInfo("[HubYi] ===== test phase answers");
                if (parry != null)
                {
                    parry.AutoParry = false;
                }
                Vector3 home = player.transform.position;
                foreach (var (label, gap) in new[] { ("Combo3", 70f), ("DashAttack", 180f), ("Charge", 150f), ("FwdJumpAttack", 200f), ("FooTap", 90f), ("FooTap", 140f), ("FwdFooAir", 180f), ("Arrow", 300f) })
                {
                    for (int k = 0; k < 3; k++)
                    {
                        if (Current != boss)
                        {
                            yield break;
                        }
                        boss.ToIdle(999f);
                        boss.ExpirePlayerFoo();
                        float w = Time.time;
                        while (player.CurrentStateType != PlayerStateType.Normal && Time.time - w < 2f)
                        {
                            yield return null;
                        }
                        yield return new WaitForSeconds(0.3f);
                        player.health.GainFull();
                        player.chiContainer.GainFull();
                        player.ammo.GainFull();
                        boss.hp = MaxHp;
                        player.transform.position = home;
                        player.Facing = Facings.Right;
                        boss.transform.position = new Vector3(home.x + gap, boss.groundY, boss.transform.position.z);
                        yield return null;
                        // The boss is left to its own mind, the first moment given to reading the player
                        boss.ToIdle(0.6f);
                        float hp0 = boss.hp;
                        Plugin.Log.LogInfo($"[HubYi] answer {label} from {gap:F0} #{k} start");
                        yield return PlayerMoveMeter.Perform(label);
                        yield return new WaitForSeconds(0.3f);
                        Plugin.Log.LogInfo($"[HubYi] answer {label} from {gap:F0} #{k}: yi hp {hp0:F0} -> {boss.hp:F0} {(boss.hp < hp0 ? "HIT" : "clear")} mode={boss.ModeName}");
                    }
                }
                boss.ExpirePlayerFoo();
                boss.hp = MaxHp;
            }
            // The palm dash against a player standing, parrying, and rolling into it or away at its start: where
            // the dash stops (23 short of the player unless the talisman sticks, then past it)
            if (Current == boss && Phase("palm"))
            {
                Plugin.Log.LogInfo("[HubYi] ===== test phase palm");
                Vector3 home = player.transform.position;
                foreach (var how in new[] { "stand", "parry", "Roll", "RollLeft" })
                {
                    if (Current != boss)
                    {
                        yield break;
                    }
                    boss.ToIdle(999f);
                    boss.ExpirePlayerFoo();
                    float w = Time.time;
                    while ((player.CurrentStateType != PlayerStateType.Normal || boss.FooPending) && Time.time - w < 3f)
                    {
                        yield return null;
                    }
                    yield return new WaitForSeconds(0.3f);
                    player.health.GainFull();
                    player.transform.position = home;
                    player.Facing = Facings.Right;
                    boss.transform.position = new Vector3(home.x + 80f, boss.groundY, boss.transform.position.z);
                    if (parry != null)
                    {
                        parry.AutoParry = how == "parry";
                    }
                    yield return null;
                    boss.chi = boss.ChiMax;
                    boss.Face(-1f);
                    boss.StartFoo(false, 0);
                    if (how.StartsWith("Roll"))
                    {
                        boss.StartCoroutine(PlayerMoveMeter.Perform(how));
                    }
                    float t0 = Time.time;
                    while (Current == boss && boss.mode == Mode.Foo && Time.time - t0 < 2f)
                    {
                        Plugin.Log.LogInfo($"[HubYi] palm {how} {Time.time - t0:F2} dx={boss.transform.position.x - player.transform.position.x:F0} phase={boss.fooPhase} player={player.CurrentStateType}");
                        yield return null;
                    }
                    Plugin.Log.LogInfo($"[HubYi] palm test {how}: ends dx={boss.transform.position.x - player.transform.position.x:F0} stuck={boss.talisman != null} mode={boss.ModeName}");
                    boss.ExpirePlayerFoo();
                }
                if (parry != null)
                {
                    parry.AutoParry = oldAuto;
                }
            }
            // Rhythm patterns against a player who parries every hit (each accurate parry knocks the boss back),
            // and the roll punish against a player who rolls at the explosion, through the boss and away from it
            // Full strength movement chains and the held charge (explicit only)
            if (Current == boss && TestOnly.Split(',').Any(x => x.Trim() == "blitz"))
            {
                yield return BlitzTest(boss, player, parry);
            }
            // The unused shield sphere on Yi's rig, for a look at it (explicit only)
            if (Current == boss && TestOnly.Split(',').Any(x => x.Trim() == "shieldlook"))
            {
                yield return ShieldLookTest(boss, player, parry);
            }
            // Yi's shield: raised, interrupted, blocking and broken (explicit only)
            if (Current == boss && TestOnly.Split(',').Any(x => x.Trim() == "shield"))
            {
                yield return ShieldTest(boss, player, parry);
            }
            // The raising clip on Yi next to the player's own (explicit only)
            if (Current == boss && TestOnly.Split(',').Any(x => x.Trim() == "hackcmp"))
            {
                yield return HackCompare(boss, player);
            }
            // What the game's monster shields are made of, and the hack clips on Yi (explicit only)
            if (Current == boss && TestOnly.Split(',').Any(x => x.Trim() == "shieldprobe"))
            {
                yield return ShieldProbe(boss, player);
            }
            // The player played by a bot through the pad against the full AI: action chains covered by numbers
            if (Current == boss && TestOnly.Split(',').Any(x => x.Trim().StartsWith("bot") && !x.Trim().StartsWith("botsec")))
            {
                yield return PlayerBotTest(boss, player, parry);
            }
            if (Current == boss && Phase("rhythm"))
            {
                Plugin.Log.LogInfo("[HubYi] ===== test phase rhythm");
                foreach (var share in new[] { 1f, 0.7f, 0.4f })
                {
                    Plugin.Log.LogInfo($"[HubYi] patterns open at hp {share:P0}: {string.Join(", ", PatternWeights.Where(w => share <= UnlockedAt(w.p) + 0.001f).Select(w => w.p))}");
                }
                ForcePatterns = true;
                Vector3 home = player.transform.position;
                foreach (var (name, roll) in new[] { ("Press", ""), ("Delay", ""), ("RollPunish", "Roll"), ("RollPunish", "RollLeft"), ("OverTop", ""), ("Lure", "Follow"), ("Lure", ""), ("TurnQuick", "Through"), ("FooFinish", "") })
                {
                    if (Current != boss)
                    {
                        yield break;
                    }
                    boss.EndPattern("test reset");
                    boss.ToIdle(999f);
                    boss.ExpirePlayerFoo();
                    float w = Time.time;
                    while ((player.CurrentStateType != PlayerStateType.Normal || boss.FooPending) && Time.time - w < 3f)
                    {
                        yield return null;
                    }
                    yield return new WaitForSeconds(0.3f);
                    player.health.GainFull();
                    boss.hp = MaxHp;
                    player.transform.position = home;
                    player.Facing = Facings.Right;
                    boss.transform.position = new Vector3(home.x + (name == "TurnQuick" ? 60f : name == "OverTop" ? 150f : 100f), boss.groundY, boss.transform.position.z);
                    if (parry != null)
                    {
                        // The roll tests need the palm to land
                        parry.AutoParry = !roll.StartsWith("Roll") && roll != "Through";
                    }
                    yield return null;
                    Plugin.Log.LogInfo($"[HubYi] rhythm test {name} {roll} start");
                    if (name == "TurnQuick")
                    {
                        // Answered, not chosen: the player rolls through a boss standing by
                        boss.patternReadyAt = 0f;
                        boss.StartCoroutine(PlayerMoveMeter.Perform("Roll"));
                    }
                    else
                    {
                        boss.DemoPattern(name);
                    }
                    float t0 = Time.time;
                    bool rolled = false;
                    string lastP = "", lastB = "";
                    float hp0 = player.health.currentValue;
                    while (Current == boss && Time.time - t0 < 7f)
                    {
                        if (player.CurrentStateType == PlayerStateType.Normal && !rolled)
                        {
                            player.Facing = boss.transform.position.x >= player.transform.position.x ? Facings.Right : Facings.Left;
                        }
                        if (roll == "Follow" && !rolled && boss.pattern == Pattern.Lure && boss.beat == 1 && boss.mode == Mode.Idle)
                        {
                            rolled = true;
                            boss.StartCoroutine(PlayerMoveMeter.Perform("WalkRight"));
                        }
                        if (roll.StartsWith("Roll") && !rolled && boss.mode == Mode.Foo && boss.fooPhase == FooPhase.Release)
                        {
                            rolled = true;
                            boss.StartCoroutine(PlayerMoveMeter.Perform(roll));
                        }
                        string ps = player.CurrentStateType.ToString(), bs = boss.ModeName;
                        if (ps != lastP || bs != lastB)
                        {
                            lastP = ps;
                            lastB = bs;
                            Plugin.Log.LogInfo($"[HubYi] rhythm {name} {Time.time - t0:F2} player={ps} boss={bs} dx={boss.transform.position.x - player.transform.position.x:F0} php={player.health.currentValue:F0}");
                        }
                        if (!boss.InPattern && boss.mode == Mode.Idle && Time.time - t0 > 1f)
                        {
                            break;
                        }
                        yield return null;
                    }
                    Plugin.Log.LogInfo($"[HubYi] rhythm test {name} {roll}: player hp {hp0:F0} -> {player.health.currentValue:F0} in {Time.time - t0:F2}s");
                    player.health.GainFull();
                }
                ForcePatterns = false;
                boss.ExpirePlayerFoo();
                boss.hp = MaxHp;
            }
            if (Current == boss && Phase("playershield"))
            {
                yield return PlayerShieldTest(boss, player);
            }
            if (Current == boss && Phase("jades"))
            {
                yield return JadeTest(boss, player, parry);
            }
            if (Current == boss && Phase("strong"))
            {
                yield return StrongHitTest(boss, player, parry);
            }
            if (Current == boss && Phase("transfer"))
            {
                yield return TransferTest(boss, player, parry);
            }
            if (Current == boss && TestOnly.Split(',').Any(x => x.Trim() == "followfx"))
            {
                yield return FollowFxTest(boss, player, parry);
            }
            if (Current == boss && TestOnly.Split(',').Any(x => x.Trim() == "handskin"))
            {
                yield return HandSkinTest(boss, player);
            }
            if (Current == boss && Phase("arrows"))
            {
                yield return ArrowTest(boss, player);
            }
            if (Current == boss && Phase("arrowcounter"))
            {
                yield return ArrowCounterTest(boss, player);
            }
            if (Current == boss && (Phase("cases") || TestOnly.Split(',').Any(x => x.Trim().StartsWith("case="))))
            {
                yield return CaseTest(boss, player, parry);
            }
            if (Current == boss && TestOnly.Contains("idle"))
            {
                yield return IdleClipTest(boss, player);
            }
            if (Current == boss && Phase("air"))
            {
                yield return AirMixTest(boss, player, parry);
            }
            if (Current == boss && Phase("charges"))
            {
                yield return ChargeAnswerTest(boss, player, parry);
            }
            if (Current == boss && TestOnly.Split(',').Any(x => x.Trim() == "chargehold"))
            {
                yield return ChargeHoldTest(boss, player, parry);
            }
            if (Current == boss && Phase("parries"))
            {
                yield return ParryTest(boss, player, parry);
            }
            if (Current == boss && Phase("transferall"))
            {
                yield return TransferAllTest(boss, player, parry);
            }
            boss.idleFor = 0.5f;
            foreach (var (phase, seconds) in new[] { ("idle", 10f), ("parry", 10f), ("attack", 14f), ("kill", 10f) }.Where(x => Phase(x.Item1)))
            {
                Plugin.Log.LogInfo($"[HubYi] ===== test phase {phase}");
                if (phase == "kill")
                {
                    boss.hp = 100f;
                    // Low on health it would get away to drink: no potion, so the kill can be checked; the
                    // revive is checked in the jades phase
                    boss.potions = 0;
                    boss.reviveUsed = true;
                    AttackAnalyzer.Shot("hubyi_bar");
                    boss.StartCoroutine(ShotLater("hubyi_end", 2.5f));
                }
                if (parry != null)
                {
                    parry.AutoParry = phase != "idle";
                }
                float t0 = Time.time;
                float nextSwing = 0f;
                while (Time.time - t0 < seconds && Current == boss && !(phase == "kill" && boss.mode == Mode.Dead && Time.time - t0 > 3f))
                {
                    yield return null;
                    if (player.health.currentValue < player.health.maxHealth.Value * 0.5f)
                    {
                        player.health.GainFull();
                    }
                    float dx = boss.transform.position.x - player.transform.position.x;
                    if (phase != "idle" && player.CurrentStateType == PlayerStateType.Normal)
                    {
                        var want = dx >= 0f ? Facings.Right : Facings.Left;
                        if (player.Facing != want)
                        {
                            player.Facing = want;
                        }
                    }
                    if ((phase == "attack" || phase == "kill") && Time.time >= nextSwing && player.CurrentStateType == PlayerStateType.Normal && Mathf.Abs(dx) < 70f)
                    {
                        nextSwing = Time.time + 0.45f;
                        player.ChangeState(PlayerStateType.Attack, true);
                    }
                    string m = boss.ModeName;
                    if (m != lastMode)
                    {
                        lastMode = m;
                        if (shots < 8 && (m.StartsWith("Attack") || m == "ChargeUp"))
                        {
                            shots++;
                            boss.StartCoroutine(ShotLater($"hubyi_{shots}_{m}", m == "AttackCharged" ? 0.25f : m == "ChargeUp" ? 0.7f : 0.1f));
                        }
                    }
                }
            }
            if (parry != null)
            {
                parry.AutoParry = oldAuto;
            }
            player.health.BecomeInvincible(invincibleVoter);
            SoundLog.On = false;
            TestShots = false;
            NoShield = false;
            Plugin.Log.LogInfo($"[HubYi] ===== test done hp={(Current != null ? Current.hp : -1f):F0}");
            if (Current != null)
            {
                Destroy(Current.gameObject);
            }
        }

        private static string AnimName(HubYi boss)
        {
            var info = boss.puppet.Animator.GetCurrentAnimatorStateInfo(0);
            foreach (var n in new[] { "Idle", "Run", "RunStart", "RunBreak", "TurnAround", "DashRoll", "Attack1", "Attack2", "Attack3", "AttackCharged", "Jump", "AirJump", "Fall", "FallLoop", "FallToGround", "FallToGround_Forward", "AirAttack", "AirAttack2", "AirChargeAttack", "ParryAir", "Parry_1", "ParryDeflect_0", "ParryDeflect_1", "ParryDeflect_2", "ParriedKnockback", "ParriedKnockbackInAir", "HurtNotMove", "HurtOnGroundKnockBack", "HurtInAirKnockBack", "JumpSpinKick", "JumpSpinKickNormalHitted", "ParryCounterPrepare", "ParryCounterDefense", "ParryCounterDeflectAttack", "Heal" })
            {
                if (info.IsName(n))
                {
                    return $"{n} {info.normalizedTime:F2}";
                }
            }
            return info.shortNameHash.ToString();
        }

        private static IEnumerator ShotLater(string name, float delay)
        {
            yield return new WaitForSeconds(delay);
            AttackAnalyzer.Shot(name);
        }
    }
}
