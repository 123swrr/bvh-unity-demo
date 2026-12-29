using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using UnityEngine.Rendering;

namespace BvhDemo
{
    public sealed class SphereHitRelay : MonoBehaviour
    {
        public UnityPhysxSphereDemo Owner;
        public int Index;

        private void OnCollisionEnter(Collision collision)
        {
            if (Owner == null) return;
            if (collision.rigidbody != null && collision.contactCount > 0)
            {
                ContactPoint cp = collision.GetContact(0);
                Owner.NotifySphereHit(Index, cp.point, cp.normal);
            }
        }
    }

    /// <summary>
    /// 统一驱动的 2D → 3D 球体碰撞演出与多后端性能对比 Demo：
    /// - 支持 Unity PhysX 以及自研 bvh_broadphase.dll 的 5 种宽相算法（BruteForce / PointerBVH / FlatMedian / FlatSAH / FlatBinnedSAH）
    /// - 可在运行途中无缝切换碰撞后端，所有后端在「性能曲线」页同图叠加对比
    /// </summary>
    public sealed class UnityPhysxSphereDemo : MonoBehaviour
    {
        private enum ShowcasePhase
        {
            Act1_2DTeaching,
            Act2_MorphTo3D,
            Act3_3DShowcase
        }

        private struct ContactVisual
        {
            public Vector3 Point;
            public Vector3 Normal;
            public float Life;
            public float MaxLife;
        }

        private struct SphereSnapshot
        {
            public Vector3 Position;
            public Vector3 Velocity;
            public float Radius;
            public float Mass;
            public bool FreezeZ;
            public bool IsHeavy;
            public bool IsHero;
        }

        [Header("Box Dimensions")]
        [SerializeField] private float boxHalfX = 12f;
        [SerializeField] private float boxHalfY = 7.5f;
        [SerializeField] private float boxHalfZ2D = 1.45f;
        [SerializeField] private float boxHalfZ3D = 10.0f;

        // 默认参数（不加 SerializeField，避免旧场景序列化覆盖最新默认值）
        private int maxBodies = 2500;
        private float spawnRatePerSec = 50f;
        private bool useGravity = true;
        private float restitution = 0.90f;
        private int solverIterations = 1;

        private bool showContactMarkers = false;
        private bool showVelocityArrows = false;
        private bool showFloorGrid = false;

        private readonly int[] _maxBodyPresets = { 500, 1000, 2500, 4000 };
        private readonly string[] _backendNames =
        {
            "Unity PhysX", "BruteForce", "PointerBVH", "FlatMedian", "FlatSAH", "FlatBinnedSAH"
        };

        // 备份编辑器原物理设置
        private SimulationMode _savedSimulationMode;
        private bool _savedAutoSyncTransforms;
        private int _savedSolverIterations;
        private int _savedSolverVelocityIterations;
        private Vector3 _savedGravity;

        // UI 状态
        private bool _settingsOpen;
        private bool _showBenchmarkPage;
        private string _maxBodiesInput = "2500";
        private readonly BenchmarkGraphView _benchmarkView = new BenchmarkGraphView();

        // 碰撞后端状态
        private string _activeBackend = "Unity PhysX";
        private bool _nativeReady;
        private IntPtr _physWorld = IntPtr.Zero;
        private BvhSphereBody[] _nativeBodies = new BvhSphereBody[256];
        private BvhContact[] _nativeContacts = new BvhContact[256];
        private BvhPhysStepStats _lastNativeStats;
        private bool IsUsingNative => _activeBackend != "Unity PhysX" && _nativeReady && _physWorld != IntPtr.Zero;

        // 场景对象与材质
        private GameObject _boxRoot;
        private GameObject _gridRoot;
        private GameObject _spheresRoot;
        private GameObject _visualsRoot;
        private Transform _wallFront;
        private Transform _wallBack;
        private LineRenderer[] _boxEdges = new LineRenderer[12];
        private LineRenderer[] _gridLines;

        private Material _sphereMat;
        private Material _contactDotMat;
        private Material _boxLineMat;
        private Material _gridLineMat;
        private Material _glLineMat;
        private PhysicsMaterial _spherePhysMat;
        private MaterialPropertyBlock _mpb;

        // 接触点红点池（Game 视图可见）
        private const int MaxContactVisuals = 64;
        private readonly List<ContactVisual> _contactVisuals = new List<ContactVisual>(MaxContactVisuals);
        private Transform[] _contactDotPool = new Transform[MaxContactVisuals];

        // 球体列表（Unity PhysX 模式下 _bodies 有刚体，自研 DLL 模式下为 null，纯视觉 Transform）
        private readonly List<Transform> _transforms = new List<Transform>(2560);
        private readonly List<Rigidbody> _bodies = new List<Rigidbody>(2560);
        private readonly List<MeshRenderer> _renderers = new List<MeshRenderer>(2560);
        private readonly List<float> _radii = new List<float>(2560);
        private readonly List<float> _masses = new List<float>(2560);
        private readonly List<float> _flashTimers = new List<float>(2560);
        private readonly List<bool> _isHeroBall = new List<bool>(2560);
        private readonly List<bool> _isHeavyBall = new List<bool>(2560);

        // 演出状态
        private ShowcasePhase _phase = ShowcasePhase.Act1_2DTeaching;
        private float _actTime;
        private float _currentHalfZ;
        private bool _spawnedSecondBall;
        private bool _firstImpactTriggered;
        private float _slowMoTimer;
        private float _spawnAccumulator;
        private bool _unfrozeZ;
        private bool _paused;
        private System.Random _rng;

        // 摄像机参数（2D 正视 → 3D 透视平滑过渡）
        private readonly Vector3 _cam2DPos = new Vector3(0f, 0f, -38f);
        private readonly Vector3 _cam3DPos = new Vector3(19.5f, 11.5f, -31.5f);
        private const float Cam2DFov = 30f;
        private const float Cam3DFov = 46f;

        // 计时与统计
        private readonly Stopwatch _stopwatch = new Stopwatch();
        private float _physicsAccum;
        private double _lastStepMs;
        private double _smoothedStepMs;
        private float _smoothedFps = 60f;

        // 样式与颜色
        private GUIStyle _bannerStyle;
        private GUIStyle _hudTextStyle;
        private GUIStyle _hudSubStyle;
        private GUIStyle _sectionStyle;
        private GUIStyle _settingsTitleStyle;
        private GUIStyle _settingsLabelStyle;
        private GUIStyle _valueBadgeStyle;
        private GUIStyle _inputFieldStyle;
        private GUIStyle _settingsButtonStyle;
        private Texture2D _whiteTex;

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly Color BgColor = new Color(0.05f, 0.07f, 0.11f);
        private static readonly Color BoxEdgeColor = new Color(0.68f, 0.86f, 1.0f, 0.92f);
        private static readonly Color GridLineColor = new Color(0.32f, 0.48f, 0.68f, 0.38f);
        private static readonly Color IdleColor = new Color(0.20f, 0.62f, 0.98f);
        private static readonly Color HeroA_Color = new Color(0.18f, 0.85f, 0.98f);
        private static readonly Color HeroB_Color = new Color(1.00f, 0.45f, 0.18f);
        private static readonly Color FastColor = new Color(0.22f, 0.95f, 0.78f);
        private static readonly Color HitColor = new Color(1.00f, 0.34f, 0.12f);
        private static readonly Color HeavyColor = new Color(1.00f, 0.82f, 0.16f);
        private const float FlashDuration = 0.22f;

        // 演出时间节点
        private const float Act1SecondBallTime = 0.65f;
        private const float Act1ExtraBallsTime = 3.20f;
        private const float Act1EndTime = 4.90f;
        private const float Act2EndTime = 10.20f;
        private const float SlowMoDurationReal = 1.25f;

        private void Start()
        {
            _savedSimulationMode = Physics.simulationMode;
            _savedAutoSyncTransforms = Physics.autoSyncTransforms;
            _savedSolverIterations = Physics.defaultSolverIterations;
            _savedSolverVelocityIterations = Physics.defaultSolverVelocityIterations;
            _savedGravity = Physics.gravity;

            Physics.simulationMode = SimulationMode.Script;
            Physics.autoSyncTransforms = false;

            _mpb = new MaterialPropertyBlock();
            _whiteTex = Texture2D.whiteTexture;
            _maxBodiesInput = maxBodies.ToString();

            InitNativePlugin();
            CreateMaterials();
            BuildGlassBoxAndGrid();
            BuildContactDotPool();
            ApplyPhysicsSettings();

            RenderPipelineManager.endCameraRendering += OnEndCameraRendering;
            RestartShowcase();
        }

        private void InitNativePlugin()
        {
            try
            {
                int abi = BvhNative.bvh_abi_version();
                if (abi != BvhNative.ExpectedAbiVersion)
                {
                    UnityEngine.Debug.LogError($"bvh_broadphase.dll ABI 版本不匹配：期望 {BvhNative.ExpectedAbiVersion}，实际 {abi}");
                    _nativeReady = false;
                    return;
                }

                _physWorld = BvhNative.bvh_phys_create();
                _nativeReady = (_physWorld != IntPtr.Zero);
            }
            catch (Exception ex)
            {
                UnityEngine.Debug.LogError($"无法加载 bvh_broadphase.dll：{ex.Message}");
                _nativeReady = false;
            }
        }

        private void OnDestroy()
        {
            RenderPipelineManager.endCameraRendering -= OnEndCameraRendering;

            if (_physWorld != IntPtr.Zero)
            {
                BvhNative.bvh_phys_destroy(_physWorld);
                _physWorld = IntPtr.Zero;
            }

            Physics.simulationMode = _savedSimulationMode;
            Physics.autoSyncTransforms = _savedAutoSyncTransforms;
            Physics.defaultSolverIterations = _savedSolverIterations;
            Physics.defaultSolverVelocityIterations = _savedSolverVelocityIterations;
            Physics.gravity = _savedGravity;

            if (_sphereMat != null) Destroy(_sphereMat);
            if (_contactDotMat != null) Destroy(_contactDotMat);
            if (_boxLineMat != null) Destroy(_boxLineMat);
            if (_gridLineMat != null) Destroy(_gridLineMat);
            if (_glLineMat != null) Destroy(_glLineMat);
            if (_spherePhysMat != null) Destroy(_spherePhysMat);
        }

        private void Update()
        {
            float realDt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            float instantFps = (realDt > 0.0001f) ? (1f / realDt) : 60f;
            _smoothedFps = Mathf.Lerp(_smoothedFps, instantFps, 0.1f);

            if (!_paused)
            {
                UpdateChoreography(realDt);

                float timeScale = 1f;
                if (_slowMoTimer > 0f)
                {
                    _slowMoTimer -= realDt;
                    float t = Mathf.Clamp01(_slowMoTimer / SlowMoDurationReal);
                    timeScale = Mathf.Lerp(1f, 0.20f, Mathf.SmoothStep(0f, 1f, Mathf.Min(1f, t * 1.6f)));
                }

                _physicsAccum += realDt * timeScale;
                const float fixedDt = SphereDemoConfig.FixedStepDt;
                int substeps = 0;
                bool stepped = false;
                while (_physicsAccum >= fixedDt && substeps < 3)
                {
                    StepPhysics(fixedDt);
                    _physicsAccum -= fixedDt;
                    substeps++;
                    stepped = true;
                }

                // 仅在 3D 场景运行期间记录纯净的物理单步耗时
                if (!_showBenchmarkPage && _phase == ShowcasePhase.Act3_3DShowcase)
                {
                    _benchmarkView.RecordFrame(_transforms.Count, _lastStepMs, stepped, realDt, allowBucketFlush: true);
                }

                DecayContactVisuals(realDt);
            }

            UpdateBoxGeometry();
            UpdateSphereColors(realDt);
        }

        private void UpdateChoreography(float realDt)
        {
            _actTime += realDt;

            if (_phase == ShowcasePhase.Act1_2DTeaching)
            {
                if (!_spawnedSecondBall && _actTime >= Act1SecondBallTime)
                {
                    _spawnedSecondBall = true;
                    SpawnSphere(new Vector3(-8.4f, -0.65f, 0f), new Vector3(11.5f, 0f, 0f), 1.25f, 4f, true, false, true);
                }

                if (_actTime >= Act1ExtraBallsTime && _transforms.Count < 8)
                {
                    _spawnAccumulator += realDt;
                    if (_spawnAccumulator >= 0.28f)
                    {
                        _spawnAccumulator = 0f;
                        SpawnRandomSphere(is2D: true);
                    }
                }

                SetCameraPose(0f);
                _currentHalfZ = boxHalfZ2D;

                if (_actTime >= Act1EndTime)
                {
                    _phase = ShowcasePhase.Act2_MorphTo3D;
                    _spawnAccumulator = 0f;
                    ApplyPhysicsSettings();
                }
            }
            else if (_phase == ShowcasePhase.Act2_MorphTo3D)
            {
                float rawT = Mathf.Clamp01((_actTime - Act1EndTime) / (Act2EndTime - Act1EndTime));
                float smoothT = rawT * rawT * (3f - 2f * rawT);

                _currentHalfZ = Mathf.Lerp(boxHalfZ2D, boxHalfZ3D, smoothT);
                SetCameraPose(smoothT);
                if (IsUsingNative) SyncNativeConfig();

                if (!_unfrozeZ && rawT >= 0.16f)
                {
                    _unfrozeZ = true;
                    UnfreezeAllZAndNudge();
                }

                SpawnWithRate(realDt, is2D: !_unfrozeZ, maxPerFrame: 12);

                if (rawT >= 1f)
                {
                    _phase = ShowcasePhase.Act3_3DShowcase;
                    _benchmarkView.ResetAccumulator();
                    if (IsUsingNative) SyncNativeConfig();
                }
            }
            else
            {
                _currentHalfZ = boxHalfZ3D;
                SetCameraPose(1f);
                SpawnWithRate(realDt, is2D: false, maxPerFrame: 15);
            }
        }

        private void SpawnWithRate(float realDt, bool is2D, int maxPerFrame)
        {
            if (_transforms.Count >= maxBodies || spawnRatePerSec <= 0f) return;
            _spawnAccumulator += realDt * spawnRatePerSec;
            int toSpawn = Mathf.Min(Mathf.FloorToInt(_spawnAccumulator), maxBodies - _transforms.Count, maxPerFrame);
            if (toSpawn > 0)
            {
                _spawnAccumulator -= toSpawn;
                for (int i = 0; i < toSpawn; i++)
                {
                    SpawnRandomSphere(is2D);
                }
            }
        }

        private void SwitchBackend(string targetBackend)
        {
            if (targetBackend == _activeBackend) return;
            if (targetBackend != "Unity PhysX" && (!_nativeReady || _physWorld == IntPtr.Zero)) return;

            bool oldNative = IsUsingNative;
            bool newNative = (targetBackend != "Unity PhysX");

            // 两种自研算法之间切换：零重建，直接换配置！
            if (oldNative && newNative)
            {
                _activeBackend = targetBackend;
                _benchmarkView.SelectBackend(targetBackend);
                SyncNativeConfig();
                _smoothedStepMs = 0.0;
                _lastStepMs = 0.0;
                return;
            }

            // Unity PhysX ↔ 自研 C++ 引擎之间切换：快照所有球体状态并无缝重建
            var snapshot = CaptureSnapshot();
            _activeBackend = targetBackend;
            _benchmarkView.SelectBackend(targetBackend);
            ClearSpheres();
            ApplyPhysicsSettings();

            for (int i = 0; i < snapshot.Count; i++)
            {
                var s = snapshot[i];
                SpawnSphere(s.Position, s.Velocity, s.Radius, s.Mass, s.FreezeZ, s.IsHeavy, s.IsHero);
            }

            _smoothedStepMs = 0.0;
            _lastStepMs = 0.0;
            _lastNativeStats = default;
        }

        private List<SphereSnapshot> CaptureSnapshot()
        {
            int count = _transforms.Count;
            var list = new List<SphereSnapshot>(count);

            if (IsUsingNative)
            {
                EnsureNativeCapacity(count);
                int read = BvhNative.bvh_phys_get_bodies(_physWorld, _nativeBodies, count);
                for (int i = 0; i < read; i++)
                {
                    list.Add(new SphereSnapshot
                    {
                        Position = _nativeBodies[i].position.ToUnity(),
                        Velocity = _nativeBodies[i].velocity.ToUnity(),
                        Radius = _nativeBodies[i].radius,
                        Mass = _masses[i],
                        FreezeZ = !_unfrozeZ,
                        IsHeavy = _isHeavyBall[i],
                        IsHero = _isHeroBall[i]
                    });
                }
            }
            else
            {
                for (int i = 0; i < count; i++)
                {
                    Rigidbody rb = _bodies[i];
                    if (rb == null) continue;
                    list.Add(new SphereSnapshot
                    {
                        Position = rb.position,
                        Velocity = rb.linearVelocity,
                        Radius = _radii[i],
                        Mass = _masses[i],
                        FreezeZ = !_unfrozeZ,
                        IsHeavy = _isHeavyBall[i],
                        IsHero = _isHeroBall[i]
                    });
                }
            }

            return list;
        }

        private void RestartShowcase()
        {
            ClearSpheres();
            _rng = new System.Random(SphereDemoConfig.DefaultSeed);

            _phase = ShowcasePhase.Act1_2DTeaching;
            _actTime = 0f;
            _currentHalfZ = boxHalfZ2D;
            _spawnedSecondBall = false;
            _firstImpactTriggered = false;
            _slowMoTimer = 0f;
            _spawnAccumulator = 0f;
            _unfrozeZ = false;
            _physicsAccum = 0f;
            _smoothedStepMs = 0.0;
            _lastStepMs = 0.0;
            _lastNativeStats = default;

            useGravity = true;
            ApplyPhysicsSettings();

            SetCameraPose(0f);
            UpdateBoxGeometry();

            SpawnSphere(new Vector3(1.6f, 0.4f, 0f), Vector3.zero, 1.25f, 4f, true, false, true);
        }

        private void SkipTo3DSandbox(int initialCount)
        {
            ClearSpheres();
            _rng = new System.Random(SphereDemoConfig.DefaultSeed);

            _phase = ShowcasePhase.Act3_3DShowcase;
            _actTime = Act2EndTime;
            _currentHalfZ = boxHalfZ3D;
            _unfrozeZ = true;
            _slowMoTimer = 0f;
            _spawnAccumulator = 0f;
            _physicsAccum = 0f;
            _smoothedStepMs = 0.0;
            _lastStepMs = 0.0;
            _lastNativeStats = default;
            _benchmarkView.ResetAccumulator();

            ApplyPhysicsSettings();
            SetCameraPose(1f);
            UpdateBoxGeometry();

            int target = Mathf.Clamp(initialCount, 0, maxBodies);
            for (int i = 0; i < target; i++)
            {
                SpawnRandomSphere(is2D: false);
            }
        }

        private void StepPhysics(float dt)
        {
            if (IsUsingNative)
            {
                BvhNative.bvh_phys_step(_physWorld, dt, out _lastNativeStats);
                _lastStepMs = _lastNativeStats.TotalMs;

                int count = _transforms.Count;
                EnsureNativeCapacity(count);
                int read = BvhNative.bvh_phys_get_bodies(_physWorld, _nativeBodies, count);
                for (int i = 0; i < read; i++)
                {
                    if (_transforms[i] != null)
                    {
                        _transforms[i].position = _nativeBodies[i].position.ToUnity();
                    }
                }

                // 从自研窄相读取真实接触点与法线
                int cCount = BvhNative.bvh_phys_get_contacts(_physWorld, _nativeContacts, _nativeContacts.Length);
                for (int i = 0; i < cCount; i++)
                {
                    BvhContact c = _nativeContacts[i];
                    if (c.a >= 0 && c.a < _flashTimers.Count) _flashTimers[c.a] = FlashDuration;
                    if (c.b >= 0 && c.b < _flashTimers.Count) _flashTimers[c.b] = FlashDuration;

                    if (_phase == ShowcasePhase.Act1_2DTeaching && !_firstImpactTriggered && _transforms.Count >= 2)
                    {
                        _firstImpactTriggered = true;
                        _slowMoTimer = SlowMoDurationReal;
                    }

                    if (showContactMarkers && i < MaxContactVisuals)
                    {
                        AddContactVisual(c.point.ToUnity(), c.normal.ToUnity());
                    }
                }
            }
            else
            {
                _stopwatch.Restart();
                Physics.Simulate(dt);
                _stopwatch.Stop();
                _lastStepMs = _stopwatch.Elapsed.TotalMilliseconds;
            }

            _smoothedStepMs = (_smoothedStepMs <= 0.0001)
                ? _lastStepMs
                : _smoothedStepMs * 0.85 + _lastStepMs * 0.15;
        }

        public void NotifySphereHit(int index, Vector3 point, Vector3 normal)
        {
            if (index >= 0 && index < _flashTimers.Count)
            {
                _flashTimers[index] = FlashDuration;
            }

            if (_phase == ShowcasePhase.Act1_2DTeaching && !_firstImpactTriggered && _transforms.Count >= 2)
            {
                _firstImpactTriggered = true;
                _slowMoTimer = SlowMoDurationReal;
            }

            if (showContactMarkers)
            {
                AddContactVisual(point, normal);
            }
        }

        private void AddContactVisual(Vector3 point, Vector3 normal)
        {
            float life = (_phase == ShowcasePhase.Act1_2DTeaching) ? 1.15f : 0.28f;
            if (_contactVisuals.Count >= MaxContactVisuals)
            {
                _contactVisuals.RemoveAt(0);
            }
            _contactVisuals.Add(new ContactVisual
            {
                Point = point,
                Normal = normal.normalized,
                Life = life,
                MaxLife = life
            });
        }

        private void UnfreezeAllZAndNudge()
        {
            if (IsUsingNative)
            {
                var snap = CaptureSnapshot();
                BvhNative.bvh_phys_clear(_physWorld);
                for (int i = 0; i < snap.Count; i++)
                {
                    Vector3 v = snap[i].Velocity;
                    if (Mathf.Abs(v.z) < 0.2f) v.z = Range(-5.5f, 5.5f);
                    var body = new BvhSphereBody
                    {
                        position = BvhVec3.FromUnity(snap[i].Position),
                        velocity = BvhVec3.FromUnity(v),
                        radius = snap[i].Radius,
                        inv_mass = snap[i].Mass > 0f ? 1f / snap[i].Mass : 0f
                    };
                    BvhNative.bvh_phys_add_body(_physWorld, ref body);
                }
                return;
            }

            for (int i = 0; i < _bodies.Count; i++)
            {
                Rigidbody rb = _bodies[i];
                if (rb == null) continue;
                rb.constraints = RigidbodyConstraints.FreezeRotation;
                Vector3 v = rb.linearVelocity;
                if (Mathf.Abs(v.z) < 0.2f)
                {
                    v.z = Range(-5.5f, 5.5f);
                    rb.linearVelocity = v;
                }
            }
        }

        private void SpawnRandomSphere(bool is2D)
        {
            float r = is2D ? Range(0.55f, 0.85f) : Range(0.32f, 0.56f);
            float mass = r * r * r * 4f;
            float px = Range(-boxHalfX + r + 1.0f, boxHalfX - r - 1.0f);
            float py = Range(-boxHalfY + r + 1.0f, boxHalfY - r - 1.0f);
            float pz = is2D ? 0f : Range(-_currentHalfZ + r + 1.0f, _currentHalfZ - r - 1.0f);

            Vector3 vel = new Vector3(
                Range(-7.5f, 7.5f),
                Range(-5.5f, 5.5f),
                is2D ? 0f : Range(-7.5f, 7.5f)
            );

            SpawnSphere(new Vector3(px, py, pz), vel, r, mass, is2D, false, false);
        }

        private void FireHeavyBall()
        {
            Camera cam = Camera.main;
            Vector3 spawnPos = new Vector3(0f, 1.5f, -_currentHalfZ + 2.2f);
            if (cam != null)
            {
                Vector3 fromOrigin = cam.transform.position.normalized;
                spawnPos = new Vector3(
                    Mathf.Clamp(fromOrigin.x * 8f, -boxHalfX + 2.2f, boxHalfX - 2.2f),
                    Mathf.Clamp(fromOrigin.y * 6f, -boxHalfY + 2.2f, boxHalfY - 2.2f),
                    Mathf.Clamp(fromOrigin.z * 8f, -_currentHalfZ + 2.2f, _currentHalfZ - 2.2f)
                );
            }
            Vector3 vel = (-spawnPos).normalized * 25f;
            if (_phase == ShowcasePhase.Act1_2DTeaching) vel.z = 0f;

            SpawnSphere(spawnPos, vel, 1.45f, 65f, _phase == ShowcasePhase.Act1_2DTeaching, true, false);
        }

        private void SpawnSphere(Vector3 pos, Vector3 vel, float radius, float mass, bool freezeZ, bool isHeavy, bool isHero)
        {
            int index = _transforms.Count;
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = isHeavy ? $"HeavyBall_{index}" : (isHero ? $"HeroBall_{index}" : $"Sphere_{index}");
            go.transform.SetParent(_spheresRoot.transform, false);
            go.transform.position = pos;
            go.transform.localScale = Vector3.one * (radius * 2f);

            var mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterial = _sphereMat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;

            Rigidbody rb = null;
            if (IsUsingNative)
            {
                // 自研物理引擎模式：完全移除 Unity Collider 与 Rigidbody，纯由 DLL 驱动
                Destroy(go.GetComponent<Collider>());
                var body = new BvhSphereBody
                {
                    position = BvhVec3.FromUnity(pos),
                    velocity = BvhVec3.FromUnity(vel),
                    radius = radius,
                    inv_mass = mass > 0f ? 1f / mass : 0f
                };
                BvhNative.bvh_phys_add_body(_physWorld, ref body);
                EnsureNativeCapacity(index + 1);
            }
            else
            {
                var col = go.GetComponent<SphereCollider>();
                col.sharedMaterial = _spherePhysMat;

                rb = go.AddComponent<Rigidbody>();
                rb.mass = mass;
                rb.linearDamping = 0f;
                rb.angularDamping = 0f;
                rb.useGravity = true;
                rb.interpolation = RigidbodyInterpolation.None;
                rb.constraints = freezeZ
                    ? (RigidbodyConstraints.FreezePositionZ | RigidbodyConstraints.FreezeRotation)
                    : RigidbodyConstraints.FreezeRotation;
                rb.sleepThreshold = 0f;
                rb.linearVelocity = vel;

                // 仅在开启「接触点与法线」时挂载 OnCollisionEnter，避免无谓的 C++->C# 回调开销污染基准测试
                if (showContactMarkers)
                {
                    var relay = go.AddComponent<SphereHitRelay>();
                    relay.Owner = this;
                    relay.Index = index;
                }
            }

            Color initColor = isHeavy ? HeavyColor : (isHero ? (index == 0 ? HeroA_Color : HeroB_Color) : IdleColor);
            _mpb.Clear();
            _mpb.SetColor(BaseColorId, initColor);
            _mpb.SetColor(ColorId, initColor);
            mr.SetPropertyBlock(_mpb);

            _transforms.Add(go.transform);
            _bodies.Add(rb);
            _renderers.Add(mr);
            _radii.Add(radius);
            _masses.Add(mass);
            _flashTimers.Add(0f);
            _isHeroBall.Add(isHero);
            _isHeavyBall.Add(isHeavy);
        }

        private void ClearSpheres()
        {
            if (_spheresRoot != null) Destroy(_spheresRoot);
            _spheresRoot = new GameObject("Spheres");
            _spheresRoot.transform.SetParent(transform, false);

            if (_physWorld != IntPtr.Zero)
            {
                BvhNative.bvh_phys_clear(_physWorld);
            }

            _transforms.Clear();
            _bodies.Clear();
            _renderers.Clear();
            _radii.Clear();
            _masses.Clear();
            _flashTimers.Clear();
            _isHeroBall.Clear();
            _isHeavyBall.Clear();
            _contactVisuals.Clear();
            HideAllContactDots();
        }

        private void EnsureNativeCapacity(int needed)
        {
            if (_nativeBodies.Length < needed)
            {
                int newSize = Mathf.NextPowerOfTwo(Mathf.Max(256, needed));
                Array.Resize(ref _nativeBodies, newSize);
            }
            if (_nativeContacts.Length < Mathf.Max(256, needed * 2))
            {
                int newSize = Mathf.NextPowerOfTwo(Mathf.Max(256, needed * 2));
                Array.Resize(ref _nativeContacts, newSize);
            }
        }

        private BvhAlgorithm GetNativeAlgorithm()
        {
            return _activeBackend switch
            {
                "BruteForce"    => BvhAlgorithm.BruteForce,
                "PointerBVH"    => BvhAlgorithm.PointerBVH,
                "FlatMedian"    => BvhAlgorithm.FlatMedian,
                "FlatSAH"       => BvhAlgorithm.FlatSAH,
                "FlatBinnedSAH" => BvhAlgorithm.FlatBinnedSAH,
                _               => BvhAlgorithm.FlatBinnedSAH
            };
        }

        private void SyncNativeConfig()
        {
            if (!_nativeReady || _physWorld == IntPtr.Zero) return;
            var cfg = new BvhPhysConfig
            {
                gravity = BvhVec3.FromUnity(useGravity ? SphereDemoConfig.DefaultGravity : Vector3.zero),
                restitution = restitution,
                slop = 0.005f,
                correction_percent = 0.8f,
                world_bounds = new BvhAabb(
                    new Vector3(-boxHalfX, -boxHalfY, -_currentHalfZ),
                    new Vector3( boxHalfX,  boxHalfY,  _currentHalfZ)
                ),
                algo = (int)GetNativeAlgorithm(),
                max_leaf_size = 4
            };
            BvhNative.bvh_phys_set_config(_physWorld, ref cfg);
        }

        private void CreateMaterials()
        {
            Shader litShader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            _sphereMat = new Material(litShader) { name = "SharedSphereMat", enableInstancing = true };
            _sphereMat.SetFloat("_Smoothness", 0.62f);

            Shader unlitShader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
            _contactDotMat = new Material(unlitShader) { name = "ContactDotMat" };
            SetMatColor(_contactDotMat, new Color(1f, 0.16f, 0.16f, 1f));

            Shader lineShader = Shader.Find("Sprites/Default") ?? unlitShader;
            _boxLineMat = new Material(lineShader) { name = "BoxLineMat" };
            _gridLineMat = new Material(lineShader) { name = "GridLineMat" };

            Shader glShader = Shader.Find("Hidden/Internal-Colored") ?? lineShader;
            _glLineMat = new Material(glShader) { name = "OverlayGLLineMat", hideFlags = HideFlags.HideAndDontSave };
            _glLineMat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            _glLineMat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            _glLineMat.SetInt("_Cull", (int)CullMode.Off);
            _glLineMat.SetInt("_ZWrite", 0);

            _spherePhysMat = new PhysicsMaterial("ShowcaseSpherePhysMat")
            {
                dynamicFriction = 0f,
                staticFriction = 0f,
                bounciness = restitution,
                frictionCombine = PhysicsMaterialCombine.Minimum,
                bounceCombine = PhysicsMaterialCombine.Maximum
            };
        }

        private void BuildGlassBoxAndGrid()
        {
            _boxRoot = new GameObject("GlassBox");
            _boxRoot.transform.SetParent(transform, false);

            const float t = 1.0f;
            float ht = t * 0.5f;
            float maxZ = boxHalfZ3D + t;

            CreateWall("Wall_Left",   new Vector3(-boxHalfX - ht, 0f, 0f), new Vector3(t, boxHalfY * 2f + t * 2f, maxZ * 2f));
            CreateWall("Wall_Right",  new Vector3( boxHalfX + ht, 0f, 0f), new Vector3(t, boxHalfY * 2f + t * 2f, maxZ * 2f));
            CreateWall("Wall_Bottom", new Vector3(0f, -boxHalfY - ht, 0f), new Vector3(boxHalfX * 2f + t * 2f, t, maxZ * 2f));
            CreateWall("Wall_Top",    new Vector3(0f,  boxHalfY + ht, 0f), new Vector3(boxHalfX * 2f + t * 2f, t, maxZ * 2f));
            _wallBack  = CreateWall("Wall_Back",  new Vector3(0f, 0f,  boxHalfZ2D + ht), new Vector3(boxHalfX * 2f + t * 2f, boxHalfY * 2f + t * 2f, t)).transform;
            _wallFront = CreateWall("Wall_Front", new Vector3(0f, 0f, -boxHalfZ2D - ht), new Vector3(boxHalfX * 2f + t * 2f, boxHalfY * 2f + t * 2f, t)).transform;

            for (int i = 0; i < 12; i++)
            {
                _boxEdges[i] = CreateLineObj(_boxRoot.transform, $"Edge_{i}", _boxLineMat, 0.085f, BoxEdgeColor);
            }

            _gridRoot = new GameObject("FloorGrid");
            _gridRoot.transform.SetParent(transform, false);
            var list = new List<LineRenderer>();
            for (int i = 0; i < 9; i++) list.Add(CreateLineObj(_gridRoot.transform, $"GridX_{i}", _gridLineMat, 0.04f, GridLineColor));
            for (int i = 0; i < 7; i++) list.Add(CreateLineObj(_gridRoot.transform, $"GridZ_{i}", _gridLineMat, 0.04f, GridLineColor));
            _gridLines = list.ToArray();
        }

        private GameObject CreateWall(string name, Vector3 pos, Vector3 size)
        {
            var go = new GameObject(name);
            go.transform.SetParent(_boxRoot.transform, false);
            go.transform.position = pos;
            var col = go.AddComponent<BoxCollider>();
            col.size = size;
            col.sharedMaterial = _spherePhysMat;
            return go;
        }

        private static LineRenderer CreateLineObj(Transform parent, string name, Material mat, float width, Color color)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.positionCount = 2;
            lr.startWidth = width;
            lr.endWidth = width;
            lr.startColor = color;
            lr.endColor = color;
            lr.useWorldSpace = true;
            lr.sharedMaterial = mat;
            lr.shadowCastingMode = ShadowCastingMode.Off;
            lr.receiveShadows = false;
            return lr;
        }

        private void BuildContactDotPool()
        {
            _visualsRoot = new GameObject("ContactDots");
            _visualsRoot.transform.SetParent(transform, false);
            for (int i = 0; i < MaxContactVisuals; i++)
            {
                var dot = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                dot.name = $"ContactDot_{i}";
                dot.transform.SetParent(_visualsRoot.transform, false);
                Destroy(dot.GetComponent<Collider>());
                var mr = dot.GetComponent<MeshRenderer>();
                mr.sharedMaterial = _contactDotMat;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
                dot.SetActive(false);
                _contactDotPool[i] = dot.transform;
            }
        }

        private void HideAllContactDots()
        {
            if (_contactDotPool == null) return;
            for (int i = 0; i < _contactDotPool.Length; i++)
            {
                if (_contactDotPool[i] != null) _contactDotPool[i].gameObject.SetActive(false);
            }
        }

        private void UpdateBoxGeometry()
        {
            const float ht = 0.5f;
            if (_wallBack != null)  _wallBack.position  = new Vector3(0f, 0f,  _currentHalfZ + ht);
            if (_wallFront != null) _wallFront.position = new Vector3(0f, 0f, -_currentHalfZ - ht);

            float z = _currentHalfZ;
            Vector3 c000 = new Vector3(-boxHalfX, -boxHalfY, -z);
            Vector3 c100 = new Vector3( boxHalfX, -boxHalfY, -z);
            Vector3 c101 = new Vector3( boxHalfX, -boxHalfY,  z);
            Vector3 c001 = new Vector3(-boxHalfX, -boxHalfY,  z);
            Vector3 c010 = new Vector3(-boxHalfX,  boxHalfY, -z);
            Vector3 c110 = new Vector3( boxHalfX,  boxHalfY, -z);
            Vector3 c111 = new Vector3( boxHalfX,  boxHalfY,  z);
            Vector3 c011 = new Vector3(-boxHalfX,  boxHalfY,  z);

            SetEdge(0, c000, c100); SetEdge(1, c100, c101); SetEdge(2, c101, c001); SetEdge(3, c001, c000);
            SetEdge(4, c010, c110); SetEdge(5, c110, c111); SetEdge(6, c111, c011); SetEdge(7, c011, c010);
            SetEdge(8, c000, c010); SetEdge(9, c100, c110); SetEdge(10, c101, c111); SetEdge(11, c001, c011);

            bool showGrid = showFloorGrid && _phase != ShowcasePhase.Act1_2DTeaching;
            _gridRoot.SetActive(showGrid);
            if (showGrid)
            {
                float y = -boxHalfY + 0.02f;
                int idx = 0;
                for (int i = 0; i < 9; i++)
                {
                    float x = Mathf.Lerp(-boxHalfX, boxHalfX, i / 8f);
                    _gridLines[idx].SetPosition(0, new Vector3(x, y, -z));
                    _gridLines[idx].SetPosition(1, new Vector3(x, y,  z));
                    idx++;
                }
                for (int i = 0; i < 7; i++)
                {
                    float gz = Mathf.Lerp(-z, z, i / 6f);
                    _gridLines[idx].SetPosition(0, new Vector3(-boxHalfX, y, gz));
                    _gridLines[idx].SetPosition(1, new Vector3( boxHalfX, y, gz));
                    idx++;
                }
            }
        }

        private void SetEdge(int idx, Vector3 a, Vector3 b)
        {
            _boxEdges[idx].SetPosition(0, a);
            _boxEdges[idx].SetPosition(1, b);
        }

        private void SetCameraPose(float t3D)
        {
            Camera cam = Camera.main;
            if (cam == null) return;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = BgColor;
            cam.transform.position = Vector3.Lerp(_cam2DPos, _cam3DPos, t3D);
            cam.fieldOfView = Mathf.Lerp(Cam2DFov, Cam3DFov, t3D);
            cam.transform.LookAt(Vector3.zero);
        }

        private void SyncPhysxHitRelays()
        {
            if (IsUsingNative) return;
            for (int i = 0; i < _transforms.Count; i++)
            {
                Transform t = _transforms[i];
                if (t == null) continue;
                var existing = t.GetComponent<SphereHitRelay>();
                if (showContactMarkers)
                {
                    if (existing == null)
                    {
                        var relay = t.gameObject.AddComponent<SphereHitRelay>();
                        relay.Owner = this;
                        relay.Index = i;
                    }
                }
                else
                {
                    if (existing != null) Destroy(existing);
                }
            }
        }

        private void ApplyPhysicsSettings()
        {
            Physics.gravity = useGravity ? SphereDemoConfig.DefaultGravity : Vector3.zero;
            Physics.defaultSolverIterations = Mathf.Max(1, solverIterations);
            Physics.defaultSolverVelocityIterations = 1;
            if (_spherePhysMat != null) _spherePhysMat.bounciness = restitution;
            SyncNativeConfig();
        }

        private void DecayContactVisuals(float realDt)
        {
            for (int i = _contactVisuals.Count - 1; i >= 0; i--)
            {
                ContactVisual cv = _contactVisuals[i];
                cv.Life -= realDt;
                if (cv.Life <= 0f) _contactVisuals.RemoveAt(i);
                else _contactVisuals[i] = cv;
            }

            for (int i = 0; i < _contactDotPool.Length; i++)
            {
                if (showContactMarkers && i < _contactVisuals.Count && !_showBenchmarkPage)
                {
                    ContactVisual cv = _contactVisuals[i];
                    float alpha = Mathf.Clamp01(cv.Life / cv.MaxLife);
                    Transform t = _contactDotPool[i];
                    t.gameObject.SetActive(true);
                    t.position = cv.Point;
                    float scale = (_phase == ShowcasePhase.Act1_2DTeaching ? 0.42f : 0.24f) * (0.45f + 0.55f * alpha);
                    t.localScale = Vector3.one * scale;
                }
                else
                {
                    _contactDotPool[i].gameObject.SetActive(false);
                }
            }
        }

        private void UpdateSphereColors(float dt)
        {
            bool fullColorUpdate = _renderers.Count <= 350;
            for (int i = 0; i < _renderers.Count; i++)
            {
                MeshRenderer mr = _renderers[i];
                if (mr == null) continue;

                bool isFlashing = _flashTimers[i] > 0f;
                if (!fullColorUpdate && !isFlashing) continue;

                Color color;
                if (_isHeavyBall[i])
                {
                    color = HeavyColor;
                }
                else if (isFlashing)
                {
                    _flashTimers[i] -= dt;
                    float t = Mathf.Clamp01(Mathf.Max(0f, _flashTimers[i]) / FlashDuration);
                    Color baseCol = _isHeroBall[i] ? (i == 0 ? HeroA_Color : HeroB_Color) : IdleColor;
                    color = Color.Lerp(baseCol, HitColor, t);
                }
                else if (_isHeroBall[i])
                {
                    color = (i == 0) ? HeroA_Color : HeroB_Color;
                }
                else
                {
                    float speed = 0f;
                    if (IsUsingNative && i < _nativeBodies.Length)
                        speed = _nativeBodies[i].velocity.ToUnity().magnitude;
                    else if (_bodies[i] != null)
                        speed = _bodies[i].linearVelocity.magnitude;
                    color = Color.Lerp(IdleColor, FastColor, Mathf.Clamp01(speed / 15f));
                }

                _mpb.Clear();
                _mpb.SetColor(BaseColorId, color);
                _mpb.SetColor(ColorId, color);
                mr.SetPropertyBlock(_mpb);
            }
        }

        private void OnEndCameraRendering(ScriptableRenderContext context, Camera cam)
        {
            if (cam != Camera.main || _glLineMat == null || _showBenchmarkPage) return;
            if (!showContactMarkers && !showVelocityArrows) return;

            _glLineMat.SetPass(0);
            GL.PushMatrix();
            GL.MultMatrix(Matrix4x4.identity);
            GL.Begin(GL.LINES);

            if (showContactMarkers)
            {
                for (int i = 0; i < _contactVisuals.Count; i++)
                {
                    ContactVisual cv = _contactVisuals[i];
                    float alpha = Mathf.Clamp01(cv.Life / cv.MaxLife);
                    float len = (_phase == ShowcasePhase.Act1_2DTeaching) ? 2.6f : 1.15f;
                    GL.Color(new Color(1.0f, 0.92f, 0.18f, alpha));
                    DrawArrow(cv.Point, cv.Normal, len);
                }
            }

            if (showVelocityArrows && _transforms.Count <= 40)
            {
                GL.Color(new Color(0.95f, 0.98f, 1.0f, 0.85f));
                for (int i = 0; i < _transforms.Count; i++)
                {
                    Vector3 pos;
                    Vector3 v;
                    if (IsUsingNative && i < _nativeBodies.Length)
                    {
                        pos = _nativeBodies[i].position.ToUnity();
                        v = _nativeBodies[i].velocity.ToUnity();
                    }
                    else if (_bodies[i] != null)
                    {
                        pos = _bodies[i].position;
                        v = _bodies[i].linearVelocity;
                    }
                    else continue;

                    float spd = v.magnitude;
                    if (spd < 0.25f) continue;
                    float arrowLen = Mathf.Clamp(spd * 0.22f, 0.6f, 3.0f);
                    DrawArrow(pos + v.normalized * _radii[i], v.normalized, arrowLen);
                }
            }

            GL.End();
            GL.PopMatrix();
        }

        private static void DrawArrow(Vector3 origin, Vector3 dir, float len)
        {
            Vector3 tip = origin + dir * len;
            GL.Vertex(origin);
            GL.Vertex(tip);

            Vector3 refAxis = (Mathf.Abs(dir.z) < 0.9f) ? Vector3.forward : Vector3.up;
            Vector3 side = Vector3.Cross(dir, refAxis).normalized * (len * 0.22f);
            Vector3 back = dir * (len * 0.28f);

            GL.Vertex(tip);
            GL.Vertex(tip - back + side);
            GL.Vertex(tip);
            GL.Vertex(tip - back - side);
        }

        private float Range(float min, float max) => min + (max - min) * (float)_rng.NextDouble();

        private static void SetMatColor(Material mat, Color color)
        {
            if (mat.HasProperty(BaseColorId)) mat.SetColor(BaseColorId, color);
            if (mat.HasProperty(ColorId)) mat.SetColor(ColorId, color);
        }

        private void OnGUI()
        {
            EnsureStyles();

            // 界面二：性能曲线
            if (_showBenchmarkPage)
            {
                _benchmarkView.DrawPanel(
                    maxBodies,
                    _nativeReady,
                    onBackendChanged: SwitchBackend,
                    onClose: () => _showBenchmarkPage = false
                );
                return;
            }

            // 界面一：满屏仿真场景
            string stageTitle = _phase switch
            {
                ShowcasePhase.Act1_2DTeaching => showContactMarkers && _firstImpactTriggered
                    ? "第一幕 / 2D 碰撞拆解 — 红点：接触点  |  黄箭：法线方向  |  白箭：速度矢量"
                    : "第一幕 / 2D 平面碰撞",
                ShowcasePhase.Act2_MorphTo3D => "第二幕 / 2D → 3D 空间展开 — 全角度多体碰撞",
                _ => $"第三幕 / 3D 多体物理仿真（后端：{_activeBackend}）"
            };

            float bannerW = Mathf.Min(540f, Screen.width - 360f);
            if (bannerW >= 240f)
            {
                Rect bannerRect = new Rect(14f, 12f, bannerW, 28f);
                DrawPanelRect(bannerRect, new Color(0.05f, 0.08f, 0.14f, 0.72f));
                GUI.Label(bannerRect, stageTitle, _bannerStyle);
            }

            // 右上角迷你工具条
            const float barW = 260f;
            float barX = Screen.width - barW - 12f;
            GUILayout.BeginArea(new Rect(barX, 10f, barW, 34f));
            GUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();
            if (GUILayout.Button(_paused ? "继续" : "暂停", GUILayout.Width(48f), GUILayout.Height(26f))) _paused = !_paused;
            if (GUILayout.Button("重播", GUILayout.Width(48f), GUILayout.Height(26f))) RestartShowcase();
            GUI.color = _settingsOpen ? new Color(0.45f, 0.85f, 1f) : Color.white;
            if (GUILayout.Button("设置", GUILayout.Width(54f), GUILayout.Height(26f))) _settingsOpen = !_settingsOpen;
            GUI.color = Color.white;
            if (GUILayout.Button("性能曲线", GUILayout.Width(74f), GUILayout.Height(26f))) _showBenchmarkPage = true;
            GUILayout.EndHorizontal();
            GUILayout.EndArea();

            // 紧凑实时读数
            Rect statusRect = new Rect(Screen.width - 300f, 42f, 288f, 20f);
            GUI.Label(statusRect, $"FPS {_smoothedFps:F0}  |  刚体 {_transforms.Count}/{maxBodies}  |  {_smoothedStepMs:F2} ms", _hudTextStyle);

            if (IsUsingNative)
            {
                Rect subRect = new Rect(Screen.width - 340f, 60f, 328f, 18f);
                GUI.Label(subRect,
                    $"宽相 {_lastNativeStats.broadphase_ms:F2}  |  窄相 {_lastNativeStats.narrowphase_ms:F2}  |  求解 {_lastNativeStats.solver_ms:F2} ms",
                    _hudSubStyle);
            }

            if (_settingsOpen)
            {
                DrawSettingsDrawer();
            }
        }

        private void DrawSettingsDrawer()
        {
            const float w = 312f;
            const float h = 528f;
            float y = IsUsingNative ? 84f : 68f;
            Rect rect = new Rect(Screen.width - w - 12f, y, w, Mathf.Min(h, Screen.height - y - 12f));

            DrawPanelRect(rect, new Color(0.07f, 0.10f, 0.16f, 0.94f));
            DrawPanelRect(new Rect(rect.x, rect.y, rect.width, 3f), new Color(0.24f, 0.72f, 1.0f, 0.95f));
            DrawPanelOutline(rect, new Color(0.28f, 0.42f, 0.62f, 0.78f), 1.2f);

            GUILayout.BeginArea(new Rect(rect.x + 16f, rect.y + 14f, rect.width - 32f, rect.height - 28f));

            GUILayout.BeginHorizontal();
            GUILayout.Label("仿真参数设置", _settingsTitleStyle);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("×", _settingsButtonStyle, GUILayout.Width(26f), GUILayout.Height(22f)))
            {
                _settingsOpen = false;
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(6f);
            DrawHorizontalDivider(rect.width - 32f);
            GUILayout.Space(6f);

            // 碰撞后端快捷切换
            GUILayout.Label("碰撞后端", _sectionStyle);
            GUILayout.Space(3f);
            for (int row = 0; row < 2; row++)
            {
                GUILayout.BeginHorizontal();
                for (int col = 0; col < 3; col++)
                {
                    int idx = row * 3 + col;
                    string bName = _backendNames[idx];
                    bool enabled = (bName == "Unity PhysX") || _nativeReady;
                    bool active = (bName == _activeBackend);

                    GUI.enabled = enabled;
                    GUI.color = active ? new Color(0.32f, 0.82f, 1.0f) : Color.white;
                    if (GUILayout.Button(bName, _settingsButtonStyle, GUILayout.Height(22f)))
                    {
                        SwitchBackend(bName);
                    }
                }
                GUI.enabled = true;
                GUI.color = Color.white;
                GUILayout.EndHorizontal();
            }

            GUILayout.Space(8f);
            DrawHorizontalDivider(rect.width - 32f);
            GUILayout.Space(6f);

            // 1. 刚体数量上限（默认 2500，支持手动输入）
            GUILayout.BeginHorizontal();
            GUILayout.Label("刚体数量上限", _settingsLabelStyle);
            GUILayout.FlexibleSpace();
            string edited = GUILayout.TextField(_maxBodiesInput, 5, _inputFieldStyle, GUILayout.Width(66f), GUILayout.Height(22f));
            if (edited != _maxBodiesInput)
            {
                _maxBodiesInput = edited;
                if (int.TryParse(edited, out int parsed))
                {
                    maxBodies = Mathf.Clamp(parsed, 10, 5000);
                }
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(3f);
            float sliderVal = GUILayout.HorizontalSlider(Mathf.Clamp(maxBodies, 50, 4000), 50, 4000);
            int snapped = Mathf.RoundToInt(sliderVal / 50f) * 50;
            if (snapped != maxBodies && Mathf.Abs(sliderVal - Mathf.Clamp(maxBodies, 50, 4000)) > 1f)
            {
                maxBodies = snapped;
                _maxBodiesInput = maxBodies.ToString();
            }

            GUILayout.Space(3f);
            GUILayout.BeginHorizontal();
            foreach (int preset in _maxBodyPresets)
            {
                GUI.color = (maxBodies == preset) ? new Color(0.32f, 0.78f, 1.0f) : Color.white;
                if (GUILayout.Button(preset.ToString(), _settingsButtonStyle, GUILayout.Height(22f)))
                {
                    maxBodies = preset;
                    _maxBodiesInput = maxBodies.ToString();
                }
            }
            GUI.color = Color.white;
            GUILayout.EndHorizontal();

            GUILayout.Space(8f);

            // 2. 生成速率（默认 50 个/秒）
            GUILayout.BeginHorizontal();
            GUILayout.Label("生成速率", _settingsLabelStyle);
            GUILayout.FlexibleSpace();
            GUILayout.Label($"{spawnRatePerSec:F0} 个/秒", _valueBadgeStyle);
            GUILayout.EndHorizontal();
            spawnRatePerSec = Mathf.Round(GUILayout.HorizontalSlider(spawnRatePerSec, 0f, 200f));

            GUILayout.Space(8f);

            // 3. 恢复系数
            GUILayout.BeginHorizontal();
            GUILayout.Label("恢复系数", _settingsLabelStyle);
            GUILayout.FlexibleSpace();
            GUILayout.Label($"{restitution:F2}", _valueBadgeStyle);
            GUILayout.EndHorizontal();
            float nextRest = GUILayout.HorizontalSlider(restitution, 0f, 1f);
            if (Mathf.Abs(nextRest - restitution) > 0.001f)
            {
                restitution = nextRest;
                ApplyPhysicsSettings();
            }

            GUILayout.Space(8f);

            // 4. 重力模拟 + 求解器迭代（仅 Unity PhysX 支持调迭代次数）
            GUILayout.BeginHorizontal();
            bool nextGravity = GUILayout.Toggle(useGravity, "  重力模拟");
            if (nextGravity != useGravity)
            {
                useGravity = nextGravity;
                ApplyPhysicsSettings();
            }
            GUILayout.FlexibleSpace();
            if (!IsUsingNative)
            {
                GUILayout.Label("求解器迭代", _settingsLabelStyle, GUILayout.Width(68f));
                GUI.color = (solverIterations == 1) ? new Color(0.32f, 0.78f, 1.0f) : Color.white;
                if (GUILayout.Button("1", _settingsButtonStyle, GUILayout.Width(32f), GUILayout.Height(22f))) { solverIterations = 1; ApplyPhysicsSettings(); }
                GUI.color = (solverIterations == 6) ? new Color(0.32f, 0.78f, 1.0f) : Color.white;
                if (GUILayout.Button("6", _settingsButtonStyle, GUILayout.Width(32f), GUILayout.Height(22f))) { solverIterations = 6; ApplyPhysicsSettings(); }
                GUI.color = Color.white;
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(8f);
            DrawHorizontalDivider(rect.width - 32f);
            GUILayout.Space(6f);

            // 5. 可视化选项（默认全部关闭）
            GUILayout.Label("可视化选项", _sectionStyle);
            GUILayout.Space(3f);
            GUILayout.BeginHorizontal();
            bool nextContact = GUILayout.Toggle(showContactMarkers, "  接触点与法线");
            if (nextContact != showContactMarkers)
            {
                showContactMarkers = nextContact;
                SyncPhysxHitRelays();
            }
            GUILayout.FlexibleSpace();
            showFloorGrid = GUILayout.Toggle(showFloorGrid, "  网格地板");
            GUILayout.EndHorizontal();
            showVelocityArrows = GUILayout.Toggle(showVelocityArrows, "  速度矢量（≤40 个刚体）");

            GUILayout.Space(8f);
            DrawHorizontalDivider(rect.width - 32f);
            GUILayout.Space(8f);

            // 6. 快捷操作
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("跳过至 3D", _settingsButtonStyle, GUILayout.Height(25f))) SkipTo3DSandbox(Mathf.Min(300, maxBodies));
            if (GUILayout.Button("发射大球", _settingsButtonStyle, GUILayout.Height(25f))) FireHeavyBall();
            GUILayout.EndHorizontal();
            GUILayout.Space(4f);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("重置开场", _settingsButtonStyle, GUILayout.Height(25f))) RestartShowcase();
            if (GUILayout.Button("清空刚体", _settingsButtonStyle, GUILayout.Height(25f))) ClearSpheres();
            GUILayout.EndHorizontal();

            GUILayout.EndArea();
        }

        private void DrawPanelRect(Rect rect, Color color)
        {
            GUI.color = color;
            GUI.DrawTexture(rect, _whiteTex);
            GUI.color = Color.white;
        }

        private void DrawPanelOutline(Rect rect, Color color, float thickness)
        {
            DrawPanelRect(new Rect(rect.xMin, rect.yMin, rect.width, thickness), color);
            DrawPanelRect(new Rect(rect.xMin, rect.yMax - thickness, rect.width, thickness), color);
            DrawPanelRect(new Rect(rect.xMin, rect.yMin, thickness, rect.height), color);
            DrawPanelRect(new Rect(rect.xMax - thickness, rect.yMin, thickness, rect.height), color);
        }

        private void DrawHorizontalDivider(float width)
        {
            Rect r = GUILayoutUtility.GetRect(width, 1f);
            DrawPanelRect(r, new Color(0.24f, 0.35f, 0.50f, 0.55f));
        }

        private void EnsureStyles()
        {
            if (_bannerStyle == null)
            {
                _bannerStyle = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.MiddleLeft,
                    padding = new RectOffset(10, 8, 0, 0),
                    fontSize = 12,
                    fontStyle = FontStyle.Bold,
                    normal = { textColor = new Color(0.92f, 0.96f, 1f) }
                };
            }
            if (_hudTextStyle == null)
            {
                _hudTextStyle = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.MiddleRight,
                    fontSize = 12,
                    normal = { textColor = new Color(0.84f, 0.91f, 0.99f, 0.92f) }
                };
            }
            if (_hudSubStyle == null)
            {
                _hudSubStyle = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.MiddleRight,
                    fontSize = 11,
                    normal = { textColor = new Color(0.55f, 0.85f, 0.72f, 0.92f) }
                };
            }
            if (_sectionStyle == null)
            {
                _sectionStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 12,
                    fontStyle = FontStyle.Bold,
                    normal = { textColor = new Color(0.48f, 0.80f, 1f) }
                };
            }
            if (_settingsTitleStyle == null)
            {
                _settingsTitleStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 15,
                    fontStyle = FontStyle.Bold,
                    normal = { textColor = new Color(0.94f, 0.97f, 1f) }
                };
            }
            if (_settingsLabelStyle == null)
            {
                _settingsLabelStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 12,
                    normal = { textColor = new Color(0.85f, 0.90f, 0.96f) }
                };
            }
            if (_valueBadgeStyle == null)
            {
                _valueBadgeStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 12,
                    fontStyle = FontStyle.Bold,
                    alignment = TextAnchor.MiddleRight,
                    normal = { textColor = new Color(0.42f, 0.84f, 1f) }
                };
            }
            if (_inputFieldStyle == null)
            {
                _inputFieldStyle = new GUIStyle(GUI.skin.textField)
                {
                    fontSize = 12,
                    alignment = TextAnchor.MiddleCenter,
                    normal = { textColor = new Color(0.94f, 0.98f, 1f) }
                };
            }
            if (_settingsButtonStyle == null)
            {
                _settingsButtonStyle = new GUIStyle(GUI.skin.button)
                {
                    fontSize = 11
                };
            }
        }
    }
}
