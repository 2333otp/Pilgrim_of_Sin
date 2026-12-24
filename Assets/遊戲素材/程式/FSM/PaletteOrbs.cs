using System.Collections.Generic;
using UnityEngine;

namespace PilgrimOfSin.StateMachine
{
    /// <summary>
    /// 調色盤的顏料浮游砲：拿著調色盤時，六色顏料（三原色＋三間色）飄在身邊；攻擊時從顏料射出光砲。
    ///
    /// 純視覺，不影響傷害。光砲完全依照 PlayerAttackHitbox 目前開著的判定決定怎麼射，調判定形狀，光砲會跟著變：
    ///   · 往前飛的判定      → 浮游砲射向飛行終點，砲頭跟判定一起往前（直徑 0.8 m 以上用三顆齊射，其他一顆）
    ///   · 水平的柱狀判定    → 六顆先聚到身前，再六色齊射
    ///   · 直立的柱狀判定    → 六色顏料柱從地面噴起
    ///   · 其他（跟著盤子的球）→ 近身招式，不射；秘劍的第一下例外：顏料向四周炸開
    /// </summary>
    [RequireComponent(typeof(PlayerController))]
    [DefaultExecutionOrder(100)]   // 要在 PlayerAttackHitbox.LateUpdate 更新判定位置之後
    public class PaletteOrbs : MonoBehaviour
    {
        private const int PaletteWeapon = 4;
        private const float MultiShotDiameter = 0.8f;

        [System.Serializable]
        public class Orb
        {
            [ColorUsage(false, true)] public Color color = Color.red;
            [Tooltip("飄浮位置（公尺；以主角為準：x 右、y 上、z 前）。")]
            public Vector3 position;
        }

        [Header("材質")]
        [SerializeField] private Material _orbMaterial;
        [SerializeField] private Material _beamMaterial;

        [Header("浮游砲（清單順序 = 輪流發射的順序）")]
        [SerializeField] private Orb[] _orbs =
        {
            new Orb { color = new Color(0.90f, 0.04f, 0.05f), position = new Vector3( 0.47f, 1.98f, -0.25f) },
            new Orb { color = new Color(1.00f, 0.28f, 0.02f), position = new Vector3(-0.45f, 2.02f, -0.25f) },
            new Orb { color = new Color(1.00f, 0.78f, 0.03f), position = new Vector3( 0.22f, 1.85f, -0.35f) },
            new Orb { color = new Color(0.05f, 0.50f, 0.12f), position = new Vector3(-0.33f, 1.66f, -0.35f) },
            new Orb { color = new Color(0.06f, 0.12f, 0.80f), position = new Vector3( 0.48f, 1.40f, -0.25f) },
            new Orb { color = new Color(0.38f, 0.06f, 0.55f), position = new Vector3(-0.62f, 1.48f, -0.15f) },
        };
        [SerializeField, Min(0.01f)] private float _orbDiameter = 0.15f;
        [SerializeField, Min(0f)] private float _bobHeight = 0.04f;
        [SerializeField, Min(0.01f), Tooltip("跟上主角的延遲（秒）。越大越飄。")] private float _followTime = 0.12f;
        [SerializeField, Min(0f), Tooltip("換到調色盤後，等多久開始浮現（秒）。")] private float _appearDelay = 0.2f;

        [Header("光砲")]
        [SerializeField, Min(0.01f), Tooltip("單發光砲的粗細（半徑，公尺）。")] private float _beamRadius = 0.13f;
        [SerializeField, Min(0.01f), Tooltip("射完之後變細消失的時間（秒）。")] private float _beamFadeTime = 0.16f;
        [SerializeField, Min(0f), Tooltip("發射時浮游砲往後彈多遠（公尺）。")] private float _recoil = 0.22f;

        private enum BeamStyle { Shot, Blast, Column }

        private class OrbState
        {
            public Transform t;
            public Vector3 velocity;
            public float visible;    // 0~1 浮現程度
            public float charge = 1f; // 剛射完會變小，再慢慢補滿
            public float recoil;
        }

        private class Beam
        {
            public GameObject go;
            public MeshRenderer renderer;
            public bool alive, released;
            public BeamStyle style;
            public int orb;
            public Vector3 start, end;
            public float radius, grow, fade;
        }

        private PlayerController _player;
        private PlayerAttackHitbox _hitbox;
        private Transform _root;
        private OrbState[] _states;
        private readonly List<Beam> _beams = new List<Beam>();
        private Mesh _beamMesh;
        private Material _dropMaterial;
        private ParticleSystem _drops;
        private MaterialPropertyBlock _block;
        private bool _equipped;
        private float _equipTime;
        private int _nextOrb;
        private int _lastSwing = -1;
        private int _lastHits;
        private bool _swingOpen;
        private bool _blastFired;
        private object _gatherMove;

        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int LengthId = Shader.PropertyToID("_BeamLength");
        private static readonly int RadiusId = Shader.PropertyToID("_BeamRadius");
        private static readonly int DissolveId = Shader.PropertyToID("_Dissolve");

        private void Start()
        {
            _player = GetComponent<PlayerController>();
            _hitbox = _player.Combat != null ? _player.Combat.Hitbox : null;
            if (_orbMaterial == null || _beamMaterial == null || _orbs.Length == 0)
            {
                Debug.LogWarning("[PaletteOrbs] 沒有設定材質或浮游砲，不顯示。", this);
                enabled = false;
                return;
            }
            _block = new MaterialPropertyBlock();
            _beamMesh = BuildBeamMesh();
            Build();
            if (_hitbox != null) { _lastSwing = _hitbox.SwingId; _lastHits = _hitbox.TotalHits; }
            _player.OnWeaponSwitched += HandleWeapon;
            HandleWeapon(_player.Combat != null ? _player.Combat.CurrentWeaponIndex : 1);
        }

        private void OnDestroy()
        {
            if (_player != null) _player.OnWeaponSwitched -= HandleWeapon;
            if (_beamMesh != null) Destroy(_beamMesh);
            if (_dropMaterial != null) Destroy(_dropMaterial);
        }

        private void HandleWeapon(int weapon)
        {
            bool equip = weapon == PaletteWeapon;
            if (equip && !_equipped)
            {
                _equipTime = 0f;
                for (int i = 0; i < _states.Length; i++) _states[i].t.position = OrbTarget(i, false);
            }
            _equipped = equip;
        }

        private void LateUpdate()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;   // 暫停中

            if (_equipped) _equipTime += dt;
            bool gather = _equipped && WantsGather();
            UpdateOrbs(dt, gather);
            UpdateSwing();
            UpdateBeams(dt);
        }

        // ── 浮游砲 ─────────────────────────────────────────────────────

        private Vector3 OrbTarget(int i, bool gather)
        {
            Vector3 local;
            if (gather)
            {
                float a = (i / (float)_orbs.Length + Time.time * 0.8f) * Mathf.PI * 2f;
                local = new Vector3(Mathf.Cos(a) * 0.32f, 1.2f + Mathf.Sin(a) * 0.32f, 0.6f);
            }
            else
            {
                local = _orbs[i].position;
                float phase = Time.time * 1.7f + i * 1.9f;
                local.y += Mathf.Sin(phase) * _bobHeight;
                local.x += Mathf.Cos(phase * 0.6f) * _bobHeight * 0.5f;
            }
            return transform.position + transform.rotation * local;
        }

        private void UpdateOrbs(float dt, bool gather)
        {
            for (int i = 0; i < _states.Length; i++)
            {
                var s = _states[i];
                bool show = _equipped && _equipTime > _appearDelay + i * 0.07f;
                s.visible = Mathf.MoveTowards(s.visible, show ? 1f : 0f, dt / (show ? 0.35f : 0.15f));
                s.charge = Mathf.MoveTowards(s.charge, 1f, dt / 0.35f);
                s.recoil = Mathf.MoveTowards(s.recoil, 0f, dt * _recoil / 0.2f);

                var target = OrbTarget(i, gather) - transform.forward * s.recoil;
                if ((target - s.t.position).sqrMagnitude > 9f) { s.t.position = target; s.velocity = Vector3.zero; }   // 傳送
                else s.t.position = Vector3.SmoothDamp(s.t.position, target, ref s.velocity,
                                                      gather ? 0.05f : _followTime, Mathf.Infinity, dt);

                // 浮現時稍微彈大一點再回來
                float pop = s.visible * (1f + 0.35f * Mathf.Sin(s.visible * Mathf.PI));
                s.t.localScale = Vector3.one * (_orbDiameter * pop * Mathf.Lerp(0.55f, 1f, s.charge));
                if (s.t.gameObject.activeSelf != s.visible > 0f) s.t.gameObject.SetActive(s.visible > 0f);
            }
        }

        /// <summary>這一招後面有水平柱狀的齊射，而且還沒射完 → 浮游砲先聚到身前。</summary>
        private bool WantsGather()
        {
            object move = null;
            List<HitWindow> windows = null;
            if (_player.CurrentStateType == PlayerStateType.MoveAttack)
            {
                var m = _player.MoveAttackDebug != null ? _player.MoveAttackDebug.CurrentMove : null;
                move = m;
                windows = m?.hitWindows;
            }
            else if (_player.CurrentStateType == PlayerStateType.SpecialSkill)
            {
                var set = _player.Feedback != null ? _player.Feedback.GetComboSet(PaletteWeapon) : null;
                move = set;
                windows = set?.specialHitWindows;
            }
            if (!ReferenceEquals(move, _gatherMove)) { _gatherMove = move; _blastFired = false; }
            if (windows == null) return false;
            if (_blastFired && !_swingOpen) return false;
            foreach (var w in windows)
                if (w.customHitbox && StyleOf(w.hitbox, out var style) && style == BeamStyle.Blast) return true;
            return false;
        }

        // ── 發射 ───────────────────────────────────────────────────────

        private static bool StyleOf(HitboxShape shape, out BeamStyle style)
        {
            style = BeamStyle.Shot;
            if (shape == null) return false;
            if (shape.motion == HitboxMotion.Projectile) return true;
            if (shape.shape != HitboxShapeType.Capsule || shape.anchor != HitboxAnchor.Player) return false;
            style = Mathf.Abs((Quaternion.Euler(shape.rotation) * Vector3.forward).y) > 0.7f ? BeamStyle.Column : BeamStyle.Blast;
            return true;
        }

        private void UpdateSwing()
        {
            if (_hitbox == null) return;
            bool open = _hitbox.isActiveAndEnabled;
            if (_hitbox.SwingId != _lastSwing)
            {
                _lastSwing = _hitbox.SwingId;
                ReleaseBeams();
                if (open && _equipped) Fire(_hitbox.ActiveShape);
            }
            else if (!open && _swingOpen) ReleaseBeams();
            _swingOpen = open;

            if (_hitbox.TotalHits != _lastHits)
            {
                _lastHits = _hitbox.TotalHits;
                foreach (var b in _beams)
                    if (b.alive && !b.released) Splash(Vector3.Lerp(b.start, b.end, b.grow), b.start - b.end, _orbs[b.orb].color, 9, 3.5f);
            }
        }

        private void ReleaseBeams()
        {
            foreach (var b in _beams) b.released = true;
        }

        private void Fire(HitboxShape shape)
        {
            if (!StyleOf(shape, out var style))
            {
                if (_player.CurrentStateType == PlayerStateType.SpecialSkill) Burst();
                return;
            }
            if (style == BeamStyle.Shot)
            {
                var from = _hitbox.ProjectileStart;
                var end = from + _hitbox.ProjectileDirection * shape.projectileDistance;
                int count = shape.size.x >= MultiShotDiameter ? Mathf.Min(3, _orbs.Length) : 1;
                var side = Vector3.Cross(Vector3.up, _hitbox.ProjectileDirection) * Mathf.Max(0f, shape.Radius - _beamRadius);
                for (int i = 0; i < count; i++)
                {
                    int orb = _nextOrb;
                    _nextOrb = (_nextOrb + 1) % _orbs.Length;
                    // 三顆齊射：在判定的寬度內散開；靠哪一側的浮游砲就射哪一側，不交叉
                    float offset = count == 1 ? 0f : Mathf.Clamp(_orbs[orb].position.x / 0.45f, -1f, 1f);
                    Spawn(style, orb, end + side * offset, _beamRadius);
                }
            }
            else
            {
                for (int i = 0; i < _orbs.Length; i++) Spawn(style, i, Vector3.zero, shape.Radius * 0.42f);
                if (style == BeamStyle.Blast) _blastFired = true;
            }
        }

        /// <summary>秘劍第一下：點完顏色，六顆顏料同時向四周炸開（聚在身前的浮游砲各噴一圈）。</summary>
        private void Burst()
        {
            var center = transform.position + transform.rotation * new Vector3(0f, 1.1f, 0.2f);
            for (int i = 0; i < _states.Length; i++)
            {
                _states[i].charge = 0f;
                Splash(_states[i].t.position, _states[i].t.position - center, _orbs[i].color, 14, 4f);
            }
        }

        private void Spawn(BeamStyle style, int orb, Vector3 end, float radius)
        {
            Beam beam = null;
            foreach (var b in _beams) if (!b.alive) { beam = b; break; }
            if (beam == null) { beam = NewBeam(); _beams.Add(beam); }
            beam.alive = true;
            beam.released = false;
            beam.style = style;
            beam.orb = orb;
            beam.end = end;
            beam.radius = radius;
            beam.grow = beam.fade = 0f;
            beam.go.SetActive(true);

            var s = _states[orb];
            s.charge = 0f;
            s.recoil = _recoil;
            if (style != BeamStyle.Column) Splash(s.t.position, transform.forward, _orbs[orb].color, 5, 2.5f);
        }

        private void UpdateBeams(float dt)
        {
            foreach (var b in _beams)
            {
                if (!b.alive) continue;
                if (b.released)
                {
                    b.fade += dt / _beamFadeTime;
                    if (b.fade >= 1f) { b.alive = false; b.go.SetActive(false); continue; }
                }
                else
                {
                    // 砲頭跟著判定走；柱狀判定一開就是全長，光砲用前 1/3 的時間衝到底
                    float p = _hitbox.ActiveProgress;
                    b.grow = b.style == BeamStyle.Shot ? p : Mathf.Clamp01(p * 3f);
                    if (b.style != BeamStyle.Shot) PlaceOnCapsule(b);
                }
                if (b.style != BeamStyle.Column) b.start = _states[b.orb].t.position;

                var full = b.end - b.start;
                float length = full.magnitude * b.grow + b.radius;
                if (full.sqrMagnitude > 0.0001f)
                    b.go.transform.SetPositionAndRotation(b.start, Quaternion.LookRotation(full, Mathf.Abs(full.normalized.y) > 0.95f ? Vector3.forward : Vector3.up));
                _block.SetColor(ColorId, _orbs[b.orb].color);
                _block.SetFloat(LengthId, length);
                _block.SetFloat(RadiusId, b.radius * (1f - b.fade * b.fade));
                _block.SetFloat(DissolveId, b.fade * 0.8f);
                b.renderer.SetPropertyBlock(_block);
            }
        }

        /// <summary>六色齊射／顏料柱：六道圍成一圈，合起來剛好填滿判定的柱子。</summary>
        private void PlaceOnCapsule(Beam b)
        {
            var shape = _hitbox.ActiveShape;
            if (shape == null || _hitbox.ActiveSlotCount == 0) return;
            var pose = _hitbox.GetSlotPose(0);
            var axis = pose.rotation * Vector3.forward;
            if (b.style == BeamStyle.Column && axis.y < 0f) axis = -axis;   // 一律由下往上噴
            float angle = b.orb * 360f / _orbs.Length + Time.time * 240f;
            var ring = Quaternion.AngleAxis(angle, axis) * (pose.rotation * Vector3.right) * (shape.Radius * 0.55f);
            var half = axis * (shape.CapsuleLength * 0.5f);
            b.end = pose.position + half + ring;
            if (b.style == BeamStyle.Column) b.start = pose.position - half + ring;
        }

        // ── 建立物件 ───────────────────────────────────────────────────

        private void Build()
        {
            _root = new GameObject("PaletteOrbs").transform;
            _root.SetParent(transform, false);
            var ps = transform.lossyScale;
            _root.localScale = new Vector3(1f / ps.x, 1f / ps.y, 1f / ps.z);

            _states = new OrbState[_orbs.Length];
            for (int i = 0; i < _orbs.Length; i++)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                go.name = "PaintOrb" + i;
                var col = go.GetComponent<Collider>();
                col.enabled = false;   // Destroy 要到這一幀結束才生效，先關掉避免碰撞
                Destroy(col);
                go.transform.SetParent(_root, false);
                go.transform.localScale = Vector3.zero;
                var r = go.GetComponent<MeshRenderer>();
                Setup(r, _orbMaterial);
                _block.Clear();
                _block.SetColor(ColorId, _orbs[i].color);
                r.SetPropertyBlock(_block);
                go.SetActive(false);
                _states[i] = new OrbState { t = go.transform };
            }
            _block.Clear();
            BuildDrops(_states[0].t.GetComponent<MeshFilter>().sharedMesh);
        }

        private static void Setup(Renderer r, Material m)
        {
            r.sharedMaterial = m;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
        }

        private Beam NewBeam()
        {
            var go = new GameObject("PaintBeam");
            go.transform.SetParent(_root, false);
            go.AddComponent<MeshFilter>().sharedMesh = _beamMesh;
            var r = go.AddComponent<MeshRenderer>();
            Setup(r, _beamMaterial);
            return new Beam { go = go, renderer = r };
        }

        private void BuildDrops(Mesh mesh)
        {
            var go = new GameObject("PaintDrops");
            go.SetActive(false);
            go.transform.SetParent(_root, false);
            _drops = go.AddComponent<ParticleSystem>();
            var main = _drops.main;
            main.playOnAwake = false;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.gravityModifier = 1.2f;
            main.maxParticles = 300;
            var emission = _drops.emission;
            emission.enabled = false;
            var shape = _drops.shape;
            shape.enabled = false;
            var size = _drops.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 1f, 1f, 0f));
            _dropMaterial = new Material(_orbMaterial);
            _dropMaterial.SetColor(ColorId, Color.white);
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Mesh;
            r.mesh = mesh;
            r.enableGPUInstancing = false;
            Setup(r, _dropMaterial);
            go.SetActive(true);
        }

        private void Splash(Vector3 position, Vector3 direction, Color color, int count, float speed)
        {
            direction = direction.sqrMagnitude > 0.0001f ? direction.normalized : Vector3.up;
            for (int i = 0; i < count; i++)
            {
                var p = new ParticleSystem.EmitParams
                {
                    position = position,
                    velocity = (direction + Random.insideUnitSphere * 0.9f) * (speed * Random.Range(0.5f, 1.1f)),
                    startColor = color,
                    startSize = Random.Range(0.03f, 0.08f),
                    startLifetime = Random.Range(0.25f, 0.5f),
                };
                _drops.Emit(p, 1);
            }
        }

        /// <summary>光砲網格：圓管＋圓頭，z 只是「哪一段」的參數，真正的形狀在 PaintBeam.shader 算。</summary>
        private static Mesh BuildBeamMesh()
        {
            const int sides = 16, tail = 6, body = 40, head = 8;
            var verts = new List<Vector3>();
            var tris = new List<int>();
            int rings = tail + body + head + 1;
            for (int r = 0; r < rings; r++)
            {
                float k = r < tail ? r / (float)tail
                        : r < tail + body ? 1f + (r - tail) / (float)body
                        : 2f + Mathf.Sin((r - tail - body) / (float)head * Mathf.PI * 0.5f);
                for (int s = 0; s < sides; s++)
                {
                    float a = s * Mathf.PI * 2f / sides;
                    verts.Add(new Vector3(Mathf.Cos(a), Mathf.Sin(a), k));
                }
            }
            for (int r = 0; r < rings - 1; r++)
                for (int s = 0; s < sides; s++)
                {
                    int a = r * sides + s, b = r * sides + (s + 1) % sides, c = a + sides, d = b + sides;
                    tris.Add(a); tris.Add(b); tris.Add(c);
                    tris.Add(b); tris.Add(d); tris.Add(c);
                }
            var mesh = new Mesh { name = "PaintBeam" };
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.bounds = new Bounds(new Vector3(0f, 0f, 5f), new Vector3(4f, 4f, 14f));   // 實際長度由 shader 決定，給夠大的範圍避免被剔除
            mesh.UploadMeshData(true);
            return mesh;
        }
    }
}
