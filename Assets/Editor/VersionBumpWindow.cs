using System;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// 按 Build 時跳出視窗，勾選這次有更新的段落，自動把版本號對應段 +1。
/// 版本格式：Alpha 0.1.XX_0.2.XX_0.3.XX_1.4.XX
///   每段 = 完成度(0/1) . 關卡(1~3，4=其他) . 更新次數(XX)
/// 命令列(batch mode) build 不會跳視窗，版本號維持不變。
/// </summary>
public class VersionBumpPreprocess : IPreprocessBuildWithReport
{
    // 比 BuildNumberIncrementer(0) 早跑，取消 Build 時 Build 號就不會被加
    public int callbackOrder => -10;

    public void OnPreprocessBuild(BuildReport report)
    {
        if (Application.isBatchMode) return;

        if (!VersionInfo.TryParse(PlayerSettings.bundleVersion, out var info))
        {
            Debug.LogWarning($"[Version] 版本號格式無法解析，略過自動升版：{PlayerSettings.bundleVersion}");
            return;
        }

        var result = VersionBumpWindow.Open(info);
        if (result == VersionBumpWindow.Result.Cancel)
            throw new BuildFailedException("已取消 Build");

        if (result == VersionBumpWindow.Result.Apply)
        {
            PlayerSettings.bundleVersion = info.ToString();
            AssetDatabase.SaveAssets();
            Debug.Log($"[Version] {PlayerSettings.bundleVersion}");
        }
    }
}

public class VersionInfo
{
    public string Prefix;
    public int[] Complete = new int[4];
    public int[] Stage = new int[4];
    public int[] Update = new int[4];

    static readonly Regex Pattern = new Regex(
        @"^(?<prefix>\S+)\s+(\d)\.(\d)\.(\d+)_(\d)\.(\d)\.(\d+)_(\d)\.(\d)\.(\d+)_(\d)\.(\d)\.(\d+)$");

    public static bool TryParse(string s, out VersionInfo info)
    {
        info = null;
        var m = Pattern.Match(s.Trim());
        if (!m.Success) return false;
        info = new VersionInfo { Prefix = m.Groups["prefix"].Value };
        for (int i = 0; i < 4; i++)
        {
            info.Complete[i] = int.Parse(m.Groups[1 + i * 3].Value);
            info.Stage[i] = int.Parse(m.Groups[2 + i * 3].Value);
            info.Update[i] = int.Parse(m.Groups[3 + i * 3].Value);
        }
        return true;
    }

    public VersionInfo Clone()
    {
        return new VersionInfo
        {
            Prefix = Prefix,
            Complete = (int[])Complete.Clone(),
            Stage = (int[])Stage.Clone(),
            Update = (int[])Update.Clone(),
        };
    }

    public override string ToString()
    {
        var parts = new string[4];
        for (int i = 0; i < 4; i++)
            parts[i] = $"{Complete[i]}.{Stage[i]}.{Update[i]:00}";
        return $"{Prefix} {string.Join("_", parts)}";
    }
}

public class VersionBumpWindow : EditorWindow
{
    public enum Result { Cancel, Skip, Apply }

    static readonly string[] SegmentNames = { "第一關", "第二關", "第三關", "其他" };

    VersionInfo _original;
    VersionInfo _info;
    bool[] _bump = new bool[4];
    bool[] _complete = new bool[4];
    Result _result = Result.Cancel;

    public static Result Open(VersionInfo info)
    {
        var w = CreateInstance<VersionBumpWindow>();
        w.titleContent = new GUIContent("Build 版本號");
        w._original = info.Clone();
        w._info = info;
        for (int i = 0; i < 4; i++) w._complete[i] = info.Complete[i] == 1;
        w.minSize = w.maxSize = new Vector2(420, 260);
        w.ShowModal();   // 會停在這裡直到視窗關閉
        return w._result;
    }

    void OnGUI()
    {
        EditorGUILayout.LabelField("目前版本", _original.ToString());
        EditorGUILayout.Space();

        _info.Prefix = EditorGUILayout.TextField("開發狀態", _info.Prefix);
        EditorGUILayout.Space();
        EditorGUILayout.LabelField("勾選這次有更新的部分（更新次數 +1）", EditorStyles.boldLabel);

        for (int i = 0; i < 4; i++)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                _bump[i] = EditorGUILayout.ToggleLeft(SegmentNames[i], _bump[i], GUILayout.Width(110));
                _complete[i] = EditorGUILayout.ToggleLeft("已完成", _complete[i], GUILayout.Width(70));
                EditorGUILayout.LabelField($"{_original.Complete[i]}.{_original.Stage[i]}.{_original.Update[i]:00}", GUILayout.Width(70));
            }
        }

        for (int i = 0; i < 4; i++)
        {
            _info.Update[i] = _original.Update[i] + (_bump[i] ? 1 : 0);
            _info.Complete[i] = _complete[i] ? 1 : 0;
        }

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("新版本", _info.ToString(), EditorStyles.boldLabel);
        GUILayout.FlexibleSpace();

        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("套用並 Build", GUILayout.Height(28))) { _result = Result.Apply; Close(); }
            if (GUILayout.Button("不改版本號直接 Build", GUILayout.Height(28))) { _result = Result.Skip; Close(); }
            if (GUILayout.Button("取消 Build", GUILayout.Height(28))) { _result = Result.Cancel; Close(); }
        }
    }
}
