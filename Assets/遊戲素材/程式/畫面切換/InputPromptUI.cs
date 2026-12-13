using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace PilgrimOfSin
{
    /// <summary>
    /// 操作提示 UI：文字 + 依目前輸入裝置(手把/鍵盤)自動換圖的按鍵圖示。
    /// 圖示格的位置、大小固定（見 Prefab 的 RectTransform + LayoutElement），
    /// 只有裡面的 Sprite 依裝置與 Action 目前實際綁定的按鍵而變動。
    ///
    /// 【使用方式】
    ///   掛在提示 UI 的根物件上，Inspector 指定 _glyphDatabase（專案共用同一份），
    ///   再呼叫 SetData(InputPromptData) 指定要顯示哪一則提示。
    /// </summary>
    public class InputPromptUI : MonoBehaviour
    {
        [Header("資料")]
        [SerializeField] private InputPromptData _data;
        [SerializeField] private InputGlyphDatabase _glyphDatabase;

        [Header("元件參照")]
        [SerializeField] private TMP_Text _text;
        [SerializeField] private Image _iconImage;
        [SerializeField] private PlayerInput _playerInput;

        private GlyphDevice _lastDevice;

        private void OnEnable()
        {
            if (_playerInput == null)
                _playerInput = FindFirstObjectByType<PlayerInput>();

            _lastDevice = InputDeviceStyle.Current;
            GameLanguage.SubtitleChanged += OnSubtitleChanged;
            Refresh();
        }

        private void OnDisable() => GameLanguage.SubtitleChanged -= OnSubtitleChanged;

        // 字幕語言切換時，提示文字跟著換（例如「返回」→「Back」）
        private void OnSubtitleChanged(SubtitleLanguage _) => Refresh();

        private void Update()
        {
            // 玩家隨時可能換裝置（PS / Xbox / Switch / 鍵鼠），用輪詢比訂閱事件簡單可靠
            var device = InputDeviceStyle.Current;
            if (device != _lastDevice)
            {
                _lastDevice = device;
                Refresh();
            }
        }

        /// <summary>切換這個提示 UI 要顯示的內容。</summary>
        public void SetData(InputPromptData data)
        {
            _data = data;
            Refresh();
        }

        private void Refresh()
        {
            if (_data == null) return;

            if (_text != null) _text.text = _data.PromptText;

            Sprite icon = ResolveIcon();
            if (_iconImage != null)
            {
                _iconImage.sprite = icon;
                _iconImage.enabled = icon != null;
            }
            AvoidOverlapOnKeyboard();
        }

        // 選單底部的「↑↓」「←→」提示：第一顆圖（Icon_First）不參與排版，刻意跟下一顆交錯疊放，
        // 讓 PS 的兩個三角形卡在一起。鍵盤的方向鍵是方形鍵帽，疊放會互相蓋住，所以鍵鼠時改排在下一顆的左邊。
        private const float KeyboardIconGap = 6f;
        private bool _hasOriginalPos;
        private Vector2 _originalPos;

        private void AvoidOverlapOnKeyboard()
        {
            if (_iconImage == null || _iconImage.gameObject != gameObject) return;
            var le = GetComponent<LayoutElement>();
            if (le == null || !le.ignoreLayout) return;

            var rt = (RectTransform)transform;
            if (!_hasOriginalPos) { _originalPos = rt.anchoredPosition; _hasOriginalPos = true; }

            RectTransform next = null;
            var parent = rt.parent;
            for (int i = rt.GetSiblingIndex() + 1; parent != null && i < parent.childCount; i++)
            {
                var c = parent.GetChild(i);
                var cle = c.GetComponent<LayoutElement>();
                if (c.GetComponent<Image>() != null && (cle == null || !cle.ignoreLayout)) { next = (RectTransform)c; break; }
            }

            if (next == null || InputDeviceStyle.Current != GlyphDevice.KeyboardMouse)
            {
                rt.anchoredPosition = _originalPos;
                return;
            }
            // 排版群組可能還沒算好下一顆的位置，先強制算一次
            if (parent is RectTransform prt) LayoutRebuilder.ForceRebuildLayoutImmediate(prt);
            float nextLeft = next.anchoredPosition.x - next.rect.width * next.pivot.x;
            float x = nextLeft - KeyboardIconGap - rt.rect.width * (1f - rt.pivot.x);
            rt.anchoredPosition = new Vector2(x, _originalPos.y);
        }

        private Sprite ResolveIcon()
        {
            var action = _data.Action != null ? _data.Action.action : null;
            if (action == null || _glyphDatabase == null) return null;

            string scheme = InputBindingUtility.GetCurrentScheme(_playerInput);
            string path = InputBindingUtility.FindBindingPath(action, scheme);
            return path == null ? null : _glyphDatabase.GetSprite(path);
        }
    }
}
