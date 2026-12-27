using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Utilities;
using UnityEngine.InputSystem.Users;

namespace PilgrimOfSin.StateMachine
{
    /// <summary>
    /// 新版 Input System（Send Messages 模式）的輸入讀取器。
    /// PlayerInput 組件會自動呼叫 On{ActionName} 方法。
    /// </summary>
    [RequireComponent(typeof(PlayerInput))]
    public class PlayerInputReader : MonoBehaviour
    {
        // ── 手把／鍵鼠隨時切換 ───────────────────────────────────────
        // PlayerInput 只會回應「目前 currentControlScheme」的綁定，另一種裝置的事件會被完全遮蔽，
        // 而且 SwitchCurrentControlScheme 會把另一種裝置解除配對，所以兩個方向都要自己切：
        //   · 按鍵：訂閱 onAnyButtonPress。它在事件套用到裝置「之前」觸發，
        //     先切好方案，這一下按鍵就會照新方案算，不會被吃掉。
        //   · 搖桿、滑鼠移動不算按鍵：每幀跟 InputDeviceStyle（按鍵圖示用的「最後操作裝置」）對齊，
        //     所以畫面上的圖示跟實際能用的裝置永遠一致。
        // Unity 內建的自動切換（m_NeverAutoSwitchControlSchemes）是關掉的，不要再打開，會兩邊搶。
        private const string GamepadScheme = "Gamepad";
        private const string KeyboardMouseScheme = "Keyboard&Mouse";
        private System.IDisposable _anyButton;
        private PlayerInput _playerInput;

        // ── 暫停備援鍵 ───────────────────────────────────────────────
        // 預設按鍵本身集中在 PlayerInputActions.inputactions（改鍵請改那裡）。
        // 這兩個是「直接讀裝置」的暫停備援（見 PlayerState.ShouldPause），要跟 Actions 的 Pause 綁定保持一致。
        [Header("暫停備援（直接讀裝置，需與 PlayerInputActions 的 Pause 綁定一致）")]
        [SerializeField] private Key _pauseFallbackKey = Key.Escape;
        [SerializeField] private bool _enableGamepadStartFallback = true;

        public bool PauseFallbackKeyPressed => Keyboard.current?[_pauseFallbackKey].wasPressedThisFrame ?? false;
        public bool PauseFallbackStartPressed
            => _enableGamepadStartFallback && (Gamepad.current?.startButton.wasPressedThisFrame ?? false);

        private void Awake() => _playerInput = GetComponent<PlayerInput>();

        private void OnEnable()
        {
            if (Keyboard.current != null) PairDevice(Keyboard.current);
            if (Mouse.current != null) PairDevice(Mouse.current);

            _anyButton?.Dispose();
            _anyButton = InputSystem.onAnyButtonPress.Call(control => SwitchTo(control.device));
        }

        private void OnDisable()
        {
            _anyButton?.Dispose();
            _anyButton = null;
        }

        private void Update()
        {
            bool wantGamepad = InputDeviceStyle.IsGamepad;
            if (wantGamepad == (_playerInput.currentControlScheme == GamepadScheme)) return;
            SwitchTo(wantGamepad ? PushedGamepad() : (InputDevice)Keyboard.current ?? Mouse.current);
        }

        // 接了兩支手把時，Gamepad.current 不一定是正在推的那支，所以先找搖桿有推的
        private static Gamepad PushedGamepad()
        {
            var pads = Gamepad.all;
            for (int i = 0; i < pads.Count; i++)
                if (pads[i].leftStick.ReadValue().magnitude > 0.5f || pads[i].rightStick.ReadValue().magnitude > 0.5f)
                    return pads[i];
            return Gamepad.current;
        }

        /// <summary>切到這個裝置所屬的方案；已經在用就什麼都不做。</summary>
        private void SwitchTo(InputDevice device)
        {
            if (device == null || !_playerInput.isActiveAndEnabled || !_playerInput.user.valid) return;

            bool isGamepad = device is Gamepad;
            if (!isGamepad && !(device is Keyboard) && !(device is Mouse)) return;

            string scheme = isGamepad ? GamepadScheme : KeyboardMouseScheme;
            if (_playerInput.currentControlScheme == scheme && IsPaired(device)) return;

            // 舊裝置按著的方向不會再收到「放開」，先歸零，免得角色一直走；新裝置按著的會重新送進來
            MoveInput = Vector2.zero;
            CameraRotateInput = Vector2.zero;

            if (isGamepad)
                _playerInput.SwitchCurrentControlScheme(scheme, device);
            else if (Keyboard.current != null && Mouse.current != null)
                _playerInput.SwitchCurrentControlScheme(scheme, Keyboard.current, Mouse.current);
            else
                _playerInput.SwitchCurrentControlScheme(scheme, device);
        }

        private bool IsPaired(InputDevice device)
        {
            var paired = _playerInput.user.pairedDevices;
            for (int i = 0; i < paired.Count; i++)
                if (paired[i] == device) return true;
            return false;
        }

        private void PairDevice(InputDevice device)
        {
            if (IsPaired(device)) return;
            InputUser.PerformPairingWithDevice(device, _playerInput.user);
        }

        // ── 移動 ─────────────────────────────────────────────────────
        public Vector2 MoveInput { get; private set; }

        // ── 攻擊（每幀只有按下那幀為 true） ──────────────────────────
        public bool LightAttackPressed { get; private set; }
        public bool HeavyAttackPressed { get; private set; }

        // 🔺 目前是否按著（蓄力判斷用）。Send Messages 模式下按鈕放開不會送回呼，
        // 所以直接讀 Action 的即時狀態；跟 HeavyAttack 用同一組綁定，改鍵一樣會套用。
        // 注意：PlayerInput 執行時會把 actions 換成複製出來的實例（第一次讀到的可能是舊的那份），
        // 所以 actions 換了就重新找，不然會一直讀到沒在運作的舊 Action、永遠是「沒按」。
        private InputAction _heavyAction;
        private InputActionAsset _heavyActionAsset;
        public bool HeavyAttackHeld
        {
            get
            {
                var asset = _playerInput != null ? _playerInput.actions : null;
                if (asset == null) return false;
                // 快取的 Action 失效（不再屬於這份 asset 的任何 Action Map，例如重新編譯後被重建）也要重新找
                if (_heavyAction == null || _heavyActionAsset != asset
                    || _heavyAction.actionMap == null || _heavyAction.actionMap.asset != asset)
                {
                    _heavyAction = asset.FindAction("HeavyAttack");
                    _heavyActionAsset = asset;
                }
                return _heavyAction != null && _heavyAction.IsPressed();
            }
        }
        // 特殊技能有 5 秒 CD 且只有特定狀態才吃得到輸入，按早了/按在不能用的那一幀就整個被吃掉，
        // 表現就是「按好幾下才有反應」。這裡把按下的輸入保留一小段時間，等狀態機真的能施放
        // （SpecialSkillState.Enter 會呼叫 ConsumeSpecial()）才清掉。
        private const float SpecialBufferSeconds = 0.25f;
        private float _specialBufferedUntil = -1f;
        public bool SpecialPressed => Time.unscaledTime <= _specialBufferedUntil;
        public void ConsumeSpecial() => _specialBufferedUntil = -1f;

        // ── 動作 ─────────────────────────────────────────────────────
        public bool JumpPressed { get; private set; }
        public bool RollPressed { get; private set; }

        // ── 武器切換 ─────────────────────────────────────────────────
        public bool WeaponSwitchPressed { get; private set; }
        public int WeaponSwitchIndex { get; private set; }

        // ── 系統 ─────────────────────────────────────────────────────
        public bool PausePressed { get; private set; }
        public bool LockOnPressed { get; private set; }
        public bool LockOnSwitchPressed { get; private set; }
        public bool ResetCameraPressed { get; private set; }
        public bool InteractPressed { get; private set; }

        // ── 鏡頭（右搖桿，持續值） ───────────────────────────────────
        public Vector2 CameraRotateInput { get; private set; }

        // ── 選單導航 ─────────────────────────────────────────────────
        public bool MenuUpPressed { get; private set; }
        public bool MenuDownPressed { get; private set; }
        public bool MenuConfirmPressed { get; private set; }
        public bool MenuBackPressed { get; private set; }
        public bool VolumeUpPressed { get; private set; }
        public bool VolumeDownPressed { get; private set; }
        public bool MenuPageLeftPressed { get; private set; }
        public bool MenuPageRightPressed { get; private set; }

        // ── 每幀結束清除一次性按鍵 ───────────────────────────────────
        private void LateUpdate()
        {
            LightAttackPressed = false;
            HeavyAttackPressed = false;
            JumpPressed = false;
            RollPressed = false;
            WeaponSwitchPressed = false;
            PausePressed = false;
            LockOnPressed = false;
            LockOnSwitchPressed = false;
            ResetCameraPressed = false;
            InteractPressed = false;
            MenuUpPressed = false;
            MenuDownPressed = false;
            MenuConfirmPressed = false;
            MenuBackPressed = false;
            VolumeUpPressed = false;
            VolumeDownPressed = false;
            MenuPageLeftPressed = false;
            MenuPageRightPressed = false;
        }

        // ── Send Messages 回呼（PlayerInput 自動呼叫） ───────────────

        private void OnMove(InputValue value)
            => MoveInput = value.Get<Vector2>();

        private void OnJump(InputValue value)
        { if (value.isPressed) JumpPressed = true; }

        private void OnRoll(InputValue value)
        { if (value.isPressed) RollPressed = true; }

        private void OnLightAttack(InputValue value)
        { if (value.isPressed && !IsDebugMouseClick()) LightAttackPressed = true; }

        // 注意：企劃書 LightAttack 打錯成 LightAttackk，Action 名稱要跟 Asset 一致
        private void OnLightAttackk(InputValue value)
        { if (value.isPressed && !IsDebugMouseClick()) LightAttackPressed = true; }

        private void OnHeavyAttack(InputValue value)
        { if (value.isPressed && !IsDebugMouseClick()) HeavyAttackPressed = true; }

        // F1 面板測試模式（F2）放開了游標：滑鼠點擊是拿來點面板的，不算攻擊
        private static bool IsDebugMouseClick()
            => CameraController.DebugFreeCursor && UnityEngine.InputSystem.Mouse.current != null
               && (UnityEngine.InputSystem.Mouse.current.leftButton.wasPressedThisFrame || UnityEngine.InputSystem.Mouse.current.rightButton.wasPressedThisFrame);

        private void OnSpecial(InputValue value)
        { if (value.isPressed) _specialBufferedUntil = Time.unscaledTime + SpecialBufferSeconds; }

        private void OnWeaponSwitch1(InputValue value)
        { if (value.isPressed) { WeaponSwitchPressed = true; WeaponSwitchIndex = 1; } }

        private void OnWeaponSwitch2(InputValue value)
        { if (value.isPressed) { WeaponSwitchPressed = true; WeaponSwitchIndex = 2; } }

        private void OnWeaponSwitch3(InputValue value)
        { if (value.isPressed) { WeaponSwitchPressed = true; WeaponSwitchIndex = 3; } }

        private void OnWeaponSwitch4(InputValue value)
        { if (value.isPressed) { WeaponSwitchPressed = true; WeaponSwitchIndex = 4; } }

        private void OnPause(InputValue value)
        {
            if (value.isPressed) PausePressed = true;
        }

        private void OnLockOn(InputValue value)
        { if (value.isPressed) LockOnPressed = true; }

        private void OnLockOnSwitch(InputValue value)
        { if (value.isPressed) LockOnSwitchPressed = true; }

        private void OnResetCamera(InputValue value)
        { if (value.isPressed) ResetCameraPressed = true; }

        private void OnInteract(InputValue value)
        { if (value.isPressed) InteractPressed = true; }

        private void OnCameraRotate(InputValue value)
            => CameraRotateInput = value.Get<Vector2>();

        private void OnMenuUp(InputValue value)
        { if (value.isPressed) MenuUpPressed = true; }

        private void OnMenuDown(InputValue value)
        { if (value.isPressed) MenuDownPressed = true; }

        private void OnMenuConfirm(InputValue value)
        { if (value.isPressed) MenuConfirmPressed = true; }

        private void OnMenuBack(InputValue value)
        { if (value.isPressed) MenuBackPressed = true; }

        private void OnVolumeUp(InputValue value)
        { if (value.isPressed) VolumeUpPressed = true; }

        private void OnVolumeDown(InputValue value)
        { if (value.isPressed) VolumeDownPressed = true; }

        private void OnMenuPageLeft(InputValue value)
        { if (value.isPressed) MenuPageLeftPressed = true; }

        private void OnMenuPageRight(InputValue value)
        { if (value.isPressed) MenuPageRightPressed = true; }
    }
}
