using UnityEngine;
using UnityEngine.InputSystem;

namespace PilgrimOfSin
{
    /// <summary>
    /// 單一操作提示的資料：提示文字 + 要顯示哪個 Input Action 的按鍵圖示。
    /// 圖示本身不存在這裡，而是由 InputPromptUI 在執行期依目前裝置(手把/鍵盤)
    /// 查詢這個 Action 實際綁定的按鍵，再到 InputGlyphDatabase 換成對應 Sprite。
    /// </summary>
    [CreateAssetMenu(fileName = "InputPromptData", menuName = "Pilgrim of Sin/UI/操作提示資料 (InputPromptData)")]
    public class InputPromptData : ScriptableObject
    {
        [Tooltip("提示文字，例如「撿取錢袋」「攻擊」")]
        [SerializeField] private string _promptText;

        [Tooltip("英文提示文字（字幕語言選 English 時顯示）。留空就顯示中文。")]
        [SerializeField] private string _promptTextEnglish;

        [Tooltip("這個提示對應 PlayerInputActions 裡的哪個 Action，按鍵圖示會依此 Action 目前的實際綁定自動決定")]
        [SerializeField] private InputActionReference _action;

        /// <summary>依目前字幕語言（GameLanguage.Subtitle）回傳對應的提示文字。</summary>
        public string PromptText => GameLanguage.Pick(_promptText, _promptTextEnglish);
        public InputActionReference Action => _action;
    }
}
