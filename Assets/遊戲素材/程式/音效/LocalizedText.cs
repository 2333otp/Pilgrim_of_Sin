using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace PilgrimOfSin
{
    /// <summary>
    /// 多語系文字：掛在有 Text（舊版 UI）或 TextMeshPro 的物件上，填好各語言的字，
    /// 會依 GameLanguage.Subtitle 自動顯示對應語言，玩家在設置選單切換時即時更新。
    ///
    /// 英文欄位留空時顯示中文，所以可以先掛上去、翻譯之後再慢慢補。
    /// 文字是程式動態產生的（例如血量數字），請改用 GameLanguage.Pick()，不要掛這個元件。
    /// </summary>
    [DisallowMultipleComponent]
    public class LocalizedText : MonoBehaviour
    {
        [TextArea(1, 4)]
        [SerializeField] private string _traditionalChinese;
        [TextArea(1, 4)]
        [SerializeField] private string _english;

        private Text _text;
        private TMP_Text _tmp;

        private void Awake()
        {
            _text = GetComponent<Text>();
            _tmp = GetComponent<TMP_Text>();

            // 中文欄位沒填 → 直接拿物件上原本的字當中文，掛上去就不用再打一次
            if (string.IsNullOrEmpty(_traditionalChinese))
                _traditionalChinese = _tmp != null ? _tmp.text : _text != null ? _text.text : string.Empty;
        }

        private void OnEnable()
        {
            GameLanguage.SubtitleChanged += OnSubtitleChanged;
            Apply();
        }

        private void OnDisable() => GameLanguage.SubtitleChanged -= OnSubtitleChanged;

        private void OnSubtitleChanged(SubtitleLanguage _) => Apply();

        /// <summary>程式需要換字時（例如同一個標題要顯示不同內容）呼叫，會立刻用目前語言更新。</summary>
        public void SetTexts(string traditionalChinese, string english)
        {
            _traditionalChinese = traditionalChinese;
            _english = english;
            Apply();
        }

        private void Apply()
        {
            string s = GameLanguage.Pick(_traditionalChinese, _english);
            if (_tmp != null) _tmp.text = s;
            else if (_text != null) _text.text = s;
        }

#if UNITY_EDITOR
        // 編輯器裡掛上元件時自動把現有文字帶進中文欄位
        private void Reset()
        {
            var tmp = GetComponent<TMP_Text>();
            var text = GetComponent<Text>();
            _traditionalChinese = tmp != null ? tmp.text : text != null ? text.text : string.Empty;
        }
#endif
    }
}
