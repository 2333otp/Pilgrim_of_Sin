namespace PilgrimOfSin.StateMachine
{
    /// <summary>
    /// 武器鎖：鎖住的武器在遊戲中切換不過去，武器欄圖示變暗。
    ///
    /// 目前鎖住 3 畫刀、4 調色盤（2026-12-01 決定）：產能不夠，這階段先專心做鉛筆和水彩筆，
    /// 畫刀和調色盤的動畫、出招表、命中區間都還沒整理好，不讓玩家拿到半成品。
    /// 要解鎖：把下面對應的 true 改成 false 就好，切換武器和武器欄都讀這裡。
    /// 只影響遊戲中的切換；暫停選單的武器介紹、Editor 工具不受影響。
    /// </summary>
    public static class WeaponLock
    {
        //                                   （未用）  鉛筆   水彩筆  畫刀   調色盤
        private static readonly bool[] Locked = { false, false, false, true,  true };

        /// <summary>武器編號 1~4。超出範圍的一律當作鎖住。</summary>
        public static bool IsLocked(int weaponIndex)
            => weaponIndex < 1 || weaponIndex >= Locked.Length || Locked[weaponIndex];
    }
}
