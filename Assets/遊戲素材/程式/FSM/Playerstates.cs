using UnityEngine;
using UnityEngine.InputSystem;

namespace PilgrimOfSin.StateMachine
{
    /// <summary>
    /// 所有玩家狀態的抽象基底類別。
    /// 每個具體狀態繼承此類別，並實作 Enter / Update / Exit。
    /// </summary>
    public abstract class PlayerState
    {
        // ── 共用引用 ─────────────────────────────────────────────────
        protected PlayerController Player { get; private set; }
        protected PlayerStateMachine Machine { get; private set; }
        protected Animator Anim { get; private set; }
        protected PlayerInputReader Input { get; private set; }

        // 此狀態對應的枚舉值（用於外部查詢目前狀態）
        public abstract PlayerStateType StateType { get; }

        // ── 建構子 ───────────────────────────────────────────────────
        protected PlayerState(PlayerController player, PlayerStateMachine machine)
        {
            Player = player;
            Machine = machine;
            Anim = player.Animator;
            Input = player.InputReader;
        }

        // ── 生命周期 ─────────────────────────────────────────────────

        /// <summary>進入此狀態時呼叫一次。</summary>
        public virtual void Enter() { }

        /// <summary>每幀呼叫（物理前）。負責邏輯判斷與狀態轉換請求。</summary>
        public virtual void Update(float deltaTime) { }

        /// <summary>每幀呼叫（物理後）。負責移動、Rigidbody 操作。</summary>
        public virtual void FixedUpdate(float fixedDeltaTime) { }

        /// <summary>離開此狀態時呼叫一次。</summary>
        public virtual void Exit() { }

        // ── 共用輔助方法 ─────────────────────────────────────────────

        /// <summary>
        /// 請求切換到另一個狀態。
        /// 若 StateMachine 的優先級檢查不通過，此切換會被忽略。
        /// </summary>
        protected void RequestTransition(PlayerStateType next)
            => Machine.RequestTransition(next);

        /// <summary>播放 Animator 參數（Trigger）。</summary>
        protected void PlayAnimation(string triggerName)
        {
            Anim.SetTrigger(triggerName);
            Player.Feedback?.NotifyTrigger(triggerName); // 音效 / 配音 / 特效（沒設定就什麼都不做）
        }

        /// <summary>設定 Animator Bool 參數。</summary>
        protected void SetAnimBool(string paramName, bool value)
            => Anim.SetBool(paramName, value);

        // 會經由 Any State 轉場消耗的一次性 Trigger（不含 Death，死亡不可被清掉）
        private static readonly string[] ClearableTriggers =
        {
            "LightAttack", "HeavyAttack", "Combo1", "Combo2", "Combo3", "Combo4",
            "SpecialSkill", "Roll", "Jump", "Fall", "Damaged",
            "WeaponSwitch_1", "WeaponSwitch_2", "WeaponSwitch_3", "WeaponSwitch_4",
        };

        /// <summary>
        /// 清掉所有殘留的 Animator Trigger。Any State 轉場（InterruptionSource=None）在任何轉場進行中
        /// 都會被擋下，Trigger 因此留在 Animator 裡沒被消耗；之後某個無關時刻轉場結束，殘留 Trigger
        /// 才突然觸發，把動畫拉進早已不屬於當前狀態的姿勢（例如被打斷的攻擊/受傷動畫），而這些
        /// 動畫都沒有「出口」轉場，Animator 就卡在該姿勢、程式狀態卻已回到 Idle/Walk。
        /// 另外，沒有對應轉場的武器（例如缺動畫的 Trigger）也會一直殘留。
        /// 受傷打斷、離開技能時呼叫。
        /// </summary>
        protected void ClearPendingTriggers()
        {
            foreach (var t in ClearableTriggers) Anim.ResetTrigger(t);
        }

        /// <summary>
        /// 攻擊動畫改用「狀態名稱 + 武器後綴」直接 CrossFade，不走 Trigger + Any State。
        /// 原因：Any State → 攻擊的轉場設定為 Can Transition To Self = false、Interruption = None，
        /// 攻擊播到一半（取消時間點）要接「同一種攻擊」時，Trigger 不會重播，還會殘留在 Animator 裡；
        /// CrossFade 直接指定狀態，同一個攻擊也能從頭重播。音效/特效走 NotifyState，
        /// 名稱與原本 NotifyTrigger 換算出來的一致（例：LightAttack → LightAttack_Pencil）。
        /// Animator 裡沒有這個 state 時（例如之後新增武器還沒做動畫）退回原本的 Trigger 寫法。
        /// </summary>
        protected void PlayAttackAnimation(string actionPrefix, float crossFadeSeconds = 0.1f)
        {
            int weaponIndex = Player.Combat != null ? Player.Combat.CurrentWeaponIndex : 1;
            string stateName = actionPrefix + "_" + WeaponSuffix(weaponIndex);
            if (!Anim.HasState(0, Animator.StringToHash(stateName)))
            {
                PlayAnimation(actionPrefix);
                return;
            }
            ClearPendingTriggers();
            Anim.CrossFadeInFixedTime(stateName, crossFadeSeconds, 0);
            Player.Feedback?.NotifyState(stateName);
        }

        protected enum AttackCancel
        {
            None,        // 還不能取消，或沒有要取消的輸入：照常播下去
            NextAttack,  // 已到取消時間點且有下一個攻擊輸入：呼叫端立刻接下一招
            Exited,      // 已經切到翻滾 / 移動，呼叫端直接 return
        }

        /// <summary>
        /// 攻擊取消時間點的共用判斷（輕攻擊、重攻擊、連段共用）。
        /// 播到 cancelRatio 之後：先看翻滾（翻滾取消收招），再看下一個攻擊；
        /// 播到 PlayerController.MoveCancelRatio 之後，推搖桿就直接離開攻擊。
        /// 翻滾優先級（3）比攻擊（2）低，一般 RequestTransition 會被擋，所以只在取消時間點之後用 ForceTransition 放行。
        /// </summary>
        protected AttackCancel CheckAttackCancel(float elapsed, float duration, float cancelRatio,
                                                 bool attackBuffered, bool rollBuffered)
        {
            if (!Player.EnableAttackCancel || duration <= 0f) return AttackCancel.None;

            float progress = elapsed / duration;
            if (progress < cancelRatio) return AttackCancel.None;

            if (rollBuffered)
            {
                Player.ComboBuffer.Reset();
                Machine.ForceTransition(PlayerStateType.Roll);
                return AttackCancel.Exited;
            }
            if (attackBuffered) return AttackCancel.NextAttack;

            if (progress >= Player.MoveCancelRatio && Input.MoveInput.sqrMagnitude > 0.01f)
            {
                Player.ComboBuffer.Reset();
                RequestIdleOrWalk();
                return AttackCancel.Exited;
            }
            return AttackCancel.None;
        }

        /// <summary>直接以狀態名稱切換 Animator（不經過 Transition 條件，適合依武器等資料切換待機姿勢）。</summary>
        protected void CrossFadeAnimation(string stateName, float duration = 0.15f)
        {
            Anim.CrossFade(stateName, duration);
            Player.Feedback?.NotifyState(stateName);
        }

        /// <summary>依 Combat.CurrentWeaponIndex（1~4）對應到 Animator 裡武器後綴，跟各 state 命名一致。</summary>
        protected static string WeaponSuffix(int weaponIndex) => weaponIndex switch
        {
            1 => "Pencil",
            2 => "Brush",
            3 => "PaintKnife",
            4 => "Palette",
            _ => "Pencil",
        };

        /// <summary>
        /// 讀取 Animator 目前正在播放的動畫實際長度，取代寫死的猜測時間——
        /// 同一個 Trigger 在不同武器下會接到長度不同的動畫（例如 Combo3_Brush 6.43s vs Combo1_Pencil 3.97s），
        /// 用這個才能讓每把武器都精準地播完自己的動畫再交還操作權，而不是全部套同一個保險時間。
        ///
        /// 用法：Enter() 把 cachedLength 歸零成 -1，之後每幀 Update() 呼叫本方法取得「這幀該用的持續時間」。
        /// 必須傳入「這次應該切到的 Animator state 名稱」比對——
        /// 有些武器目前還沒有對應動畫（例如調色刀/調色盤的攻擊、除了鉛筆以外的切換武器動畫），
        /// 這種情況下 Trigger 送出去但 Animator 沒有任何轉場可用，會停在原本的狀態（例如還在 Idle/Locomotion）。
        /// 如果不比對名稱、只看「有沒有在轉場」，就會誤把 Idle 或跑步 Blend Tree 的長度當成這次攻擊的長度，
        /// 導致沒動畫的武器攻擊起來反而要等更久。名稱對不上就一路用 fallback，絕不鎖定錯誤的長度。
        /// </summary>
        protected float ResolveDuration(ref float cachedLength, string expectedStateName, float fallback)
        {
            // PlayerProfile 有放這個 state 的 Clip：直接用 Clip 長度（換不同長度的動畫會自動對齊）。
            // 沒放就走下面原本的邏輯，Profile 可自訂保險時間。
            var feedback = Player.Feedback;
            if (feedback != null)
            {
                if (feedback.TryGetDuration(expectedStateName, out float clipDuration)) return clipDuration;
                fallback = feedback.GetFallback(expectedStateName, fallback);
            }

            if (cachedLength < 0f)
            {
                if (Anim.IsInTransition(0)) return fallback;
                var info = Anim.GetCurrentAnimatorStateInfo(0);
                if (info.IsName(expectedStateName) && info.length > 0.01f)
                    cachedLength = info.length;
                else
                    return fallback;
            }
            return cachedLength;
        }

        /// <summary>
        /// ESC 暫停偵測：PlayerInput.PausePressed 或 Keyboard/Gamepad 直讀裝置備援。
        /// 手把直讀是必要的：手把第一次被摸到那一下，PlayerInput 的 currentControlScheme
        /// 還沒切過去 "Gamepad"（配對跟切換方案有時間差），Action 的 SendMessage
        /// 會用舊方案判斷而被吃掉，PausePressed 抓不到那一下，要直接讀裝置原始狀態備援。
        /// </summary>
        protected bool ShouldPause()
            => Input.PausePressed
               || Input.PauseFallbackKeyPressed
               || Input.PauseFallbackStartPressed;

        /// <summary>
        /// 攻擊/技能/切換武器結束時用這個決定回哪個狀態，取代直接 RequestTransition(Idle)。
        /// 玩家還按著移動鍵的話直接接回 Walk，不要先繞路回 Idle——IdleState.Enter() 會
        /// CrossFade 到 Idle 姿勢（0.15s），這段 Crossfade 進行中 Any State 轉場無法打斷
        /// （InterruptionSource=None），但 WalkState 已經開始用 Move() 全速位移，
        /// 表現就是「攻擊完回到跑步會平移一下才切正確動畫」。
        /// </summary>
        protected void RequestIdleOrWalk()
        {
            RequestTransition(Input.MoveInput.sqrMagnitude > 0.01f
                ? PlayerStateType.Walk
                : PlayerStateType.Idle);
        }

        /// <summary>空中按的攻擊：記下時間和輕/重，LandState 落地那一刻在 AirAttackBufferSeconds 內就直接出招。</summary>
        protected void BufferAirAttack()
        {
            if (Input.HeavyAttackPressed) { Player.AirAttackPressedAt = Time.time; Player.AirAttackHeavy = true; }
            else if (Input.LightAttackPressed) { Player.AirAttackPressedAt = Time.time; Player.AirAttackHeavy = false; }
        }

        /// <summary>Jump/Fall 用：垂直速度幾乎為 0 已經持續多久（見 SupportedInAir）。各狀態 Enter 歸零。</summary>
        protected float _supportedTime;

        /// <summary>
        /// 在空中卻被東西撐住（垂直速度 ≈ 0 持續 0.1s）就當作落地。IsLanded 只從角色正中心往下打一條短射線，
        /// 角色只有邊角踩在台座/台階邊緣，或貼著牆被摩擦力撐住時打不到，會永遠卡在 Jump/Fall；
        /// 空中不能出招之後，這就是完全動不了。正常跳躍只有最高點那一瞬間速度接近 0（不到 0.01s），不會誤判。
        /// </summary>
        protected bool SupportedInAir(float dt)
        {
            _supportedTime = Mathf.Abs(Player.VerticalVelocity) < 0.05f ? _supportedTime + dt : 0f;
            return _supportedTime >= 0.1f;
        }

        /// <summary>
        /// Jump / Fall 碰地時用：目前武器在 Animator 裡有 Land_&lt;武器&gt; 就進 Land（落地緩衝），
        /// 還沒做落地動畫的武器照舊直接回 Idle。
        /// </summary>
        protected void RequestLanding()
        {
            int weaponIndex = Player.Combat != null ? Player.Combat.CurrentWeaponIndex : 1;
            bool hasLand = Anim.HasState(0, Animator.StringToHash("Land_" + WeaponSuffix(weaponIndex)));
            RequestTransition(hasLand ? PlayerStateType.Land : PlayerStateType.Idle);
        }

        /// <summary>
        /// 地面攻擊入口（Idle / Walk / Sprint 用）：目前武器有勾選出招表就走 MoveAttack，
        /// 否則維持舊的輕／重攻擊狀態。空中攻擊（Jump / Fall）不走這裡，仍用舊狀態。
        /// </summary>
        protected void RequestGroundAttack(bool heavy)
        {
            if (Player.CurrentComboSet != null)
            {
                Player.PendingAttackHeavy = heavy;
                RequestTransition(PlayerStateType.MoveAttack);
                return;
            }
            RequestTransition(heavy ? PlayerStateType.HeavyAttack : PlayerStateType.LightAttack);
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  IdleState
    // ════════════════════════════════════════════════════════════════
    public class IdleState : PlayerState
    {
        public override PlayerStateType StateType => PlayerStateType.Idle;

        public IdleState(PlayerController p, PlayerStateMachine m) : base(p, m) { }

        // 依 Combat.CurrentWeaponIndex（1~4）對應到 Animator 裡的待機狀態名稱
        private static readonly string[] IdleStateNames =
        {
            null,              // 0：未使用
            "Idle_Pencil",     // 武器1 鉛筆
            "Idle_Brush",      // 武器2 水彩筆
            "Idle_PaintKnife", // 武器3 畫刀
            "Idle_Palette",    // 武器4 調色盤
        };

        public override void Enter()
        {
            SetAnimBool("IsMoving", false);
            SetAnimBool("IsSprinting", false);
            ClearPendingTriggers(); // 見 ClearPendingTriggers：避免殘留 Trigger 在待機中途把動畫拉走

            int weaponIndex = Player.Combat != null ? Player.Combat.CurrentWeaponIndex : 1;
            if (weaponIndex >= 1 && weaponIndex < IdleStateNames.Length)
                // Land 最後一格就是待機第 1 格，淡出短一點（0.1s）；其他維持 0.15s
                CrossFadeAnimation(IdleStateNames[weaponIndex],
                    Machine.PreviousStateType == PlayerStateType.Land ? 0.1f : 0.15f);

            // 從空中落地才需要跳躍冷卻，避免落地瞬間又立刻連跳
            if (Machine.PreviousStateType == PlayerStateType.Jump
                || Machine.PreviousStateType == PlayerStateType.Fall)
            {
                Player.StartJumpCooldown();
            }
        }

        public override void Update(float dt)
        {
            if (ShouldPause()) { RequestTransition(PlayerStateType.Paused); return; }
            if (Player.IsDead) { RequestTransition(PlayerStateType.Dead); return; }
            // 特殊招式（優先1）
            if (Input.SpecialPressed && Player.CanUseSpecial)
            { RequestTransition(PlayerStateType.SpecialSkill); return; }
            // 切換武器
            if (Input.WeaponSwitchPressed)
            {
                Player.RequestWeaponSwitch(Input.WeaponSwitchIndex);
                return;
            }
            // 跳躍
            if (Input.JumpPressed && Player.CanJump) { RequestTransition(PlayerStateType.Jump); return; }
            // 翻滾
            if (Input.RollPressed) { RequestTransition(PlayerStateType.Roll); return; }
            // 攻擊
            if (Input.LightAttackPressed) { RequestGroundAttack(false); return; }
            if (Input.HeavyAttackPressed) { RequestGroundAttack(true); return; }
            // 移動
            if (Input.MoveInput.sqrMagnitude > 0.01f)
            { RequestTransition(PlayerStateType.Walk); return; }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  WalkState
    // ════════════════════════════════════════════════════════════════
    public class WalkState : PlayerState
    {
        public override PlayerStateType StateType => PlayerStateType.Walk;

        private float _holdTime;
        private const float SprintThreshold = 1.2f;

        public WalkState(PlayerController p, PlayerStateMachine m) : base(p, m) { }

        public override void Enter()
        {
            _holdTime = 0f;
            SetAnimBool("IsMoving", true);
            SetAnimBool("IsSprinting", false);

            // 只靠 IsMoving 讓 Any State 轉場切到 Locomotion 不夠穩：Any State 轉場
            // （InterruptionSource=None）在任何轉場進行中都會被擋下，例如技能/攻擊結束後
            // Idle 的 CrossFade 或動畫收尾混合。此時 Walk 已經用 Move() 全速位移，
            // 腿卻還沒動，表現就是「先滑行一小段才開始走路」。這裡跟 IdleState 一樣主動
            // CrossFade，直接打斷進行中的轉場；已經在 Locomotion 就不重播，避免動畫被重置。
            int weaponIndex = Player.Combat != null ? Player.Combat.CurrentWeaponIndex : 1;
            string locomotion = "Locomotion_" + WeaponSuffix(weaponIndex);
            var info = Anim.GetCurrentAnimatorStateInfo(0);
            if (Anim.IsInTransition(0) || !info.IsName(locomotion))
                CrossFadeAnimation(locomotion, 0.1f);
        }

        public override void Update(float dt)
        {
            if (ShouldPause()) { RequestTransition(PlayerStateType.Paused); return; }
            if (Player.IsDead) { RequestTransition(PlayerStateType.Dead); return; }
            if (Input.SpecialPressed && Player.CanUseSpecial)
            { RequestTransition(PlayerStateType.SpecialSkill); return; }
            if (Input.WeaponSwitchPressed) { Player.RequestWeaponSwitch(Input.WeaponSwitchIndex); return; }
            if (Input.JumpPressed && Player.CanJump) { RequestTransition(PlayerStateType.Jump); return; }
            if (Input.RollPressed) { RequestTransition(PlayerStateType.Roll); return; }
            if (Input.LightAttackPressed) { RequestGroundAttack(false); return; }
            if (Input.HeavyAttackPressed) { RequestGroundAttack(true); return; }

            if (Input.MoveInput.sqrMagnitude < 0.01f)
            {
                RequestTransition(PlayerStateType.Idle);
                return;
            }

            // 長按 1.2 秒 → 跑步
            _holdTime += dt;
            if (_holdTime >= SprintThreshold)
            {
                RequestTransition(PlayerStateType.Sprint);
            }
        }

        public override void FixedUpdate(float fdt)
            => Player.Move(Input.MoveInput, Player.WalkSpeed);
    }

    // ════════════════════════════════════════════════════════════════
    //  SprintState
    // ════════════════════════════════════════════════════════════════
    public class SprintState : PlayerState
    {
        public override PlayerStateType StateType => PlayerStateType.Sprint;

        public SprintState(PlayerController p, PlayerStateMachine m) : base(p, m) { }

        public override void Enter()
        {
            SetAnimBool("IsMoving", true);
            SetAnimBool("IsSprinting", true);
        }

        public override void Update(float dt)
        {
            if (ShouldPause()) { RequestTransition(PlayerStateType.Paused); return; }
            if (Player.IsDead) { RequestTransition(PlayerStateType.Dead); return; }
            if (Input.SpecialPressed && Player.CanUseSpecial)
            { RequestTransition(PlayerStateType.SpecialSkill); return; }
            if (Input.WeaponSwitchPressed) { Player.RequestWeaponSwitch(Input.WeaponSwitchIndex); return; }
            if (Input.JumpPressed && Player.CanJump) { RequestTransition(PlayerStateType.Jump); return; }
            if (Input.RollPressed) { RequestTransition(PlayerStateType.Roll); return; }
            if (Input.LightAttackPressed) { RequestGroundAttack(false); return; }
            if (Input.HeavyAttackPressed) { RequestGroundAttack(true); return; }

            if (Input.MoveInput.sqrMagnitude < 0.01f)
                RequestTransition(PlayerStateType.Walk);
        }

        public override void FixedUpdate(float fdt)
            => Player.Move(Input.MoveInput, Player.SprintSpeed);
    }

    // ════════════════════════════════════════════════════════════════
    //  JumpState
    // ════════════════════════════════════════════════════════════════
    public class JumpState : PlayerState
    {
        public override PlayerStateType StateType => PlayerStateType.Jump;

        private float _airTime; // 起跳後已經過的時間
        private float _windup;  // 按下跳躍後、物理起跳前的蓄力時間
        private bool _launched;
        private const float MinAirTime = 0.15f; // 至少滯空這麼久才判斷落地

        public JumpState(PlayerController p, PlayerStateMachine m) : base(p, m) { }

        public override void Enter()
        {
            _airTime = 0f;
            _supportedTime = 0f;
            _windup = 0f;
            _launched = false;
            // 空中水平速度跟起跳前的地面速度一樣（跑步 7、其他 4），起跳和落地前後不會頓一下；整段跳躍固定用這個速度
            Player.AirMoveSpeed = Machine.PreviousStateType == PlayerStateType.Sprint ? Player.SprintSpeed : Player.WalkSpeed;
            // 見 RollState.Enter() 註解：IsMoving 還是 true 會讓 Any State → Locomotion 切掉跳躍動畫。
            SetAnimBool("IsMoving", false);
            SetAnimBool("IsSprinting", false);
            // 直接 CrossFade 到 Jump_<武器>，不走 Trigger + Any State：剛開始走路（Locomotion 淡入中）就跳時，
            // Any State 轉場會被擋下，空中一直播走路動畫。見 PlayAttackAnimation 註解。
            PlayAttackAnimation("Jump");
            // 物理起跳延到動畫蓄力（深蹲）結束的影格，見 PlayerController._jumpLaunchDelay。
            if (Player.JumpLaunchDelay <= 0f) Launch();
        }

        private void Launch()
        {
            _launched = true;
            Player.ApplyJumpForce();
        }

        public override void Update(float dt)
        {
            if (_launched) _airTime += dt;
            else
            {
                _windup += dt;
                if (_windup >= Player.JumpLaunchDelay) Launch();
            }

            if (ShouldPause()) { RequestTransition(PlayerStateType.Paused); return; }
            if (Player.IsDead) { RequestTransition(PlayerStateType.Dead); return; }
            // 還沒有空中攻擊：攻擊/大招不在空中出，攻擊記下來給落地用（見 BufferAirAttack），大招靠輸入本身的 0.25s 緩衝
            BufferAirAttack();

            // 還在蓄力（沒離地）或 MinAirTime 內不判斷落地，避免起跳第一幀就被拉回 Idle
            if (!_launched || _airTime < MinAirTime) return;

            if (Player.IsFalling) { RequestTransition(PlayerStateType.Fall); return; }
            // 還在上升不算落地（剛起跳腳底仍貼著地面）
            if (Player.IsLanded && Player.VerticalVelocity <= 0.5f) { RequestLanding(); return; } // 矮跳直接落地
            if (SupportedInAir(dt)) { RequestLanding(); return; }
        }

        public override void FixedUpdate(float fdt)
        {
            if (_launched) Player.MoveAerial(Input.MoveInput);
            // 蓄力（還踩在地上）也照原本速度繼續走，跑步中起跳不會先停住；沒推搖桿就原地蹲
            else Player.Move(Input.MoveInput, Player.AirMoveSpeed);
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  FallState
    // ════════════════════════════════════════════════════════════════
    public class FallState : PlayerState
    {
        public override PlayerStateType StateType => PlayerStateType.Fall;

        public FallState(PlayerController p, PlayerStateMachine m) : base(p, m) { }

        public override void Enter()
        {
            _supportedTime = 0f;
            PlayAttackAnimation("Fall"); // 同 JumpState：直接 CrossFade，不怕轉場中被擋
        }

        public override void Update(float dt)
        {
            if (ShouldPause()) { RequestTransition(PlayerStateType.Paused); return; }
            if (Player.IsDead) { RequestTransition(PlayerStateType.Dead); return; }
            BufferAirAttack(); // 見 JumpState：空中不出招，只記下來給落地用
            // 落地
            if (Player.IsLanded) { RequestLanding(); return; }
            if (SupportedInAir(dt)) { RequestLanding(); return; }
        }

        public override void FixedUpdate(float fdt)
            => Player.MoveAerial(Input.MoveInput);
    }

    // ════════════════════════════════════════════════════════════════
    //  LandState  （落地緩衝，播完 Land_<武器> 才回待機）
    // ════════════════════════════════════════════════════════════════
    public class LandState : PlayerState
    {
        public override PlayerStateType StateType => PlayerStateType.Land;

        private float _elapsed;
        private float _cachedLength;
        private string _stateName;

        /// <summary>進 Land 的淡入。落到比較高的地方時 Fall 還沒伸腿就碰地，淡入蓋掉腳跳一下。</summary>
        private const float BlendIn = 0.05f;
        /// <summary>這之前不能移動、再跳、換武器：緩衝蹲到最低（Land 第 5 格）之後才放手，保留重量感。
        /// Animator Land_* 1.3 倍速：第 5 格 = 4/24/1.3 ≈ 0.13s。改 Land 速度要跟著換算。</summary>
        public const float LockTime = 0.13f;
        /// <summary>找不到 Clip 長度時的保險時間（= 鉛筆 Land 10 格）。</summary>
        private const float FallbackDuration = 0.375f;

        public LandState(PlayerController p, PlayerStateMachine m) : base(p, m) { }

        public override void Enter()
        {
            _elapsed = 0f;
            _cachedLength = -1f;
            _speed = -1f;
            int weaponIndex = Player.Combat != null ? Player.Combat.CurrentWeaponIndex : 1;
            _stateName = "Land_" + WeaponSuffix(weaponIndex);
            // 見 RollState.Enter() 註解：IsMoving 還是 true 會讓 Any State → Locomotion 切掉落地動畫。
            SetAnimBool("IsMoving", false);
            SetAnimBool("IsSprinting", false);
            ClearPendingTriggers();
            Anim.CrossFadeInFixedTime(_stateName, BlendIn, 0);
            Player.Feedback?.NotifyState(_stateName);
            Player.StopHorizontal();
            Player.StartJumpCooldown(); // 原本在 IdleState 做（從 Jump/Fall 回來時），改到真正落地這一刻
        }

        public override void Update(float dt)
        {
            _elapsed += dt;

            if (ShouldPause()) { RequestTransition(PlayerStateType.Paused); return; }
            if (Player.IsDead) { RequestTransition(PlayerStateType.Dead); return; }
            // 落地前 AirAttackBufferSeconds 內在空中按的攻擊：落地直接出招
            if (Player.AirAttackPressedAt >= 0f
                && Time.time - Player.AirAttackPressedAt <= PlayerController.AirAttackBufferSeconds)
            {
                Player.AirAttackPressedAt = -1f;
                RequestGroundAttack(Player.AirAttackHeavy);
                return;
            }
            // 攻擊、大招、翻滾：隨時可以打斷
            if (Input.SpecialPressed && Player.CanUseSpecial)
            { RequestTransition(PlayerStateType.SpecialSkill); return; }
            if (Input.RollPressed) { RequestTransition(PlayerStateType.Roll); return; }
            if (Input.LightAttackPressed) { RequestGroundAttack(false); return; }
            if (Input.HeavyAttackPressed) { RequestGroundAttack(true); return; }

            if (_elapsed >= LockTime)
            {
                if (Input.WeaponSwitchPressed)
                {
                    Player.RequestWeaponSwitch(Input.WeaponSwitchIndex);
                    return;
                }
                if (Input.JumpPressed && Player.CanJump) { RequestTransition(PlayerStateType.Jump); return; }
                if (Input.MoveInput.sqrMagnitude > 0.01f) { RequestTransition(PlayerStateType.Walk); return; }
            }

            // Clip 長度不含 Animator state 的播放速度（Land_* 1.3 倍），要除掉才是實際播放時間
            if (_elapsed >= ResolveDuration(ref _cachedLength, _stateName, FallbackDuration) / StateSpeed())
                RequestTransition(PlayerStateType.Idle);
        }

        private float _speed = -1f;
        private float StateSpeed()
        {
            if (_speed > 0f) return _speed;
            var cur = Anim.GetCurrentAnimatorStateInfo(0);
            var next = Anim.GetNextAnimatorStateInfo(0);
            if (cur.IsName(_stateName) && cur.speed > 0.01f) _speed = cur.speed;
            else if (next.IsName(_stateName) && next.speed > 0.01f) _speed = next.speed;
            return _speed > 0f ? _speed : 1f;
        }

        public override void FixedUpdate(float fdt) => Player.StopHorizontal();
    }

    // ════════════════════════════════════════════════════════════════
    //  RollState  （有無敵幀，只有 SpecialSkill 可打斷）
    // ════════════════════════════════════════════════════════════════
    public class RollState : PlayerState
    {
        public override PlayerStateType StateType => PlayerStateType.Roll;

        private float _rollTimer;
        private Vector3 _rollDir;

        public RollState(PlayerController p, PlayerStateMachine m) : base(p, m) { }

        public override void Enter()
        {
            _rollTimer = 0f;
            _rollDir = Player.GetRollDirection(Input.MoveInput);
            // 見 LightAttackState.Enter() 註解：從 Walk/Sprint 進來時 IsMoving 還是 true，
            // Any State → Locomotion 轉場會在 Roll 轉場結束後立刻成立，把翻滾動畫切掉。
            SetAnimBool("IsMoving", false);
            SetAnimBool("IsSprinting", false);
            Player.SetInvincible(true);
            PlayAnimation("Roll");
        }

        public override void Update(float dt)
        {
            if (ShouldPause()) { RequestTransition(PlayerStateType.Paused); return; }
            // 只有特殊招式可打斷（優先1 < 3）
            if (Input.SpecialPressed && Player.CanUseSpecial)
            { RequestTransition(PlayerStateType.SpecialSkill); return; }

            _rollTimer += dt;
            if (_rollTimer >= Player.RollDuration)
                RequestTransition(PlayerStateType.Idle);
        }

        public override void FixedUpdate(float fdt)
            => Player.MoveRoll(_rollDir);

        public override void Exit()
            => Player.SetInvincible(false);
    }

    // ════════════════════════════════════════════════════════════════
    //  LightAttackState
    // ════════════════════════════════════════════════════════════════
    public class LightAttackState : PlayerState
    {
        public override PlayerStateType StateType => PlayerStateType.LightAttack;

        private bool _animDone;
        private float _elapsed;
        private float _clipLength;
        private bool _nextInputBuffered; // 動畫中提前輸入的緩衝
        private bool _rollBuffered;      // 動畫中按了翻滾，到取消時間點才執行

        // SoftAttack_pencil=1.70s、SoftAttack_Brush=1.93s；實際長度改由 ResolveDuration 動態讀取，這只是兩者都讀不到時的保險值
        private const float FallbackDuration = 2.0f;

        public LightAttackState(PlayerController p, PlayerStateMachine m) : base(p, m) { }

        public override void Enter()
        {
            _animDone = false;
            _elapsed = 0f;
            _clipLength = -1f;
            _nextInputBuffered = false;
            _rollBuffered = false;
            // 移動中攻擊會卡住的根因：Animator 有「Any State -> 移動 BlendTree」轉場，條件只看
            // IsMoving==true，沒有 Exit Time、每幀重判。若不在這裡關掉 IsMoving，攻擊動畫播下一幀
            // 就被拉回 Locomotion，ResolveDuration() 永遠比對不到攻擊動畫名稱，只能用保底時間鎖住
            // 操作，表現就是移動時攻擊卡住不動、要等保底時間到才恢復。
            SetAnimBool("IsMoving", false);
            SetAnimBool("IsSprinting", false);
            PlayAttackAnimation("LightAttack");
            Player.OnAttackAnimationEnd += HandleAnimEnd;
            Player.Combat?.StartLightAttack();
            Player.ComboBuffer.AddInput(ComboBuffer.AttackInput.Light);
        }

        public override void Update(float dt)
        {
            Player.ComboBuffer.Tick(dt);

            if (ShouldPause()) { RequestTransition(PlayerStateType.Paused); return; }
            if (Player.IsDead) { RequestTransition(PlayerStateType.Dead); return; }
            if (Input.SpecialPressed && Player.CanUseSpecial)
            { RequestTransition(PlayerStateType.SpecialSkill); return; }

            // 動畫進行中：提前記錄下一個輸入
            if (!_animDone)
            {
                _elapsed += dt;
                int weaponIndex = Player.Combat != null ? Player.Combat.CurrentWeaponIndex : 1;
                float duration = ResolveDuration(ref _clipLength, "LightAttack_" + WeaponSuffix(weaponIndex), FallbackDuration);
                if (Input.HeavyAttackPressed)
                {
                    Player.ComboBuffer.AddInput(ComboBuffer.AttackInput.Heavy);
                    _nextInputBuffered = true;
                }
                else if (Input.LightAttackPressed)
                {
                    Player.ComboBuffer.AddInput(ComboBuffer.AttackInput.Light);
                    _nextInputBuffered = true;
                }
                if (Input.RollPressed) _rollBuffered = true;

                switch (CheckAttackCancel(_elapsed, duration, Player.LightCancelRatio, _nextInputBuffered, _rollBuffered))
                {
                    case AttackCancel.Exited: return;
                    case AttackCancel.NextAttack: _animDone = true; break; // 提前進入下面的連段判斷
                }
                if (_elapsed >= duration) _animDone = true;
                if (!_animDone) return;
            }

            // 動畫結束（或到了取消時間點且有下一個輸入）：判斷是否觸發連段
            if (Player.ComboBuffer.TryGetCombo(out _))
            {
                RequestTransition(PlayerStateType.ComboAttack);
                return;
            }
            if (_nextInputBuffered)
            {
                // 有輸入但不符合連段 → 執行對應攻擊
                var lastInput = Player.ComboBuffer.LastInput;
                Player.ComboBuffer.Reset();
                RequestTransition(lastInput == ComboBuffer.AttackInput.Heavy
                    ? PlayerStateType.HeavyAttack
                    : PlayerStateType.LightAttack);
                return;
            }
            // 這次攻擊沒有接成連段、也沒有後續輸入：把緩衝清乾淨。
            // 不清的話，這一下攻擊殘留的輸入紀錄會在視窗時間內（現在拉長到 3s）
            // 跟下一次完全獨立、玩家沒打算連段的攻擊被誤判成連段序列。
            Player.ComboBuffer.Reset();
            RequestIdleOrWalk();
        }

        public override void Exit()
        {
            Player.OnAttackAnimationEnd -= HandleAnimEnd;
            Player.Combat?.EndAttack();
        }

        private void HandleAnimEnd() => _animDone = true;
    }

    // ════════════════════════════════════════════════════════════════
    //  HeavyAttackState
    // ════════════════════════════════════════════════════════════════
    public class HeavyAttackState : PlayerState
    {
        public override PlayerStateType StateType => PlayerStateType.HeavyAttack;

        private bool _animDone;
        private float _elapsed;
        private float _clipLength;
        private bool _nextInputBuffered;
        private bool _rollBuffered;
        // HardAttack_pencil=2.80s、HardAttack_Brush=2.10s；實際長度改由 ResolveDuration 動態讀取，這只是保險值
        private const float FallbackDuration = 2.9f;

        public HeavyAttackState(PlayerController p, PlayerStateMachine m) : base(p, m) { }

        public override void Enter()
        {
            _animDone = false;
            _elapsed = 0f;
            _clipLength = -1f;
            _nextInputBuffered = false;
            _rollBuffered = false;
            // 見 LightAttackState.Enter() 註解：移動中攻擊卡住的根因同一套，這裡同樣要關掉。
            SetAnimBool("IsMoving", false);
            SetAnimBool("IsSprinting", false);
            PlayAttackAnimation("HeavyAttack");
            Player.OnAttackAnimationEnd += HandleAnimEnd;
            Player.Combat?.StartHeavyAttack();
            Player.ComboBuffer.AddInput(ComboBuffer.AttackInput.Heavy);
        }

        public override void Update(float dt)
        {
            Player.ComboBuffer.Tick(dt);

            if (ShouldPause()) { RequestTransition(PlayerStateType.Paused); return; }
            if (Player.IsDead) { RequestTransition(PlayerStateType.Dead); return; }
            if (Input.SpecialPressed && Player.CanUseSpecial)
            { RequestTransition(PlayerStateType.SpecialSkill); return; }

            if (!_animDone)
            {
                _elapsed += dt;
                int weaponIndex = Player.Combat != null ? Player.Combat.CurrentWeaponIndex : 1;
                float duration = ResolveDuration(ref _clipLength, "HeavyAttack_" + WeaponSuffix(weaponIndex), FallbackDuration);
                if (Input.HeavyAttackPressed)
                {
                    Player.ComboBuffer.AddInput(ComboBuffer.AttackInput.Heavy);
                    _nextInputBuffered = true;
                }
                else if (Input.LightAttackPressed)
                {
                    Player.ComboBuffer.AddInput(ComboBuffer.AttackInput.Light);
                    _nextInputBuffered = true;
                }
                if (Input.RollPressed) _rollBuffered = true;

                switch (CheckAttackCancel(_elapsed, duration, Player.HeavyCancelRatio, _nextInputBuffered, _rollBuffered))
                {
                    case AttackCancel.Exited: return;
                    case AttackCancel.NextAttack: _animDone = true; break;
                }
                if (_elapsed >= duration) _animDone = true;
                if (!_animDone) return;
            }

            if (Player.ComboBuffer.TryGetCombo(out _))
            {
                RequestTransition(PlayerStateType.ComboAttack);
                return;
            }
            if (_nextInputBuffered)
            {
                var lastInput = Player.ComboBuffer.LastInput;
                Player.ComboBuffer.Reset();
                RequestTransition(lastInput == ComboBuffer.AttackInput.Heavy
                    ? PlayerStateType.HeavyAttack
                    : PlayerStateType.LightAttack);
                return;
            }
            // 沒接成連段、也沒有後續輸入：清掉緩衝，避免殘留輸入跟下一次無關的攻擊誤判成連段。
            Player.ComboBuffer.Reset();
            RequestIdleOrWalk();
        }

        public override void Exit()
        {
            Player.OnAttackAnimationEnd -= HandleAnimEnd;
            Player.Combat?.EndAttack();
        }

        private void HandleAnimEnd() => _animDone = true;
    }

    // ════════════════════════════════════════════════════════════════
    //  ComboAttackState  （4種 per 武器）
    // ════════════════════════════════════════════════════════════════
    public class ComboAttackState : PlayerState
    {
        public override PlayerStateType StateType => PlayerStateType.ComboAttack;

        private bool _animDone;
        private float _elapsed;
        private float _clipLength;
        private int _comboIndex;
        // 連段收招後提前按下的下一個攻擊（開始新的一輪），以及翻滾取消
        private bool _nextAttackBuffered;
        private ComboBuffer.AttackInput _nextAttack;
        private bool _rollBuffered;
        // Combo1~4 × 鉛筆/畫筆最長是 Combo3_Brush = 6.43s；實際長度改由 ResolveDuration 依當下
        // 播的是哪個 Combo{n}_武器 動態讀取，這只是完全讀不到時的保險值
        private const float FallbackDuration = 6.5f;

        public ComboAttackState(PlayerController p, PlayerStateMachine m) : base(p, m) { }

        public override void Enter()
        {
            _animDone = false;
            _elapsed = 0f;
            _clipLength = -1f;
            _nextAttackBuffered = false;
            _rollBuffered = false;
            _comboIndex = Player.ComboBuffer.CurrentComboIndex;
            // 見 LightAttackState.Enter() 註解：移動中攻擊卡住的根因同一套，這裡同樣要關掉。
            SetAnimBool("IsMoving", false);
            SetAnimBool("IsSprinting", false);
            PlayAttackAnimation($"Combo{_comboIndex}");
            Player.OnAttackAnimationEnd += HandleAnimEnd;
            Player.Combat?.StartComboAttack(_comboIndex);
        }

        public override void Update(float dt)
        {
            if (ShouldPause()) { RequestTransition(PlayerStateType.Paused); return; }
            if (Player.IsDead) { RequestTransition(PlayerStateType.Dead); return; }
            if (Input.SpecialPressed && Player.CanUseSpecial)
            { RequestTransition(PlayerStateType.SpecialSkill); return; }

            if (!_animDone)
            {
                _elapsed += dt;
                int weaponIndex = Player.Combat != null ? Player.Combat.CurrentWeaponIndex : 1;
                float duration = ResolveDuration(ref _clipLength, $"Combo{_comboIndex}_" + WeaponSuffix(weaponIndex), FallbackDuration);

                // 連段播放中提前按的攻擊：記住最後一個，取消時間點到了就從它開始新的一輪
                if (Input.HeavyAttackPressed) { _nextAttack = ComboBuffer.AttackInput.Heavy; _nextAttackBuffered = true; }
                else if (Input.LightAttackPressed) { _nextAttack = ComboBuffer.AttackInput.Light; _nextAttackBuffered = true; }
                if (Input.RollPressed) _rollBuffered = true;

                switch (CheckAttackCancel(_elapsed, duration, Player.ComboCancelRatio, _nextAttackBuffered, _rollBuffered))
                {
                    case AttackCancel.Exited: return;
                    case AttackCancel.NextAttack: _animDone = true; break;
                }
                if (_elapsed >= duration) _animDone = true;
                if (!_animDone) return;
            }

            Player.ComboBuffer.Reset();
            if (_nextAttackBuffered)
            {
                // 連段結束後接新的一輪：交給輕/重攻擊狀態，它們的 Enter() 會把這一下記進連段緩衝
                RequestTransition(_nextAttack == ComboBuffer.AttackInput.Heavy
                    ? PlayerStateType.HeavyAttack
                    : PlayerStateType.LightAttack);
                return;
            }
            RequestIdleOrWalk();
        }

        public override void Exit()
        {
            Player.OnAttackAnimationEnd -= HandleAnimEnd;
            Player.ComboBuffer.Reset();
            Player.Combat?.EndAttack();
        }

        private void HandleAnimEnd() => _animDone = true;
    }

    // ════════════════════════════════════════════════════════════════
    //  MoveAttackState（出招表：無雙式連段研究）
    //
    //  依目前武器 WeaponActions 的「出招表」出招：
    //    ⬜ 連按：N1 → N2 → N3 → N4（N4 之後再按 ⬜ 從 N1 重新開始）
    //    🔺：直接按 = C1；第 k 下一般攻擊後按 = C(k+1)；強攻擊之後再按 🔺 = C1
    //  惡魔獵人分支（有放動畫才會啟用）：
    //    停頓連打：在第 pauseAfterNormal 下一般攻擊（預設 N2）的「停頓判定點（預設播完）→ 播完 + 停頓寬限」之間按 ⬜。
    //              判定點之前按 ⬜ = 一般連段的下一下；寬限也過了才按 = 從 N1 重新開始。
    //    蓄力：🔺 按住超過 chargeHoldSeconds 出蓄力；更早放開出原本該出的 C。
    //          按住的時間從按下那一刻算（預輸入時就開始計），所以在連段中提早按住不會多等。
    //    停頓連打 / 蓄力之後再按 ⬜ = N1、🔺 = C1。
    //  每一招播的就是出招表裡放的那段動畫（AttackClipPlayer 疊在 Animator 上播），
    //  進度直接讀「這段動畫實際播到哪」，所以動畫換長換短都不會被提早切掉或卡住。
    //  播到這一招的取消時間點之後：已按下的下一招立刻接上 / 可翻滾取消；
    //  播到 MoveCancelRatio 之後推搖桿可直接移動。整段播完回 Idle / Walk。
    // ════════════════════════════════════════════════════════════════
    public class MoveAttackState : PlayerState
    {
        public override PlayerStateType StateType => PlayerStateType.MoveAttack;

        /// <summary>目前這一招屬於出招表的哪一排。</summary>
        public enum MoveKind { Normal, Strong, Pause, Hold }

        private ComboMoveSet _set;
        private ComboMoveEntry _move;
        private MoveKind _kind;
        private int _index;            // 一般攻擊：0 = N1；強攻擊：0 = C1；分支招固定 0
        private bool _bufferedLight;
        private bool _bufferedHeavy;
        private bool _bufferedPause;
        private bool _bufferedRoll;
        private float _elapsed;        // 這一招已播的動畫時間（保險計時）
        private float _graceTimer;     // 停頓寬限：這一招播完之後又等了多久

        // 命中區間：每一下各開一次攻擊判定
        private float _moveDamage;     // 整招傷害
        private HitImpactLevel _moveImpact;   // 整招打擊感檔位
        private int _activeWindow = -1;

        // 🔺 長按判斷
        private float _heavyPressTime;
        private bool _heavyReleased;   // 這次按下的 🔺 已經放開過
        private bool _awaitingHold;    // 正在等「放開 → C」或「按滿 → 蓄力」
        private int _pendingStrongIndex;

        // ── 唯讀狀態（給 F1 開發者面板顯示連段進度用，不影響邏輯） ──
        public ComboMoveEntry CurrentMove => _move;
        public MoveKind Kind => _kind;
        public bool IsCharge => _kind == MoveKind.Strong;
        public int MoveIndex => _index;
        /// <summary>目前這一招播到動畫的比例（0~1，停頓寬限中會超過 1）。</summary>
        public float Progress { get; private set; }
        public bool BufferedLight => _bufferedLight;
        public bool BufferedHeavy => _bufferedHeavy;
        public bool BufferedPause => _bufferedPause;
        public bool BufferedRoll => _bufferedRoll;
        public bool AwaitingHold => _awaitingHold;
        public int PendingStrongIndex => _pendingStrongIndex;
        /// <summary>目前開著的命中區間（-1 = 沒有；這一招沒設命中區間時整招都算 0）。</summary>
        public int ActiveHitWindow => _activeWindow;
        /// <summary>目前這一招之後可以接停頓連打（取消時間點之後按 ⬜ 就是停頓連打）。</summary>
        public bool PauseEligible =>
            _move != null && _set != null && _kind == MoveKind.Normal &&
            _index == _set.pauseAfterNormal - 1 && _set.pauseCombo != null && _set.pauseCombo.IsValid;
        public string SlotName => _kind switch
        {
            MoveKind.Normal => "N" + (_index + 1),
            MoveKind.Strong => "C" + (_index + 1),
            MoveKind.Pause => "D",
            _ => "H",
        };

        public MoveAttackState(PlayerController p, PlayerStateMachine m) : base(p, m) { }

        // ── 測試出招（F1 面板點格子用）：照順序自動出招，每招播到取消時間點就接下一招 ──
        public struct ScriptStep
        {
            public MoveKind kind;
            public int index;
            public ScriptStep(MoveKind kind, int index) { this.kind = kind; this.index = index; }
        }
        private readonly System.Collections.Generic.Queue<ScriptStep> _script = new System.Collections.Generic.Queue<ScriptStep>();
        /// <summary>測試出招還剩幾招沒出（不含正在播的這一招）。</summary>
        public int ScriptRemaining => _script.Count;

        /// <summary>排入測試出招。已經在攻擊中時由 PlayerController 呼叫 RunScriptNow() 立刻開始。</summary>
        public void SetScript(System.Collections.Generic.IEnumerable<ScriptStep> steps)
        {
            _script.Clear();
            foreach (var s in steps) _script.Enqueue(s);
        }

        /// <summary>已經在 MoveAttack 裡：直接打斷目前這一招，從測試出招的第一招開始。</summary>
        public void RunScriptNow()
        {
            _set = Player.CurrentComboSet;
            _awaitingHold = false;
            if (!StartScriptStep() && _move == null) RequestIdleOrWalk();
        }

        /// <summary>出測試出招的下一招（沒放動畫的招跳過）；一招都出不了回傳 false。</summary>
        private bool StartScriptStep()
        {
            while (_script.Count > 0)
            {
                var s = _script.Dequeue();
                bool ok = s.kind switch
                {
                    MoveKind.Normal => StartNormal(s.index),
                    MoveKind.Strong => StartStrong(s.index),
                    MoveKind.Pause => StartPause(),
                    _ => StartHold(),
                };
                if (ok) return true;
            }
            return false;
        }

        public override void Enter()
        {
            _move = null;
            _awaitingHold = false;
            _set = Player.CurrentComboSet;
            if (_set == null) { _script.Clear(); return; }   // 出招表剛好被關掉：Update 會直接回 Idle/Walk

            // 見 LightAttackState.Enter() 註解：IsMoving 不關掉，Any State → Locomotion 會把底下的 Animator 拉去跑步。
            SetAnimBool("IsMoving", false);
            SetAnimBool("IsSprinting", false);
            ClearPendingTriggers();
            // 底下的 Animator 先回待機姿勢：攻擊結束淡出時銜接待機，而不是露出進攻擊前的跑步姿勢
            int weaponIndex = Player.Combat != null ? Player.Combat.CurrentWeaponIndex : 1;
            string idle = "Idle_" + WeaponSuffix(weaponIndex);
            if (Anim.HasState(0, Animator.StringToHash(idle))) Anim.CrossFadeInFixedTime(idle, 0.1f, 0);

            Player.ComboBuffer.Reset();
            if (_script.Count > 0)
            {
                StartScriptStep();   // 測試出招
            }
            else if (Player.PendingAttackHeavy)
            {
                BeginHeavyTracking();
                QueueStrong(0);   // 有蓄力動畫時會先等一下看是不是長按
            }
            else
            {
                StartNormal(0);
            }
        }

        public override void Update(float dt)
        {
            if (ShouldPause()) { RequestTransition(PlayerStateType.Paused); return; }
            if (Player.IsDead) { RequestTransition(PlayerStateType.Dead); return; }
            if (_move == null && !_awaitingHold) { RequestIdleOrWalk(); return; }
            if (Input.SpecialPressed && Player.CanUseSpecial)
            { RequestTransition(PlayerStateType.SpecialSkill); return; }

            if (!Input.HeavyAttackHeld) _heavyReleased = true;

            // 正在判斷 🔺 是短按還是長按：上一招照常播（播完就停在最後一格），等判斷完才出下一招
            if (_awaitingHold)
            {
                ResolveHold();
                return;
            }

            // 進度以「動畫實際播到哪」為準；另外自己用遊戲時間計一份，取較大者當保險——
            // 播放器萬一沒在走（例如 Play 中途重新編譯），也保證會播完離開，不會卡死在攻擊裡。
            _elapsed += Time.deltaTime * Mathf.Max(0.1f, _move.speed);
            float length = _move.clip.length;
            float progress = length > 0f
                ? Mathf.Max(Player.ClipPlayer.CurrentClipTime, _elapsed) / length
                : 1f;
            Progress = progress;
            UpdateHitWindows(progress);

            // 測試出招：不吃玩家輸入，播到取消時間點（沒開攻擊取消時 = 播完）就自動接下一招
            if (_script.Count > 0)
            {
                var nextKind = _script.Peek().kind;
                float cutAt = nextKind == MoveKind.Strong || nextKind == MoveKind.Hold ? _move.StrongCancelRatio : _move.cancelRatio;
                bool cut = Player.EnableAttackCancel ? progress >= cutAt : progress >= 1f;
                if (cut && !StartScriptStep() && progress >= 1f) RequestIdleOrWalk();
                return;
            }

            bool pauseEligible = PauseEligible;

            // 預輸入：只有播到「接收開始」之後按的鍵才算，而且只認第一個（⬜ / 🔺 / 翻滾 都算一個指令）。
            // 接收開始之前按的直接忽略；收到第一個之後，這一招剩下的時間再按什麼都不改。
            // 可以接停頓連打的那一招：取消時間點之後才按的 ⬜ 算停頓連打。
            bool alreadyBuffered = _bufferedLight || _bufferedHeavy || _bufferedPause || _bufferedRoll;
            if (!alreadyBuffered && progress >= _move.inputStartRatio)
            {
                if (Input.RollPressed) _bufferedRoll = true;
                else if (Input.HeavyAttackPressed) { _bufferedHeavy = true; BeginHeavyTracking(); }
                else if (Input.LightAttackPressed)
                {
                    if (pauseEligible && progress >= _set.PauseStartFor(_move)) _bufferedPause = true;
                    else _bufferedLight = true;
                }
            }

            bool canCancel = Player.EnableAttackCancel ? progress >= _move.cancelRatio : progress >= 1f;
            // 🔺 可以有自己的取消時間點（例：N1 接 C2 的起手姿勢在 N1 中段，接 N2 則在最後一格）
            bool canCancelStrong = Player.EnableAttackCancel ? progress >= _move.StrongCancelRatio : progress >= 1f;
            if (_bufferedHeavy && canCancelStrong)
            {
                // 第 k 下一般攻擊後 → C(k+1)；強攻擊／分支招之後、或停頓寬限中（已經播完）→ C1
                int target = _kind == MoveKind.Normal && progress < 1f ? _index + 1 : 0;
                QueueStrong(target);
                return;
            }
            if (canCancel)
            {
                if (_bufferedRoll)
                {
                    Machine.ForceTransition(PlayerStateType.Roll);   // 翻滾優先級較低，只在取消點之後強制放行
                    return;
                }
                if (_bufferedPause)
                {
                    if (!StartPause()) StartNormal(0);
                    return;
                }
                if (_bufferedLight)
                {
                    // 一般攻擊接下一下；強攻擊／分支招之後或 N4 之後從 N1 重新開始
                    if (_kind != MoveKind.Normal || !StartNormal(_index + 1)) StartNormal(0);
                    return;
                }
                if (_bufferedHeavy) return;   // 🔺 等自己的取消時間點（上面處理）
                if (Player.EnableAttackCancel && progress >= Player.MoveCancelRatio && Input.MoveInput.sqrMagnitude > 0.01f)
                {
                    RequestIdleOrWalk();
                    return;
                }
            }

            if (progress >= 1f)
            {
                // 可以接停頓連打：播完後再留一小段寬限，讓「停半拍」再按的 ⬜ 還接得到。
                // 寬限中動畫不能停在最後一格（會被看成「動作播完卡住」）：播完就開始淡回待機，
                // 狀態留在攻擊裡繼續收 ⬜；真的出停頓連打時 AttackClipPlayer.Play 會從目前的淡出權重接回來。
                if (pauseEligible)
                {
                    if (_graceTimer <= 0f) Player.ClipPlayer.Stop(0.15f);
                    _graceTimer += dt;
                    if (_graceTimer <= _set.pauseGraceSeconds) return;
                }
                RequestIdleOrWalk();
            }
        }

        public override void Exit()
        {
            Player.ClipPlayer.Stop(0.15f);
            Player.Combat?.EndAttack();
            _move = null;
            _awaitingHold = false;
            _script.Clear();   // 被打斷（受傷、翻滾、秘劍…）就不再接剩下的測試出招
        }

        // ── 🔺 長按判斷 ────────────────────────────────────────────────
        private void BeginHeavyTracking()
        {
            _heavyPressTime = Time.time;
            _heavyReleased = !Input.HeavyAttackHeld;
        }

        private bool HasHoldMove => _set != null && _set.chargeHold != null && _set.chargeHold.IsValid;

        private bool HeldLongEnough => !_heavyReleased && Time.time - _heavyPressTime >= _set.chargeHoldSeconds;

        /// <summary>要出強攻擊 C(target)：有蓄力動畫就先判斷是不是長按，沒有就立刻出。</summary>
        private void QueueStrong(int target)
        {
            _bufferedHeavy = false;
            if (!HasHoldMove || _heavyReleased) { StartStrongOrFallback(target); return; }
            if (HeldLongEnough) { StartHold(); return; }

            _awaitingHold = true;
            _pendingStrongIndex = target;
        }

        private void ResolveHold()
        {
            if (_heavyReleased) { _awaitingHold = false; StartStrongOrFallback(_pendingStrongIndex); }
            else if (HeldLongEnough) { _awaitingHold = false; StartHold(); }
        }

        /// <summary>出 C(target)；沒有就出 C1；連 C1 都沒有而且手上沒招在播，至少出 N1。</summary>
        private void StartStrongOrFallback(int target)
        {
            if (StartStrong(target) || StartStrong(0)) return;
            if (_move == null) StartNormal(0);
        }

        // ── 出招 ───────────────────────────────────────────────────────
        private bool StartNormal(int index) => Begin(_set?.GetNormal(index), MoveKind.Normal, index);
        private bool StartStrong(int index) => Begin(_set?.GetCharge(index), MoveKind.Strong, index);
        private bool StartPause() => Begin(_set?.pauseCombo, MoveKind.Pause, 0);
        private bool StartHold() => Begin(_set?.chargeHold, MoveKind.Hold, 0);

        private bool Begin(ComboMoveEntry move, MoveKind kind, int index)
        {
            if (move == null || !move.IsValid) return false;

            _move = move;
            _kind = kind;
            _index = index;
            _elapsed = 0f;
            _graceTimer = 0f;
            Progress = 0f;
            _bufferedLight = _bufferedHeavy = _bufferedPause = _bufferedRoll = false;

            Player.ClipPlayer.Play(move.clip, move.speed, 0.1f);
            Player.Feedback?.FireMove(move);

            _activeWindow = -1;
            if (Player.Combat != null)
            {
                Player.Combat.EndAttack();
                _moveDamage = move.damage > 0f ? move.damage
                    : kind == MoveKind.Pause ? Player.Combat.GetDefaultBranchMoveDamage(false)
                    : kind == MoveKind.Hold ? Player.Combat.GetDefaultBranchMoveDamage(true)
                    : Player.Combat.GetDefaultMoveDamage(kind == MoveKind.Strong, index);
                _moveImpact = move.impact != HitImpactLevel.Auto ? move.impact : DefaultImpact(kind, index);
                // 沒設命中區間：整招只算一下（舊行為），一出招就開判定
                if (!move.HasHitWindows)
                {
                    Player.Combat.StartMoveAttack(_moveDamage, _set.ResolveHitbox(null, move.customHitbox, move.hitbox), move.Duration, _moveImpact);
                    _activeWindow = 0;
                }
            }
            return true;
        }

        /// <summary>
        /// 依動畫進度開關攻擊判定：進入一個命中區間就重新開一次（命中記錄清空，同一個敵人可以再被打一次），
        /// 離開區間就關掉。區間沒填傷害時平分整招傷害。
        /// </summary>
        private void UpdateHitWindows(float progress)
        {
            if (_move == null || !_move.HasHitWindows || Player.Combat == null) return;
            int w = _move.GetWindowAt(progress);
            if (w == _activeWindow) return;
            _activeWindow = w;
            if (w >= 0)
            {
                var window = _move.hitWindows[w];
                var shape = _set.ResolveHitbox(window, _move.customHitbox, _move.hitbox);
                float seconds = (window.end - window.start) * _move.Duration;
                Player.Combat.StartMoveAttack(_move.GetWindowDamage(w, _moveDamage), shape, seconds,
                                              HitWindow.ImpactAt(_move.hitWindows, w, _moveImpact));
            }
            else Player.Combat.EndAttack();
        }

        /// <summary>
        /// 招式打擊感「自動」時的檔位：一般攻擊 N1~N3 輕、N4 中；強攻擊 C1~C3 中、C4 重；停頓連打 中；蓄力 重。
        /// 原則：輕的很輕、重的很重，普攻不會每下都大震。
        /// </summary>
        private static HitImpactLevel DefaultImpact(MoveKind kind, int index) => kind switch
        {
            MoveKind.Normal => index >= 3 ? HitImpactLevel.Medium : HitImpactLevel.Light,
            MoveKind.Strong => index >= 3 ? HitImpactLevel.Heavy : HitImpactLevel.Medium,
            MoveKind.Pause => HitImpactLevel.Medium,
            MoveKind.Hold => HitImpactLevel.Heavy,
            _ => HitImpactLevel.Light,
        };
    }


    // ════════════════════════════════════════════════════════════════
    //  SpecialSkillState  （有無敵幀，大部分幀，末尾幾幀無）
    // ════════════════════════════════════════════════════════════════
    public class SpecialSkillState : PlayerState
    {
        public override PlayerStateType StateType => PlayerStateType.SpecialSkill;

        private float _timer;
        private float _clipLength;
        private bool _animDone;
        private const float FallbackDuration = 5.4f; // SP_skill_pencil 實際長度 5.27s，讀不到動畫長度時的保險值
        private const float InvincibleEndPercent = 0.8f; // 前80%有無敵幀

        // 命中區間（出招表的「秘劍」欄）：每一下各開一次判定；沒設就整招一下（舊行為）
        private System.Collections.Generic.List<HitWindow> _windows;
        private int _activeWindow = -1;

        /// <summary>給 F1 面板：秘劍有幾下、目前第幾下（-1 = 判定關著）、播到哪。</summary>
        public int HitCount => _windows != null ? _windows.Count : 0;
        public int ActiveHitWindow => _activeWindow;
        public float Progress { get; private set; }

        public SpecialSkillState(PlayerController p, PlayerStateMachine m) : base(p, m) { }

        public override void Enter()
        {
            _timer = 0f;
            _clipLength = -1f;
            _animDone = false;
            // 見 LightAttackState.Enter() 註解：移動中攻擊卡住的根因同一套，這裡同樣要關掉。
            SetAnimBool("IsMoving", false);
            SetAnimBool("IsSprinting", false);
            Input.ConsumeSpecial();
            Player.SetInvincible(true);
            // 直接切到動畫，不走 Trigger：前一個轉場還沒結束時 Trigger 會被擋住，動畫晚一拍才開始，命中區間就跟動作對不上
            PlayAttackAnimation("SpecialSkill");
            Player.OnSpecialSkillAnimationEnd += HandleAnimEnd;

            int weapon = Player.Combat != null ? Player.Combat.CurrentWeaponIndex : 1;
            _set = Player.Feedback?.GetComboSet(weapon);
            if (Player.Combat?.Hitbox != null) Player.Combat.Hitbox.InterruptsTarget = true;   // 特殊技每一下都打斷 Boss
            var windows = _set?.specialHitWindows;
            _windows = windows != null && windows.Count > 0 ? windows : null;
            _activeWindow = -1;
            Progress = 0f;
            if (_windows == null)
            {
                // 沒設命中區間：整招一下（舊行為）；有設判定形狀就用形狀
                var shape = _set?.ResolveHitbox(null, _set.specialCustomHitbox, _set.specialHitbox);
                if (shape == null) Player.Combat?.StartSpecialAttack();
                else Player.Combat?.StartMoveAttack(Player.Combat.SpecialDamage, shape, FallbackDuration, SpecialImpact);
            }
            else Player.Combat?.EndAttack();
        }

        private ComboMoveSet _set;

        /// <summary>秘劍整招的打擊感檔位：出招表有指定就用，自動 = 重。</summary>
        private HitImpactLevel SpecialImpact =>
            _set != null && _set.specialImpact != HitImpactLevel.Auto ? _set.specialImpact : HitImpactLevel.Heavy;

        public override void Update(float dt)
        {
            if (ShouldPause()) { RequestTransition(PlayerStateType.Paused); return; }
            if (Player.IsDead) { RequestTransition(PlayerStateType.Dead); return; }

            // 用遊戲時間，不用 dt（狀態機傳進來的是 unscaledDeltaTime）：頓幀時動畫會停，
            // 計時要一起停，否則每打中一下，後面的命中區間就比動作早一點
            _timer += Time.deltaTime;
            int weaponIndex = Player.Combat != null ? Player.Combat.CurrentWeaponIndex : 1;
            float duration = ResolveDuration(ref _clipLength, "SpecialSkill_" + WeaponSuffix(weaponIndex), FallbackDuration);
            Progress = duration > 0f ? _timer / duration : 1f;
            UpdateHitWindows(Progress, duration);

            // 前80%有無敵，後20%移除（模擬末尾幾幀無無敵）。
            // 無敵拿掉之後被打會扣血，但不會被打斷：SpecialSkill 不在 PlayerStateMachine.DamagableStates 白名單，
            // 被打時進不了 Damaged（霸體），秘劍一定會放完；只有血量歸零會直接死亡。
            if (_timer >= duration * InvincibleEndPercent)
                Player.SetInvincible(false);

            if (!_animDone && _timer >= duration)
                _animDone = true;

            if (_animDone)
                RequestTransition(PlayerStateType.SpecialSkillCooldown);
        }

        public override void Exit()
        {
            Player.SetInvincible(false);
            Player.OnSpecialSkillAnimationEnd -= HandleAnimEnd;
            Anim.ResetTrigger("SpecialSkill"); // 該武器沒有對應轉場時 Trigger 會一直殘留
            Player.Combat?.EndAttack();
            if (Player.Combat?.Hitbox != null) Player.Combat.Hitbox.InterruptsTarget = false;
            Player.StartSpecialSkillCooldown();
        }

        private void HandleAnimEnd() => _animDone = true;

        /// <summary>進入一個命中區間就重新開一次判定（每個敵人每一下各打一次），離開就關掉。</summary>
        private void UpdateHitWindows(float progress, float duration)
        {
            if (_windows == null || Player.Combat == null) return;
            int w = HitWindow.IndexAt(_windows, progress);
            if (w == _activeWindow) return;
            _activeWindow = w;
            if (w >= 0)
            {
                var window = _windows[w];
                var shape = _set?.ResolveHitbox(window, _set.specialCustomHitbox, _set.specialHitbox);
                Player.Combat.StartMoveAttack(HitWindow.DamageAt(_windows, w, Player.Combat.SpecialDamage), shape,
                                              (window.end - window.start) * duration,
                                              HitWindow.ImpactAt(_windows, w, SpecialImpact));
            }
            else Player.Combat.EndAttack();
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  SpecialSkillCooldownState
    // ════════════════════════════════════════════════════════════════
    public class SpecialSkillCooldownState : PlayerState
    {
        public override PlayerStateType StateType => PlayerStateType.SpecialSkillCooldown;

        public SpecialSkillCooldownState(PlayerController p, PlayerStateMachine m) : base(p, m) { }

        public override void Enter()
            => RequestIdleOrWalk(); // CD 由 PlayerController 計時，這裡只負責回 Idle/Walk
    }

    // ════════════════════════════════════════════════════════════════
    //  WeaponSwitchState  （動畫有傷害，動畫中不可再切換）
    // ════════════════════════════════════════════════════════════════
    public class WeaponSwitchState : PlayerState
    {
        public override PlayerStateType StateType => PlayerStateType.WeaponSwitch;

        // 新版切換分兩段：先播「現在武器的 Stow_<武器>」收進腰包，再播「新武器的 Draw_<武器>」拿出來，
        // 兩段的接點是 8 段共用的中性姿勢，武器模型就在接點換掉（ApplyWeaponSwitch）。
        // 還沒有新動畫的武器照舊：沒有 Stow 就略過收的那段；沒有 Draw 就播舊的 WeaponSwitch_<武器>，
        // 舊動畫整段播完才換武器模型（跟以前一樣）。
        private enum Phase { Stow, Draw, Legacy }
        private Phase _phase;
        private bool _animDone;      // 舊動畫的 AnimEvent_WeaponSwitchEnd
        private bool _applied;       // 武器模型 / 戰鬥武器已經換過
        private float _elapsed;      // 這一段已經播了多久
        private float _clipLength;
        private float _speed;
        private string _stateName;   // 這一段的 Animator state
        private int _fromIndex;
        // 舊的 ChangeWeapon 最長 2.21s（調色盤），讀不到長度時走這個保險時間
        private const float FallbackDuration = 2.3f;
        /// <summary>Stow → Draw 中間不淡入：兩段的接點姿勢完全一樣，淡入反而會糊掉換武器那一格。</summary>
        private const float StowBlendIn = 0.1f;
        private const float DrawBlendIn = 0f;
        private const float NoStowBlendIn = 0.15f;

        // 接點前後藏武器（24 fps 的格數，第 1 格 = 0 秒）：中性姿勢的右手會讓畫刀、水彩筆穿進腰帶／腰包，
        // 鉛筆也藏不住，四把統一在收的後段藏起來、拔的第 4 格才出現，看起來像放進腰包再拿出來。
        // 藏著的時候換武器模型，就看不到跳一下。
        private const int StowHideFrame = 8;        // 水彩筆從第 7 格就開始穿
        private const int StowHideFrameBrush = 7;
        private const int DrawShowFrame = 4;        // 穿模到 Draw 第 3 格為止
        private static float FrameTime(int frame) => (frame - 1) / 24f;

        private PlayerWeaponVisual _visual;
        private bool _hidden;
        private void SetWeaponVisible(bool visible)
        {
            if (_visual == null) _visual = Player.GetComponentInChildren<PlayerWeaponVisual>(true);
            if (_visual != null) _visual.SetWeaponsVisible(visible);
            _hidden = !visible;
        }

        public WeaponSwitchState(PlayerController p, PlayerStateMachine m) : base(p, m) { }

        private bool HasState(string name) => Anim.HasState(0, Animator.StringToHash(name));

        public override void Enter()
        {
            _animDone = false;
            _applied = false;
            _phase = Phase.Legacy; // 還沒開始任何一段；StartSecondHalf 用它判斷有沒有收過
            _hidden = false;
            _fromIndex = Player.Combat != null ? Player.Combat.CurrentWeaponIndex : 1;
            // 見 LightAttackState.Enter() 註解：移動中攻擊卡住的根因同一套，這裡同樣要關掉。
            SetAnimBool("IsMoving", false);
            SetAnimBool("IsSprinting", false);
            ClearPendingTriggers();
            Player.OnWeaponSwitchAnimationEnd += HandleAnimEnd;
            Player.SetInvincible(true);

            string stow = "Stow_" + WeaponSuffix(_fromIndex);
            if (HasState(stow)) StartSegment(Phase.Stow, stow, StowBlendIn);
            else StartSecondHalf();
        }

        private void StartSegment(Phase phase, string stateName, float blend)
        {
            _phase = phase;
            _stateName = stateName;
            _elapsed = 0f;
            _clipLength = -1f;
            _speed = -1f;
            Anim.CrossFadeInFixedTime(stateName, blend, 0);
            Player.Feedback?.NotifyState(stateName);
        }

        /// <summary>收完（或沒有收）之後：新武器有 Draw 就在這裡換武器模型再拔出來，沒有就播舊的整段切換動畫。</summary>
        private void StartSecondHalf()
        {
            int to = Player.PendingWeaponIndex; // 收的途中再按別的武器，會換成最後一次按的
            string draw = "Draw_" + WeaponSuffix(to);
            if (HasState(draw))
            {
                Player.ApplyWeaponSwitch();
                _applied = true;
                SetWeaponVisible(false); // 新武器剛生成，先藏著，Draw 第 DrawShowFrame 格才出現
                // 有收過：接點姿勢一樣，直接切；沒收（舊武器還沒有 Stow）：從舊武器的待機淡入到中性姿勢
                StartSegment(Phase.Draw, draw, _phase == Phase.Stow ? DrawBlendIn : NoStowBlendIn);
            }
            else
            {
                // 舊動畫：跟以前一樣走 Trigger（Any State → WeaponSwitch_<武器>），武器模型在 Exit 才換
                _phase = Phase.Legacy;
                SetWeaponVisible(true); // 舊動畫整段都拿著舊武器，最後才換
                _stateName = "WeaponSwitch_" + WeaponSuffix(to);
                _elapsed = 0f;
                _clipLength = -1f;
                _speed = -1f;
                PlayAnimation($"WeaponSwitch_{to}");
            }
        }

        public override void Update(float dt)
        {
            if (ShouldPause()) { RequestTransition(PlayerStateType.Paused); return; }
            if (Player.IsDead) { RequestTransition(PlayerStateType.Dead); return; }

            // 還沒換武器之前可更新目標武器（換過之後就照這次的結果，冷卻完再切）
            if (!_applied && Input.WeaponSwitchPressed)
                Player.BufferWeaponSwitch(Input.WeaponSwitchIndex);

            _elapsed += dt;
            // 動畫實際播到的時間（Animator state 速度要算進去）
            float clipTime = _elapsed * SegmentSpeed();
            if (_phase == Phase.Stow && !_hidden
                && clipTime >= FrameTime(_fromIndex == 2 ? StowHideFrameBrush : StowHideFrame))
                SetWeaponVisible(false);
            else if (_phase == Phase.Draw && _hidden && clipTime >= FrameTime(DrawShowFrame))
                SetWeaponVisible(true);

            float fallback = _phase == Phase.Legacy ? FallbackDuration : 0.6f;
            float duration = ResolveDuration(ref _clipLength, _stateName, fallback) / SegmentSpeed();
            bool done = _elapsed >= duration || (_phase == Phase.Legacy && _animDone);
            if (!done) return;

            if (_phase == Phase.Stow) { StartSecondHalf(); return; }
            RequestIdleOrWalk();
        }

        /// <summary>Animator state 的播放速度（Clip 長度不含它），讀不到就當 1。</summary>
        private float SegmentSpeed()
        {
            if (_speed > 0f) return _speed;
            var cur = Anim.GetCurrentAnimatorStateInfo(0);
            var next = Anim.GetNextAnimatorStateInfo(0);
            if (cur.IsName(_stateName) && cur.speed > 0.01f) _speed = cur.speed;
            else if (next.IsName(_stateName) && next.speed > 0.01f) _speed = next.speed;
            return _speed > 0f ? _speed : 1f;
        }

        public override void Exit()
        {
            Player.SetInvincible(false);
            Player.OnWeaponSwitchAnimationEnd -= HandleAnimEnd;
            if (!_applied) Player.ApplyWeaponSwitch();
            SetWeaponVisible(true); // 被暫停／死亡打斷時也要把武器顯示回來
            Player.StartWeaponSwitchCooldown();
        }

        private void HandleAnimEnd() => _animDone = true;
    }

    // ════════════════════════════════════════════════════════════════
    //  DamagedState  （受傷硬直）
    // ════════════════════════════════════════════════════════════════
    public class DamagedState : PlayerState
    {
        public override PlayerStateType StateType => PlayerStateType.Damaged;

        private float _stunTimer;

        public DamagedState(PlayerController p, PlayerStateMachine m) : base(p, m) { }

        public override void Enter()
        {
            _stunTimer = 0f;
            // 見 LightAttackState.Enter() 註解：IsMoving 還是 true 會讓 Any State → Locomotion 把受傷動畫切掉。
            SetAnimBool("IsMoving", false);
            SetAnimBool("IsSprinting", false);
            // 被打斷的攻擊/技能殘留的 Trigger 一併清掉，之後才不會冒出來把動畫拉走。
            ClearPendingTriggers();
            // 不用 Trigger：Any State 轉場在任何轉場進行中（Idle 的 CrossFade、技能收尾混合）都會被擋下，
            // Trigger 會延遲到轉場結束才觸發，甚至硬直結束都還沒播到受傷動畫。CrossFade 直接打斷。
            int weaponIndex = Player.Combat != null ? Player.Combat.CurrentWeaponIndex : 1;
            CrossFadeAnimation("Damaged_" + WeaponSuffix(weaponIndex), 0.05f);
        }

        public override void Update(float dt)
        {
            if (ShouldPause()) { RequestTransition(PlayerStateType.Paused); return; } 
            if (Player.IsDead) { RequestTransition(PlayerStateType.Dead); return; }
            _stunTimer += dt;
            if (_stunTimer >= Player.StunDuration)
                RequestTransition(PlayerStateType.Idle);
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  DeadState  （HP 歸零）
    // ════════════════════════════════════════════════════════════════
    public class DeadState : PlayerState
    {
        public override PlayerStateType StateType => PlayerStateType.Dead;

        public DeadState(PlayerController p, PlayerStateMachine m) : base(p, m) { }

        public override void Enter()
        {
            // 走路/跑步中死亡時 IsMoving 還是 true，Any State → Locomotion 會把死亡動畫切回跑步（原地跑、沒倒下）。
            SetAnimBool("IsMoving", false);
            SetAnimBool("IsSprinting", false);
            ClearPendingTriggers();
            // 不用 Trigger：剛進受傷/待機的淡入期間會被擋下，死亡動畫會慢半拍（同 DamagedState）。
            Anim.CrossFadeInFixedTime("Death", 0.1f, 0);
            Player.Feedback?.NotifyState("Death");
            Player.OnDeath();
            BossResultPortal.Instance?.OnPlayerDefeated();
        }

        // 死亡後不再接受任何輸入
    }

    // ════════════════════════════════════════════════════════════════
    //  PausedState  （系統層面暫停，優先級 0）
    // ════════════════════════════════════════════════════════════════
    public class PausedState : PlayerState
    {
        public override PlayerStateType StateType => PlayerStateType.Paused;

        private PlayerStateType _resumeState;

        public PausedState(PlayerController p, PlayerStateMachine m) : base(p, m) { }

        public override void Enter()
        {
            // 保險：若 PauseCanvas 因場景編輯疏失被存成 inactive，
            // Awake() 就不會執行、Instance 會是 null。這裡主動找出來喚醒它，
            // 避免每次都要手動去場景檔案修正。
            if (PilgrimOfSin.PauseMenuUI.Instance == null)
            {
                var menu = UnityEngine.Object.FindFirstObjectByType<PilgrimOfSin.PauseMenuUI>(FindObjectsInactive.Include);
                if (menu != null) menu.gameObject.SetActive(true);
            }

            // Machine.PreviousStateType 是進入 Paused 之前的狀態
            // 過濾掉不適合恢復的狀態（Damaged / Dead / Paused 本身）
            // → 這些情況一律回 Idle
            var prev = Machine.PreviousStateType;
            _resumeState = IsSafeResumeState(prev) ? prev : PlayerStateType.Idle;

            Time.timeScale = 0f;
            // 顯示暫停 UI（若場景中有 PauseMenuUI）
            PilgrimOfSin.PauseMenuUI.Instance?.Show(Player);
        }

        public override void Update(float dt)
        {
            // 游標解鎖後 Game View 可能失焦，PlayerInput 不再送 OnPause()
            // 因此直接讀取 Keyboard.current 作為備援，確保 ESC 在任何情況下都能恢復
            // 手把 Options（start）與鍵盤 Esc 分開處理：
            //  · Options：操作說明頁／確認框不作用（只有 ✕ 能退）；其他情況直接關閉整個選單。
            //  · Esc：維持「先退一層子面板，沒有才恢復遊戲」（鍵盤沒有 ✕）。
            bool startPressed = Input.PauseFallbackStartPressed;
            bool keyboardPause = Input.PauseFallbackKeyPressed
                                 || (Input.PausePressed && !startPressed);

            if (startPressed && PilgrimOfSin.PauseMenuUI.Instance != null &&
                PilgrimOfSin.PauseMenuUI.Instance.IgnoreGamepadStartNow)
                return;

            if (startPressed || keyboardPause)
            {
                if (!startPressed && PilgrimOfSin.PauseMenuUI.Instance != null &&
                    PilgrimOfSin.PauseMenuUI.Instance.ConsumeEscIfSubPanelOpen())
                    return;

                // 用 ForceTransition 而非 RequestTransition：Paused 優先權是 0（最高），
                // 但 _resumeState 可能是 Roll/攻擊/連段/跳躍/特殊招式，優先權數字是 2~3，
                // 一般的優先權檢查（目標數字 <= 目前數字）在這裡永遠不通過，會讓
                // RequestTransition 靜默失敗，角色卡在 Paused、timeScale 永遠回不去 1。
                // 這裡是「離開系統層暫停、恢復先前動作」，不該被戰鬥打斷規則擋下。
                Machine.ForceTransition(_resumeState);
            }
        }

        public override void Exit()
        {
            // 直接重置時間與游標，不依賴 PauseMenuUI 是否存在
            Time.timeScale = 1f;
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
            PilgrimOfSin.PauseMenuUI.Instance?.Hide();
        }

        /// <summary>
        /// 判斷是否為可安全恢復的狀態。
        /// Damaged / Dead / Paused 本身不可恢復 → 回 Idle。
        /// SpecialSkillCooldown 也不恢復（CD 計時器仍在跑，回 Idle 即可）。
        /// </summary>
        private static bool IsSafeResumeState(PlayerStateType state)
        {
            return state != PlayerStateType.Damaged
                && state != PlayerStateType.Dead
                && state != PlayerStateType.Paused
                && state != PlayerStateType.SpecialSkillCooldown
                && state != PlayerStateType.MoveAttack;   // 出招表：恢復時重進會自動再出一招，改回 Idle
        }
    }

}