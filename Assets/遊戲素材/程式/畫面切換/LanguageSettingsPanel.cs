using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using PilgrimOfSin.StateMachine;

namespace PilgrimOfSin
{
    /// <summary>
    /// 設置選單「語言設置」子頁：語音語言（台語／英語）＋字幕語言（繁體中文／English）。
    /// 放在共用的 SettingsSubPanels.prefab 裡，主選單（MainMenuSettingsPanel）和 ESC 選單（PauseMenuUI）共用。
    ///
    /// 跟 DisplaySettingsPanel 一樣，這一頁自己處理所有輸入（上下選項目、左右切換、滑鼠點擊），
    /// 兩邊選單只負責「打開／關掉這一頁」和返回鍵。
    /// 切換當下就寫入 GameLanguage（會自己存檔），字幕語言一換，畫面上的 LocalizedText 立刻跟著變。
    /// </summary>
    public class LanguageSettingsPanel : MonoBehaviour
    {
        [Header("語音語言")]
        [Tooltip("顯示「＜ 台語 ＞」，滑鼠點這裡切換。")]
        [SerializeField] private Text _voiceValueText;

        [Header("字幕語言")]
        [Tooltip("顯示「＜ 繁體中文 ＞」，滑鼠點這裡切換。")]
        [SerializeField] private Text _subtitleValueText;

        [Header("反白")]
        [SerializeField] private Color _normalColor = Color.white;
        [SerializeField] private Color _highlightColor = new Color(1f, 0.82f, 0.35f, 1f);

        private const int RowCount = 2;             // 0 = 語音、1 = 字幕
        private const float SelectedScale = 1.08f;
        private const float NavRepeatDelay = 0.18f;

        private PlayerInputReader _inputReader;
        private int _index;
        private float _navCooldown;
        private Vector2? _lastMousePos;

        private void OnEnable()
        {
            _inputReader = FindFirstObjectByType<PlayerInputReader>();
            GameLanguage.SubtitleChanged += OnSubtitleChanged;
            RefreshTexts();
            _index = 0;
            _navCooldown = NavRepeatDelay;   // 剛從上一頁按確認進來，避免同一下被當成這一頁的操作
            _lastMousePos = null;
            RefreshHighlight();
        }

        private void OnDisable()
        {
            GameLanguage.SubtitleChanged -= OnSubtitleChanged;
            for (int i = 0; i < RowCount; i++) SetHighlight(i, false);
        }

        // 字幕語言換了，選項名稱本身也要換語言（例如「台語」→「Taiwanese」）
        private void OnSubtitleChanged(SubtitleLanguage _) => RefreshTexts();

        private void Update()
        {
            if (_navCooldown > 0f) _navCooldown -= Time.unscaledDeltaTime;

            HandleMouse();
            HandleUpDown();
            HandleLeftRight();
        }

        // ── 輸入（比照 DisplaySettingsPanel）────────────────────────────

        private void HandleUpDown()
        {
            if (_navCooldown > 0f) return;

            var pad = Gamepad.current;
            var kb = Keyboard.current;
            float stickY = pad != null ? pad.leftStick.ReadValue().y : 0f;
            bool up = (_inputReader != null && _inputReader.MenuUpPressed)
                      || (pad != null && (pad.dpad.up.isPressed || stickY > 0.5f))
                      || (kb != null && (kb.upArrowKey.wasPressedThisFrame || kb.wKey.wasPressedThisFrame));
            bool down = (_inputReader != null && _inputReader.MenuDownPressed)
                        || (pad != null && (pad.dpad.down.isPressed || stickY < -0.5f))
                        || (kb != null && (kb.downArrowKey.wasPressedThisFrame || kb.sKey.wasPressedThisFrame));

            if (up == down) return;
            Select((_index + (down ? 1 : -1) + RowCount) % RowCount);
            _navCooldown = NavRepeatDelay;
        }

        private void HandleLeftRight()
        {
            var pad = Gamepad.current;
            var kb = Keyboard.current;
            // 直讀裝置備援：同音量頁，避免 currentControlScheme 還沒切過去時吃掉第一下
            bool right = (_inputReader != null && _inputReader.VolumeUpPressed)
                         || (pad != null && (pad.dpad.right.wasPressedThisFrame || pad.leftStick.right.wasPressedThisFrame))
                         || (kb != null && (kb.rightArrowKey.wasPressedThisFrame || kb.dKey.wasPressedThisFrame));
            bool left = (_inputReader != null && _inputReader.VolumeDownPressed)
                        || (pad != null && (pad.dpad.left.wasPressedThisFrame || pad.leftStick.left.wasPressedThisFrame))
                        || (kb != null && (kb.leftArrowKey.wasPressedThisFrame || kb.aKey.wasPressedThisFrame));
            if (right == left) return;

            Cycle(_index, right ? 1 : -1);
        }

        private void HandleMouse()
        {
            var mouse = Mouse.current;
            if (mouse == null) return;

            Vector2 pos = mouse.position.ReadValue();
            // 滑鼠真的有動才改反白（避免蓋掉手把剛選的項目）；剛打開那一幀只記座標
            if (_lastMousePos == null) _lastMousePos = pos;
            else if (pos != _lastMousePos.Value)
            {
                _lastMousePos = pos;
                int hovered = GetRowUnder(pos);
                if (hovered >= 0) Select(hovered);
            }

            if (mouse.leftButton.wasPressedThisFrame)
            {
                int clicked = GetRowUnder(pos);
                if (clicked >= 0)
                {
                    Select(clicked);
                    Cycle(clicked, 1);
                }
            }
        }

        private int GetRowUnder(Vector2 pos)
        {
            for (int i = 0; i < RowCount; i++)
            {
                var t = GetValueText(i);
                if (t != null && IsOver(t.rectTransform, pos)) return i;
            }
            return -1;
        }

        private static bool IsOver(RectTransform rect, Vector2 screenPos)
        {
            if (rect == null || !rect.gameObject.activeInHierarchy) return false;
            var canvas = rect.GetComponentInParent<Canvas>();
            Camera cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
            return RectTransformUtility.RectangleContainsScreenPoint(rect, screenPos, cam);
        }

        // ── 值 ────────────────────────────────────────────────────────

        private void Cycle(int row, int dir)
        {
            if (row == 0) GameLanguage.Current = Next(GameLanguage.Current, dir);
            else GameLanguage.Subtitle = Next(GameLanguage.Subtitle, dir);   // 會觸發 OnSubtitleChanged → RefreshTexts
            RefreshTexts();
        }

        /// <summary>在 enum 的所有值之間循環（之後加新語言不用改這裡）。</summary>
        private static T Next<T>(T current, int dir) where T : Enum
        {
            var values = (T[])Enum.GetValues(typeof(T));
            int i = Array.IndexOf(values, current);
            return values[(i + dir + values.Length) % values.Length];
        }

        private void RefreshTexts()
        {
            if (_voiceValueText != null)
                _voiceValueText.text = $"＜  {VoiceName(GameLanguage.Current)}  ＞";
            if (_subtitleValueText != null)
                _subtitleValueText.text = $"＜  {SubtitleName(GameLanguage.Subtitle)}  ＞";
        }

        // 配音語言名稱跟著字幕語言翻譯
        private static string VoiceName(VoiceLanguage lang) => lang switch
        {
            VoiceLanguage.Taiwanese => GameLanguage.Pick("台語", "Taiwanese"),
            VoiceLanguage.English   => GameLanguage.Pick("英語", "English"),
            _ => lang.ToString(),
        };

        // 字幕語言名稱一律用該語言自己的寫法（業界慣例：看不懂目前語言的玩家也找得到自己的語言）
        private static string SubtitleName(SubtitleLanguage lang) => lang switch
        {
            SubtitleLanguage.TraditionalChinese => "繁體中文",
            SubtitleLanguage.English            => "English",
            _ => lang.ToString(),
        };

        // ── 反白 ──────────────────────────────────────────────────────

        private Text GetValueText(int row) => row == 0 ? _voiceValueText : _subtitleValueText;

        private void Select(int index)
        {
            if (index == _index) return;
            _index = index;
            RefreshHighlight();
        }

        private void RefreshHighlight()
        {
            for (int i = 0; i < RowCount; i++) SetHighlight(i, i == _index);
        }

        private void SetHighlight(int row, bool on)
        {
            var t = GetValueText(row);
            if (t == null) return;
            t.color = on ? _highlightColor : _normalColor;
            t.transform.localScale = on ? Vector3.one * SelectedScale : Vector3.one;
        }
    }
}
