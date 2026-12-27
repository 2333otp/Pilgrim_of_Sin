using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace PilgrimOfSin.StateMachine
{
    /// <summary>
    /// 讀取 PlayerProfile，負責三件事：
    ///   1. 把 Profile 裡換掉的 AnimationClip 套進 Animator（AnimatorOverrideController）。
    ///   2. 提供「依動畫 Clip 實際長度」的動作時間給各狀態使用。
    ///   3. 動作開始時播放該動作的音效、配音、特效（欄位為空就什麼都不做，不報錯）。
    /// 沒掛這個元件、或沒指定 Profile 時，主角行為與沒有這套系統時完全一樣。
    /// </summary>
    [DisallowMultipleComponent]
    public class PlayerActionFeedback : MonoBehaviour
    {
        [SerializeField] private PlayerProfile _profile;

        private PlayerController _player;
        private Dictionary<string, PlayerActionEntry> _byState;
        private readonly Dictionary<string, Transform> _boneCache = new Dictionary<string, Transform>();
        private readonly List<Coroutine> _pending = new List<Coroutine>();

        public PlayerProfile Profile => _profile;

        // ── 初始化（由 PlayerController.Awake 在 Animator 參數設定前呼叫）──────
        public void Initialize(Animator animator)
        {
            _player = GetComponent<PlayerController>();
            BuildLookup();
            ApplyAnimationOverrides(animator);
        }

        private void BuildLookup()
        {
            _byState = new Dictionary<string, PlayerActionEntry>();
            if (_profile == null) return;
            foreach (var e in _profile.AllEntries())
                if (!string.IsNullOrEmpty(e.stateName)) _byState.TryAdd(e.stateName, e);
        }

        private PlayerActionEntry Find(string stateName)
        {
            if (_profile == null || string.IsNullOrEmpty(stateName)) return null;
            if (_byState == null) BuildLookup(); // Domain Reload 後字典會被清空
            return _byState.TryGetValue(stateName, out var e) ? e : null;
        }

        /// <summary>
        /// 只有真的有 Clip 被換掉時才建立 OverrideController；全部維持原樣就完全不碰 Animator。
        /// 必須在 Animator 參數設定之前呼叫（換 Controller 會重置參數）。
        /// </summary>
        private void ApplyAnimationOverrides(Animator animator)
        {
            if (_profile == null || animator == null || animator.runtimeAnimatorController == null) return;

            var swaps = new Dictionary<AnimationClip, AnimationClip>();
            foreach (var e in _profile.AllEntries())
            {
                if (e.clip != null && e.baseClip == null)
                {
                    // 沒有 baseClip 就不知道要替換 Animator 裡的哪個 Clip，整筆會被略過（例如 Locomotion 是 BlendTree、
                    // 或該 state 在 Animator Controller 裡不存在）。用「PilgrimOfSin/主角/檢查素材總表」查原因。
                    Debug.LogWarning($"[PlayerActionFeedback] 「{e.stateName}」放了 Clip 但沒有 baseClip，動畫不會被替換。" +
                                     "請用選單 PilgrimOfSin/主角/檢查素材總表 檢查。", _profile);
                    continue;
                }
                if (e.clip != null && e.baseClip != null && e.clip != e.baseClip)
                    swaps[e.baseClip] = e.clip;
            }
            if (swaps.Count == 0) return;

            var overrideController = new AnimatorOverrideController(animator.runtimeAnimatorController);
            var pairs = new List<KeyValuePair<AnimationClip, AnimationClip>>();
            overrideController.GetOverrides(pairs);
            for (int i = 0; i < pairs.Count; i++)
                if (swaps.TryGetValue(pairs[i].Key, out var replacement))
                    pairs[i] = new KeyValuePair<AnimationClip, AnimationClip>(pairs[i].Key, replacement);
            overrideController.ApplyOverrides(pairs);
            animator.runtimeAnimatorController = overrideController;
        }

        // ── 動作時間 ─────────────────────────────────────────────────
        /// <summary>該 state 有放 Clip 時，回傳 Clip 長度 + 餘裕。</summary>
        public bool TryGetDuration(string stateName, out float duration)
        {
            var e = Find(stateName);
            if (e != null && e.HasClipDuration) { duration = e.ClipDuration; return true; }
            duration = 0f;
            return false;
        }

        /// <summary>同 TryGetDuration，但 state 名稱由「動作前綴 + 目前武器後綴」組成（如 Damaged → Damaged_Pencil）。</summary>
        public bool TryGetCurrentWeaponDuration(string actionPrefix, out float duration)
            => TryGetDuration(actionPrefix + "_" + Suffix(CurrentWeapon), out duration);

        /// <summary>該 state 有自訂保險時間就用它，否則用程式內建的值。</summary>
        public float GetFallback(string stateName, float defaultValue)
        {
            var e = Find(stateName);
            return e != null && e.fallbackDuration > 0f ? e.fallbackDuration : defaultValue;
        }

        // ── 動作通知（由 PlayerState.PlayAnimation / CrossFadeAnimation 呼叫）──
        public void NotifyTrigger(string trigger)
        {
            if (string.IsNullOrEmpty(trigger)) return;
            string state;
            if (trigger.StartsWith("WeaponSwitch_") && int.TryParse(trigger.Substring("WeaponSwitch_".Length), out int target))
                state = "WeaponSwitch_" + Suffix(target);  // 切換動畫依「目標武器」
            else if (trigger == "Roll" || trigger == "Death")
                state = trigger;
            else
                state = trigger + "_" + Suffix(CurrentWeapon); // LightAttack / HeavyAttack / Combo1~4 / SpecialSkill / Jump / Fall
            NotifyState(state);
        }

        public void NotifyState(string stateName)
        {
            var entry = Find(stateName);
            CancelPending();
            if (entry != null) Fire(entry);
        }

        /// <summary>目前武器的出招表（沒有總表或沒勾選時回傳 null／不可用）。</summary>
        public ComboMoveSet GetComboSet(int weaponIndex)
            => _profile != null ? _profile.GetSet(weaponIndex)?.combo : null;

        /// <summary>出招表的一招開始時呼叫：取消上一招還沒播的音效/特效，排程這一招的。時間點以這一招的實際長度換算。</summary>
        public void FireMove(ComboMoveEntry move)
        {
            CancelPending();
            if (move == null) return;
            float length = move.Duration;

            Schedule(move.sfxNormalizedTime * length, () => PlayRandom(move.sfx, move.sfxVolume));
            // 播放機率：Random.value 可能剛好等於 1，所以機率 1 要直接放行
            if (move.voiceChance >= 1f || Random.value < move.voiceChance)
                Schedule(move.voiceNormalizedTime * length, () => Speak(move.GetVoice(GameLanguage.Current), move.voiceVolume, move,
                    move.voiceIsShout ? PlayerVoiceKind.Shout : PlayerVoiceKind.Line));

            if (move.vfx == null) return;
            foreach (var v in move.vfx)
            {
                if (v == null || v.prefab == null) continue;
                var vfx = v;
                Schedule(vfx.normalizedTime * length, () => SpawnVfx(vfx));
            }
        }

        private void Fire(PlayerActionEntry entry)
        {
            float length = entry.HasClipDuration ? entry.ClipDuration : 0f;

            Schedule(entry.sfxNormalizedTime * length, () => PlayRandom(entry.sfx, entry.sfxVolume));
            // 配音依目前語言取清單，在觸發的當下才決定（中途切換語言也會立刻生效）
            Schedule(entry.voiceNormalizedTime * length, () => Speak(entry.GetVoice(GameLanguage.Current), entry.voiceVolume, entry, KindOf(entry)));

            if (entry.vfx == null) return;
            foreach (var v in entry.vfx)
            {
                if (v == null || v.prefab == null) continue;
                var vfx = v;
                Schedule(vfx.normalizedTime * length, () => SpawnVfx(vfx));
            }
        }

        /// <summary>延遲 0 以內就立刻執行；否則等指定秒數（受 timeScale 影響，暫停時會跟著停）。</summary>
        private void Schedule(float delay, System.Action action)
        {
            if (delay <= 0.0001f) action();
            else _pending.Add(StartCoroutine(RunDelayed(delay, action)));
        }

        private static IEnumerator RunDelayed(float delay, System.Action action)
        {
            yield return new WaitForSeconds(delay);
            action();
        }

        // 每份清單上次抽到第幾個，有 2 個以上音檔時避免連續兩次播到同一個
        private readonly Dictionary<AudioClip[], int> _lastPick = new Dictionary<AudioClip[], int>();

        /// <summary>從清單隨機播一個音效（跳過空格，空清單什麼都不做）。</summary>
        private void PlayRandom(AudioClip[] list, float volume)
            => SfxPlayer.PlayClip(PickRandom(list), volume, 1f, _profile != null ? _profile.mixerGroup : null, 0f, transform.position);

        // ── 配音：同一時間只講一句，規則見 PlayerVoicePlayer ──────────────
        private PlayerVoicePlayer _voice;
        public PlayerVoicePlayer Voice => _voice ??= new PlayerVoicePlayer(this);

        private void Speak(AudioClip[] list, float volume, object owner, PlayerVoiceKind kind)
        {
            if (!Voice.CanSpeak(owner, kind)) return; // 先問再抽，沒播的不算進「上次抽到」
            Voice.Speak(PickRandom(list), volume, owner, kind, _profile != null ? _profile.mixerGroup : null);
        }

        private static PlayerVoiceKind KindOf(PlayerActionEntry entry) => entry.action switch
        {
            PlayerActionId.SpecialSkill or PlayerActionId.Damaged or PlayerActionId.Death => PlayerVoiceKind.Forced,
            _ => PlayerVoiceKind.Line,
        };

        /// <summary>從清單隨機抽一個音檔（跳過空格，空清單回傳 null）。</summary>
        private AudioClip PickRandom(AudioClip[] list)
        {
            if (list == null || list.Length == 0) return null;
            int count = 0;
            foreach (var c in list) if (c != null) count++;
            if (count == 0) return null;

            int pick = Random.Range(0, count);
            if (count > 1 && _lastPick.TryGetValue(list, out int last) && pick == last)
                pick = (pick + 1 + Random.Range(0, count - 1)) % count;
            _lastPick[list] = pick;

            foreach (var c in list)
            {
                if (c == null) continue;
                if (pick-- == 0) return c;
            }
            return null;
        }

        private void CancelPending()
        {
            for (int i = 0; i < _pending.Count; i++)
                if (_pending[i] != null) StopCoroutine(_pending[i]);
            _pending.Clear();
        }

        private void SpawnVfx(PlayerVfxEntry v)
        {
            Transform bone = FindBone(v.boneName);
            // 偏移用角色根物件的方向換算，不用骨骼的（骨架匯入時帶 100 倍縮放，骨骼座標軸也不直觀）
            Vector3 worldPos = bone.position + transform.TransformVector(v.positionOffset);
            Quaternion worldRot = transform.rotation * Quaternion.Euler(v.rotationOffset);

            var instance = Instantiate(v.prefab, worldPos, worldRot);
            if (v.followBone) instance.transform.SetParent(bone, true); // true = 保持世界座標與大小，縮放不會被骨架放大
            if (v.lifetime > 0f) Destroy(instance, v.lifetime);
        }

        private Transform FindBone(string boneName)
        {
            if (string.IsNullOrEmpty(boneName)) return transform;
            if (_boneCache.TryGetValue(boneName, out var cached) && cached != null) return cached;
            var found = FindDescendant(transform, boneName);
            if (found == null) found = transform;
            _boneCache[boneName] = found;
            return found;
        }

        private static Transform FindDescendant(Transform root, string name)
        {
            if (root.name == name) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                var found = FindDescendant(root.GetChild(i), name);
                if (found != null) return found;
            }
            return null;
        }

        // ── 武器後綴（與 PlayerState.WeaponSuffix 一致）────────────────
        private int CurrentWeapon
        {
            get
            {
                if (_player == null) _player = GetComponent<PlayerController>();
                return _player != null && _player.Combat != null ? _player.Combat.CurrentWeaponIndex : 1;
            }
        }

        public static string Suffix(int weaponIndex) => weaponIndex switch
        {
            1 => "Pencil",
            2 => "Brush",
            3 => "PaintKnife",
            4 => "Palette",
            _ => "Pencil",
        };
    }
}
