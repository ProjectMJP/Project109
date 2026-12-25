using System;
using System.Collections.Generic;
using LitMotion;
using UnityEngine;

/// <summary>
/// 타일의 순수 지형(통행 가능성) 레이어를 정의합니다.
/// 점유자(유닛/파괴물) 및 위험 요소(함정/장판)와 완전히 분리됩니다.
/// </summary>
public enum TerrainType
{
    Walkable = 0, // 일반 보행 가능 지형 (함정/장판은 위험 요소 레이어에 독립 배치)
    Wall = 1,     // 통행 불가능한 벽
    Obstacle = 2  // 장애물 (파괴 가능한 오브젝트 등)
}

public class Tile : MonoBehaviour
{
    [SerializeField]
    private Vector2Int coord;

    private GameMap _ownerMap;
    public GameMap ownerMap
    {
        get
        {
            if (_ownerMap == null)
            {
                var parentMap = GetComponentInParent<GameMap>();
                _ownerMap = parentMap != null ? parentMap : GameMap.current;
            }
            return _ownerMap;
        }
        set => _ownerMap = value;
    }

    // =========================================================================
    // Layer 1: 지형 (Terrain)
    // =========================================================================

    [SerializeField]
    private TerrainType _terrainType = TerrainType.Walkable;
    public TerrainType terrainType
    {
        get => _terrainType;
        set
        {
            TerrainType previous = _terrainType;
            _terrainType = value;
            UpdateLayerByTerrain();

            if (previous != value)
            {
                GameMap map = _ownerMap != null ? _ownerMap : GameMap.current;
                if (map != null)
                {
                    map.NotifyTileTerrainChanged(this, previous, value);
                }
            }
        }
    }

    /// <summary>벽(Wall) 또는 장애물(Obstacle)로 인해 통행이 차단된 타일인지 여부</summary>
    public bool isBlocked => _terrainType == TerrainType.Wall || _terrainType == TerrainType.Obstacle;

    /// <summary>기본적으로 보행 가능한 지형인지 여부 (Walkable)</summary>
    public bool isWalkable => _terrainType == TerrainType.Walkable;

    // =========================================================================
    // Layer 2: 점유자 (Occupants)
    // =========================================================================

    private Character _occupyingCharacter;
    public Character occupyingCharacter
    {
        get => _occupyingCharacter;
        set => _occupyingCharacter = value;
    }

    private DestructibleObject _occupyingDestructible;
    public DestructibleObject occupyingDestructible
    {
        get => _occupyingDestructible;
        set => _occupyingDestructible = value;
    }

    // =========================================================================
    // Layer 3: 위험 요소 (Hazards — 단일 함정 슬롯 + 이종 장판 리스트)
    // =========================================================================

    private ITileHazard _occupyingTrap;
    public ITileHazard occupyingTrap
    {
        get
        {
            if (!IsHazardAlive(_occupyingTrap))
            {
                _occupyingTrap = null;
            }
            return _occupyingTrap;
        }
    }

    private readonly List<ITileHazard> _activeZones = new List<ITileHazard>();
    private readonly Stack<List<ITileHazard>> _zoneSnapshotPool = new Stack<List<ITileHazard>>();

    private List<ITileHazard> RentZoneSnapshot()
    {
        return _zoneSnapshotPool.Count > 0 ? _zoneSnapshotPool.Pop() : new List<ITileHazard>();
    }

    private void ReturnZoneSnapshot(List<ITileHazard> snapshot)
    {
        if (snapshot == null) return;
        snapshot.Clear();
        _zoneSnapshotPool.Push(snapshot);
    }

    /// <summary>현재 타일에 설치된 이종 장판 목록 (설치 순 FIFO)</summary>
    public IReadOnlyList<ITileHazard> activeZones
    {
        get
        {
            PruneDeadZones();
            return _activeZones;
        }
    }

    public GameObject canMoveAreaTextureObject;

    // =========================================================================
    // Layer 4: 타일 임팩트 피드백 (물리 바운스 + MaterialPropertyBlock 순간 섬광)
    // =========================================================================

    private static readonly int ImpactBaseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly int ImpactColorId = Shader.PropertyToID("_Color");
    private static readonly int ImpactEmissionColorId = Shader.PropertyToID("_EmissionColor");

    private static readonly Color DefaultImpactFlashColor = new Color(1.00f, 0.72f, 0.42f, 1f);
    private static readonly Color NeutralTileTint = Color.white;
    private static readonly Color NeutralTileEmission = Color.black;

    private const float BaseImpactDuration = 0.24f;
    private const float BaseImpactDepressDepth = 0.11f;

    private Transform _terrainVisualTransform;
    private Vector3 _terrainVisualRestLocalPos;
    private bool _hasCapturedTerrainRestPos;
    private Renderer[] _terrainVisualRenderers;
    private MaterialPropertyBlock _impactPropertyBlock;
    private MotionHandle _impactMotionHandle;
    private Action<float> _onImpactUpdate;
    private Action _onImpactComplete;

    private bool _isImpactActive;
    private bool _hasAppliedImpactBlock;
    private bool _useReducedImpactFlash;
    private float _lastBrightImpactFlashTime = float.NegativeInfinity;
    private float _editModeImpactClock;
    private float _impactDurationCurrent;
    private float _impactElapsedForTest;
    private float _activeDepressDepth;
    private Color _activeFlashColor = DefaultImpactFlashColor;
    private Color _lastAppliedImpactEmission;

    /// <summary>EditMode 단위 테스트에서 타일 섬광 스로틀(0.34s) 시간을 결정론적으로 제어하기 위한 시계 공급자입니다.</summary>
    public Func<float> ClockProviderForTest { get; set; }

    public bool IsImpactActive => _isImpactActive;
    public bool HasAppliedImpactBlock => _hasAppliedImpactBlock;
    public bool IsImpactFlashReducedOrThrottled => _useReducedImpactFlash;
    public Transform TerrainVisualTransform => _terrainVisualTransform;
    public Vector3 TerrainVisualRestLocalPos => _terrainVisualRestLocalPos;
    public Color LastAppliedImpactEmission => _lastAppliedImpactEmission;

    private void Awake()
    {
        UpdateLayerByTerrain();
    }

    private void OnDisable()
    {
        ResetImpactImmediate();
    }

    private void OnDestroy()
    {
        ResetImpactImmediate();
        ClearTile();
    }

    private void Start()
    {
        if (transform.childCount > 0)
        {
            canMoveAreaTextureObject = transform.GetChild(0).gameObject;
            // 구형 10x10 CanMoveArea Plane이 이동 인디케이터와 중복 표시되지 않도록 비활성화 보장
            if (canMoveAreaTextureObject != null)
            {
                canMoveAreaTextureObject.SetActive(false);
            }
        }
    }

    public void SetCoord(int column, int row)
    {
        coord = new Vector2Int(column, row);
    }

    public Vector2Int GetCoord()
    {
        return coord;
    }

    public string GetCoordToString()
    {
        return coord.x + ", " + coord.y;
    }

    /// <summary>
    /// 타일 이동 범위 표시(비주얼) 켜고 끄기
    /// </summary>
    public void SetMoveIndicator(bool isActive)
    {
        if (canMoveAreaTextureObject != null)
        {
            canMoveAreaTextureObject.SetActive(isActive);
        }
    }

    /// <summary>
    /// 타일 자체의 레이어는 언제나 클릭 감지를 위해 Tile로 고정하고,
    /// 하위 비주얼 요소들의 레이어만 지형에 맞춰 관리합니다.
    /// </summary>
    public void UpdateLayerByTerrain()
    {
        // 타일 자신은 항상 Tile 레이어로 고정하여 마우스 클릭 레이캐스트가 언제든 닿을 수 있게 보장합니다.
        gameObject.layer = LayerMask.NameToLayer("Tile");

        int targetChildLayer = (_terrainType == TerrainType.Wall || _terrainType == TerrainType.Obstacle)
            ? LayerMask.NameToLayer("Map")
            : LayerMask.NameToLayer("Tile");

        // 하위 자식(장애물 모델 등)들의 레이어만 변경하여 물리 가림 및 투과 클릭 필터링이 먹히게 처리합니다.
        foreach (Transform child in GetComponentsInChildren<Transform>(true))
        {
            if (child != this.transform)
            {
                child.gameObject.layer = targetChildLayer;
            }
        }
    }

    /// <summary>
    /// 캐릭터 이동 기믹을 고려하여 이 타일에 해당 캐릭터가 멈춰 설 수 있는지 판단합니다.
    /// </summary>
    public bool CanEnter(CharacterMove mover)
    {
        if (mover == null) return false;

        // 벽(Wall) 타일 내부 멈춤은 벽 통과(PassWalls) 비트가 있더라도 항상 차단합니다.
        if (_terrainType == TerrainType.Wall)
            return false;

        // 장애물(Obstacle) 타일 위에 올라서려면 PassObstacles 비트가 켜져 있어야 합니다.
        if (_terrainType == TerrainType.Obstacle)
        {
            return (mover.capabilities & MoverCapability.PassObstacles) != 0;
        }

        // 다른 생존 유닛이 이미 점유 중인 타일에는 올라설 수 없음 (자기 자신 제외)
        if (occupyingCharacter != null && !occupyingCharacter.isDead)
        {
            if (mover.character != null && occupyingCharacter != mover.character)
            {
                return false;
            }
        }

        // 그 외 보행 가능 타일(Walkable)은 함정/장판 존재 여부와 무관하게 진입 및 멈춤 가능
        return true;
    }

    /// <summary>
    /// 두 타일 간의 육각 격자 거리(Cube 거리)를 계산합니다.
    /// </summary>
    public static int GetDistance(Tile t1, Tile t2)
    {
        if (t1 == null || t2 == null) return int.MaxValue;
        return HexMath.Distance(t1.coord, t2.coord);
    }

    /// <summary>
    /// 다른 타일까지의 육각 격자 거리를 계산합니다.
    /// </summary>
    public int GetDistanceTo(Tile other)
    {
        return GetDistance(this, other);
    }

    // =========================================================================
    // 위험 요소 슬롯 제어 API (함정 1슬롯 + 이종 장판 리스트)
    // =========================================================================

    /// <summary>
    /// 타일의 단일 함정 슬롯에 함정을 설치합니다.
    /// 동일 ID 함정이 이미 있으면 갱신을 시도하고, 이종 함정이거나 갱신이 불가하면 기존 함정을 해제(Disarm)한 뒤 교체합니다.
    /// </summary>
    public ITileHazard SetTrap(ITileHazard trap)
    {
        if (!IsHazardAlive(trap))
        {
            ClearTrap();
            return null;
        }

        ITileHazard existing = occupyingTrap;
        if (ReferenceEquals(existing, trap))
        {
            return existing;
        }

        if (existing != null)
        {
            bool sameId = !string.IsNullOrEmpty(existing.HazardId) &&
                          string.Equals(existing.HazardId, trap.HazardId, StringComparison.Ordinal);
            if (sameId && existing.TryRefresh(trap))
            {
                return existing;
            }

            existing.Disarm();
        }

        _occupyingTrap = trap;
        return _occupyingTrap;
    }

    /// <summary>
    /// 지정된 함정이 현재 슬롯을 점유 중이면 슬롯에서 제거합니다.
    /// </summary>
    public bool RemoveTrap(ITileHazard trap)
    {
        if (trap == null) return false;
        if (ReferenceEquals(_occupyingTrap, trap))
        {
            _occupyingTrap = null;
            return true;
        }
        return false;
    }

    /// <summary>
    /// 현재 함정 슬롯을 비웁니다.
    /// </summary>
    public void ClearTrap()
    {
        _occupyingTrap = null;
    }

    /// <summary>
    /// 타일에 장판(Zone)을 추가하거나, 동일 ID 장판이 이미 존재하면 갱신(또는 해당 위치 교체)합니다.
    /// 서로 다른 ID의 장판은 설치 순서(FIFO)를 유지하며 공존합니다.
    /// </summary>
    public ITileHazard AddOrRefreshZone(ITileHazard zone)
    {
        if (!IsHazardAlive(zone)) return null;

        PruneDeadZones();

        for (int i = 0; i < _activeZones.Count; i++)
        {
            ITileHazard existing = _activeZones[i];
            if (ReferenceEquals(existing, zone))
            {
                return existing;
            }

            bool sameId = !string.IsNullOrEmpty(existing.HazardId) &&
                          string.Equals(existing.HazardId, zone.HazardId, StringComparison.Ordinal);
            if (sameId)
            {
                if (existing.TryRefresh(zone))
                {
                    return existing;
                }

                existing.Disarm();
                _activeZones[i] = zone;
                return zone;
            }
        }

        _activeZones.Add(zone);
        return zone;
    }

    /// <summary>
    /// 특정 장판 인스턴스를 타일에서 제거합니다.
    /// </summary>
    public bool RemoveZone(ITileHazard zone)
    {
        if (zone == null) return false;
        return _activeZones.Remove(zone);
    }

    /// <summary>
    /// 지정된 ID의 장판을 타일에서 제거합니다.
    /// </summary>
    public bool RemoveZoneById(string hazardId)
    {
        if (string.IsNullOrEmpty(hazardId)) return false;
        PruneDeadZones();

        for (int i = _activeZones.Count - 1; i >= 0; i--)
        {
            if (string.Equals(_activeZones[i].HazardId, hazardId, StringComparison.Ordinal))
            {
                _activeZones.RemoveAt(i);
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// 유닛이 이 타일에 진입했을 때 위험 요소를 [함정 → 장판(설치 순 FIFO)] 순서로 발동합니다.
    /// 함정 발동으로 유닛이 사망하면 후속 장판 발동을 즉시 중단합니다.
    /// </summary>
    public void NotifyUnitEntered(Character unit)
    {
        if (unit == null) return;

        // 1. 함정 우선 발동
        ITileHazard trap = occupyingTrap;
        if (trap != null && trap.IsActive)
        {
            trap.OnUnitEnter(unit);
        }

        // 함정 발동으로 유닛이 사망했으면 장판 발동 즉시 중단
        if (unit == null || unit.isDead)
        {
            return;
        }

        // 2. 장판 설치 순(FIFO) 순차 발동 (재진입 시에도 외부 스냅샷이 오염되지 않도록 풀링 버퍼 대여)
        PruneDeadZones();
        if (_activeZones.Count == 0) return;

        List<ITileHazard> snapshot = RentZoneSnapshot();
        try
        {
            for (int i = 0; i < _activeZones.Count; i++)
            {
                snapshot.Add(_activeZones[i]);
            }

            for (int i = 0; i < snapshot.Count; i++)
            {
                if (unit == null || unit.isDead)
                {
                    break;
                }

                ITileHazard zone = snapshot[i];
                if (IsHazardAlive(zone) && zone.IsActive)
                {
                    zone.OnUnitEnter(unit);
                }
            }
        }
        finally
        {
            ReturnZoneSnapshot(snapshot);
        }
    }

    /// <summary>
    /// 유닛이 이 타일에서 이탈했을 때 점유 중인 함정 및 장판에 알립니다.
    /// </summary>
    public void NotifyUnitExited(Character unit)
    {
        if (unit == null) return;

        ITileHazard trap = occupyingTrap;
        if (trap != null)
        {
            trap.OnUnitExit(unit);
        }

        PruneDeadZones();
        if (_activeZones.Count == 0) return;

        List<ITileHazard> snapshot = RentZoneSnapshot();
        try
        {
            for (int i = 0; i < _activeZones.Count; i++)
            {
                snapshot.Add(_activeZones[i]);
            }

            for (int i = 0; i < snapshot.Count; i++)
            {
                ITileHazard zone = snapshot[i];
                if (IsHazardAlive(zone))
                {
                    zone.OnUnitExit(unit);
                }
            }
        }
        finally
        {
            ReturnZoneSnapshot(snapshot);
        }
    }

    /// <summary>
    /// 이 타일의 바닥 3D 지형 비주얼 오브젝트를 바인딩하여 타격 임팩트(바운스·순간 섬광)를 적용할 수 있게 합니다.
    /// </summary>
    public void BindTerrainVisual(GameObject visualRoot)
    {
        ResetImpactImmediate();

        if (visualRoot == null)
        {
            _terrainVisualTransform = null;
            _hasCapturedTerrainRestPos = false;
            _terrainVisualRenderers = null;
            return;
        }

        _terrainVisualTransform = visualRoot.transform;
        _terrainVisualRestLocalPos = _terrainVisualTransform.localPosition;
        _hasCapturedTerrainRestPos = true;
        CacheTerrainVisualRenderers(visualRoot);
    }

    /// <summary>
    /// 피격 또는 광역 적중 시 육각 바닥 타일이 순간 눌렸다 탄성 복원(Y축 바운스)되고
    /// MaterialPropertyBlock으로 순간 섬광을 발하는 프로시저럴 피드백을 재생합니다.
    /// </summary>
    private float GetImpactClockNow()
    {
        if (ClockProviderForTest != null)
        {
            return ClockProviderForTest();
        }

        return Application.isPlaying ? Time.unscaledTime : _editModeImpactClock;
    }

    public void PlayImpactFeedback(float intensity = 1f, Color? flashColor = null)
    {
        EnsureImpactVisualResolved();
        if (_terrainVisualTransform == null && (_terrainVisualRenderers == null || _terrainVisualRenderers.Length == 0))
        {
            return;
        }

        if (_onImpactUpdate == null)
        {
            _onImpactUpdate = EvaluateImpactAt;
        }
        if (_onImpactComplete == null)
        {
            _onImpactComplete = CompleteImpact;
        }

        // 연속 적중 시 기존 트윈을 취소하고 기준 높이로 복원한 뒤 재시작(드리프트 방지)
        CancelImpactMotion(clearPropertyBlock: false, restorePosition: true);

        bool reduceFlashing = GameFeelAccessibilitySettings.ReduceFlashing;
        float now = GetImpactClockNow();
        bool throttled = !reduceFlashing &&
                         (now - _lastBrightImpactFlashTime) < GameFeelAccessibilitySettings.MinFlashIntervalSeconds;
        _useReducedImpactFlash = reduceFlashing || throttled;
        if (!_useReducedImpactFlash)
        {
            _lastBrightImpactFlashTime = now;
        }

        float clampedIntensity = Mathf.Clamp(intensity, 0.35f, 1.8f);
        float battleSpeed = Mathf.Max(0.1f, BattleManager.GlobalBattleSpeed);

        _impactDurationCurrent = Mathf.Max(0.06f, BaseImpactDuration / battleSpeed);
        _impactElapsedForTest = 0f;
        _activeDepressDepth = BaseImpactDepressDepth * clampedIntensity;
        _activeFlashColor = flashColor ?? DefaultImpactFlashColor;
        _isImpactActive = true;

        EvaluateImpactAt(0f);

        if (Application.isPlaying)
        {
            _impactMotionHandle = LMotion.Create(0f, 1f, _impactDurationCurrent)
                .WithOnComplete(_onImpactComplete)
                .Bind(_onImpactUpdate);
        }
    }

    /// <summary>
    /// EditMode 단위 테스트에서 타일 임팩트 진행을 프레임 독립적으로 검증하기 위한 수동 시간 진행 API입니다.
    /// </summary>
    public void AdvanceImpactForTest(float deltaTime)
    {
        float dt = Mathf.Max(0f, deltaTime);
        _editModeImpactClock += dt;

        if (!_isImpactActive)
        {
            return;
        }

        _impactElapsedForTest += dt;
        float t = _impactDurationCurrent > 0.0001f
            ? Mathf.Clamp01(_impactElapsedForTest / _impactDurationCurrent)
            : 1f;

        if (t >= 1f)
        {
            CompleteImpact();
        }
        else
        {
            EvaluateImpactAt(t);
        }
    }

    /// <summary>
    /// 진행 중인 타일 임팩트 바운스 및 섬광을 즉시 중단하고 위치와 MaterialPropertyBlock을 원복합니다.
    /// </summary>
    public void ResetImpactImmediate()
    {
        CancelImpactMotion(clearPropertyBlock: true, restorePosition: true);
    }

    private void EnsureImpactVisualResolved()
    {
        if (_terrainVisualTransform != null && _hasCapturedTerrainRestPos)
        {
            return;
        }

        // 별도 바인딩이 없는 경우, canMoveAreaTextureObject를 제외한 자체 자식 렌더러를 폴백으로 탐색합니다.
        Renderer[] renderers = GetComponentsInChildren<Renderer>(false);
        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer r = renderers[i];
            if (r == null) continue;
            if (canMoveAreaTextureObject != null &&
                (r.gameObject == canMoveAreaTextureObject || r.transform.IsChildOf(canMoveAreaTextureObject.transform)))
            {
                continue;
            }

            _terrainVisualTransform = r.transform;
            _terrainVisualRestLocalPos = r.transform.localPosition;
            _hasCapturedTerrainRestPos = true;
            _terrainVisualRenderers = new[] { r };
            return;
        }
    }

    private void CacheTerrainVisualRenderers(GameObject visualRoot)
    {
        int worldUiLayer = LayerMask.NameToLayer("WorldUI");
        Renderer[] all = visualRoot.GetComponentsInChildren<Renderer>(true);
        int count = 0;
        for (int i = 0; i < all.Length; i++)
        {
            if (all[i] != null && (worldUiLayer < 0 || all[i].gameObject.layer != worldUiLayer))
            {
                count++;
            }
        }

        _terrainVisualRenderers = new Renderer[count];
        int writeIdx = 0;
        for (int i = 0; i < all.Length; i++)
        {
            if (all[i] != null && (worldUiLayer < 0 || all[i].gameObject.layer != worldUiLayer))
            {
                _terrainVisualRenderers[writeIdx++] = all[i];
            }
        }
    }

    private void EvaluateImpactAt(float normalizedTime)
    {
        if (!_isImpactActive)
        {
            return;
        }

        float t = Mathf.Clamp01(normalizedTime);

        // 1. Y축 바운스: 0~0.25 빠른 눌림, 0.25~1.0 감쇠 탄성 복원
        if (_terrainVisualTransform != null && _hasCapturedTerrainRestPos)
        {
            float yOffset;
            if (t < 0.25f)
            {
                float u = t / 0.25f;
                float easeOut = 1f - (1f - u) * (1f - u);
                yOffset = -_activeDepressDepth * easeOut;
            }
            else
            {
                float u = (t - 0.25f) / 0.75f;
                float damping = (1f - u) * (1f - u);
                // 음수 눌림에서 시작해 살짝 반동 후 0으로 수렴
                yOffset = -_activeDepressDepth * damping * Mathf.Cos(u * Mathf.PI * 1.5f);
            }

            _terrainVisualTransform.localPosition = _terrainVisualRestLocalPos + new Vector3(0f, yOffset, 0f);
        }

        // 2. MaterialPropertyBlock 단일 피크 섬광 (플래시 감소/0.34s 스로틀 시 무발광 저대비 틴트로 대체)
        if (_terrainVisualRenderers != null && _terrainVisualRenderers.Length > 0)
        {
            float flashWeight = t < 0.30f ? 1f : Mathf.Clamp01(1f - ((t - 0.30f) / 0.70f));
            Color tint;
            Color emission;
            if (_useReducedImpactFlash)
            {
                tint = Color.Lerp(NeutralTileTint, _activeFlashColor, flashWeight * 0.32f);
                emission = NeutralTileEmission;
            }
            else
            {
                tint = Color.Lerp(NeutralTileTint, _activeFlashColor, flashWeight * 0.55f);
                emission = Color.Lerp(NeutralTileEmission, _activeFlashColor * 0.60f, flashWeight);
            }
            ApplyImpactFlash(tint, emission);
        }
    }

    private void ApplyImpactFlash(Color tint, Color emission)
    {
        _lastAppliedImpactEmission = emission;

        if (_impactPropertyBlock == null)
        {
            _impactPropertyBlock = new MaterialPropertyBlock();
        }

        _impactPropertyBlock.Clear();
        _impactPropertyBlock.SetColor(ImpactBaseColorId, tint);
        _impactPropertyBlock.SetColor(ImpactColorId, tint);
        _impactPropertyBlock.SetColor(ImpactEmissionColorId, emission);

        for (int i = 0; i < _terrainVisualRenderers.Length; i++)
        {
            Renderer r = _terrainVisualRenderers[i];
            if (r != null)
            {
                r.SetPropertyBlock(_impactPropertyBlock);
                _hasAppliedImpactBlock = true;
            }
        }
    }

    private void ClearImpactPropertyBlock()
    {
        if (_hasAppliedImpactBlock && _terrainVisualRenderers != null)
        {
            for (int i = 0; i < _terrainVisualRenderers.Length; i++)
            {
                Renderer r = _terrainVisualRenderers[i];
                if (r != null)
                {
                    r.SetPropertyBlock(null);
                }
            }
        }

        _hasAppliedImpactBlock = false;
        _lastAppliedImpactEmission = default;
    }

    private void CompleteImpact()
    {
        CancelImpactMotion(clearPropertyBlock: true, restorePosition: true);
    }

    private void CancelImpactMotion(bool clearPropertyBlock, bool restorePosition)
    {
        if (_impactMotionHandle.IsActive())
        {
            _impactMotionHandle.Cancel();
        }

        _isImpactActive = false;
        _impactElapsedForTest = 0f;

        if (restorePosition && _hasCapturedTerrainRestPos && _terrainVisualTransform != null)
        {
            _terrainVisualTransform.localPosition = _terrainVisualRestLocalPos;
        }

        if (clearPropertyBlock)
        {
            ClearImpactPropertyBlock();
        }
    }

    /// <summary>
    /// 타일이 리셋/정리될 때 모든 점유 참조와 위험 요소를 해제합니다.
    /// </summary>
    public void ClearTile()
    {
        ResetImpactImmediate();
        _lastBrightImpactFlashTime = float.NegativeInfinity;
        _occupyingCharacter = null;
        _occupyingDestructible = null;
        _occupyingTrap = null;
        _activeZones.Clear();
    }

    private void PruneDeadZones()
    {
        for (int i = _activeZones.Count - 1; i >= 0; i--)
        {
            if (!IsHazardAlive(_activeZones[i]))
            {
                _activeZones.RemoveAt(i);
            }
        }
    }

    private static bool IsHazardAlive(ITileHazard hazard)
    {
        if (hazard == null) return false;
        if (hazard is UnityEngine.Object unityObj)
        {
            return unityObj != null;
        }
        return true;
    }
}
