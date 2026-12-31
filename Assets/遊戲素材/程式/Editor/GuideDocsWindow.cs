using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace PilgrimOfSin.EditorTools
{
    /// <summary>
    /// 選單「PilgrimOfSin/文件指引」：在 Unity 裡直接看專案根目錄的 .md 文件，不用另外裝軟體。
    /// 左側清單會自動列出根目錄所有 .md；選單上的捷徑要在下面手動加一條 MenuItem。
    /// 只能看，不能改；要改按右上角「用程式編輯器打開」。
    /// 支援文件裡有用到的 Markdown：標題、清單、表格、引用、程式碼區塊、分隔線、粗體、行內程式碼。
    /// </summary>
    public class GuideDocsWindow : EditorWindow
    {
        private const string Root = "PilgrimOfSin/文件指引/";
        private const int Priority = 2000;   // 排在選單最下面，自成一組

        [MenuItem(Root + "SO 設定檔指引", priority = Priority)]
        private static void OpenSo() => Open("SO設定檔指引.md");

        [MenuItem(Root + "連段出招表", priority = Priority + 1)]
        private static void OpenCombo() => Open("連段出招表.md");

        [MenuItem(Root + "打擊感調整備忘", priority = Priority + 2)]
        private static void OpenHitFeedback() => Open("打擊感調整備忘.md");

        [MenuItem(Root + "多語系總表", priority = Priority + 3)]
        private static void OpenLocalization() => Open("多語系總表.md");

        [MenuItem(Root + "企劃與實作差異", priority = Priority + 4)]
        private static void OpenDesignDiff() => Open("企劃與實作差異.md");

        [SerializeField] private string _file;

        private ScrollView _list, _content;
        private Label _title;

        private static string ProjectRoot => Path.GetDirectoryName(Application.dataPath);

        public static void Open(string file)
        {
            var w = GetWindow<GuideDocsWindow>("文件指引");
            w.minSize = new Vector2(560f, 320f);
            w.Show();
            w.Load(file);
        }

        private void CreateGUI()
        {
            var bar = new VisualElement();
            bar.style.flexDirection = FlexDirection.Row;
            bar.style.alignItems = Align.Center;
            bar.style.flexShrink = 0f;
            Pad(bar, 4f, 8f);
            _title = new Label();
            _title.style.flexGrow = 1f;
            _title.style.unityFontStyleAndWeight = FontStyle.Bold;
            bar.Add(_title);
            bar.Add(new Button(() => Load(_file)) { text = "重新讀取" });
            bar.Add(new Button(OpenInEditor) { text = "用程式編輯器打開" });
            bar.Add(new Button(() => EditorUtility.RevealInFinder(FullPath(_file))) { text = "在檔案總管顯示" });
            rootVisualElement.Add(bar);

            var body = new VisualElement();
            body.style.flexDirection = FlexDirection.Row;
            body.style.flexGrow = 1f;
            rootVisualElement.Add(body);

            _list = new ScrollView();
            _list.style.width = 170f;
            _list.style.flexShrink = 0f;
            _list.style.borderRightWidth = 1f;
            _list.style.borderRightColor = LineColor;
            body.Add(_list);

            _content = new ScrollView(ScrollViewMode.Vertical);
            _content.style.flexGrow = 1f;
            _content.style.flexBasis = 0f;
            Pad(_content.contentContainer, 10f, 18f);
            body.Add(_content);

            // 重新編譯後視窗會重建，接著看原本那一份
            Load(_file);
        }

        private static string FullPath(string file) => Path.Combine(ProjectRoot, file ?? "");

        private void OpenInEditor()
        {
            string path = FullPath(_file);
            if (File.Exists(path)) UnityEditorInternal.InternalEditorUtility.OpenFileAtLineExternal(path, 1);
        }

        private void Load(string file)
        {
            var files = Directory.GetFiles(ProjectRoot, "*.md").Select(Path.GetFileName).OrderBy(f => f).ToList();
            if (string.IsNullOrEmpty(file)) file = files.FirstOrDefault();
            _file = file;
            if (_content == null) return;   // CreateGUI 還沒跑，它最後會自己再讀一次

            _list.Clear();
            foreach (var f in files)
            {
                string target = f;
                var b = new Button(() => Load(target)) { text = Path.GetFileNameWithoutExtension(f) };
                b.style.unityTextAlign = TextAnchor.MiddleLeft;
                b.style.whiteSpace = WhiteSpace.Normal;
                if (f == file) b.style.unityFontStyleAndWeight = FontStyle.Bold;
                _list.Add(b);
            }

            _content.Clear();
            _content.scrollOffset = Vector2.zero;
            _title.text = Path.GetFileNameWithoutExtension(file ?? "");
            string path = FullPath(file);
            if (string.IsNullOrEmpty(file) || !File.Exists(path))
            {
                _content.Add(new HelpBox($"在專案根目錄找不到「{file}」，可能被改名或移走了。", HelpBoxMessageType.Warning));
                return;
            }
            Render(File.ReadAllLines(path), _content);
        }

        // ── Markdown → UI ────────────────────────────────────────────

        private static Color LineColor => EditorGUIUtility.isProSkin ? new Color(1f, 1f, 1f, 0.15f) : new Color(0f, 0f, 0f, 0.2f);
        private static Color BoxColor => EditorGUIUtility.isProSkin ? new Color(1f, 1f, 1f, 0.05f) : new Color(0f, 0f, 0f, 0.05f);
        private static string CodeColor => EditorGUIUtility.isProSkin ? "#E8B86D" : "#8A4B00";

        private static readonly Regex Heading = new Regex(@"^(#{1,6})\s+(.*)$");
        private static readonly Regex ListItem = new Regex(@"^(\s*)([-*+]|\d+\.)\s+(.*)$");
        private static readonly Regex Rule = new Regex(@"^\s*(-{3,}|\*{3,})\s*$");
        private static readonly Regex TableDivider = new Regex(@"^\s*\|?\s*:?-+:?\s*(\|\s*:?-+:?\s*)*\|?\s*$");

        private static Font _monoFont;
        /// <summary>中文剛好是英文兩倍寬的字型，文字圖才對得齊。</summary>
        private static Font MonoFont => _monoFont ? _monoFont
            : _monoFont = Font.CreateDynamicFontFromOSFont(new[] { "MingLiU", "MS Gothic", "Consolas" }, 13);

        private static void Render(string[] lines, VisualElement root)
        {
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                if (string.IsNullOrWhiteSpace(line)) continue;

                if (line.TrimStart().StartsWith("```"))
                {
                    var code = new List<string>();
                    for (i++; i < lines.Length && !lines[i].TrimStart().StartsWith("```"); i++) code.Add(lines[i]);
                    var text = Text(Escape(string.Join("\n", code)), 13);
                    text.style.whiteSpace = WhiteSpace.Pre;   // 出招圖靠空白對齊，不能換行也不能吃掉空白
                    text.style.unityFontDefinition = FontDefinition.FromFont(MonoFont);
                    var box = new ScrollView(ScrollViewMode.Horizontal);
                    box.style.backgroundColor = BoxColor;
                    box.style.marginTop = box.style.marginBottom = 4f;
                    Pad(box, 6f, 8f);
                    box.Add(text);
                    root.Add(box);
                    continue;
                }

                var h = Heading.Match(line);
                if (h.Success)
                {
                    int level = h.Groups[1].Length;
                    var label = Text(Inline(h.Groups[2].Value), level == 1 ? 21 : level == 2 ? 17 : 14);
                    label.style.unityFontStyleAndWeight = FontStyle.Bold;
                    label.style.marginTop = level <= 2 ? 14f : 10f;
                    root.Add(label);
                    continue;
                }

                if (Rule.IsMatch(line))
                {
                    var hr = new VisualElement();
                    hr.style.height = 1f;
                    hr.style.backgroundColor = LineColor;
                    hr.style.marginTop = hr.style.marginBottom = 8f;
                    root.Add(hr);
                    continue;
                }

                if (line.Contains("|") && i + 1 < lines.Length && lines[i + 1].Contains("|") && TableDivider.IsMatch(lines[i + 1]))
                {
                    var rows = new List<string[]> { Cells(line) };
                    for (i += 2; i < lines.Length && lines[i].Contains("|"); i++) rows.Add(Cells(lines[i]));
                    i--;
                    root.Add(Table(rows));
                    continue;
                }

                if (line.TrimStart().StartsWith(">"))
                {
                    var quote = new List<string>();
                    for (; i < lines.Length && lines[i].TrimStart().StartsWith(">"); i++)
                    {
                        string q = lines[i].TrimStart().Substring(1);
                        quote.Add(q.StartsWith(" ") ? q.Substring(1) : q);
                    }
                    i--;
                    var box = new VisualElement();
                    box.style.marginTop = box.style.marginBottom = 4f;
                    Render(quote.ToArray(), box);   // 引用裡面也可能有清單、表格
                    box.style.backgroundColor = BoxColor;
                    box.style.borderLeftWidth = 3f;
                    box.style.borderLeftColor = LineColor;
                    Pad(box, 6f, 8f);
                    root.Add(box);
                    continue;
                }

                var item = ListItem.Match(line);
                if (item.Success)
                {
                    var row = new VisualElement();
                    row.style.flexDirection = FlexDirection.Row;
                    row.style.marginLeft = 6f + item.Groups[1].Value.Replace("\t", "  ").Length * 8f;
                    string mark = item.Groups[2].Value;
                    var bullet = Text(char.IsDigit(mark[0]) ? mark : "•", 12);
                    bullet.style.width = 20f;
                    bullet.style.flexShrink = 0f;
                    var text = Text(Inline(item.Groups[3].Value), 12);
                    text.style.flexGrow = 1f;
                    text.style.flexBasis = 0f;
                    row.Add(bullet);
                    row.Add(text);
                    root.Add(row);
                    continue;
                }

                root.Add(Text(Inline(line.Trim()), 12));
            }
        }

        private static VisualElement Table(List<string[]> rows)
        {
            int columns = rows.Max(r => r.Length);
            // 欄寬照內容長度分配，太短或太長的都收斂一點
            var weight = new float[columns];
            for (int c = 0; c < columns; c++)
                weight[c] = Mathf.Clamp(rows.Max(r => c < r.Length ? r[c].Length : 0), 5, 36);

            var table = new VisualElement();
            table.style.marginTop = table.style.marginBottom = 6f;
            table.style.borderTopWidth = table.style.borderLeftWidth = 1f;
            table.style.borderTopColor = table.style.borderLeftColor = LineColor;
            for (int r = 0; r < rows.Count; r++)
            {
                var row = new VisualElement();
                row.style.flexDirection = FlexDirection.Row;
                if (r == 0) row.style.backgroundColor = BoxColor;
                for (int c = 0; c < columns; c++)
                {
                    var cell = Text(Inline(c < rows[r].Length ? rows[r][c] : ""), 12);
                    cell.style.flexGrow = weight[c];
                    cell.style.flexBasis = 0f;
                    cell.style.marginTop = cell.style.marginBottom = 0f;
                    cell.style.borderRightWidth = cell.style.borderBottomWidth = 1f;
                    cell.style.borderRightColor = cell.style.borderBottomColor = LineColor;
                    if (r == 0) cell.style.unityFontStyleAndWeight = FontStyle.Bold;
                    Pad(cell, 4f, 6f);
                    row.Add(cell);
                }
                table.Add(row);
            }
            return table;
        }

        private static string[] Cells(string line)
        {
            line = line.Trim();
            if (line.StartsWith("|")) line = line.Substring(1);
            if (line.EndsWith("|") && !line.EndsWith("\\|")) line = line.Substring(0, line.Length - 1);
            return Regex.Split(line, @"(?<!\\)\|").Select(c => c.Trim().Replace("\\|", "|")).ToArray();
        }

        private static Label Text(string richText, int size)
        {
            var label = new Label(richText) { enableRichText = true };
            label.selection.isSelectable = true;   // 可以反白複製檔名、欄位名
            label.style.whiteSpace = WhiteSpace.Normal;
            label.style.fontSize = size;
            label.style.marginTop = label.style.marginBottom = 2f;
            return label;
        }

        private static void Pad(VisualElement e, float vertical, float horizontal)
        {
            e.style.paddingTop = e.style.paddingBottom = vertical;
            e.style.paddingLeft = e.style.paddingRight = horizontal;
        }

        /// <summary>文件裡的「&lt;」不要被當成 Rich Text 標籤。</summary>
        private static string Escape(string s) => s.Replace("<", "<\u200B");

        private static string Inline(string s)
        {
            s = Regex.Replace(s, @"<br\s*/?>", "\n");
            // 用 ` 切開：奇數段是行內程式碼，裡面的 * 不處理
            var parts = s.Split('`');
            for (int i = 0; i < parts.Length; i++)
            {
                string p = Escape(parts[i]);
                if (i % 2 == 1 && i < parts.Length - 1) { parts[i] = $"<color={CodeColor}>{p}</color>"; continue; }
                parts[i] = Regex.Replace(p, @"\[([^\]]+)\]\([^)]+\)", "$1");
            }
            // 粗體可能包住行內程式碼，所以組回去之後才處理
            return Regex.Replace(string.Concat(parts), @"\*\*(.+?)\*\*", "<b>$1</b>");
        }
    }
}
