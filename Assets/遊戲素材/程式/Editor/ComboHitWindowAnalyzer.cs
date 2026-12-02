#if UNITY_EDITOR
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace PilgrimOfSin.StateMachine.EditorTools
{
    /// <summary>
    /// 自動抓出招表每一招的命中區間（每一下揮擊各一個）。
    ///
    /// 做法：在預覽場景放一隻主角 Player.prefab，用跟遊戲一樣的 Playable 逐格（30 fps）播動畫，
    ///       追蹤「攻擊判定的中心點」（手上武器掛點 + 這一招判定形狀的偏移，也就是遊戲裡真正會碰到敵人的位置）。
    ///       一格算「在出招」要同時滿足：
    ///         · 判定點在身體前方（在身後的是舉手蓄勢）
    ///         · 不是往身體收回來（收招）
    ///         · 移動夠快（超過這段動畫出招速度最高值的一半）
    ///       連續的出招影格就是一下揮擊，前後各多留 1 格。
    ///       單格瞬移（動畫切片接縫、武器換手）先濾掉，不然會被當成最快的一下。
    /// 舊版只看手速，舉手和收手也算進去，命中常常落在蓄勢階段，頓幀時機就怪。
    /// 注意：主角骨架縮放約 100 倍，一定要用世界座標量距離（InverseTransformPoint 會被縮放吃掉，量起來全是 0）。
    /// 判定形狀自訂過的招（例如調色盤的投射物）視為手動調過，全部重抓時也不動。
    /// </summary>
    public static class ComboHitWindowAnalyzer
    {
        private const string PlayerPrefabPath = "Assets/遊戲素材/預製物/Player.prefab";
        private const string WeaponActionsFolder = "Assets/遊戲素材/SO/主角";
        private const string HumanoidFolder = "Assets/遊戲素材/角色/謬爾/animation/Update/Humanoid";
        // 調色盤不在名單裡：它是舉著調色盤施法（投射物），不是揮砍，「判定點往前揮」的判斷不適用，命中區間請手調。
        // 要分析它還是可以在 Inspector 對單一武器按按鈕（RunOne）。
        private static readonly string[] Weapons = { "Pencil", "Brush", "PaintKnife" };

        private const float SampleFps = 30f;
        private const float PeakRatio = 0.5f;        // 超過出招速度最高值的 50% 才算在揮
        private const float MinSwingSpeed = 1.0f;    // 門檻至少這麼快（公尺/秒），但不超過最高值的 80%（慢動作的招也抓得到）
        private const float BehindLimit = -0.15f;    // 判定點在骨盆後方超過這麼多（公尺）= 在身後，不算出招
        private const float RetractRatio = 0.4f;     // 往身體收的速度超過總速度這個比例 = 收招
        private const float BackwardRatio = 0.6f;    // 往後的速度超過總速度這個比例 = 收招或往後舉（橫掃的後半段只有一部分往後，不受影響）
        private const float KeepPeakRatio = 0.65f;   // 太短的一段要夠快才留下（避免小晃動被當成一下）
        private const int KeepMinFrames = 3;
        private const int PadFrames = 1;             // 命中區間前後各多留幾格
        private const int MergeGapFrames = 2;        // 兩段之間只差這麼多格就合成一下

        // ════════════════════════════════════════════════════════════
        //  選單
        // ════════════════════════════════════════════════════════════

        [MenuItem("PilgrimOfSin/主角/出招表/自動抓命中區間（只填還沒設的招）")]
        private static void FillEmptyMenu() => Debug.Log(RunAll(overwrite: false));

        [MenuItem("PilgrimOfSin/主角/出招表/自動抓命中區間（全部重抓，會蓋掉手調的）")]
        private static void OverwriteAllMenu()
        {
            if (!EditorUtility.DisplayDialog("自動抓命中區間", "四把武器所有招式的命中區間都會重抓，手動調過的會被蓋掉。確定嗎？", "全部重抓", "取消"))
                return;
            Debug.Log(RunAll(overwrite: true));
        }

        /// <summary>四把武器全部處理，回傳報告文字。</summary>
        public static string RunAll(bool overwrite)
        {
            var report = new StringBuilder($"[ComboHitWindowAnalyzer] 自動抓命中區間（{(overwrite ? "全部重抓" : "只填還沒設的")}）\n");
            using (var sampler = new Sampler())
            {
                if (!sampler.Valid) return "[ComboHitWindowAnalyzer] 找不到主角 Player.prefab 或它不是 Humanoid，無法分析。";
                foreach (string w in Weapons)
                {
                    var set = AssetDatabase.LoadAssetAtPath<WeaponActionSet>($"{WeaponActionsFolder}/WeaponActions_{w}.asset");
                    if (set == null) { report.AppendLine($"✗ 找不到 WeaponActions_{w}"); continue; }
                    report.AppendLine($"── {w} ──");
                    Fill(set, overwrite, sampler, report);
                }
            }
            AssetDatabase.SaveAssets();
            return report.ToString();
        }

        /// <summary>處理一把武器（Inspector 按鈕也用這個）。</summary>
        public static string RunOne(WeaponActionSet set, bool overwrite)
        {
            var report = new StringBuilder($"[ComboHitWindowAnalyzer] {set.name}\n");
            using (var sampler = new Sampler())
            {
                if (!sampler.Valid) return "[ComboHitWindowAnalyzer] 找不到主角 Player.prefab 或它不是 Humanoid，無法分析。";
                Fill(set, overwrite, sampler, report);
            }
            AssetDatabase.SaveAssets();
            return report.ToString();
        }

        private static void Fill(WeaponActionSet set, bool overwrite, Sampler sampler, StringBuilder report)
        {
            var c = set.combo;
            var slots = new (string name, ComboMoveEntry move)[]
            {
                ("N1", c.n1), ("N2", c.n2), ("N3", c.n3), ("N4", c.n4),
                ("C1", c.c1), ("C2", c.c2), ("C3", c.c3), ("C4", c.c4),
                ("停頓連打", c.pauseCombo), ("蓄力", c.chargeHold),
            };

            Undo.RecordObject(set, "自動抓命中區間");
            foreach (var (name, move) in slots)
            {
                if (move == null || !move.IsValid) continue;
                if (move.HasHitWindows && !overwrite) { report.AppendLine($"  {name}：已經有 {move.hitWindows.Count} 下，略過"); continue; }
                if (IsHandTuned(move)) { report.AppendLine($"  {name}：判定形狀或傷害是手動設定的，不動"); continue; }

                var windows = Analyze(sampler, move.clip, c.ResolveHitbox(null, move.customHitbox, move.hitbox));
                move.hitWindows = windows;
                var sb = new StringBuilder();
                foreach (var hw in windows)
                    sb.Append($"{hw.start * move.clip.length:F2}~{hw.end * move.clip.length:F2}s  ");
                report.AppendLine($"  {name} {move.clip.name}：{windows.Count} 下　{sb}");
            }

            // 秘劍：動畫在動作清單的 SpecialSkill 那一筆
            AnimationClip special = null;
            foreach (var e in set.actions)
                if (e.action == PlayerActionId.SpecialSkill && e.clip != null) { special = e.clip; break; }
            if (special == null) report.AppendLine("  秘劍：動作清單沒有放動畫，略過");
            else if (c.specialHitWindows != null && c.specialHitWindows.Count > 0 && !overwrite)
                report.AppendLine($"  秘劍：已經有 {c.specialHitWindows.Count} 下，略過");
            else
            {
                // Generic 動畫放在 Humanoid 主角上量不到手的位置：改用 Update/Humanoid 裡轉好的同名動畫（時間軸相同）
                var sampleClip = special;
                string note = "";
                if (!special.humanMotion)
                {
                    var humanoid = AssetDatabase.LoadAssetAtPath<AnimationClip>($"{HumanoidFolder}/{special.name}_Humanoid.anim");
                    if (humanoid != null) { sampleClip = humanoid; note = $"（用 {humanoid.name} 量）"; }
                    else note = "（⚠ Generic 動畫、找不到 Humanoid 版，結果可能不準）";
                }
                var windows = Analyze(sampler, sampleClip, c.ResolveHitbox(null, c.specialCustomHitbox, c.specialHitbox));
                // 區間是比例：用來量的動畫長度跟實際播的不同時，比例照樣適用
                c.specialHitWindows = windows;
                var sb = new StringBuilder();
                foreach (var hw in windows)
                    sb.Append($"{hw.start * special.length:F2}~{hw.end * special.length:F2}s  ");
                report.AppendLine($"  秘劍 {special.name}{note}：{windows.Count} 下　{sb}");
            }
            EditorUtility.SetDirty(set);
        }

        // ════════════════════════════════════════════════════════════
        //  分析
        // ════════════════════════════════════════════════════════════

        /// <summary>判定形狀或傷害是手動設定過的招：全部重抓時也不動。</summary>
        private static bool IsHandTuned(ComboMoveEntry move)
        {
            if (move.customHitbox) return true;
            if (move.hitWindows == null) return false;
            foreach (var w in move.hitWindows)
                if (w.customHitbox || w.damage > 0f || !Mathf.Approximately(w.weight, 1f)) return true;
            return false;
        }

        /// <summary>回傳這段動畫的命中區間（動畫長度比例）。shape = null 時量右手掛點。</summary>
        public static List<HitWindow> Analyze(AnimationClip clip, HitboxShape shape = null)
        {
            using (var sampler = new Sampler())
                return sampler.Valid ? Analyze(sampler, clip, shape) : new List<HitWindow>();
        }

        private static List<HitWindow> Analyze(Sampler sampler, AnimationClip clip, HitboxShape shape)
        {
            int frames = Mathf.Max(2, Mathf.RoundToInt(clip.length * SampleFps));
            float[] score = sampler.StrikeSpeeds(clip, frames, shape);   // score[f] = 第 f-1 → f 格「在出招」的速度，不算的格 = 0

            // 平滑（1-2-1），避免單格雜訊切出很多碎段
            var smooth = new float[score.Length];
            for (int f = 0; f < score.Length; f++)
            {
                float a = score[Mathf.Max(0, f - 1)], b = score[f], d = score[Mathf.Min(score.Length - 1, f + 1)];
                smooth[f] = (a + 2f * b + d) * 0.25f;
            }

            float peak = 0f; int peakFrame = 0;
            for (int f = 1; f < smooth.Length; f++)
                if (smooth[f] > peak) { peak = smooth[f]; peakFrame = f; }
            float threshold = Mathf.Max(peak * PeakRatio, Mathf.Min(MinSwingSpeed, peak * 0.8f));

            // 超過門檻的連續影格 = 一下揮擊（以影格範圍記錄）
            var segs = new List<Vector2Int>();
            int startF = -1;
            for (int f = 1; f < smooth.Length; f++)
            {
                bool on = peak > 0f && smooth[f] >= threshold;
                if (on && startF < 0) startF = f - 1;          // 第 f-1 → f 格在動，判定從 f-1 開始
                if (!on && startF >= 0) { segs.Add(new Vector2Int(startF, f - 1)); startF = -1; }
            }
            if (startF >= 0) segs.Add(new Vector2Int(startF, frames));

            // 太近的合成一下
            for (int i = segs.Count - 1; i > 0; i--)
            {
                if (segs[i].x - segs[i - 1].y <= MergeGapFrames)
                {
                    segs[i - 1] = new Vector2Int(segs[i - 1].x, segs[i].y);
                    segs.RemoveAt(i);
                }
            }
            // 又短又不快的一段是小晃動，不算一下
            segs.RemoveAll(s =>
            {
                float m = 0f;
                for (int f = s.x; f <= Mathf.Min(s.y, frames); f++) m = Mathf.Max(m, smooth[f]);
                return s.y - s.x < KeepMinFrames && m < peak * KeepPeakRatio;
            });
            if (segs.Count == 0) segs.Add(new Vector2Int(Mathf.Max(0, peakFrame - 2), Mathf.Min(frames, peakFrame + 1)));

            var result = new List<HitWindow>();
            foreach (var s in segs)
            {
                int a = Mathf.Max(0, s.x - PadFrames);
                int b = Mathf.Min(frames, s.y + PadFrames);
                if (result.Count > 0)
                {
                    // 跟上一下重疊時從上一下結束後開始，保持每一下各自獨立
                    float prevEnd = result[result.Count - 1].end;
                    a = Mathf.Max(a, Mathf.CeilToInt(prevEnd * frames));
                }
                if (b <= a) continue;
                result.Add(new HitWindow { start = Round(a / (float)frames), end = Round(b / (float)frames) });
            }
            return result;
        }

        private static float Round(float v) => Mathf.Round(v * 1000f) / 1000f;

        /// <summary>在預覽場景放一隻主角，量動畫中攻擊判定點的移動。用完要 Dispose。</summary>
        private sealed class Sampler : System.IDisposable
        {
            private readonly UnityEngine.SceneManagement.Scene _scene;
            private readonly GameObject _go;
            private readonly Animator _anim;
            private readonly Transform _hips, _attachR, _attachL;
            public bool Valid => _go != null && _hips != null && _attachR != null && _attachL != null;

            public Sampler()
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath);
                if (prefab == null) return;
                _scene = EditorSceneManager.NewPreviewScene();
                _go = Object.Instantiate(prefab);
                _go.transform.localScale = Vector3.one;   // Prefab 是 (1, 1.7, 1)，場景裡都覆寫回 1，跟遊戲一致
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(_go, _scene);
                _anim = _go.GetComponent<Animator>();
                if (_anim == null || !_anim.isHuman) return;
                _anim.applyRootMotion = false;
                _hips = _anim.GetBoneTransform(HumanBodyBones.Hips);
                // 跟遊戲裡的判定用同一個掛點（沒有武器模型時遊戲也是用這個骨頭）
                _attachR = HitboxBones.Find(_go.transform, HitboxBones.RightHandAttach) ?? _anim.GetBoneTransform(HumanBodyBones.RightHand);
                _attachL = HitboxBones.Find(_go.transform, HitboxBones.LeftHandAttach) ?? _anim.GetBoneTransform(HumanBodyBones.LeftHand);
            }

            /// <summary>
            /// 每一格判定點「在出招」的速度（公尺/秒）；在身後或正在收回來的格 = 0。
            /// 用 Playable 取樣，跟遊戲裡 AttackClipPlayer 播的姿勢一致（腳部 IK 一樣關掉）。
            /// </summary>
            public float[] StrikeSpeeds(AnimationClip clip, int frames, HitboxShape shape)
            {
                var anchors = new List<Transform>();
                var anchor = shape != null ? shape.anchor : HitboxAnchor.RightHand;
                Vector3 offset = shape != null && anchor != HitboxAnchor.Player ? shape.offset : Vector3.zero;
                if (anchor == HitboxAnchor.LeftHand || anchor == HitboxAnchor.BothHands) anchors.Add(_attachL);
                if (anchor != HitboxAnchor.LeftHand) anchors.Add(_attachR);   // 右手、雙手；掛在主角身上的判定改量兩隻手
                if (anchor == HitboxAnchor.Player) anchors.Add(_attachL);

                // 判定點位置：以骨盆為原點、主角面向為 z（世界座標量，骨架 100 倍縮放不影響）
                int n = anchors.Count;
                var pos = new Vector3[n, frames + 1];
                var graph = PlayableGraph.Create("HitWindowSampler");
                graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                try
                {
                    var playable = AnimationClipPlayable.Create(graph, clip);
                    playable.SetApplyFootIK(false);
                    var output = AnimationPlayableOutput.Create(graph, "out", _anim);
                    output.SetSourcePlayable(playable);
                    for (int f = 0; f <= frames; f++)
                    {
                        playable.SetTime(Mathf.Min(clip.length, f / SampleFps));
                        graph.Evaluate(0f);
                        Vector3 fwd = _go.transform.forward; fwd.y = 0f; fwd.Normalize();
                        Vector3 right = Vector3.Cross(Vector3.up, fwd);
                        for (int a = 0; a < n; a++)
                        {
                            var t = anchors[a];
                            Vector3 rel = t.position + t.rotation * offset - _hips.position;
                            pos[a, f] = new Vector3(Vector3.Dot(rel, right), rel.y, Vector3.Dot(rel, fwd));
                        }
                    }
                }
                finally { graph.Destroy(); }

                var score = new float[frames + 1];
                var raw = new float[frames + 1];
                for (int a = 0; a < n; a++)
                {
                    for (int f = 1; f <= frames; f++) raw[f] = (pos[a, f] - pos[a, f - 1]).magnitude * SampleFps;
                    raw[0] = raw[1];
                    for (int f = 1; f <= frames; f++)
                    {
                        float speed = DespikedSpeed(raw, f);
                        Vector3 p = pos[a, f];
                        Vector3 v = (p - pos[a, f - 1]) * SampleFps;
                        var flat = new Vector2(p.x, p.z);
                        float radial = flat.sqrMagnitude > 1e-4f ? Vector2.Dot(new Vector2(v.x, v.z), flat.normalized) : 0f;
                        bool behind = p.z < BehindLimit;
                        // 收招：往身體收，或主要往後拉（判定點離身體很近時「往內」算不準，用往後補）
                        bool retracting = (radial < -RetractRatio * speed && v.z < 0f) || v.z < -BackwardRatio * speed;
                        float s = behind || retracting ? 0f : speed;
                        if (s > score[f]) score[f] = s;
                    }
                }
                return score;
            }

            /// <summary>單格瞬移（切片接縫、武器換手）：比前後兩格都快很多時，用前後的中位數代替。</summary>
            private static float DespikedSpeed(float[] raw, int f)
            {
                var near = new List<float>(4);
                for (int k = -2; k <= 2; k++)
                {
                    int g = f + k;
                    if (k != 0 && g >= 1 && g < raw.Length) near.Add(raw[g]);
                }
                if (near.Count == 0) return raw[f];
                near.Sort();
                float median = near[near.Count / 2];
                return raw[f] > Mathf.Max(3f * median, median + 4f) ? median : raw[f];
            }

            public void Dispose()
            {
                if (_go != null) Object.DestroyImmediate(_go);
                if (_scene.IsValid()) EditorSceneManager.ClosePreviewScene(_scene);
            }
        }
    }
}
#endif
