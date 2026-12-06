using UnityEngine.InputSystem;

namespace PilgrimOfSin
{
    /// <summary>
    /// 共用的 Input System 查詢輔助方法：從 PlayerInput 判斷目前裝置 Scheme、
    /// 從 Action 找出該 Scheme 下實際綁定的 Control Path。
    /// 供 InputPromptUI、GlyphHighlightIcon 共用，避免重複實作。
    /// </summary>
    public static class InputBindingUtility
    {
        /// <summary>
        /// 取得目前要顯示的 ControlScheme 名稱（"Gamepad" 或 "Keyboard&Mouse"）。
        ///
        /// 不看 PlayerInput.currentControlScheme：鍵盤/滑鼠在 PlayerInputReader.OnEnable() 就會主動配對，
        /// 手把要等玩家按下才配對，所以玩家還沒摸手把前它會一路停在 "Keyboard&Mouse"，不代表玩家真的在用鍵盤。
        /// 改看 InputDeviceStyle（玩家最後實際操作的裝置；剛進遊戲時有接手把就先算手把）。
        /// playerInput 參數保留給舊呼叫端，已不使用。
        /// </summary>
        public static string GetCurrentScheme(PlayerInput playerInput)
            => InputDeviceStyle.Current == GlyphDevice.KeyboardMouse ? "Keyboard&Mouse" : "Gamepad";

        /// <summary>在指定 Action 裡找出屬於某個 ControlScheme group 的第一條非 Composite binding path。</summary>
        public static string FindBindingPath(InputAction action, string schemeGroup)
        {
            if (action == null || string.IsNullOrEmpty(schemeGroup)) return null;

            foreach (var binding in action.bindings)
            {
                if (binding.isComposite || string.IsNullOrEmpty(binding.effectivePath)) continue;
                if (string.IsNullOrEmpty(binding.groups)) continue;

                foreach (var group in binding.groups.Split(InputBinding.Separator))
                {
                    if (group != schemeGroup) continue;
                    // WASD 組合（移動）顯示成一張 WASD 圖，而不是只有第一個 W
                    if (binding.isPartOfComposite && IsWasd(binding.effectivePath)) return "<Keyboard>/wasd";
                    return binding.effectivePath;
                }
            }

            // 鏡頭旋轉的滑鼠部分由 CameraController 直接讀 Mouse.delta（沒放進 Action，否則會跟搖桿重複加），
            // 圖示這邊補回滑鼠圖
            if (action.name == "CameraRotate" && schemeGroup == "Keyboard&Mouse") return "<Mouse>/delta";
            // 選單返回在鍵盤上是 ESC（暫停鍵）：PausedState 收到 ESC 會先呼叫 ConsumeEscIfSubPanelOpen 關掉上一層。
            // 不把 ESC 綁進 MenuBack，否則同一下會同時觸發暫停＋返回而一次退兩層，所以只在圖示這邊補上
            if (action.name == "MenuBack" && schemeGroup == "Keyboard&Mouse") return "<Keyboard>/escape";
            return null;
        }

        private static bool IsWasd(string path)
        {
            switch (path.ToLowerInvariant())
            {
                case "<keyboard>/w": case "<keyboard>/a": case "<keyboard>/s": case "<keyboard>/d": return true;
                default: return false;
            }
        }
    }
}
