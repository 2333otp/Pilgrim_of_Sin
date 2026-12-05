using System;
using System.Collections.Generic;
using UnityEngine;

namespace PilgrimOfSin
{
    /// <summary>
    /// 輸入圖示資料庫：把 Input System 的 Control Path（例如 &lt;Gamepad&gt;/buttonSouth、
    /// &lt;Keyboard&gt;/space）對應到實際要顯示的按鍵圖示。
    ///
    /// · 手把清單 = PS 圖示，也是 Xbox / Switch 的後備：Xbox、Switch 清單只要填「長得不一樣」的鍵
    ///   （圖形鍵、肩鍵、選單鍵），十字鍵、搖桿這類通用造型留給 PS 清單即可。
    /// · 要顯示哪一套由 InputDeviceStyle（玩家最後操作的裝置）決定。
    /// · 注意 Input System 是用「位置」命名：buttonSouth（下面那顆）在 Xbox 是 A、在 Switch 是 B。
    /// · 除了真正的綁定路徑，也可以填自訂的組合鍵名稱給引導用，例如 &lt;Keyboard&gt;/wasd、&lt;Gamepad&gt;/dpad、&lt;Mouse&gt;/delta。
    /// </summary>
    [CreateAssetMenu(fileName = "InputGlyphDatabase", menuName = "Pilgrim of Sin/UI/輸入圖示資料庫 (InputGlyphDatabase)")]
    public class InputGlyphDatabase : ScriptableObject
    {
        [Serializable]
        public class GlyphEntry
        {
            [Tooltip("Input System 的 Control Path，例如 <Gamepad>/buttonSouth")]
            public string controlPath;
            public Sprite sprite;

            [Tooltip("按下時要顯示的圖（例如桃紅色高亮版），沒有的話留空即可")]
            public Sprite pressedSprite;
        }

        [Header("手把按鍵圖示（PS，也是 Xbox / Switch 沒填的鍵的後備）")]
        [SerializeField] private List<GlyphEntry> _gamepadEntries = new List<GlyphEntry>();

        [Header("Xbox 手把（只填跟 PS 不一樣的鍵）")]
        [SerializeField] private List<GlyphEntry> _xboxEntries = new List<GlyphEntry>();

        [Header("Switch 手把（只填跟 PS 不一樣的鍵）")]
        [SerializeField] private List<GlyphEntry> _switchEntries = new List<GlyphEntry>();

        [Header("鍵盤 / 滑鼠按鍵圖示")]
        [SerializeField] private List<GlyphEntry> _keyboardEntries = new List<GlyphEntry>();

        /// <summary>依玩家目前的裝置取圖。</summary>
        public Sprite GetSprite(string controlPath) => GetSprite(controlPath, InputDeviceStyle.Current, false);

        /// <summary>取得按下時的高亮圖示；沒有設定的話 fallback 回一般圖示。</summary>
        public Sprite GetPressedSprite(string controlPath) => GetSprite(controlPath, InputDeviceStyle.Current, true);

        /// <summary>
        /// 指定裝置取圖。fallbackToPlayStation = false 時，Xbox / Switch 清單沒有這個鍵就回傳 null
        /// （給「PS 版本自己另外有圖」的地方用，例如引導面板）。
        /// </summary>
        public Sprite GetSprite(string controlPath, GlyphDevice device, bool pressed, bool fallbackToPlayStation = true)
        {
            var entry = FindEntry(controlPath, device, fallbackToPlayStation);
            if (entry == null) return null;
            return pressed && entry.pressedSprite != null ? entry.pressedSprite : entry.sprite;
        }

        public GlyphEntry FindEntry(string controlPath, GlyphDevice device, bool fallbackToPlayStation = true)
        {
            if (string.IsNullOrEmpty(controlPath)) return null;

            GlyphEntry e = null;
            if (device == GlyphDevice.Xbox) e = Find(_xboxEntries, controlPath);
            else if (device == GlyphDevice.Switch) e = Find(_switchEntries, controlPath);
            if (e != null) return e;

            bool isPadFamily = device == GlyphDevice.Xbox || device == GlyphDevice.Switch;
            if (isPadFamily && !fallbackToPlayStation && controlPath.StartsWith("<Gamepad>", StringComparison.OrdinalIgnoreCase))
                return null;

            return Find(_gamepadEntries, controlPath) ?? Find(_keyboardEntries, controlPath);
        }

        private static GlyphEntry Find(List<GlyphEntry> entries, string controlPath)
        {
            foreach (var entry in entries)
                if (string.Equals(entry.controlPath, controlPath, StringComparison.OrdinalIgnoreCase))
                    return entry;
            return null;
        }
    }
}
