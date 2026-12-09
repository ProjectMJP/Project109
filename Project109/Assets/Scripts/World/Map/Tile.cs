using System;
using System.Collections.Generic;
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

    private void Awake()
    {
        UpdateLayerByTerrain();
    }

    private void OnDestroy()
    {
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
    /// 타일이 리셋/정리될 때 모든 점유 참조와 위험 요소를 해제합니다.
    /// </summary>
    public void ClearTile()
    {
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
