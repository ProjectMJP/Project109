using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

/// <summary>
/// 15종 공용 경량 전투 VFX 프리셋의 풀링 생성·재생·수명 관리·투사체/광역 파동 동기화를 담당하는 L3 매니저입니다.
/// 커스텀 프리팹 오버라이드가 등록되지 않은 프리셋은 URP 호환 경량 프로시저럴(ParticleSystem/LineRenderer/TrailRenderer)
/// 이펙트를 공유 머티리얼과 함께 1회 구성하여 풀에서 재사용합니다(핫패스 GC·머티리얼 할당 최소화).
/// </summary>
public class CombatVFXManager : MonoBehaviour, ICombatVFXService
{
    [Serializable]
    public struct PresetPrefabEntry
    {
        public CombatVFXPreset preset;
        public GameObject prefab;
    }

    private struct PendingVFXSpawn
    {
        public CombatVFXRequest request;
        public float remainingDelay;
    }

    private struct RecentVFXRecord
    {
        public CombatVFXPreset preset;
        public Vector3 position;
        public float timestamp;
        public float window;
    }

    private const int DefaultMaxPoolPerPreset = 24;
    private const float DefaultProjectileSpeed = 14f;
    private const float MinProjectileDuration = 0.09f;
    private const float MaxProjectileDuration = 0.60f;
    private const float DuplicatePositionSqrThreshold = 0.25f;

    private static CombatVFXManager _instance;
    private static bool _isShuttingDown;

    public static bool IsShuttingDown => _isShuttingDown;
    public static bool HasInstance => _instance != null && !_isShuttingDown && Application.isPlaying;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStaticState()
    {
        _isShuttingDown = false;
        _instance = null;
        CombatVFXServiceLocator.Register(null);
    }

    public static CombatVFXManager Instance
    {
        get
        {
            if (_isShuttingDown || !Application.isPlaying)
            {
                return null;
            }

            if (_instance == null)
            {
                _instance = FindFirstObjectByType<CombatVFXManager>();
                if (_instance == null)
                {
                    GameObject go = new GameObject("[CombatVFXManager]");
                    _instance = go.AddComponent<CombatVFXManager>();
                    if (Application.isPlaying)
                    {
                        DontDestroyOnLoad(go);
                    }
                }
            }

            return _instance;
        }
    }

    private static readonly CombatVFXPreset[] CorePrewarmPresets =
    {
        CombatVFXPreset.Slash,
        CombatVFXPreset.Thrust,
        CombatVFXPreset.Projectile,
        CombatVFXPreset.AoEWave,
        CombatVFXPreset.HitImpact,
        CombatVFXPreset.ShieldGain,
        CombatVFXPreset.ShieldBlock,
        CombatVFXPreset.ShieldBreak,
        CombatVFXPreset.Heal,
        CombatVFXPreset.BuffAura,
        CombatVFXPreset.DebuffMark,
        CombatVFXPreset.StepDust,
        CombatVFXPreset.DashDust,
        CombatVFXPreset.DeathBurst
    };

    [Header("Pool Settings")]
    [SerializeField, Min(1)] private int maxPoolPerPreset = DefaultMaxPoolPerPreset;
    [SerializeField, Min(0)] private int corePrewarmCountPerPreset = 2;

    [Header("Shared Shader References (선택 지정, 미지정 시 Shader.Find 폴백)")]
    [SerializeField] private Shader urpParticleShader;
    [SerializeField] private Shader fallbackSpriteShader;

    [Header("Optional Custom Preset Prefabs")]
    [SerializeField] private List<PresetPrefabEntry> presetPrefabs = new List<PresetPrefabEntry>();

    private readonly Stack<CombatVFXInstance>[] _pools = new Stack<CombatVFXInstance>[CombatVFXPresetUtility.PresetEnumCount];
    private readonly GameObject[] _customPrefabs = new GameObject[CombatVFXPresetUtility.PresetEnumCount];
    private readonly List<CombatVFXInstance> _activeInstances = new List<CombatVFXInstance>(32);
    private readonly List<PendingVFXSpawn> _pendingSpawns = new List<PendingVFXSpawn>(32);
    private readonly List<RecentVFXRecord> _recentRecords = new List<RecentVFXRecord>(16);
    private readonly List<Action> _cancelCallbacksScratch = new List<Action>(8);

    private Material _alphaMaterial;
    private Material _additiveMaterial;
    private Texture2D _softCircleTexture;
    private MaterialPropertyBlock _sharedPropertyBlock;
    private bool _isInitialized;
    private bool _isPrewarmed;
    private float _internalClock;

    public int ActiveCount => _activeInstances.Count;
    public int PendingSpawnCount => _pendingSpawns.Count;

    public int PooledCount
    {
        get
        {
            int total = 0;
            for (int i = 0; i < _pools.Length; i++)
            {
                if (_pools[i] != null)
                {
                    total += _pools[i].Count;
                }
            }
            return total;
        }
    }

    private void Awake()
    {
        if (_instance == null)
        {
            _instance = this;
            if (Application.isPlaying)
            {
                DontDestroyOnLoad(gameObject);
            }
            EnsureInitialized();
            CombatVFXServiceLocator.Register(this);
        }
        else if (_instance != this)
        {
            DestroyUnityObject(gameObject);
        }
    }

    private void OnEnable()
    {
        if (_instance == this)
        {
            EnsureInitialized();
            CombatVFXServiceLocator.Register(this);
        }

        if (Application.isPlaying)
        {
            AssetCacheManager.OnAllDataLoadComplete -= HandleAllDataLoadComplete;
            AssetCacheManager.OnAllDataLoadComplete += HandleAllDataLoadComplete;
        }
    }

    private void OnDisable()
    {
        AssetCacheManager.OnAllDataLoadComplete -= HandleAllDataLoadComplete;
    }

    private void OnApplicationQuit()
    {
        _isShuttingDown = true;
    }

    private void OnDestroy()
    {
        AssetCacheManager.OnAllDataLoadComplete -= HandleAllDataLoadComplete;
        CombatVFXServiceLocator.Unregister(this);

        ClearAllActive();

        for (int i = 0; i < _pools.Length; i++)
        {
            Stack<CombatVFXInstance> stack = _pools[i];
            if (stack == null) continue;
            while (stack.Count > 0)
            {
                CombatVFXInstance inst = stack.Pop();
                if (inst != null && inst.Root != null)
                {
                    DestroyUnityObject(inst.Root);
                }
            }
        }

        if (_alphaMaterial != null)
        {
            DestroyUnityObject(_alphaMaterial);
            _alphaMaterial = null;
        }

        if (_additiveMaterial != null)
        {
            DestroyUnityObject(_additiveMaterial);
            _additiveMaterial = null;
        }

        if (_softCircleTexture != null)
        {
            DestroyUnityObject(_softCircleTexture);
            _softCircleTexture = null;
        }

        if (_instance == this)
        {
            _instance = null;
        }
    }

    private void LateUpdate()
    {
        StepSimulation(Time.deltaTime, Time.unscaledDeltaTime);
    }

    /// <summary>
    /// 활성 VFX와 지연 스폰 파동, 투사체 비행을 지정한 델타 타임만큼 진행합니다.
    /// LateUpdate에서 자동 호출되며 EditMode 테스트에서도 직접 호출할 수 있습니다.
    /// </summary>
    public void StepSimulation(float scaledDeltaTime, float unscaledDeltaTime)
    {
        float safeScaledDt = Mathf.Max(0f, scaledDeltaTime);
        float safeUnscaledDt = Mathf.Max(0f, unscaledDeltaTime);
        _internalClock += safeUnscaledDt;

        // 1. 예약된 지연 VFX(AoEWave 등) 처리
        for (int i = _pendingSpawns.Count - 1; i >= 0; i--)
        {
            PendingVFXSpawn pending = _pendingSpawns[i];
            float dt = pending.request.useUnscaledTime ? safeUnscaledDt : safeScaledDt;
            pending.remainingDelay -= dt * Mathf.Max(0.1f, pending.request.speedScale);
            if (pending.remainingDelay <= 0f)
            {
                _pendingSpawns.RemoveAt(i);
                PlayImmediate(in pending.request);
            }
            else
            {
                _pendingSpawns[i] = pending;
            }
        }

        // 2. 활성 VFX 인스턴스 갱신 및 만료 회수 (역순 루프로 무할당 제거)
        for (int i = _activeInstances.Count - 1; i >= 0; i--)
        {
            CombatVFXInstance inst = _activeInstances[i];
            if (inst == null || inst.Root == null)
            {
                _activeInstances.RemoveAt(i);
                if (inst != null)
                {
                    Action cancelCallback = inst.ConsumeCallbacksForCancel();
                    cancelCallback?.Invoke();
                }
                continue;
            }

            float dt = inst.UseUnscaledTime ? safeUnscaledDt : safeScaledDt;
            if (inst.Tick(dt))
            {
                Action arriveCallback = inst.ConsumeCallbacksForArrival();
                _activeInstances.RemoveAt(i);
                ReturnToPool(inst);
                arriveCallback?.Invoke();
            }
        }

        // 3. 만료된 중복 억제 레코드 정리
        for (int i = _recentRecords.Count - 1; i >= 0; i--)
        {
            RecentVFXRecord rec = _recentRecords[i];
            if (_internalClock - rec.timestamp > rec.window)
            {
                _recentRecords.RemoveAt(i);
            }
        }
    }

    public void EnsureInitialized()
    {
        if (_isInitialized) return;
        _isInitialized = true;

        _sharedPropertyBlock = new MaterialPropertyBlock();

        for (int i = 0; i < _pools.Length; i++)
        {
            _pools[i] = new Stack<CombatVFXInstance>(4);
        }

        if (presetPrefabs != null)
        {
            for (int i = 0; i < presetPrefabs.Count; i++)
            {
                PresetPrefabEntry entry = presetPrefabs[i];
                if (entry.preset != CombatVFXPreset.None && entry.prefab != null)
                {
                    _customPrefabs[(int)entry.preset] = entry.prefab;
                }
            }
        }

        CreateSharedRenderingResources();
    }

    public void RegisterPresetPrefab(CombatVFXPreset preset, GameObject prefab)
    {
        if (preset == CombatVFXPreset.None) return;
        EnsureInitialized();

        int idx = (int)preset;
        _customPrefabs[idx] = prefab;

        Stack<CombatVFXInstance> stack = _pools[idx];
        while (stack.Count > 0)
        {
            CombatVFXInstance inst = stack.Pop();
            if (inst != null && inst.Root != null)
            {
                DestroyUnityObject(inst.Root);
            }
        }
    }

    public bool Play(in CombatVFXRequest request)
    {
        if (request.preset == CombatVFXPreset.None || _isShuttingDown)
        {
            return false;
        }

        EnsureInitialized();

        if (request.suppressDuplicateWindow > 0f && IsSuppressedDuplicate(request.preset, request.position, request.suppressDuplicateWindow))
        {
            return false;
        }

        return PlayImmediate(in request) != null;
    }

    public float PlayProjectile(
        Vector3 from,
        Vector3 to,
        Color? colorOverride = null,
        float speed = 0f,
        float scale = 1f,
        Action onArrive = null)
    {
        if (!TrySpawnProjectileInstance(from, to, colorOverride, speed, scale, out CombatVFXInstance inst, out float duration))
        {
            onArrive?.Invoke();
            return 0f;
        }

        inst.OnArriveCallback = onArrive;
        return duration;
    }

    private bool TrySpawnProjectileInstance(
        Vector3 from,
        Vector3 to,
        Color? colorOverride,
        float speed,
        float scale,
        out CombatVFXInstance inst,
        out float duration)
    {
        inst = null;
        duration = 0f;

        if (_isShuttingDown)
        {
            return false;
        }

        EnsureInitialized();

        float battleSpeed = Mathf.Max(0.1f, BattleManager.GlobalBattleSpeed);
        float effectiveSpeed = (speed > 0.1f ? speed : DefaultProjectileSpeed) * battleSpeed;
        float distance = Vector3.Distance(from, to);
        duration = Mathf.Clamp(distance / effectiveSpeed, MinProjectileDuration / battleSpeed, MaxProjectileDuration / battleSpeed);

        Vector3 dir = to - from;
        Quaternion rot = dir.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(dir.normalized) : Quaternion.identity;

        CombatVFXRequest req = CombatVFXRequest.Create(
            CombatVFXPreset.Projectile,
            from,
            rot,
            colorOverride,
            scale,
            useUnscaledTime: false,
            speedScale: 1f);
        req.targetPosition = to;
        req.hasTargetPosition = true;
        req.durationOverride = duration;

        inst = PlayImmediate(in req);
        if (inst == null)
        {
            duration = 0f;
            return false;
        }

        return true;
    }

    public UniTask PlayProjectileAsync(
        Vector3 from,
        Vector3 to,
        Color? colorOverride = null,
        float speed = 0f,
        float scale = 1f,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return UniTask.FromCanceled(cancellationToken);
        }

        if (!TrySpawnProjectileInstance(from, to, colorOverride, speed, scale, out CombatVFXInstance inst, out float duration) || duration <= 0f)
        {
            return UniTask.CompletedTask;
        }

        AutoResetUniTaskCompletionSource tcs = AutoResetUniTaskCompletionSource.Create();
        bool finished = false;
        CancellationTokenRegistration registration = default;

        inst.OnArriveCallback = () =>
        {
            if (finished) return;
            finished = true;
            registration.Dispose();
            tcs.TrySetResult();
        };

        inst.OnCancelCallback = () =>
        {
            if (finished) return;
            finished = true;
            registration.Dispose();
            tcs.TrySetCanceled(cancellationToken);
        };

        if (cancellationToken.CanBeCanceled)
        {
            registration = cancellationToken.Register(() =>
            {
                if (finished) return;
                finished = true;
                inst.ClearCallbacks();
                registration.Dispose();
                tcs.TrySetCanceled(cancellationToken);
            });

            if (finished)
            {
                registration.Dispose();
            }
        }

        return tcs.Task;
    }

    public void PlayAoEWave(
        Vector3 originWorld,
        IReadOnlyList<Vector3> tileWorldPositions,
        IReadOnlyList<int> hexDistances,
        Color? colorOverride = null,
        float delayPerDistance = 0.04f,
        float scale = 1f)
    {
        if (_isShuttingDown || tileWorldPositions == null || tileWorldPositions.Count == 0)
        {
            return;
        }

        EnsureInitialized();

        float battleSpeed = Mathf.Max(0.1f, BattleManager.GlobalBattleSpeed);
        float stepDelay = Mathf.Max(0f, delayPerDistance);

        for (int i = 0; i < tileWorldPositions.Count; i++)
        {
            Vector3 tilePos = tileWorldPositions[i];
            int dist = (hexDistances != null && i < hexDistances.Count) ? Mathf.Max(0, hexDistances[i]) : 0;
            float delay = dist * stepDelay;

            CombatVFXRequest req = CombatVFXRequest.Create(
                CombatVFXPreset.AoEWave,
                tilePos + Vector3.up * 0.08f,
                Quaternion.identity,
                colorOverride,
                scale,
                useUnscaledTime: false,
                speedScale: battleSpeed);

            if (delay <= 0.0001f)
            {
                PlayImmediate(in req);
            }
            else
            {
                _pendingSpawns.Add(new PendingVFXSpawn
                {
                    request = req,
                    remainingDelay = delay
                });
            }
        }
    }

    public void ClearAllActive()
    {
        _pendingSpawns.Clear();
        _recentRecords.Clear();
        _cancelCallbacksScratch.Clear();

        for (int i = _activeInstances.Count - 1; i >= 0; i--)
        {
            CombatVFXInstance inst = _activeInstances[i];
            _activeInstances.RemoveAt(i);
            if (inst != null)
            {
                Action cancelCallback = inst.ConsumeCallbacksForCancel();
                if (cancelCallback != null)
                {
                    _cancelCallbacksScratch.Add(cancelCallback);
                }
                ReturnToPool(inst);
            }
        }

        for (int i = 0; i < _cancelCallbacksScratch.Count; i++)
        {
            _cancelCallbacksScratch[i].Invoke();
        }
        _cancelCallbacksScratch.Clear();
    }

    /// <summary>
    /// 테스트·디버그용: 특정 프리셋의 풀에 대기 중인 인스턴스 개수를 반환합니다.
    /// </summary>
    public int GetPooledCount(CombatVFXPreset preset)
    {
        int idx = (int)preset;
        if (idx < 0 || idx >= _pools.Length || _pools[idx] == null) return 0;
        return _pools[idx].Count;
    }

    /// <summary>
    /// 지정한 VFX 프리셋 인스턴스를 목표 수량까지 사전에 풀에 적재합니다.
    /// </summary>
    public void Prewarm(CombatVFXPreset preset, int count)
    {
        if (_isShuttingDown || count <= 0) return;

        EnsureInitialized();

        int idx = (int)preset;
        if (idx <= 0 || idx >= _pools.Length || _pools[idx] == null) return;

        int targetCount = Mathf.Min(count, maxPoolPerPreset);
        Stack<CombatVFXInstance> stack = _pools[idx];
        while (stack.Count < targetCount)
        {
            CombatVFXInstance inst = CreateInstance(preset);
            if (inst == null || inst.Root == null)
            {
                break;
            }
            inst.Deactivate();
            inst.Root.transform.SetParent(transform, false);
            inst.Root.SetActive(false);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            inst.IsPooled = true;
#endif
            stack.Push(inst);
        }
    }

    /// <summary>
    /// 전투 핵심 VFX 프리셋을 사전에 풀에 적재하여 첫 타격 히치를 방지합니다. (중복 호출 안전)
    /// </summary>
    public void PrewarmCorePresets()
    {
        if (_isShuttingDown || _isPrewarmed) return;
        _isPrewarmed = true;

        int count = Mathf.Min(corePrewarmCountPerPreset, maxPoolPerPreset);
        if (count <= 0) return;

        for (int i = 0; i < CorePrewarmPresets.Length; i++)
        {
            Prewarm(CorePrewarmPresets[i], count);
        }
    }

    private void HandleAllDataLoadComplete(AssetCacheManager _)
    {
        if (Application.isPlaying)
        {
            PrewarmCorePresets();
        }
    }

    private CombatVFXInstance PlayImmediate(in CombatVFXRequest request)
    {
        int idx = (int)request.preset;
        if (idx <= 0 || idx >= _pools.Length) return null;

        CombatVFXInstance inst = RentFromPool(request.preset);
        if (inst == null || inst.Root == null) return null;

        Color resolvedColor = request.hasColorOverride
            ? request.color
            : CombatVFXPresetUtility.GetDefaultColor(request.preset);

        inst.Activate(in request, resolvedColor, _sharedPropertyBlock);
        _activeInstances.Add(inst);

        RecordRecentSpawn(request.preset, request.position, Mathf.Max(request.suppressDuplicateWindow, 0.25f));
        return inst;
    }

    private bool IsSuppressedDuplicate(CombatVFXPreset preset, Vector3 position, float suppressWindow)
    {
        for (int i = _recentRecords.Count - 1; i >= 0; i--)
        {
            RecentVFXRecord rec = _recentRecords[i];
            if (rec.preset != preset) continue;
            if (_internalClock - rec.timestamp > suppressWindow) continue;
            if ((rec.position - position).sqrMagnitude <= DuplicatePositionSqrThreshold)
            {
                return true;
            }
        }
        return false;
    }

    private void RecordRecentSpawn(CombatVFXPreset preset, Vector3 position, float window)
    {
        if (window <= 0f) return;
        _recentRecords.Add(new RecentVFXRecord
        {
            preset = preset,
            position = position,
            timestamp = _internalClock,
            window = window
        });
    }

    private CombatVFXInstance RentFromPool(CombatVFXPreset preset)
    {
        Stack<CombatVFXInstance> stack = _pools[(int)preset];
        while (stack.Count > 0)
        {
            CombatVFXInstance cached = stack.Pop();
            if (cached != null && cached.Root != null)
            {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                cached.IsPooled = false;
#endif
                return cached;
            }
        }

        return CreateInstance(preset);
    }

    private void ReturnToPool(CombatVFXInstance inst)
    {
        if (inst == null || inst.Root == null) return;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (inst.IsPooled)
        {
            Debug.LogWarning($"[CombatVFXManager] 이미 풀에 반환된 VFX 인스턴스({inst.Preset})의 중복 반환을 무시했습니다.");
            return;
        }
#endif

        inst.Deactivate();

        int idx = (int)inst.Preset;
        if (_isShuttingDown || idx <= 0 || idx >= _pools.Length || _pools[idx].Count >= maxPoolPerPreset)
        {
            DestroyUnityObject(inst.Root);
            return;
        }

        inst.Root.transform.SetParent(transform, false);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        inst.IsPooled = true;
#endif
        _pools[idx].Push(inst);
    }

    private CombatVFXInstance CreateInstance(CombatVFXPreset preset)
    {
        GameObject customPrefab = _customPrefabs[(int)preset];
        if (customPrefab != null)
        {
            GameObject go = Instantiate(customPrefab, transform);
            go.SetActive(false);
            return CombatVFXInstance.CreateFromCustomPrefab(preset, go, GetDefaultDuration(preset));
        }

        return BuildProceduralInstance(preset);
    }

    private void CreateSharedRenderingResources()
    {
        _softCircleTexture = BuildSoftCircleTexture(32);

        Shader particleShader = urpParticleShader != null
            ? urpParticleShader
            : Shader.Find("Universal Render Pipeline/Particles/Unlit");
        Shader fallbackShader = fallbackSpriteShader != null
            ? fallbackSpriteShader
            : Shader.Find("Sprites/Default");
        if (fallbackShader == null)
        {
            fallbackShader = Shader.Find("Universal Render Pipeline/Unlit");
        }

        if (particleShader != null)
        {
            _alphaMaterial = new Material(particleShader)
            {
                name = "CombatVFX_Alpha_Shared",
                hideFlags = HideFlags.HideAndDontSave
            };
            ConfigureUrpParticleMaterial(_alphaMaterial, additive: false);

            _additiveMaterial = new Material(particleShader)
            {
                name = "CombatVFX_Additive_Shared",
                hideFlags = HideFlags.HideAndDontSave
            };
            ConfigureUrpParticleMaterial(_additiveMaterial, additive: true);
        }
        else if (fallbackShader != null)
        {
            _alphaMaterial = new Material(fallbackShader)
            {
                name = "CombatVFX_Alpha_Fallback",
                hideFlags = HideFlags.HideAndDontSave
            };
            if (_softCircleTexture != null && _alphaMaterial.HasProperty("_MainTex"))
            {
                _alphaMaterial.SetTexture("_MainTex", _softCircleTexture);
            }

            _additiveMaterial = new Material(_alphaMaterial)
            {
                name = "CombatVFX_Additive_Fallback",
                hideFlags = HideFlags.HideAndDontSave
            };
        }
    }

    private void ConfigureUrpParticleMaterial(Material mat, bool additive)
    {
        if (_softCircleTexture != null)
        {
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", _softCircleTexture);
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", _softCircleTexture);
        }

        if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f); // Transparent
        if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", additive ? 2f : 0f); // 0=Alpha, 2=Additive
        if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
        if (mat.HasProperty("_Cull")) mat.SetFloat("_Cull", 0f); // Off
        if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", (float)(additive ? UnityEngine.Rendering.BlendMode.One : UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha));

        mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        if (additive)
        {
            mat.EnableKeyword("_BLENDMODE_ADD");
        }
        else
        {
            mat.EnableKeyword("_BLENDMODE_ALPHA");
        }
    }

    private static Texture2D BuildSoftCircleTexture(int size)
    {
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: false)
        {
            name = "CombatVFX_SoftCircle",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
            hideFlags = HideFlags.HideAndDontSave
        };

        float half = (size - 1) * 0.5f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x - half) / half;
                float dy = (y - half) / half;
                float dist = Mathf.Sqrt(dx * dx + dy * dy);
                float alpha = Mathf.Clamp01(1f - dist);
                alpha *= alpha;
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
            }
        }

        tex.Apply(updateMipmaps: false, makeNoLongerReadable: true);
        return tex;
    }

    private static float GetDefaultDuration(CombatVFXPreset preset)
    {
        switch (preset)
        {
            case CombatVFXPreset.Slash: return 0.24f;
            case CombatVFXPreset.Thrust: return 0.22f;
            case CombatVFXPreset.Projectile: return 0.30f;
            case CombatVFXPreset.AoEWave: return 0.36f;
            case CombatVFXPreset.HitImpact: return 0.26f;
            case CombatVFXPreset.ShieldGain: return 0.42f;
            case CombatVFXPreset.ShieldBlock: return 0.24f;
            case CombatVFXPreset.ShieldBreak: return 0.44f;
            case CombatVFXPreset.Heal: return 0.50f;
            case CombatVFXPreset.BuffAura: return 0.52f;
            case CombatVFXPreset.DebuffMark: return 0.48f;
            case CombatVFXPreset.StepDust: return 0.26f;
            case CombatVFXPreset.DashDust: return 0.40f;
            case CombatVFXPreset.DeathBurst: return 0.55f;
            case CombatVFXPreset.PlayerDeath: return 0.85f;
            default: return 0.30f;
        }
    }

    private CombatVFXInstance BuildProceduralInstance(CombatVFXPreset preset)
    {
        GameObject root = new GameObject($"VFX_{preset}");
        root.transform.SetParent(transform, false);

        Material matAdd = _additiveMaterial != null ? _additiveMaterial : _alphaMaterial;
        Material matAlpha = _alphaMaterial != null ? _alphaMaterial : _additiveMaterial;
        float duration = GetDefaultDuration(preset);

        LineRenderer primaryLine = null;
        LineRenderer secondaryLine = null;
        TrailRenderer trail = null;
        ParticleSystem ps = null;

        switch (preset)
        {
            case CombatVFXPreset.Slash:
                primaryLine = CreateArcLine(root.transform, "SlashArc", matAdd, 10, 0.95f, -70f, 70f, 0.16f);
                ps = CreateBurstParticles(root.transform, "Sparks", matAdd, 10, 0.14f, 0.22f, 2.5f, 5.5f, 0.12f, 0f, 0.35f);
                break;

            case CombatVFXPreset.Thrust:
                primaryLine = CreateStreakLine(root.transform, "ThrustStreak", matAdd, 1.55f, 0.18f);
                ps = CreateBurstParticles(root.transform, "Sparks", matAdd, 12, 0.12f, 0.20f, 3.0f, 6.5f, 0.11f, 0f, 0.25f);
                break;

            case CombatVFXPreset.Projectile:
                primaryLine = CreateStreakLine(root.transform, "CoreStreak", matAdd, 0.55f, 0.18f);
                trail = CreateTrail(root.transform, "Trail", matAdd, 0.16f, 0.14f, 0.01f);
                ps = CreateBurstParticles(root.transform, "Glow", matAdd, 6, 0.12f, 0.18f, 0.3f, 1.2f, 0.16f, 0f, 0.15f);
                break;

            case CombatVFXPreset.AoEWave:
                primaryLine = CreateHexRingLine(root.transform, "HexRing", matAdd, 0.55f, 0.10f);
                ps = CreateBurstParticles(root.transform, "WaveSparks", matAdd, 8, 0.18f, 0.30f, 1.2f, 3.2f, 0.13f, -0.3f, 0.45f);
                break;

            case CombatVFXPreset.HitImpact:
                primaryLine = CreateHexRingLine(root.transform, "ImpactRing", matAdd, 0.25f, 0.08f);
                ps = CreateBurstParticles(root.transform, "ImpactSparks", matAdd, 14, 0.12f, 0.24f, 2.8f, 6.8f, 0.14f, 0.2f, 0.2f);
                break;

            case CombatVFXPreset.ShieldGain:
                primaryLine = CreateHexRingLine(root.transform, "ShieldRing", matAdd, 0.62f, 0.10f);
                ps = CreateBurstParticles(root.transform, "ShieldMotes", matAdd, 12, 0.24f, 0.38f, 0.6f, 1.8f, 0.14f, -0.4f, 0.55f);
                break;

            case CombatVFXPreset.ShieldBlock:
                primaryLine = CreateHexRingLine(root.transform, "BlockRipple", matAdd, 0.48f, 0.12f);
                ps = CreateBurstParticles(root.transform, "BlockSparks", matAdd, 8, 0.10f, 0.20f, 1.8f, 4.0f, 0.11f, 0f, 0.30f);
                break;

            case CombatVFXPreset.ShieldBreak:
                primaryLine = CreateHexRingLine(root.transform, "BreakRing", matAdd, 0.55f, 0.14f);
                ps = CreateBurstParticles(root.transform, "Shards", matAdd, 18, 0.22f, 0.40f, 3.0f, 7.2f, 0.18f, 1.2f, 0.35f);
                break;

            case CombatVFXPreset.Heal:
                primaryLine = CreateHexRingLine(root.transform, "HealHalo", matAdd, 0.58f, 0.08f);
                ps = CreateBurstParticles(root.transform, "HealMotes", matAdd, 14, 0.30f, 0.48f, 0.4f, 1.4f, 0.15f, -0.8f, 0.50f);
                break;

            case CombatVFXPreset.BuffAura:
                primaryLine = CreateHexRingLine(root.transform, "BuffRingA", matAdd, 0.60f, 0.09f);
                secondaryLine = CreateHexRingLine(root.transform, "BuffRingB", matAdd, 0.42f, 0.07f);
                ps = CreateBurstParticles(root.transform, "BuffSparks", matAdd, 14, 0.28f, 0.46f, 0.6f, 2.0f, 0.14f, -0.9f, 0.50f);
                break;

            case CombatVFXPreset.DebuffMark:
                primaryLine = CreateHexRingLine(root.transform, "DebuffRing", matAlpha, 0.72f, 0.10f);
                ps = CreateBurstParticles(root.transform, "DebuffWisps", matAlpha, 12, 0.24f, 0.44f, 0.4f, 1.4f, 0.16f, 0.5f, 0.45f);
                break;

            case CombatVFXPreset.StepDust:
                ps = CreateBurstParticles(root.transform, "StepPuff", matAlpha, 5, 0.14f, 0.24f, 0.4f, 1.2f, 0.18f, -0.15f, 0.20f);
                break;

            case CombatVFXPreset.DashDust:
                primaryLine = CreateArcLine(root.transform, "GustChevron", matAdd, 5, 0.62f, -55f, 55f, 0.09f);
                trail = CreateTrail(root.transform, "DashTrail", matAlpha, 0.22f, 0.22f, 0.02f);
                ps = CreateBurstParticles(root.transform, "DashPuff", matAlpha, 14, 0.18f, 0.36f, 1.4f, 3.8f, 0.26f, -0.25f, 0.35f);
                break;

            case CombatVFXPreset.DeathBurst:
                primaryLine = CreateHexRingLine(root.transform, "DeathRing", matAdd, 0.40f, 0.12f);
                ps = CreateBurstParticles(root.transform, "DeathEmbers", matAdd, 22, 0.26f, 0.50f, 2.0f, 5.8f, 0.20f, -0.35f, 0.40f);
                break;

            case CombatVFXPreset.PlayerDeath:
                primaryLine = CreateHexRingLine(root.transform, "PlayerDeathRingA", matAdd, 0.45f, 0.18f);
                secondaryLine = CreateHexRingLine(root.transform, "PlayerDeathRingB", matAdd, 0.25f, 0.12f);
                ps = CreateBurstParticles(root.transform, "PlayerDeathEmbers", matAdd, 36, 0.38f, 0.80f, 2.2f, 7.5f, 0.24f, -0.75f, 0.55f);
                break;
        }

        root.SetActive(false);
        return new CombatVFXInstance(preset, root, duration, primaryLine, secondaryLine, trail, ps);
    }

    private static LineRenderer CreateBaseLine(Transform parent, string name, Material mat, float width, bool loop)
    {
        GameObject child = new GameObject(name);
        child.transform.SetParent(parent, false);
        LineRenderer lr = child.AddComponent<LineRenderer>();
        lr.useWorldSpace = false;
        lr.loop = loop;
        lr.startWidth = width;
        lr.endWidth = width;
        lr.numCapVertices = 2;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;
        lr.alignment = LineAlignment.View;
        if (mat != null)
        {
            lr.sharedMaterial = mat;
        }
        return lr;
    }

    private static LineRenderer CreateHexRingLine(Transform parent, string name, Material mat, float radius, float width)
    {
        LineRenderer lr = CreateBaseLine(parent, name, mat, width, loop: true);
        lr.positionCount = 6;
        for (int i = 0; i < 6; i++)
        {
            float angleRad = (60f * i - 30f) * Mathf.Deg2Rad;
            lr.SetPosition(i, new Vector3(Mathf.Cos(angleRad) * radius, 0f, Mathf.Sin(angleRad) * radius));
        }
        return lr;
    }

    private static LineRenderer CreateArcLine(Transform parent, string name, Material mat, int segments, float radius, float startDeg, float endDeg, float width)
    {
        LineRenderer lr = CreateBaseLine(parent, name, mat, width, loop: false);
        lr.positionCount = segments;
        for (int i = 0; i < segments; i++)
        {
            float t = segments > 1 ? (float)i / (segments - 1) : 0f;
            float angleRad = Mathf.Lerp(startDeg, endDeg, t) * Mathf.Deg2Rad;
            lr.SetPosition(i, new Vector3(Mathf.Sin(angleRad) * radius, 0f, Mathf.Cos(angleRad) * radius));
        }
        lr.widthCurve = new AnimationCurve(
            new Keyframe(0f, 0.25f),
            new Keyframe(0.5f, 1.0f),
            new Keyframe(1f, 0.15f));
        return lr;
    }

    private static LineRenderer CreateStreakLine(Transform parent, string name, Material mat, float length, float width)
    {
        LineRenderer lr = CreateBaseLine(parent, name, mat, width, loop: false);
        lr.positionCount = 2;
        lr.SetPosition(0, new Vector3(0f, 0f, -length * 0.4f));
        lr.SetPosition(1, new Vector3(0f, 0f, length * 0.6f));
        lr.widthCurve = new AnimationCurve(
            new Keyframe(0f, 0.1f),
            new Keyframe(0.75f, 1.0f),
            new Keyframe(1f, 0.15f));
        return lr;
    }

    private static TrailRenderer CreateTrail(Transform parent, string name, Material mat, float time, float startWidth, float endWidth)
    {
        GameObject child = new GameObject(name);
        child.transform.SetParent(parent, false);
        TrailRenderer tr = child.AddComponent<TrailRenderer>();
        tr.time = time;
        tr.startWidth = startWidth;
        tr.endWidth = endWidth;
        tr.minVertexDistance = 0.08f;
        tr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        tr.receiveShadows = false;
        tr.emitting = false;
        if (mat != null)
        {
            tr.sharedMaterial = mat;
        }
        return tr;
    }

    private static ParticleSystem CreateBurstParticles(
        Transform parent,
        string name,
        Material mat,
        int count,
        float minLife,
        float maxLife,
        float minSpeed,
        float maxSpeed,
        float startSize,
        float gravityModifier,
        float radius)
    {
        GameObject child = new GameObject(name);
        child.transform.SetParent(parent, false);
        ParticleSystem ps = child.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        ParticleSystem.MainModule main = ps.main;
        main.loop = false;
        main.playOnAwake = false;
        main.duration = maxLife;
        main.startLifetime = new ParticleSystem.MinMaxCurve(minLife, maxLife);
        main.startSpeed = new ParticleSystem.MinMaxCurve(minSpeed, maxSpeed);
        main.startSize = new ParticleSystem.MinMaxCurve(startSize * 0.65f, startSize);
        main.gravityModifier = gravityModifier;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = Mathf.Max(8, count * 2);

        ParticleSystem.EmissionModule emission = ps.emission;
        emission.enabled = true;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)count) });

        ParticleSystem.ShapeModule shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = radius;

        ParticleSystem.SizeOverLifetimeModule sol = ps.sizeOverLifetime;
        sol.enabled = true;
        sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
            new Keyframe(0f, 1f),
            new Keyframe(1f, 0f)));

        ParticleSystem.ColorOverLifetimeModule col = ps.colorOverLifetime;
        col.enabled = true;
        Gradient grad = new Gradient();
        grad.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
        col.color = grad;

        ParticleSystemRenderer renderer = ps.GetComponent<ParticleSystemRenderer>();
        if (renderer != null && mat != null)
        {
            renderer.sharedMaterial = mat;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }

        return ps;
    }

    private static void DestroyUnityObject(UnityEngine.Object obj)
    {
        if (obj == null) return;
        if (Application.isPlaying)
        {
            Destroy(obj);
        }
        else
        {
            DestroyImmediate(obj);
        }
    }

    /// <summary>
    /// 풀에서 재사용되는 단일 전투 VFX 인스턴스 래퍼입니다.
    /// 컴포넌트 배열은 생성 시 1회만 캐싱하여 재생 시 GetComponentsInChildren 할당을 방지합니다.
    /// </summary>
    private sealed class CombatVFXInstance
    {
        public CombatVFXPreset Preset { get; }
        public GameObject Root { get; }
        public bool UseUnscaledTime { get; private set; }
        public Action OnArriveCallback { get; set; }
        public Action OnCancelCallback { get; set; }
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        public bool IsPooled { get; set; }
#endif

        private readonly float _defaultDuration;
        private readonly LineRenderer _primaryLine;
        private readonly LineRenderer _secondaryLine;
        private readonly TrailRenderer _trail;
        private readonly ParticleSystem _particle;
        private readonly ParticleSystem[] _customParticles;
        private readonly TrailRenderer[] _customTrails;
        private readonly LineRenderer[] _customLines;
        private readonly bool _isCustom;
        private readonly float _primaryBaseWidth;
        private readonly float _secondaryBaseWidth;

        private float _elapsed;
        private float _duration;
        private float _speedScale;
        private Color _color;
        private bool _isProjectile;
        private Vector3 _startPos;
        private Vector3 _endPos;
        private float _arcHeight;
        private Quaternion _baseRotation;

        public CombatVFXInstance(
            CombatVFXPreset preset,
            GameObject root,
            float defaultDuration,
            LineRenderer primaryLine,
            LineRenderer secondaryLine,
            TrailRenderer trail,
            ParticleSystem particle)
        {
            Preset = preset;
            Root = root;
            _defaultDuration = Mathf.Max(0.05f, defaultDuration);
            _primaryLine = primaryLine;
            _secondaryLine = secondaryLine;
            _trail = trail;
            _particle = particle;
            _primaryBaseWidth = primaryLine != null ? primaryLine.startWidth : 0.1f;
            _secondaryBaseWidth = secondaryLine != null ? secondaryLine.startWidth : 0.1f;
            _isCustom = false;
        }

        private CombatVFXInstance(CombatVFXPreset preset, GameObject root, float defaultDuration)
        {
            Preset = preset;
            Root = root;
            _defaultDuration = Mathf.Max(0.05f, defaultDuration);
            _customParticles = root.GetComponentsInChildren<ParticleSystem>(true);
            _customTrails = root.GetComponentsInChildren<TrailRenderer>(true);
            _customLines = root.GetComponentsInChildren<LineRenderer>(true);
            _isCustom = true;
        }

        public static CombatVFXInstance CreateFromCustomPrefab(CombatVFXPreset preset, GameObject root, float defaultDuration)
        {
            return new CombatVFXInstance(preset, root, defaultDuration);
        }

        public void Activate(in CombatVFXRequest request, Color color, MaterialPropertyBlock mpb)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            IsPooled = false;
#endif
            _elapsed = 0f;
            _speedScale = request.speedScale > 0f ? request.speedScale : 1f;
            _duration = request.durationOverride > 0f ? request.durationOverride : (_defaultDuration / _speedScale);
            UseUnscaledTime = request.useUnscaledTime || Preset == CombatVFXPreset.PlayerDeath;
            _color = color;
            _baseRotation = request.rotation;
            _isProjectile = Preset == CombatVFXPreset.Projectile && request.hasTargetPosition;
            _startPos = request.position;
            _endPos = request.hasTargetPosition ? request.targetPosition : request.position;
            _arcHeight = _isProjectile ? Mathf.Clamp(Vector3.Distance(_startPos, _endPos) * 0.10f, 0.05f, 0.55f) : 0f;

            Transform t = Root.transform;
            t.position = request.position;
            t.rotation = request.rotation;
            t.localScale = Vector3.one * (request.scale > 0f ? request.scale : 1f);

            Root.SetActive(true);

            if (_isCustom)
            {
                ActivateCustom(color);
                return;
            }

            if (_trail != null)
            {
                _trail.Clear();
                _trail.startColor = color;
                _trail.endColor = new Color(color.r, color.g, color.b, 0f);
                _trail.emitting = true;
            }

            if (_primaryLine != null)
            {
                _primaryLine.transform.localPosition = Vector3.zero;
                _primaryLine.transform.localRotation = Quaternion.identity;
                _primaryLine.transform.localScale = Vector3.one;
                ApplyLineStyle(_primaryLine, color, _primaryBaseWidth);
            }

            if (_secondaryLine != null)
            {
                _secondaryLine.transform.localPosition = Vector3.zero;
                _secondaryLine.transform.localRotation = Quaternion.identity;
                _secondaryLine.transform.localScale = Vector3.one;
                Color secColor = Preset == CombatVFXPreset.PlayerDeath
                    ? new Color(1.00f, 0.82f, 0.30f, 1f)
                    : color;
                ApplyLineStyle(_secondaryLine, secColor, _secondaryBaseWidth);
            }

            if (_particle != null)
            {
                ParticleSystem.MainModule main = _particle.main;
                main.useUnscaledTime = UseUnscaledTime;
                main.simulationSpeed = UseUnscaledTime ? 1f : _speedScale;
                main.startColor = color;
                _particle.Clear(true);
                _particle.Play(true);
            }

            ApplyProceduralFrame(0f);
        }

        private void ActivateCustom(Color color)
        {
            if (_customTrails != null)
            {
                for (int i = 0; i < _customTrails.Length; i++)
                {
                    if (_customTrails[i] != null)
                    {
                        _customTrails[i].Clear();
                    }
                }
            }

            if (_customLines != null)
            {
                for (int i = 0; i < _customLines.Length; i++)
                {
                    if (_customLines[i] != null)
                    {
                        _customLines[i].startColor = color;
                        _customLines[i].endColor = color;
                    }
                }
            }

            if (_customParticles != null)
            {
                for (int i = 0; i < _customParticles.Length; i++)
                {
                    ParticleSystem ps = _customParticles[i];
                    if (ps == null) continue;
                    ParticleSystem.MainModule main = ps.main;
                    main.useUnscaledTime = UseUnscaledTime;
                    main.simulationSpeed = UseUnscaledTime ? 1f : _speedScale;
                    ps.Clear(true);
                    ps.Play(true);
                }
            }
        }

        public bool Tick(float deltaTime)
        {
            _elapsed += deltaTime;
            float normalized = _duration > 0.0001f ? Mathf.Clamp01(_elapsed / _duration) : 1f;

            if (_isProjectile)
            {
                Vector3 pos = Vector3.Lerp(_startPos, _endPos, normalized);
                pos.y += Mathf.Sin(normalized * Mathf.PI) * _arcHeight;
                Vector3 prevPos = Root.transform.position;
                Root.transform.position = pos;
                Vector3 moveDir = pos - prevPos;
                if (moveDir.sqrMagnitude > 0.00001f)
                {
                    Root.transform.rotation = Quaternion.LookRotation(moveDir.normalized);
                }
            }

            if (!_isCustom)
            {
                ApplyProceduralFrame(normalized);
            }

            return _elapsed >= _duration;
        }

        private void ApplyProceduralFrame(float t)
        {
            float easeOut = 1f - ((1f - t) * (1f - t));
            float fade = 1f - t;

            switch (Preset)
            {
                case CombatVFXPreset.Slash:
                    if (_primaryLine != null)
                    {
                        _primaryLine.transform.localRotation = Quaternion.Euler(0f, Mathf.Lerp(-35f, 35f, easeOut), 12f);
                        _primaryLine.transform.localScale = Vector3.one * Mathf.Lerp(0.75f, 1.25f, easeOut);
                        ApplyLineStyle(_primaryLine, new Color(_color.r, _color.g, _color.b, _color.a * fade), _primaryBaseWidth * fade);
                    }
                    break;

                case CombatVFXPreset.Thrust:
                    if (_primaryLine != null)
                    {
                        _primaryLine.transform.localPosition = new Vector3(0f, 0f, Mathf.Lerp(-0.35f, 0.55f, easeOut));
                        _primaryLine.transform.localScale = new Vector3(1f, 1f, Mathf.Lerp(0.55f, 1.35f, easeOut));
                        ApplyLineStyle(_primaryLine, new Color(_color.r, _color.g, _color.b, _color.a * fade), _primaryBaseWidth * fade);
                    }
                    break;

                case CombatVFXPreset.Projectile:
                    if (_primaryLine != null)
                    {
                        ApplyLineStyle(_primaryLine, _color, _primaryBaseWidth);
                    }
                    break;

                case CombatVFXPreset.AoEWave:
                case CombatVFXPreset.HitImpact:
                case CombatVFXPreset.ShieldBlock:
                case CombatVFXPreset.ShieldBreak:
                case CombatVFXPreset.DeathBurst:
                    if (_primaryLine != null)
                    {
                        float endScale = Preset == CombatVFXPreset.DeathBurst ? 2.1f : (Preset == CombatVFXPreset.ShieldBreak ? 1.85f : 1.55f);
                        _primaryLine.transform.localScale = Vector3.one * Mathf.Lerp(0.55f, endScale, easeOut);
                        ApplyLineStyle(_primaryLine, new Color(_color.r, _color.g, _color.b, _color.a * fade), _primaryBaseWidth * fade);
                    }
                    break;

                case CombatVFXPreset.ShieldGain:
                case CombatVFXPreset.Heal:
                    if (_primaryLine != null)
                    {
                        _primaryLine.transform.localPosition = new Vector3(0f, Mathf.Lerp(0.05f, 1.15f, easeOut), 0f);
                        _primaryLine.transform.localScale = Vector3.one * Mathf.Lerp(0.85f, 1.15f, easeOut);
                        ApplyLineStyle(_primaryLine, new Color(_color.r, _color.g, _color.b, _color.a * fade), _primaryBaseWidth * fade);
                    }
                    break;

                case CombatVFXPreset.BuffAura:
                    if (_primaryLine != null)
                    {
                        _primaryLine.transform.localPosition = new Vector3(0f, Mathf.Lerp(0.05f, 1.35f, easeOut), 0f);
                        _primaryLine.transform.localScale = Vector3.one * Mathf.Lerp(0.8f, 1.25f, easeOut);
                        ApplyLineStyle(_primaryLine, new Color(_color.r, _color.g, _color.b, _color.a * fade), _primaryBaseWidth * fade);
                    }
                    if (_secondaryLine != null)
                    {
                        float delayed = Mathf.Clamp01((t - 0.15f) / 0.85f);
                        float secFade = 1f - delayed;
                        _secondaryLine.transform.localPosition = new Vector3(0f, Mathf.Lerp(0.15f, 1.65f, delayed), 0f);
                        _secondaryLine.transform.localScale = Vector3.one * Mathf.Lerp(1.1f, 0.75f, delayed);
                        ApplyLineStyle(_secondaryLine, new Color(_color.r, _color.g, _color.b, _color.a * secFade), _secondaryBaseWidth * secFade);
                    }
                    break;

                case CombatVFXPreset.DebuffMark:
                    if (_primaryLine != null)
                    {
                        _primaryLine.transform.localPosition = new Vector3(0f, Mathf.Lerp(1.45f, 0.25f, easeOut), 0f);
                        _primaryLine.transform.localScale = Vector3.one * Mathf.Lerp(1.35f, 0.70f, easeOut);
                        _primaryLine.transform.localRotation = Quaternion.Euler(0f, t * 90f, 0f);
                        ApplyLineStyle(_primaryLine, new Color(_color.r, _color.g, _color.b, _color.a * fade), _primaryBaseWidth * fade);
                    }
                    break;

                case CombatVFXPreset.DashDust:
                    if (_primaryLine != null)
                    {
                        _primaryLine.transform.localPosition = new Vector3(0f, 0.35f, Mathf.Lerp(0.1f, -0.55f, easeOut));
                        _primaryLine.transform.localScale = Vector3.one * Mathf.Lerp(0.75f, 1.45f, easeOut);
                        ApplyLineStyle(_primaryLine, new Color(_color.r, _color.g, _color.b, _color.a * fade), _primaryBaseWidth * fade);
                    }
                    if (!_isProjectile)
                    {
                        Root.transform.position = _startPos + (_baseRotation * Vector3.back) * (easeOut * 0.45f);
                    }
                    break;

                case CombatVFXPreset.PlayerDeath:
                    if (_primaryLine != null)
                    {
                        _primaryLine.transform.localScale = Vector3.one * Mathf.Lerp(0.45f, 3.1f, easeOut);
                        ApplyLineStyle(_primaryLine, new Color(_color.r, _color.g, _color.b, _color.a * fade), _primaryBaseWidth * fade);
                    }
                    if (_secondaryLine != null)
                    {
                        float delayed = Mathf.Clamp01((t - 0.12f) / 0.88f);
                        float secEase = 1f - ((1f - delayed) * (1f - delayed));
                        float secFade = 1f - delayed;
                        _secondaryLine.transform.localPosition = new Vector3(0f, Mathf.Lerp(0.05f, 1.2f, secEase), 0f);
                        _secondaryLine.transform.localScale = Vector3.one * Mathf.Lerp(0.35f, 2.2f, secEase);
                        ApplyLineStyle(_secondaryLine, new Color(1.00f, 0.82f, 0.30f, secFade), _secondaryBaseWidth * secFade);
                    }
                    break;
            }
        }

        private static void ApplyLineStyle(LineRenderer lr, Color color, float width)
        {
            lr.startColor = color;
            lr.endColor = color;
            float safeWidth = Mathf.Max(0.005f, width);
            lr.startWidth = safeWidth;
            lr.endWidth = safeWidth;
        }

        public Action ConsumeCallbacksForArrival()
        {
            Action cb = OnArriveCallback;
            OnArriveCallback = null;
            OnCancelCallback = null;
            return cb;
        }

        public Action ConsumeCallbacksForCancel()
        {
            Action cb = OnCancelCallback;
            OnArriveCallback = null;
            OnCancelCallback = null;
            return cb;
        }

        public void ClearCallbacks()
        {
            OnArriveCallback = null;
            OnCancelCallback = null;
        }

        public void Deactivate()
        {
            if (_trail != null)
            {
                _trail.emitting = false;
                _trail.Clear();
            }

            if (_particle != null)
            {
                _particle.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            }

            if (_customTrails != null)
            {
                for (int i = 0; i < _customTrails.Length; i++)
                {
                    if (_customTrails[i] != null)
                    {
                        _customTrails[i].Clear();
                    }
                }
            }

            if (_customParticles != null)
            {
                for (int i = 0; i < _customParticles.Length; i++)
                {
                    if (_customParticles[i] != null)
                    {
                        _customParticles[i].Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                    }
                }
            }

            Root.SetActive(false);
        }
    }
}
