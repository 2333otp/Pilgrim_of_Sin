using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Audio;

namespace PilgrimOfSin
{
    /// <summary>
    /// 遊戲進度管理器（DontDestroyOnLoad 單例）。
    /// 統一管理：
    ///   - 存檔讀寫（JSON）
    ///   - Boss 通關記錄
    ///   - 音量設定（需在 Inspector 指定 AudioMixer）
    /// </summary>
    public class GameProgressManager : MonoBehaviour
    {
        public static GameProgressManager Instance { get; private set; }

        [Header("AudioMixer（需在 Inspector 指定）")]
        [SerializeField] private AudioMixer _audioMixer;

        private SaveData _data = new SaveData();
        private string SavePath => Path.Combine(Application.persistentDataPath, "save.json");

        /// <summary>
        /// 是否已有存檔（供主選單「繼續進度」按鈕判斷可用狀態）。
        /// 靜態方法：MainScene 尚未實例化 GameProgressManager 前也能呼叫。
        /// </summary>
        public static bool SaveFileExists()
            => File.Exists(Path.Combine(Application.persistentDataPath, "save.json"));

        // ── 生命週期 ─────────────────────────────────────────────────

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            DontDestroyOnLoad(gameObject);
            Load();
        }

        // ── Boss 通關記錄 ────────────────────────────────────────────

        public bool IsBossDefeated(SceneTransitionManager.BossType boss)
            => _data.defeatedBosses.Contains(boss.ToString());

        public void MarkBossDefeated(SceneTransitionManager.BossType boss)
        {
            string key = boss.ToString();
            if (!_data.defeatedBosses.Contains(key))
                _data.defeatedBosses.Add(key);
        }

        /// <summary>貪、嗔、癡三隻 Boss 是否皆已擊敗（供結局跑馬燈名單判斷觸發時機）。</summary>
        public bool AllBossesDefeated =>
            IsBossDefeated(SceneTransitionManager.BossType.Greed) &&
            IsBossDefeated(SceneTransitionManager.BossType.Wrath) &&
            IsBossDefeated(SceneTransitionManager.BossType.Foolish);

        /// <summary>回傳「已成功克服Ｘ、Ｙ之心魔」格式的文字（依字幕語言），供玩家狀態頁顯示。</summary>
        public string GetDefeatedBossesText()
        {
            if (_data.defeatedBosses.Count == 0)
                return GameLanguage.Pick("尚未克服任何心魔", "No inner demons overcome yet");

            var names = new List<string>();
            foreach (string b in _data.defeatedBosses)
            {
                switch (b)
                {
                    case "Greed":   names.Add(GameLanguage.Pick("貪", "Greed")); break;
                    case "Wrath":   names.Add(GameLanguage.Pick("嗔", "Anger")); break;
                    case "Foolish": names.Add(GameLanguage.Pick("癡", "Delusion")); break;
                }
            }
            return GameLanguage.Subtitle == SubtitleLanguage.English
                ? $"Inner demons overcome: {string.Join(", ", names)}"
                : $"已成功克服{string.Join("、", names)}之心魔";
        }

        // ── 音量存取 ─────────────────────────────────────────────────

        public float MasterVolume => _data.masterVolume;
        public float MusicVolume  => _data.musicVolume;
        public float SFXVolume    => _data.sfxVolume;

        public void SetMasterVolume(float value)
        {
            _data.masterVolume = value;
            ApplyMixerVolume("MasterVolume", value);
        }

        public void SetMusicVolume(float value)
        {
            _data.musicVolume = value;
            ApplyMixerVolume("MusicVolume", value);
        }

        public void SetSFXVolume(float value)
        {
            _data.sfxVolume = value;
            ApplyMixerVolume("SFXVolume", value);
        }

        public void ApplyAllVolumes()
        {
            ApplyMixerVolume("MasterVolume", _data.masterVolume);
            ApplyMixerVolume("MusicVolume",  _data.musicVolume);
            ApplyMixerVolume("SFXVolume",    _data.sfxVolume);
        }

        /// <summary>
        /// BGM 整體降多少 dB（音量滑桿 100% 時的實際音量）。音樂檔比配音大約 12 dB，不降會蓋過配音。
        /// 改這個值時，GameAudioMixer 的 Music 群組預設音量也要改成一樣（還沒有存檔時用的是那邊的值）。
        /// </summary>
        private const float MusicTrimDb = -12f;

        // Slider 值 0~1 轉換為 AudioMixer dB（-80 dB ~ 0 dB；音樂再加上 MusicTrimDb）
        private void ApplyMixerVolume(string exposedParam, float linearValue)
        {
            if (_audioMixer == null) return;
            float db = linearValue > 0.0001f ? Mathf.Log10(linearValue) * 20f : -80f;
            if (exposedParam == "MusicVolume") db = Mathf.Max(-80f, db + MusicTrimDb);
            _audioMixer.SetFloat(exposedParam, db);
        }

        // ── 存檔 / 讀檔 ─────────────────────────────────────────────

        public void Save()
        {
            File.WriteAllText(SavePath, JsonUtility.ToJson(_data, true));
        }

        private void Load()
        {
            if (!File.Exists(SavePath)) return;
            try
            {
                _data = JsonUtility.FromJson<SaveData>(File.ReadAllText(SavePath));
                ApplyAllVolumes();
            }
            catch
            {
                _data = new SaveData();
                Debug.LogWarning("[GameProgress] 存檔讀取失敗，使用預設值");
            }
        }
    }
}
