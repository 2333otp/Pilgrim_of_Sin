using TMPro;
using UnityEngine;

namespace PilgrimOfSin
{
    /// <summary>「操作說明」總覽清單的單一行：固定寬度文字 + 對齊同一條線的按鍵圖示。</summary>
    public class ControlsSummaryRowUI : MonoBehaviour
    {
        [SerializeField] private TMP_Text _label;
        [SerializeField] private GlyphHighlightIcon _icon;

        private ControlsSummaryData.Entry _entry;

        public void SetData(ControlsSummaryData.Entry entry, InputGlyphDatabase glyphDatabase)
        {
            _entry = entry;
            if (_label != null && !_label.enableAutoSizing)
            {
                // 文字欄寬度固定：英文比較長，放不下就自動縮小（中文本來就放得下，不受影響）
                _label.fontSizeMax = _label.fontSize;
                _label.fontSizeMin = _label.fontSize * 0.5f;
                _label.enableAutoSizing = true;
            }
            RefreshLabel();
            if (_icon != null)
            {
                _icon.Setup(entry.action, glyphDatabase);
                _icon.transform.localScale = Vector3.one * (entry.iconScale > 0 ? entry.iconScale : 1f);
            }
        }

        // 清單只在第一次打開時生成一次，所以切換字幕語言後要自己更新文字
        private void OnEnable()
        {
            GameLanguage.SubtitleChanged += OnSubtitleChanged;
            RefreshLabel();
        }

        private void OnDisable() => GameLanguage.SubtitleChanged -= OnSubtitleChanged;

        private void OnSubtitleChanged(SubtitleLanguage _) => RefreshLabel();

        private void RefreshLabel()
        {
            if (_label != null && _entry != null) _label.text = _entry.LabelText;
        }
    }
}
