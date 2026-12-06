using UnityEditor;
using UnityEngine;

namespace PilgrimOfSin.EditorTools
{
    /// <summary>
    /// 存檔相關的 Editor 選單。
    /// 存檔 save.json 放在 Application.persistentDataPath，
    /// 目前是 C:\Users\<使用者>\AppData\LocalLow\DefaultCompany\Pilgrim_of_Sin
    /// （中間那層是 Player Settings 的公司名稱，改了公司名稱存檔位置也會跟著換）。
    /// </summary>
    public static class SaveFolderMenu
    {
        private const string Root = "PilgrimOfSin/存檔/";

        [MenuItem(Root + "開啟存檔資料夾")]
        private static void OpenSaveFolder()
        {
            // 有存檔就直接打開資料夾並選取 save.json；還沒存過檔就單純打開資料夾
            if (System.IO.File.Exists(SavePath)) EditorUtility.RevealInFinder(SavePath);
            else Application.OpenURL("file:///" + Application.persistentDataPath);
        }

        private static string SavePath => System.IO.Path.Combine(Application.persistentDataPath, "save.json");

        /// <summary>
        /// 刪掉 save.json，下次進遊戲就是全新進度（Boss 全部未打倒、音量回預設）。
        /// 只刪正式存檔：畫面震動、手把震動、語言是存在 PlayerPrefs，不受影響；
        /// 結局流程測試的備份檔 save.test_backup.json 也不動。
        /// </summary>
        [MenuItem(Root + "清空存檔", priority = 20)]
        private static void ClearSave()
        {
            if (!EditorUtility.DisplayDialog("清空存檔",
                    "確定要刪除存檔嗎？\n\n打倒 Boss 的紀錄和音量設定都會清掉，刪了就救不回來。",
                    "刪除", "取消"))
                return;

            System.IO.File.Delete(SavePath);
            Debug.Log("[存檔] 已清空存檔：" + SavePath);
        }

        // 遊戲執行中不能清：記憶體裡還留著舊進度，之後一存檔又會整份寫回去，等於沒清
        [MenuItem(Root + "清空存檔", true)]
        private static bool ClearSaveValidate() => !EditorApplication.isPlaying && System.IO.File.Exists(SavePath);
    }
}
