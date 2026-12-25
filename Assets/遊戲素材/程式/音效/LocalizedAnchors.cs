using UnityEngine;

namespace PilgrimOfSin
{
    /// <summary>
    /// 依字幕語言切換 RectTransform 的錨點位置。
    /// 用在疊在圖片上的 UI（例如機制說明圖上的按鍵圖示）：中文圖和英文圖的字長度不同，
    /// 圖示要接在字後面，所以每種語言各記一組位置。
    ///
    /// 中文位置 = 物件在 prefab 裡原本的錨點（Awake 時記下來），只需要填英文那組。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RectTransform))]
    public class LocalizedAnchors : MonoBehaviour
    {
        [Tooltip("字幕選 English 時的 Anchor Min（0～1，左下角為 0,0）")]
        [SerializeField] private Vector2 _englishAnchorMin;
        [Tooltip("字幕選 English 時的 Anchor Max（0～1）")]
        [SerializeField] private Vector2 _englishAnchorMax;

        private RectTransform _rect;
        private Vector2 _zhMin, _zhMax;
        private bool _captured;

        private void Awake() => Capture();

        private void Capture()
        {
            if (_captured) return;
            _rect = (RectTransform)transform;
            _zhMin = _rect.anchorMin;
            _zhMax = _rect.anchorMax;
            _captured = true;
        }

        private void OnEnable()
        {
            Capture();
            GameLanguage.SubtitleChanged += OnSubtitleChanged;
            Apply();
        }

        private void OnDisable() => GameLanguage.SubtitleChanged -= OnSubtitleChanged;

        private void OnSubtitleChanged(SubtitleLanguage _) => Apply();

        private void Apply()
        {
            bool en = GameLanguage.Subtitle == SubtitleLanguage.English;
            _rect.anchorMin = en ? _englishAnchorMin : _zhMin;
            _rect.anchorMax = en ? _englishAnchorMax : _zhMax;
        }

#if UNITY_EDITOR
        // 掛上元件時先帶入目前位置，只要微調英文那組
        private void Reset()
        {
            var r = (RectTransform)transform;
            _englishAnchorMin = r.anchorMin;
            _englishAnchorMax = r.anchorMax;
        }
#endif
    }
}
