using System;
using System.Collections.Generic;
using UnityEngine;

namespace PilgrimOfSin.StateMachine
{
    /// <summary>
    /// 繆爾玩家控制器。
    /// 負責：
    ///   - 組裝並初始化 PlayerStateMachine
    ///   - 持有所有共用資料（HP、能量、武器索引等）
    ///   - 呼叫物理相關方法（Move、Jump、Roll）
    ///   - 透過事件通知各狀態動畫結束
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    [RequireComponent(typeof(Animator))]
    public class PlayerController : MonoBehaviour
    {
        // ── 外部引用 ─────────────────────────────────────────────────
        [Header("References")]
        public Animator Animator { get; private set; }
        public PlayerInputReader InputReader { get; private set; }
        public Rigidbody Rb { get; private set; }
        [Header("Camera")]
        [SerializeField] private CameraController _cameraController;
        public PlayerCombat Combat { get; private set; }

        // 簡寫（各狀態常用）
        public PlayerInputReader Input => InputReader;

        // ── 移動參數 ─────────────────────────────────────────────────
        [Header("Movement")]
        [SerializeField] private float _walkSpeed = 4f;
        [SerializeField] private float _sprintSpeed = 7f;
        [SerializeField] private float _jumpForce = 8f;
        [SerializeField] private float _jumpCooldown = 0.12f; // 落地後至少要等這麼久才能再次跳躍，避免連跳
        [SerializeField] private float _rollSpeed = 4.2f; // 用 MovePosition 全程等速位移，跟 Move() 同一套邏輯，讓位移速度跟動畫播放時間對齊，不會因為 Impulse+阻力衰減而提早滑到定點
        [SerializeField] private float _rollDuration = 1.2f; // Roll 動畫實際長度 1.167s，留一點餘裕
        [SerializeField] private float _aerialControl = 0.6f;

        [Header("Jump Feel（有重力感的跳躍）")]
        [Tooltip("關掉就回到舊版：Impulse 起跳 + Rigidbody 阻力自然衰減（飄、滯空短）。")]
        [SerializeField] private bool _weightyJump = true;
        [SerializeField] private float _jumpHeight = 1.6f;          // 起跳最高點高度（公尺）
        [SerializeField] private float _riseGravityScale = 1.5f;    // 上升時的重力倍率
        [SerializeField] private float _fallGravityScale = 1.8f;    // 下降時的重力倍率（比上升重，落下有份量）
        [SerializeField] private float _maxFallSpeed = 20f;
        [Tooltip("按下跳躍到物理真正起跳的延遲（秒），對齊 Jump 動畫的蓄力段。"
               + "Jump（1225）第 6 格最後踩地、第 7 格離地 = 1 倍速 0.22s；Animator Jump_* 現在 1.6 倍速 → 0.14s。"
               + "改重力倍率時，Jump_* 速度要讓動畫播完剛好在最高點、Fall_* 讓碰地時播到第 11 格，這裡再跟著換算。0 = 立刻起跳。")]
        [SerializeField] private float _jumpLaunchDelay = 0.22f;
        public float JumpLaunchDelay => _jumpLaunchDelay;

        /// <summary>還沒有空中攻擊：空中按的攻擊在落地前這麼久以內，落地那一刻直接出招。</summary>
        public const float AirAttackBufferSeconds = 0.2f;
        /// <summary>Jump/Fall 中最後一次按攻擊的時間（Time.time），-1 = 沒有。LandState 用掉就清回 -1。</summary>
        public float AirAttackPressedAt { get; set; } = -1f;
        public bool AirAttackHeavy { get; set; }

        public float WalkSpeed => _walkSpeed;
        public float SprintSpeed => _sprintSpeed;
        // 有在 PlayerProfile 放 Roll 動畫時，翻滾時間跟著 Clip 長度走；沒放就用上面的 _rollDuration
        public float RollDuration
            => Feedback != null && Feedback.TryGetDuration("Roll", out float d) ? d : _rollDuration;

        /// <summary>素材總表的執行元件（音效 / 配音 / 特效 / 動畫換 Clip）。沒掛就是 null，所有呼叫端都要容許。</summary>
        public PlayerActionFeedback Feedback
        {
            get
            {
                if (_feedback == null) _feedback = GetComponent<PlayerActionFeedback>();
                // 編輯器裡 GetComponent 找不到時回傳的是「假 null」，呼叫端的 ?. 會判斷不出來，所以這裡統一轉成真 null
                return _feedback != null ? _feedback : null;
            }
        }
        private PlayerActionFeedback _feedback;

        // ── 戰鬥參數 ─────────────────────────────────────────────────
        [Header("Combat")]
        [SerializeField] private float _maxHp = 9000f;
        [SerializeField] private float _stunDuration = 1.2f; // Damage_* 動畫實際長度 1.167s，留一點餘裕
        [SerializeField] private float _specialCd = 5f;
        [SerializeField] private float _weaponSwitchCd = 1.5f;
        [SerializeField] private bool _enableWeaponSwitch = true;

        [Header("Ground Check")]
        [SerializeField] private float _groundCheckDistance = 0.6f; // 依角色高度調整
        [SerializeField] private LayerMask _groundLayer = ~0;       // 預設偵測所有層

        // ── 攻擊取消時間點（連段研究：ResearchWeaponCombo） ─────────────
        // 數值是「動畫長度的比例」。攻擊播到這個比例之後：
        //   · 已經按下的下一個攻擊立刻接上（不必等整段動畫播完）
        //   · 可用翻滾取消收招
        // 播到「移動取消」比例之後，推搖桿就直接離開攻擊開始移動。
        // 之後改成每一招各自的連段表設定，這裡是所有招式共用的初版數值。
        [Header("Attack Cancel（攻擊取消時間點，比例 0~1）")]
        [Tooltip("關閉 = 回到舊行為：每一招都要播完整段動畫才能接下一招。")]
        [SerializeField] private bool _enableAttackCancel = true;
        [Tooltip("輕攻擊播到這個比例後可接下一招／翻滾取消。")]
        [SerializeField, Range(0f, 1f)] private float _lightCancelRatio = 0.45f;
        [Tooltip("重攻擊播到這個比例後可接下一招／翻滾取消。")]
        [SerializeField, Range(0f, 1f)] private float _heavyCancelRatio = 0.5f;
        [Tooltip("連段播到這個比例後可接下一招／翻滾取消。")]
        [SerializeField, Range(0f, 1f)] private float _comboCancelRatio = 0.7f;
        [Tooltip("任何攻擊播到這個比例後，推搖桿就直接離開攻擊開始移動（收招尾段）。")]
        [SerializeField, Range(0f, 1f)] private float _moveCancelRatio = 0.85f;

        public bool EnableAttackCancel => _enableAttackCancel;
        public float LightCancelRatio => _lightCancelRatio;
        public float HeavyCancelRatio => _heavyCancelRatio;
        public float ComboCancelRatio => _comboCancelRatio;
        public float MoveCancelRatio => _moveCancelRatio;

        // 同上：有放該武器的 Damaged 動畫就跟 Clip 長度走
        public float StunDuration
            => Feedback != null && Feedback.TryGetCurrentWeaponDuration("Damaged", out float d) ? d : _stunDuration;

        public float CurrentHp { get; private set; }
        public float MaxHp => _maxHp;
        public bool IsDead => CurrentHp <= 0f;
        public bool IsGrounded { get; private set; }
        public bool IsFalling { get; private set; }
        /// <summary>腳底貼地（短射線），Jump/Fall 用這個判斷真正落地。</summary>
        public bool IsLanded { get; private set; }
        public float VerticalVelocity => Rb.linearVelocity.y;
        // 四把武器的 SpecialSkill_* Animator state 都已接好。新增武器時要先補 state + 轉場才能放行，
        // 否則 Trigger 找不到轉場，Animator 會停在原本的動畫，玩家卻已卡進 SpecialSkillState 動不了。
        public bool CanUseSpecial => _specialCdTimer <= 0f;
        public bool CanJump => _jumpCooldownTimer <= 0f;
        public bool EnableWeaponSwitch => _enableWeaponSwitch;
        public PlayerStateType CurrentStateType => _stateMachine?.CurrentStateType ?? PlayerStateType.Idle;

        // 武器切換
        public int PendingWeaponIndex { get; private set; }

        // 連段緩衝器
        public ComboBuffer ComboBuffer { get; private set; }

        // ── 內部計時器 ───────────────────────────────────────────────
        private float _specialCdTimer;
        private float _weaponSwitchCdTimer;
        private float _jumpCooldownTimer;

        // 無敵來源分開管理，避免善區免疫與翻滾/特殊招式無敵幀互相覆蓋
        // 只有兩個都是 false 才真正可以受傷
        private bool _isFrameInvincible; // 翻滾、特殊招式、武器切換等動作幀無敵
        private bool _isSafeZoneImmune;  // 玩家在善區內的環境免疫

        // 受到傷害倍率（1.0 = 正常；< 1.0 = 有防禦增益）
        // 由關卡 Boss 邏輯呼叫 ApplyDefenseBonus() 設定，Inspector 無法直接看到此值
        private float _incomingDamageMultiplier = 1.0f;

        private bool IsInvincible => _isFrameInvincible || _isSafeZoneImmune;

        // ── 動畫事件（各狀態訂閱） ───────────────────────────────────
        public event Action OnAttackAnimationEnd;
        public event Action OnSpecialSkillAnimationEnd;
        public event Action OnWeaponSwitchAnimationEnd;

        // ── UI 事件 ──────────────────────────────────────────────────
        public event Action<int> OnWeaponSwitched;

        // ── 狀態機 ───────────────────────────────────────────────────
        private PlayerStateMachine _stateMachine;

        // ── 鏡頭方向快取（Update 更新，FixedUpdate 使用）────────────
        private Vector3 _cachedCamForward = Vector3.forward;
        private Vector3 _cachedCamRight   = Vector3.right;

        // ────────────────────────────────────────────────────────────
        //  Unity 生命周期
        // ────────────────────────────────────────────────────────────

        private void Awake()
        {
            Animator = GetComponent<Animator>();
            InputReader = GetComponent<PlayerInputReader>();
            Rb = GetComponent<Rigidbody>();
            Combat = GetComponent<PlayerCombat>();

            ComboBuffer = new ComboBuffer();
            CurrentHp = _maxHp;

            // 要在下面設定 Animator 參數之前：套用 Profile 換掉的 Clip 會換 Controller，參數會被重置
            Feedback?.Initialize(Animator);

            BuildStateMachine();

            // Animator 一開始就要知道目前武器，Idle/攻擊/受擊才能選到正確的分支
            Animator.SetInteger("WeaponIndex", Combat != null ? Combat.CurrentWeaponIndex : 1);

            // 開啟 Apply Root Motion，交給 OnAnimatorMove 自行決定何時採用——
            // 大部分狀態（Walk/Sprint/Roll…）都是程式碼算好速度用 Rb.MovePosition 移動，
            // 這裡開了之後也不會被 Unity 自動套用，因為同物件上有 OnAnimatorMove() 就一定走那邊。
            Animator.applyRootMotion = true;
        }

        // ── 出招表（無雙式連段研究） ─────────────────────────────────
        private AttackClipPlayer _clipPlayer;

        /// <summary>出招表動畫播放器（Domain Reload 後自動重建）。</summary>
        public AttackClipPlayer ClipPlayer => _clipPlayer ??= new AttackClipPlayer(Animator);

        /// <summary>從 Idle/Walk/Sprint 進入 MoveAttack 時，第一招是強攻擊（🔺）還是一般攻擊（⬜）。</summary>
        public bool PendingAttackHeavy { get; set; }

        /// <summary>目前武器的出招表；沒勾選或沒放 N1 動畫時回傳 null（改走舊連段）。</summary>
        public ComboMoveSet CurrentComboSet
        {
            get
            {
                var set = Feedback?.GetComboSet(Combat != null ? Combat.CurrentWeaponIndex : 1);
                return set != null && set.IsUsable ? set : null;
            }
        }

        /// <summary>出招表狀態（唯讀，給 F1 開發者面板顯示連段進度）。</summary>
        public MoveAttackState MoveAttackDebug { get; private set; }

        /// <summary>秘劍狀態（唯讀，給 F1 開發者面板顯示命中第幾下）。</summary>
        public SpecialSkillState SpecialSkillDebug { get; private set; }

        /// <summary>
        /// 測試出招（F1 面板點格子）：照順序自動出招。待機／走路／跑步／攻擊中才會接受，
        /// 攻擊中會直接打斷目前這一招重新開始。回傳 false = 現在的狀態不能出招（跳躍、受傷、翻滾等）。
        /// </summary>
        public bool DebugPlayMoves(System.Collections.Generic.IList<MoveAttackState.ScriptStep> steps)
        {
            if (_stateMachine == null || MoveAttackDebug == null || steps == null || steps.Count == 0) return false;
            if (CurrentComboSet == null) return false;
            var state = _stateMachine.CurrentStateType;
            MoveAttackDebug.SetScript(steps);
            if (state == PlayerStateType.MoveAttack) { MoveAttackDebug.RunScriptNow(); return true; }
            if (state == PlayerStateType.Idle || state == PlayerStateType.Walk || state == PlayerStateType.Sprint)
            {
                _stateMachine.ForceTransition(PlayerStateType.MoveAttack);
                return true;
            }
            MoveAttackDebug.SetScript(System.Array.Empty<MoveAttackState.ScriptStep>());
            return false;
        }

        /// <summary>測試用：放秘劍（不檢查輸入，只檢查冷卻）。</summary>
        public bool DebugPlaySpecial()
        {
            if (_stateMachine == null || !CanUseSpecial) return false;
            var state = _stateMachine.CurrentStateType;
            if (state != PlayerStateType.Idle && state != PlayerStateType.Walk && state != PlayerStateType.Sprint
                && state != PlayerStateType.MoveAttack) return false;
            _stateMachine.ForceTransition(PlayerStateType.SpecialSkill);
            return true;
        }

        private void OnDestroy() => _clipPlayer?.Dispose();

        public void ForceExitPause()
        {
            Time.timeScale = 1f;
            _stateMachine.ForceTransition(PlayerStateType.Idle);
        }

        private void Update()
        {
            EnsureStateMachine();

            // 開場操作引導開著時整個狀態機停住：玩家在引導裡試按的鍵不會出招，Options 也不會打開 ESC 選單
            if (PilgrimOfSin.OpeningGuidePanel.IsOpen) return;

            // timeScale = 0 時只跑狀態機（讓 PausedState 可以偵測輸入恢復）
            _stateMachine.Update(Time.unscaledDeltaTime);
            _clipPlayer?.Tick(Time.deltaTime);   // 出招表動畫的淡入淡出（暫停時 deltaTime = 0，跟著停）

            if (Time.timeScale == 0f) return;

            CacheCameraDirections();
            UpdateTimers(Time.deltaTime);
            UpdateGroundCheck();
        }

        private void FixedUpdate()
        {
            EnsureStateMachine();
            _stateMachine.FixedUpdate(Time.fixedDeltaTime);
            ApplyPendingRootMotion();
        }

        /// <summary>
        /// 測試時發現：Play Mode 途中如果剛好觸發腳本重新編譯（Domain Reload），Unity 不會對場景裡
        /// 已存在的物件重新呼叫 Awake()，但 _stateMachine 這種純 C# 物件（非 MonoBehaviour、沒有被
        /// 序列化）會被整個清空成 null——Update()/FixedUpdate()/OnAnimatorMove() 因此每幀丟
        /// NullReferenceException，狀態機再也不會被推進，角色會定格在 reload 當下正在播的動畫
        /// （例如跑步）上，看起來完全卡死、操作沒有任何反應。這裡偵測到 null 就重建一次自救，
        /// 代價是重建後會回到 Idle（比永久卡死好得多）。
        /// </summary>
        private void EnsureStateMachine()
        {
            // Domain Reload 後 ComboBuffer 也會被清空（非序列化），攻擊狀態每幀會因此丟 NullReferenceException
            ComboBuffer ??= new ComboBuffer();
            if (_stateMachine != null) return;
            Debug.LogWarning("[PlayerController] _stateMachine 是 null（可能是 Play Mode 中途發生了 Domain Reload），重新建立狀態機。");
            BuildStateMachine();
        }

        /// <summary>
        /// HeavyAttack、ComboAttack 採用動畫本身的位移，讓角色停在動畫最後一幀腳下實際站的位置，
        /// 而不是動畫播完、切回 Idle 時瞬間彈回原本的 root（鉛筆/畫筆的重攻擊跟連段1~4都已經把
        /// 對應 fbx 的 lockRootPositionXZ 取消勾選，位移是真的 root motion curve，這裡才吃得到）。
        /// 其他狀態一律不採用——維持既有「全部用程式碼控制位移」的設計，避免跟 Move()/MoveRoll() 打架。
        /// </summary>
        private void OnAnimatorMove()
        {
            if (_stateMachine == null) return; // 見 EnsureStateMachine() 註解：Domain Reload 後這裡可能還沒被 Update() 救回來
            var state = _stateMachine.CurrentStateType;
            if (state == PlayerStateType.LightAttack || state == PlayerStateType.HeavyAttack
                || state == PlayerStateType.ComboAttack || state == PlayerStateType.SpecialSkill
                || state == PlayerStateType.MoveAttack)
                _pendingRootMotion += Animator.deltaPosition;
        }

        // OnAnimatorMove 每個渲染幀跑一次，但 Rb.MovePosition 只在下個物理步生效——直接在那裡呼叫，
        // 一個物理步內多次呼叫會互相覆蓋，而且非 kinematic 的 MovePosition 是瞬移、不會掃描路徑，
        // 動畫位移稍大就會直接穿進天秤/怪物。所以先累積，到 FixedUpdate 掃描過再一次移動。
        private Vector3 _pendingRootMotion;
        private const float RootMotionSkin = 0.02f;

        private void ApplyPendingRootMotion()
        {
            Vector3 delta = _pendingRootMotion;
            _pendingRootMotion = Vector3.zero;
            if (delta.sqrMagnitude < 1e-10f) return;

            // 只吃水平位移。Y 軸交給重力與碰撞處理：換進來的新動畫如果 FBX 沒勾「Bake Into Pose: Root Transform
            // Position (Y)」，動畫的根高度曲線會被當成位移累加進來，角色就會一路沉進地板（遁地）或飄起來。
            Vector3 horizontal = new Vector3(delta.x, 0f, delta.z);
            Vector3 move = Vector3.zero;

            // 最多掃兩輪：第一輪撞到就貼著障礙停下，剩餘位移沿碰撞面滑開再掃一次
            for (int i = 0; i < 2 && horizontal.sqrMagnitude > 1e-8f; i++)
            {
                float dist = horizontal.magnitude;
                Vector3 dir = horizontal / dist;
                if (!Rb.SweepTest(dir, out RaycastHit hit, dist + RootMotionSkin, QueryTriggerInteraction.Ignore)
                    || hit.normal.y > 0.5f) // 地板/緩坡不算擋路
                {
                    move += horizontal;
                    horizontal = Vector3.zero;
                    break;
                }

                float allowed = Mathf.Max(0f, hit.distance - RootMotionSkin);
                move += dir * Mathf.Min(allowed, dist);

                Vector3 rest = horizontal - dir * Mathf.Min(allowed, dist);
                Vector3 n = new Vector3(hit.normal.x, 0f, hit.normal.z).normalized;
                horizontal = Vector3.ProjectOnPlane(rest, n);
            }

            Rb.MovePosition(Rb.position + move);
        }

        // ────────────────────────────────────────────────────────────
        //  狀態機組裝
        // ────────────────────────────────────────────────────────────

        private void BuildStateMachine()
        {
            _stateMachine = new PlayerStateMachine();

            var states = new Dictionary<PlayerStateType, PlayerState>
            {
                { PlayerStateType.Idle,                 new IdleState(this, _stateMachine)                 },
                { PlayerStateType.Walk,                 new WalkState(this, _stateMachine)                 },
                { PlayerStateType.Sprint,               new SprintState(this, _stateMachine)               },
                { PlayerStateType.Jump,                 new JumpState(this, _stateMachine)                 },
                { PlayerStateType.Fall,                 new FallState(this, _stateMachine)                 },
                { PlayerStateType.Land,                 new LandState(this, _stateMachine)                 },
                { PlayerStateType.Roll,                 new RollState(this, _stateMachine)                 },
                { PlayerStateType.LightAttack,          new LightAttackState(this, _stateMachine)          },
                { PlayerStateType.HeavyAttack,          new HeavyAttackState(this, _stateMachine)          },
                { PlayerStateType.ComboAttack,          new ComboAttackState(this, _stateMachine)          },
                { PlayerStateType.SpecialSkill,         SpecialSkillDebug = new SpecialSkillState(this, _stateMachine) },
                { PlayerStateType.SpecialSkillCooldown, new SpecialSkillCooldownState(this, _stateMachine) },
                { PlayerStateType.WeaponSwitch,         new WeaponSwitchState(this, _stateMachine)         },
                { PlayerStateType.Damaged,              new DamagedState(this, _stateMachine)               },
                { PlayerStateType.Dead,                 new DeadState(this, _stateMachine)                  },
                { PlayerStateType.Paused,               new PausedState(this, _stateMachine)                },
                { PlayerStateType.MoveAttack,           MoveAttackDebug = new MoveAttackState(this, _stateMachine) },
            };

            _stateMachine.Init(states, PlayerStateType.Idle);
        }

        // ────────────────────────────────────────────────────────────
        //  物理 / 移動
        // ────────────────────────────────────────────────────────────

        public void Move(Vector2 input, float speed)
        {
            Vector3 dir = GetCameraRelativeDirection(input);
            Rb.MovePosition(Rb.position + dir * speed * Time.fixedDeltaTime);
            if (dir != Vector3.zero)
            {
                Quaternion targetRot = Quaternion.LookRotation(dir);
                Rb.MoveRotation(Quaternion.Slerp(Rb.rotation, targetRot, 10f * Time.fixedDeltaTime));
            }

            // 角色目前朝向 vs. 移動方向的局部分量，餵給 Animator 的 8 方向混合樹
            // （角色會轉身面向 dir，所以正常情況下 MoveZ 會很快貼近 1；
            //  轉身補間期間或鎖定視角時，才會出現左右/後退的分量）
            Vector3 localDir = transform.InverseTransformDirection(dir);
            Animator.SetFloat("MoveX", localDir.x);
            Animator.SetFloat("MoveZ", localDir.z);
        }

        /// <summary>落地緩衝時停住水平速度（空中控制留下的慣性），避免蹲下時腳滑。</summary>
        public void StopHorizontal()
        {
            Vector3 v = Rb.linearVelocity;
            v.x = 0f; v.z = 0f;
            Rb.linearVelocity = v;
        }

        /// <summary>這次跳躍的空中水平速度，JumpState.Enter 依起跳前狀態決定（跑步 = SprintSpeed，其他 = WalkSpeed）。</summary>
        public float AirMoveSpeed { get; set; } = 4f;

        /// <summary>
        /// 空中移動：有推搖桿就直接用 AirMoveSpeed 往那個方向走（可以改方向，身體跟地面一樣轉過去），
        /// 沒推就水平速度歸零 = 原地跳。舊版用 AddForce(walkSpeed × _aerialControl)，被 linearDamping 5 吃到
        /// 最多 0.5 m/s，幾乎是原地跳。直接設速度時先除掉這一步會被阻力吃掉的比例，實際速度才會等於 AirMoveSpeed。
        /// _weightyJump 關掉時維持舊版推力。
        /// </summary>
        public void MoveAerial(Vector2 input)
        {
            Vector3 dir = GetCameraRelativeDirection(input);
            if (!_weightyJump)
            {
                Rb.AddForce(dir * _walkSpeed * _aerialControl, ForceMode.Force);
                return;
            }
            float keep = 1f - Rb.linearDamping * Time.fixedDeltaTime;
            Vector3 v = Rb.linearVelocity;
            Vector3 h = dir * AirMoveSpeed / (keep > 0.01f ? keep : 1f);
            // 前面是牆（例如場中央的天秤側面）：把撞進牆的分量拿掉，只沿著牆滑。
            // 不拿掉的話每一步都把角色往牆裡推，摩擦力會把角色黏在牆上掉不下來，Jump/Fall 永遠等不到落地。
            if (h != Vector3.zero
                && Rb.SweepTest(h.normalized, out RaycastHit wall, h.magnitude * Time.fixedDeltaTime + 0.05f,
                                QueryTriggerInteraction.Ignore)
                && wall.normal.y < 0.5f)
            {
                Vector3 n = Vector3.ProjectOnPlane(wall.normal, Vector3.up).normalized;
                float into = Vector3.Dot(h, n);
                if (into < 0f) h -= n * into;
            }
            v.x = h.x; v.z = h.z;
            Rb.linearVelocity = v;
            if (dir != Vector3.zero)
                Rb.MoveRotation(Quaternion.Slerp(Rb.rotation, Quaternion.LookRotation(dir), 10f * Time.fixedDeltaTime));
            ApplyWeightyGravity();
        }

        public void ApplyJumpForce()
        {
            if (!_weightyJump)
            {
                Rb.AddForce(Vector3.up * _jumpForce, ForceMode.Impulse);
                return;
            }
            // 由目標高度反推初速：v = sqrt(2 * g * scale * h)，垂直速度直接設定、水平速度保留
            float g = Mathf.Abs(Physics.gravity.y) * _riseGravityScale;
            Vector3 v = Rb.linearVelocity;
            v.y = Mathf.Sqrt(2f * g * _jumpHeight);
            Rb.linearVelocity = v;
        }

        /// <summary>
        /// Rigidbody.linearDamping（水平要靠它限速）對垂直方向也生效，會讓上升快速衰減、
        /// 下落被終端速度（g/drag ≈ 2m/s）壓住，表現就是飄、滯空短。這裡每個物理步先把垂直方向
        /// 被阻力吃掉的量補回去，再依上升/下降套不同的重力倍率。只在 Jump/Fall 狀態呼叫。
        /// </summary>
        private void ApplyWeightyGravity()
        {
            if (!_weightyJump) return;
            float dt = Time.fixedDeltaTime;
            Vector3 v = Rb.linearVelocity;
            float keep = 1f - Rb.linearDamping * dt;
            if (keep > 0.01f) v.y /= keep;
            float scale = v.y > 0f ? _riseGravityScale : _fallGravityScale;
            v.y += Physics.gravity.y * (scale - 1f) * dt;
            v.y = Mathf.Max(v.y, -_maxFallSpeed);
            Rb.linearVelocity = v;
        }

        /// <summary>翻滾方向在 Enter() 時鎖定一次，避免滾動途中搖桿方向改變導致軌跡跑掉。</summary>
        public Vector3 GetRollDirection(Vector2 input)
        {
            return input.sqrMagnitude > 0.01f
                   ? GetCameraRelativeDirection(input)
                   : transform.forward;
        }

        /// <summary>翻滾全程等速位移（跟 Move() 同樣用 MovePosition），取代舊版 Impulse+阻力衰減——
        /// 舊作法位移在最初 0.3~0.5 秒就衰減掉大半，導致角色看起來已經滾到定點，但 Roll 動畫其實還在播。</summary>
        public void MoveRoll(Vector3 dir)
            => Rb.MovePosition(Rb.position + dir * _rollSpeed * Time.fixedDeltaTime);

        private void CacheCameraDirections()
        {
            // 鎖定時用玩家→Boss方向作為前方，避免攝影機 LookAt 改變造成移動方向抖動
            if (_cameraController != null && _cameraController.IsLockedOn && _cameraController.LockTarget != null)
            {
                Vector3 toBoss = _cameraController.LockTarget.position - transform.position;
                _cachedCamForward = Vector3.ProjectOnPlane(toBoss, Vector3.up).normalized;
                _cachedCamRight   = Vector3.Cross(Vector3.up, _cachedCamForward).normalized;
                return;
            }

            Transform cam = Camera.main?.transform;
            if (cam == null) return;
            _cachedCamForward = Vector3.ProjectOnPlane(cam.forward, Vector3.up).normalized;
            _cachedCamRight   = Vector3.ProjectOnPlane(cam.right,   Vector3.up).normalized;
        }

        private Vector3 GetCameraRelativeDirection(Vector2 input)
        {
            if (input.sqrMagnitude < 0.01f) return Vector3.zero;
            return (_cachedCamForward * input.y + _cachedCamRight * input.x).normalized;
        }

        // ────────────────────────────────────────────────────────────
        //  戰鬥公共介面
        // ────────────────────────────────────────────────────────────

        public void TakeDamage(float amount)
        {
            if (IsInvincible) return;
            bool wasAlive = CurrentHp > 0f;
            CurrentHp = Mathf.Max(0f, CurrentHp - amount * _incomingDamageMultiplier);

            // 被打的回饋：一般 中、被打倒 重（環境持續傷害 TakeEnvironmentDamage 不震，避免一直晃）
            if (wasAlive)
                HitFeedback.PlayerHurt(CurrentHp <= 0f ? HitImpactLevel.Heavy : HitImpactLevel.Medium);

            if (CurrentHp <= 0f)
            {
                _stateMachine.ForceTransition(PlayerStateType.Dead);
                return;
            }

            // 透過 RequestTransition 讓 DamagableStates 白名單生效
            // SpecialSkill / Roll / WeaponSwitch / Paused 下會被白名單擋住，不進入 Damaged
            _stateMachine.RequestTransition(PlayerStateType.Damaged);
        }

        /// <summary>
        /// 環境持續傷害（癡的惡區）。與 TakeDamage 的差別：
        ///   · 不會進入 Damaged 受擊硬直（每幀小量扣血不該一直打斷玩家動作）。
        ///   · 翻滾/特殊招式的動作幀無敵擋不住，避免靠連續翻滾穿越惡區。
        ///   · 善區的判斷由呼叫端（FoolishBossController）負責，站在善區內就不要呼叫。
        /// </summary>
        public void TakeEnvironmentDamage(float amount)
        {
            if (IsDead || amount <= 0f) return;

            CurrentHp = Mathf.Max(0f, CurrentHp - amount * _incomingDamageMultiplier);
            if (CurrentHp <= 0f)
                _stateMachine.ForceTransition(PlayerStateType.Dead);
        }

        /// <summary>
        /// 動作幀無敵（翻滾、特殊招式、武器切換）。
        /// 由各狀態的 Enter/Exit 呼叫。
        /// </summary>
        public void SetInvincible(bool value) => _isFrameInvincible = value;

        /// <summary>
        /// 善區環境免疫（癡 Boss 的 SafeZone）。
        /// 由 SafeZone.OnTriggerEnter/Exit 呼叫。
        /// 與動作幀無敵完全獨立，不會互相覆蓋。
        /// </summary>
        public void SetSafeZoneImmune(bool value) => _isSafeZoneImmune = value;

        /// <summary>
        /// 嗔關卡：改第一幅畫後由 WrathBossController 呼叫。
        /// multiplier 傳入 0.8 表示受到傷害降低 20%（Inspector 由 Boss 那邊調整）。
        /// </summary>
        public void ApplyDefenseBonus(float multiplier)
        {
            _incomingDamageMultiplier = Mathf.Clamp01(multiplier);
        }

        /// <summary>關卡結束或重試時重置防禦倍率。</summary>
        public void ResetDefenseBonus() => _incomingDamageMultiplier = 1.0f;

        public void StartSpecialSkillCooldown() => _specialCdTimer = _specialCd;
        public void StartWeaponSwitchCooldown() => _weaponSwitchCdTimer = _weaponSwitchCd;
        public void StartJumpCooldown() => _jumpCooldownTimer = _jumpCooldown;

        public void RequestWeaponSwitch(int index)
        {
            if (!_enableWeaponSwitch) return;
            if (WeaponLock.IsLocked(index)) return;         // 這階段鎖住的武器（見 WeaponLock）
            if (_weaponSwitchCdTimer > 0f) return;          // CD 未到
            if (Combat != null && Combat.CurrentWeaponIndex == index) return; // 已是當前武器
            PendingWeaponIndex = index;
            _stateMachine.RequestTransition(PlayerStateType.WeaponSwitch);
        }

        /// <summary>
        /// 切換動畫進行中更新待切換目標，不觸發新動畫。
        /// 動畫結束時 ApplyWeaponSwitch 會套用最後一次按的武器。
        /// </summary>
        public void BufferWeaponSwitch(int index)
        {
            if (WeaponLock.IsLocked(index)) return;
            if (Combat != null && Combat.CurrentWeaponIndex == index) return;
            PendingWeaponIndex = index;
        }

        public void ApplyWeaponSwitch()
        {
            if (Combat != null)
                Combat.CurrentWeaponIndex = PendingWeaponIndex;
            Animator.SetInteger("WeaponIndex", PendingWeaponIndex);
            OnWeaponSwitched?.Invoke(PendingWeaponIndex);
        }

        public void OnDeath()
        {
            // 死亡後續流程由 DeadState.Enter() 呼叫 BossResultPortal.OnPlayerDefeated() 處理
        }

        /// <summary>
        /// 由 PauseMenuUI 的「繼續遊戲」按鈕呼叫，
        /// 等同玩家再按一次 Esc 離開暫停狀態。
        /// </summary>
        public void ResumeFromPause()
        {
            _stateMachine.RequestTransition(PlayerStateType.Idle);
        }

        // ────────────────────────────────────────────────────────────
        //  動畫事件（由 Animation Event 呼叫）
        // ────────────────────────────────────────────────────────────

        public void AnimEvent_AttackEnd() => OnAttackAnimationEnd?.Invoke();
        public void AnimEvent_SpecialEnd() => OnSpecialSkillAnimationEnd?.Invoke();
        public void AnimEvent_WeaponSwitchEnd() => OnWeaponSwitchAnimationEnd?.Invoke();
        /// <summary>動畫事件：特殊招式末尾幾幀移除無敵。</summary>
        public void AnimEvent_RemoveInvincible() => SetInvincible(false);

        // ────────────────────────────────────────────────────────────
        //  內部更新
        // ────────────────────────────────────────────────────────────

        private void UpdateTimers(float dt)
        {
            if (_specialCdTimer > 0f) _specialCdTimer -= dt;
            if (_weaponSwitchCdTimer > 0f) _weaponSwitchCdTimer -= dt;
            if (_jumpCooldownTimer > 0f) _jumpCooldownTimer -= dt;
        }

        private void UpdateGroundCheck()
        {
            IsGrounded = Physics.Raycast(transform.position, Vector3.down,
                                         _groundCheckDistance, _groundLayer);
            // IsGrounded 的射線長度是給「站在地上」用的寬鬆值（場景裡設 1m），角色原點在腳底，
            // 拿來當落地判定會在離地 1m 就切回 Idle/Walk，Walk 又是 MovePosition 全速位移，
            // 表現就是「跳躍結束後在空中繼續走」。Jump/Fall 的落地改用貼地的短射線：
            // 從腳底上方一點往下，只看腳下一小段。
            IsLanded = Physics.Raycast(transform.position + Vector3.up * LandCheckLift, Vector3.down,
                                       LandCheckLift + LandCheckDistance, _groundLayer,
                                       QueryTriggerInteraction.Ignore);
            IsFalling = !IsLanded && Rb.linearVelocity.y < -0.1f;
        }

        private const float LandCheckLift = 0.1f;
        private const float LandCheckDistance = 0.12f;
    }
}