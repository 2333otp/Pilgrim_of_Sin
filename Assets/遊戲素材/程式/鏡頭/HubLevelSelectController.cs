using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

namespace PilgrimOfSin.StateMachine
{
    /// <summary>
    /// HubScene 運鏡選關控制器。取代 CameraController 驅動 Main Camera：
    /// 場景載入後鏡頭自動從全景滑到第一個焦點，玩家上下切換三支煙囪（三個 Boss），
    /// 按確認鍵進入對應 Boss 場景（該關有設定 introImage 時，先顯示機制說明圖，按 Options/ESC 跳過才進關）。
    /// 沒有取消鍵，離開交給既有的 ESC 暫停選單。
    /// </summary>
    public class HubLevelSelectController : MonoBehaviour
    {
        [Serializable]
        private class FocusEntry
        {
            public string label;
            [TextArea] public string description;
            [Tooltip("英文名稱（字幕語言選 English 時顯示）。留空就顯示中文。")]
            public string labelEnglish;
            [Tooltip("英文說明。留空就顯示中文。")]
            [TextArea] public string descriptionEnglish;
            public SceneTransitionManager.BossType bossType;
            public Transform focusPoint;
            [Tooltip("進關前顯示的機制說明圖。留空 = 不顯示，確認後直接進關。")]
            public Sprite introImage;
            [Tooltip("英文版機制說明圖（字幕語言選 English 時顯示）。留空就顯示中文圖。")]
            public Sprite introImageEnglish;

            public Sprite IntroImageLocalized =>
                GameLanguage.Subtitle == SubtitleLanguage.English && introImageEnglish != null
                    ? introImageEnglish : introImage;
        }

        [Header("References")]
        [SerializeField] private Camera _mainCamera;
        [SerializeField] private PlayerInputReader _input;
        [SerializeField] private Transform _widePoint;
        [SerializeField] private List<FocusEntry> _entries;

        [Header("Blend 設定")]
        [SerializeField] private float _blendDuration = 0.7f;
        [SerializeField] private float _openingHoldDuration = 0.4f;
        [SerializeField] private AnimationCurve _blendEase = AnimationCurve.EaseInOut(0, 0, 1, 1);

        [Header("UI")]
        [SerializeField] private TMP_Text _bossNameText;
        [SerializeField] private TMP_Text _bossDescriptionText;
        [SerializeField] private GameObject _dividerRoot;
        [SerializeField] private GameObject _confirmHintRoot;
        [SerializeField] private GameObject _menuHintRoot;
        [SerializeField] private LevelIntroPanel _introPanel;

        private int _currentIndex;
        private bool _inputLocked;

        private Vector3 _blendStartPos;
        private Quaternion _blendStartRot;
        private Vector3 _blendTargetPos;
        private Quaternion _blendTargetRot;
        private float _blendTimer;
        private bool _isBlending;

        private void Start()
        {
            _inputLocked = true;
            if (_confirmHintRoot != null) _confirmHintRoot.SetActive(false);
            if (_menuHintRoot != null) _menuHintRoot.SetActive(false);
            if (_bossNameText != null) _bossNameText.gameObject.SetActive(false);
            if (_bossDescriptionText != null) _bossDescriptionText.gameObject.SetActive(false);
            if (_dividerRoot != null) _dividerRoot.SetActive(false);

            StartCoroutine(OpeningRoutine());
        }

        private System.Collections.IEnumerator OpeningRoutine()
        {
            BeginBlend(_widePoint.position, _widePoint.rotation);
            yield return WaitForBlend();

            yield return new WaitForSeconds(_openingHoldDuration);

            _currentIndex = 0;
            BeginBlend(_entries[_currentIndex].focusPoint.position, _entries[_currentIndex].focusPoint.rotation);
            yield return WaitForBlend();

            UpdateBossInfoText();
            if (_bossNameText != null) _bossNameText.gameObject.SetActive(true);
            if (_bossDescriptionText != null) _bossDescriptionText.gameObject.SetActive(true);
            if (_dividerRoot != null) _dividerRoot.SetActive(true);
            if (_confirmHintRoot != null) _confirmHintRoot.SetActive(true);
            if (_menuHintRoot != null) _menuHintRoot.SetActive(true);
            _inputLocked = false;
        }

        private System.Collections.IEnumerator WaitForBlend()
        {
            while (_isBlending) yield return null;
        }

        private bool _pauseMenuOpen;
        private int _pauseMenuClosedFrame = -1;

        private void Update()
        {
            if (_isBlending) UpdateBlend();

            // 機制說明圖顯示中（含跳過後載入場景的空檔）：Options/ESC 是「跳過」，不能同時開暫停選單。
            if (_introPanel != null && _introPanel.IsShowing) return;

            // ── ESC 暫停選單：Hub 沒有玩家 FSM（沒有 PausedState），這裡自己接 ──
            // 手把直讀是必要的備援：手把第一次被摸到那一下，currentControlScheme 還沒切過去
            // "Gamepad"，_input.PausePressed 會用舊方案判斷而吃不到那一下，需要直接讀裝置原始狀態。
            // 手把 Options 與鍵盤 Esc 分開：選單開著時 Options 直接關閉整個選單（操作說明頁／確認框內不作用，
            // 只有 ✕ 能退）；Esc 維持先退一層子面板（鍵盤沒有 ✕）。
            bool startPressed = Gamepad.current?.startButton.wasPressedThisFrame ?? false;
            bool keyboardPause = (Keyboard.current?[Key.Escape].wasPressedThisFrame ?? false)
                                 || (_input != null && _input.PausePressed && !startPressed);
            if (startPressed || keyboardPause)
            {
                if (_pauseMenuOpen)
                {
                    if (startPressed)
                    {
                        var menu = PauseMenuUI.Instance;
                        if (menu != null && menu.IgnoreGamepadStartNow) return;
                        ClosePauseMenu(force: true);
                    }
                    else ClosePauseMenu();
                }
                else OpenPauseMenu();
                return;
            }
            if (_pauseMenuOpen) return; // 選單開著時不處理選關輸入
            // 選單剛在這一格關掉（例如用 ○ 按「繼續遊戲」）：同一下 ○ 不能再被當成「進入關卡」
            if (Time.frameCount == _pauseMenuClosedFrame) return;

            if (_inputLocked) return;

            // 正常走場景內 HubInput 上的 PlayerInputReader（鍵鼠 + 手把都吃）。
            // 萬一 _input 沒接到，仍用直接讀裝置當後備，確保上下切換與確認鍵可用。
            // 確認鍵刻意不吃 _input.InteractPressed（R2/互動鍵）——進入關卡只能按圈圈，
            // R2 要留給撿錢袋、進傳送門等世界互動用，避免混用。
            bool up = (_input != null && _input.MenuUpPressed) || MenuUpFallback();
            bool down = (_input != null && _input.MenuDownPressed) || MenuDownFallback();
            bool confirm = ConfirmFallback();

            if (up) SwitchFocus(1);
            else if (down) SwitchFocus(-1);
            else if (confirm) Confirm();
        }

        private static bool MenuUpFallback()
        {
            var kb = Keyboard.current;
            var gp = Gamepad.current;
            return (kb != null && (kb.upArrowKey.wasPressedThisFrame || kb.wKey.wasPressedThisFrame))
                   || (gp != null && (gp.dpad.up.wasPressedThisFrame || gp.leftStick.up.wasPressedThisFrame));
        }

        private static bool MenuDownFallback()
        {
            var kb = Keyboard.current;
            var gp = Gamepad.current;
            return (kb != null && (kb.downArrowKey.wasPressedThisFrame || kb.sKey.wasPressedThisFrame))
                   || (gp != null && (gp.dpad.down.wasPressedThisFrame || gp.leftStick.down.wasPressedThisFrame));
        }

        private static bool ConfirmFallback()
        {
            var kb = Keyboard.current;
            var gp = Gamepad.current;
            return (kb != null && (kb.xKey.wasPressedThisFrame || kb.enterKey.wasPressedThisFrame))
                   || (gp != null && gp.buttonEast.wasPressedThisFrame);
        }

        // ── ESC 暫停選單（Hub 專用接線）──────────────────────────────

        private void OpenPauseMenu()
        {
            var menu = PauseMenuUI.Instance;
            if (menu == null)
            {
                // PauseCanvas 若存成 inactive，Awake 沒跑、Instance 是 null → 主動喚醒
                var found = FindFirstObjectByType<PauseMenuUI>(FindObjectsInactive.Include);
                if (found != null)
                {
                    found.gameObject.SetActive(true);
                    menu = PauseMenuUI.Instance;
                }
            }
            if (menu == null) return;

            menu.Show(_input, () => ClosePauseMenu());
            _pauseMenuOpen = true;
        }

        private void ClosePauseMenu(bool force = false)
        {
            var menu = PauseMenuUI.Instance;
            if (menu != null)
            {
                if (!force && menu.ConsumeEscIfSubPanelOpen()) return; // 先退子面板，選單不關
                menu.Hide();
            }
            _pauseMenuOpen = false;
            _pauseMenuClosedFrame = Time.frameCount;
        }

        private void SwitchFocus(int direction)
        {
            if (_entries == null || _entries.Count == 0) return;

            _currentIndex = (_currentIndex + direction + _entries.Count) % _entries.Count;
            UpdateBossInfoText();

            var target = _entries[_currentIndex].focusPoint;
            BeginBlend(target.position, target.rotation);
        }

        private void Confirm()
        {
            if (_entries == null || _entries.Count == 0) return;

            _inputLocked = true;

            var entry = _entries[_currentIndex];
            if (_introPanel != null && entry.introImage != null)
            {
                // 先看機制說明圖，玩家按跳過鍵（Options/ESC）才真正進關。
                // 玩家看圖的時間拿來預載場景，按下跳過後才不用乾等載入。
                // 預載一開始會讓主執行緒凍結一陣子，所以要等說明圖完整顯示出來之後才開始（見 PreloadAfterIntroShown）。
                _introPanel.Show(entry.IntroImageLocalized, () => SceneTransitionManager.Instance?.LoadBossScene(entry.bossType));
                StartCoroutine(PreloadAfterIntroShown(entry.bossType));
                return;
            }

            SceneTransitionManager.Instance?.LoadBossScene(entry.bossType);
        }

        [Tooltip("說明圖開始顯示後，等這麼久才開始預載場景（要大於淡入時間，讓圖先完整出現）")]
        [SerializeField] private float _preloadDelayAfterIntro = 0.8f;

        private System.Collections.IEnumerator PreloadAfterIntroShown(SceneTransitionManager.BossType bossType)
        {
            yield return new WaitForSecondsRealtime(_preloadDelayAfterIntro);
            if (_introPanel != null && _introPanel.IsShowing)
                SceneTransitionManager.Instance?.PreloadBossScene(bossType);
        }

        // ── Blend ────────────────────────────────────────────────────

        private void BeginBlend(Vector3 targetPos, Quaternion targetRot)
        {
            _blendStartPos = _mainCamera.transform.position;
            _blendStartRot = _mainCamera.transform.rotation;
            _blendTargetPos = targetPos;
            _blendTargetRot = targetRot;
            _blendTimer = 0f;
            _isBlending = true;
        }

        private void UpdateBlend()
        {
            _blendTimer += Time.deltaTime;
            float t = _blendDuration <= 0f ? 1f : Mathf.Clamp01(_blendTimer / _blendDuration);
            float eased = _blendEase.Evaluate(t);

            _mainCamera.transform.position = Vector3.Lerp(_blendStartPos, _blendTargetPos, eased);
            _mainCamera.transform.rotation = Quaternion.Slerp(_blendStartRot, _blendTargetRot, eased);

            if (t >= 1f) _isBlending = false;
        }

        private void UpdateBossInfoText()
        {
            var entry = _entries[_currentIndex];
            if (_bossNameText != null) _bossNameText.text = GameLanguage.Pick(entry.label, entry.labelEnglish);
            if (_bossDescriptionText != null) _bossDescriptionText.text = GameLanguage.Pick(entry.description, entry.descriptionEnglish);
        }
    }
}
