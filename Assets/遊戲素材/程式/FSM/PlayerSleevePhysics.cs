using UnityEngine;

namespace PilgrimOfSin.StateMachine
{
    /// <summary>
    /// 謬爾大袖子的下垂與避開身體。
    ///
    /// 袖骨（DEF-sleeve.L/R，各三節，掛在前臂）在 Unity 沒有動畫曲線，袖子只會跟著前臂硬轉，
    /// 前臂貼近腰時就插進肚子和大腿。這裡在動畫算完之後（LateUpdate）改袖骨：
    ///   1. 整個袖袋繞著前臂轉到下方（像布順著手臂滑下去）
    ///   2. 每一節再往正下方垂一點，方向帶延遲，動作快時會甩
    ///   3. 碰到軀幹／大腿的膠囊就往外推
    /// 只改袖骨，不影響手、武器和命中判定。
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(50)]
    public class PlayerSleevePhysics : MonoBehaviour
    {
        [Header("哪些武器啟用（1 鉛筆 2 水彩筆 3 畫刀 4 調色盤）")]
        [SerializeField] private bool _pencil = true;
        [SerializeField] private bool _brush = true;
        [SerializeField] private bool _paintKnife = true;
        [SerializeField] private bool _palette = true;

        [Header("下垂")]
        [Tooltip("袖袋繞前臂轉到下方的程度。0 = 不轉（原本的樣子），1 = 完全轉到下方。")]
        [SerializeField, Range(0f, 1f)] private float _twist = 1f;
        [Tooltip("繞前臂最多轉幾度，太大袖口的布會擰在一起。")]
        [SerializeField, Range(0f, 180f)] private float _maxTwist = 110f;
        [Tooltip("每一節往正下方垂的程度。")]
        [SerializeField, Range(0f, 1f)] private float _gravity = 0.8f;
        [Tooltip("跟上目標的速度。越小越飄、越大越硬。")]
        [SerializeField, Range(2f, 40f)] private float _follow = 14f;

        [Header("避開身體（公尺）")]
        [SerializeField] private float _torsoRadius = 0.12f;
        [SerializeField] private float _thighRadius = 0.09f;
        [Tooltip("袖袋本身的厚度半徑。")]
        [SerializeField] private float _sleeveRadius = 0.09f;
        [SerializeField] private float _purseRadius = 0.05f;

        private const int Segments = 3;
        private const float WeightFadeSpeed = 5f;    // 換武器時約 0.2 秒淡入淡出

        private sealed class Sleeve
        {
            public Transform forearm, hand;
            public readonly Transform[] bones = new Transform[Segments];
            public readonly Quaternion[] rest = new Quaternion[Segments];
            public readonly float[] length = new float[Segments];
            public readonly Vector3[] dir = new Vector3[Segments];
            public float twist;
        }

        private Animator _animator;
        private PlayerCombat _combat;
        private Sleeve[] _sleeves;
        private Transform _hips, _chest, _legL, _legR, _kneeL, _kneeR, _purse;
        private float _weight;
        private bool _primed;

        private void Awake() => Setup();

        private void OnEnable() => _primed = false;

        private void OnDisable() => RestorePose();

        private void LateUpdate()
        {
            int weapon = _combat != null ? _combat.CurrentWeaponIndex : 2;
            Step(Time.deltaTime, IsEnabledFor(weapon));
        }

        private bool IsEnabledFor(int weapon) => weapon switch
        {
            1 => _pencil,
            2 => _brush,
            3 => _paintKnife,
            4 => _palette,
            _ => false,
        };

        public void Setup()
        {
            _animator = GetComponent<Animator>();
            _combat = GetComponent<PlayerCombat>();
            _sleeves = null;
            if (_animator == null || !_animator.isHuman) return;

            _hips = _animator.GetBoneTransform(HumanBodyBones.Hips);
            _chest = _animator.GetBoneTransform(HumanBodyBones.Chest);
            _legL = _animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
            _legR = _animator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
            _kneeL = _animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
            _kneeR = _animator.GetBoneTransform(HumanBodyBones.RightLowerLeg);

            _purse = FindDeep(_hips, "DEF-purse");   // 左腰的腰包，找不到就略過

            var left = Build("L", HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand);
            var right = Build("R", HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand);
            if (left == null || right == null || !_hips || !_chest || !_legL || !_legR || !_kneeL || !_kneeR)
            {
                Debug.LogWarning("[PlayerSleevePhysics] 找不到袖骨或身體骨頭，袖子維持原樣。", this);
                return;
            }
            _sleeves = new[] { left, right };
            _primed = false;
        }

        private static Transform FindDeep(Transform root, string boneName)
        {
            if (!root || root.name == boneName) return root;
            foreach (Transform child in root)
            {
                var found = FindDeep(child, boneName);
                if (found) return found;
            }
            return null;
        }

        private Sleeve Build(string side, HumanBodyBones forearm, HumanBodyBones hand)
        {
            var s = new Sleeve { forearm = _animator.GetBoneTransform(forearm), hand = _animator.GetBoneTransform(hand) };
            if (!s.forearm || !s.hand) return null;

            Transform parent = s.forearm;
            string boneName = "DEF-sleeve." + side;
            for (int i = 0; i < Segments; i++)
            {
                var bone = parent.Find(i == 0 ? boneName : boneName + ".00" + i);
                if (!bone) return null;
                s.bones[i] = bone;
                s.rest[i] = bone.localRotation;
                parent = bone;
            }
            for (int i = 0; i < Segments - 1; i++)
                s.length[i] = Vector3.Distance(s.bones[i].position, s.bones[i + 1].position);
            s.length[Segments - 1] = s.length[Segments - 2];   // 最後一節沒有子骨，長度跟前一節一樣
            return s;
        }

        private void RestorePose()
        {
            if (_sleeves == null) return;
            foreach (var s in _sleeves)
                for (int i = 0; i < Segments; i++)
                    if (s.bones[i]) s.bones[i].localRotation = s.rest[i];
        }

        /// <summary>算一步。dt = 0（暫停）時只套用姿勢，不推進。</summary>
        public void Step(float dt, bool active)
        {
            if (_sleeves == null) return;
            float targetWeight = active ? 1f : 0f;
            _weight = _primed ? Mathf.MoveTowards(_weight, targetWeight, WeightFadeSpeed * dt) : targetWeight;

            RestorePose();
            if (_weight <= 0f) { _primed = false; return; }

            float blend = _primed ? 1f - Mathf.Exp(-_follow * dt) : 1f;
            foreach (var s in _sleeves) Solve(s, blend);
            _primed = true;
        }

        private void Solve(Sleeve s, float blend)
        {
            // 1. 繞前臂轉到下方
            Vector3 axis = (s.hand.position - s.forearm.position).normalized;
            Vector3 tip = s.bones[Segments - 1].position + s.bones[Segments - 1].up * s.length[Segments - 1];
            Vector3 from = Vector3.ProjectOnPlane(tip - s.bones[0].position, axis);
            Vector3 to = Vector3.ProjectOnPlane(Vector3.down, axis);

            float angle = Vector3.SignedAngle(from, to, axis);
            // 快到正對面時維持原本的轉向，避免在 +180 和 -180 之間跳
            if (Mathf.Abs(angle) > 150f && _primed && s.twist * angle < 0f) angle -= Mathf.Sign(angle) * 360f;
            // 前臂接近垂直時「下方」沒有意義，逐漸放掉
            float horizontal = Mathf.InverseLerp(0.15f, 0.5f, to.magnitude);
            angle = Mathf.Clamp(angle, -_maxTwist, _maxTwist) * _twist * horizontal;
            s.twist = Mathf.Lerp(s.twist, angle, blend);
            s.bones[0].rotation = Quaternion.AngleAxis(s.twist * _weight, axis) * s.bones[0].rotation;

            // 2 + 3. 由上往下一節一節處理；轉上一節時，下一節會跟著走
            // 手臂垂直時少垂一點，不然袖袋會貼著前臂往下包住手，手指從布裡穿出來
            float gravity = _gravity * Mathf.Lerp(0.3f, 1f, Mathf.InverseLerp(0.2f, 0.7f, to.magnitude));
            for (int i = 0; i < Segments; i++)
            {
                Transform bone = s.bones[i];
                Vector3 current = bone.up;
                Vector3 target = Vector3.Slerp(current, Vector3.down, gravity);
                Vector3 dir = _primed ? Vector3.Slerp(s.dir[i], target, blend) : target;

                Vector3 origin = bone.position;
                Vector3 tail = origin + dir.normalized * s.length[i];
                for (int k = 0; k < 2; k++)
                {
                    tail = PushOut(tail, _hips.position, _chest.position, _torsoRadius);
                    tail = PushOut(tail, _legL.position, _kneeL.position, _thighRadius);
                    tail = PushOut(tail, _legR.position, _kneeR.position, _thighRadius);
                    if (_purse) tail = PushOut(tail, _purse.position, _purse.position + _purse.up * 0.1f, _purseRadius);
                    tail = origin + (tail - origin).normalized * s.length[i];
                }
                dir = (tail - origin).normalized;
                s.dir[i] = dir;

                Quaternion swing = Quaternion.FromToRotation(current, dir);
                bone.rotation = Quaternion.Slerp(Quaternion.identity, swing, _weight) * bone.rotation;
            }
        }

        private Vector3 PushOut(Vector3 p, Vector3 a, Vector3 b, float radius)
        {
            Vector3 ab = b - a;
            float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / Mathf.Max(ab.sqrMagnitude, 1e-6f));
            Vector3 closest = a + ab * t;
            Vector3 away = p - closest;
            float r = radius + _sleeveRadius;
            float d = away.magnitude;
            return d >= r || d < 1e-5f ? p : closest + away * (r / d);
        }
    }
}
