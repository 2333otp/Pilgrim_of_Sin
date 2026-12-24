namespace PilgrimOfSin.StateMachine
{
    /// <summary>
    /// 武器鎖：鎖住的武器在遊戲中切換不過去，武器欄圖示變暗。
    ///
    /// 目前四把都解鎖，其中兩把是暫時的，換上新動畫後測試用；要再鎖回去就改回 true：
    ///   3 畫刀   2026-12-19 暫時解鎖
    ///   4 調色盤 2026-12-20 暫時解鎖
    /// 原本 2026-12-01 因產能不夠，兩把一起鎖住。
    /// 要解鎖：把下面對應的 true 改成 false 就好，切換武器和武器欄都讀這裡。
    /// 只影響遊戲中的切換；暫停選單的武器介紹、Editor 工具不受影響。
    /// </summary>
    public static class WeaponLock
    {
        //                                   （未用）  鉛筆   水彩筆  畫刀   調色盤
        private static readonly bool[] Locked = { false, false, false, false, false };

        /// <summary>武器編號 1~4。超出範圍的一律當作鎖住。</summary>
        public static bool IsLocked(int weaponIndex)
            => weaponIndex < 1 || weaponIndex >= Locked.Length || Locked[weaponIndex];
    }
}
