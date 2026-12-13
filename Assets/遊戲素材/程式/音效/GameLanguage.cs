using System;
using UnityEngine;

namespace PilgrimOfSin
{
    /// <summary>配音語言。要加新語言就在這裡加一項，並在 PlayerActionEntry 補對應的配音清單。</summary>
    public enum VoiceLanguage
    {
        Taiwanese = 0,
        English = 1,
    }

    /// <summary>字幕／介面文字語言。要加新語言就在這裡加一項，並在 LocalizedText、GameLanguage.Pick 補對應欄位。</summary>
    public enum SubtitleLanguage
    {
        TraditionalChinese = 0,
        English = 1,
    }

    /// <summary>
    /// 全域語言設定，分成兩個獨立選項（玩家可以台語配音＋英文字幕，任意搭配）：
    ///   Current  → 配音語言（台語／英語），招式語音播放時讀這個
    ///   Subtitle → 字幕／介面文字語言（繁中／English），LocalizedText 會自動跟著換字
    /// 都用 PlayerPrefs 記住，下次開遊戲沿用。玩家在設置選單「語言設置」頁（LanguageSettingsPanel）切換。
    /// </summary>
    public static class GameLanguage
    {
        private const string VoicePrefsKey = "GameLanguage";        // 沿用舊 key，已存的配音設定不會跑掉
        private const string SubtitlePrefsKey = "SubtitleLanguage";
        private const VoiceLanguage DefaultVoice = VoiceLanguage.Taiwanese;
        private const SubtitleLanguage DefaultSubtitle = SubtitleLanguage.TraditionalChinese;

        private static VoiceLanguage? _current;
        private static SubtitleLanguage? _subtitle;

        /// <summary>配音語言被切換時觸發（參數是新語言）。</summary>
        public static event Action<VoiceLanguage> Changed;

        /// <summary>字幕語言被切換時觸發（參數是新語言）。</summary>
        public static event Action<SubtitleLanguage> SubtitleChanged;

        /// <summary>目前配音語言。</summary>
        public static VoiceLanguage Current
        {
            get
            {
                if (_current == null)
                {
                    int saved = PlayerPrefs.GetInt(VoicePrefsKey, (int)DefaultVoice);
                    _current = Enum.IsDefined(typeof(VoiceLanguage), saved) ? (VoiceLanguage)saved : DefaultVoice;
                }
                return _current.Value;
            }
            set
            {
                if (_current == value) return;
                _current = value;
                PlayerPrefs.SetInt(VoicePrefsKey, (int)value);
                PlayerPrefs.Save();
                Changed?.Invoke(value);
            }
        }

        /// <summary>目前字幕／介面文字語言。</summary>
        public static SubtitleLanguage Subtitle
        {
            get
            {
                if (_subtitle == null)
                {
                    int saved = PlayerPrefs.GetInt(SubtitlePrefsKey, (int)DefaultSubtitle);
                    _subtitle = Enum.IsDefined(typeof(SubtitleLanguage), saved) ? (SubtitleLanguage)saved : DefaultSubtitle;
                }
                return _subtitle.Value;
            }
            set
            {
                if (_subtitle == value) return;
                _subtitle = value;
                PlayerPrefs.SetInt(SubtitlePrefsKey, (int)value);
                PlayerPrefs.Save();
                SubtitleChanged?.Invoke(value);
            }
        }

        /// <summary>
        /// 程式裡動態組出來的文字用這個挑語言，例如 GameLanguage.Pick("擊敗貪", "Greed Defeated")。
        /// 英文留空時退回中文，翻譯還沒補齊也不會出現空白。
        /// 注意：用 Pick 設的文字不會自己跟著切換，需要的話訂閱 SubtitleChanged 重新設一次。
        /// </summary>
        public static string Pick(string zhTW, string en)
            => Subtitle == SubtitleLanguage.English && !string.IsNullOrEmpty(en) ? en : zhTW;

        // 關閉 Domain Reload 進 Play Mode 時，靜態變數不會自動清掉，要手動重置。
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _current = null;
            _subtitle = null;
            Changed = null;
            SubtitleChanged = null;
        }
    }
}
