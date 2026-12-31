using CardTypes;
using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 다중/단일 강제 이동의 동기 논리 스텝 시뮬레이션 결과를 담는 경량 구조체입니다.
/// </summary>
public readonly struct ForcedMoveResult
{
    public readonly Character target;
    public readonly Vector2Int startCoord;
    public readonly Vector2Int finalCoord;
    public readonly bool isCollided;
    public readonly Character collidedUnit;

    public ForcedMoveResult(Character target, Vector2Int startCoord, Vector2Int finalCoord, bool isCollided, Character collidedUnit)
    {
        this.target = target;
        this.startCoord = startCoord;
        this.finalCoord = finalCoord;
        this.isCollided = isCollided;
        this.collidedUnit = collidedUnit;
    }
}

public class GameMap : MonoBehaviour
{
    /// <summary>이 맵 인스턴스에서 특정 타일의 지형(TerrainType)이 변경되었을 때 발행되는 이벤트</summary>
    public event Action<Tile, TerrainType, TerrainType> OnTileTerrainChanged;

    /// <summary>활성 맵의 타일 지형(TerrainType)이 변경되었을 때 발행되는 정적 이벤트 (BattleManager Intent 동기화용)</summary>
    public static event Action<GameMap, Tile, TerrainType, TerrainType> OnAnyTileTerrainChanged;
    [SerializeField]
    private List<List<Tile>> tileMap;

    public GameObject prefabTile;
    public GameObject moveRangeIndicatorPrefab;
    private MapMoveRangeIndicator moveRangeIndicator;
    private readonly List<TimedTileZone> _timedZones = new List<TimedTileZone>();
    private Tile _hoveredTile;
    private bool _isHoverInputSubscribed;

    /// <summary>현재 커서가 호버 중인 유효 타일입니다.</summary>
    public Tile HoveredTile => _hoveredTile;

    /// <summary>
    /// 외부 컨트롤러(예: 타깃팅 모드의 캐릭터 스냅 피킹)가 호버 타일 갱신을 직접 제어하는지 여부입니다.
    /// true인 동안 GameMap의 기본 자동 호버 갱신을 생략합니다.
    /// </summary>
    public bool IsHoverExternallyControlled { get; set; }

    public int mapColumn;
    public int mapRow;

    /// <summary>
    /// 현재 활성화된 씬의 GameMap 인스턴스 (단일 접근 창구)
    /// </summary>
    public static GameMap current { get; private set; }

    /// <summary>
    /// 맵 내부 A* 경로 탐색 인스턴스
    /// </summary>
    private RoutePathfinding _routePathfinding;
    public RoutePathfinding routePathfinding
    {
        get
        {
            if (_routePathfinding == null)
            {
                _routePathfinding = new RoutePathfinding();
            }
            return _routePathfinding;
        }
    }

    private void Awake()
    {
        current = this;
    }

    private void OnEnable()
    {
        if (Application.isPlaying || PlayerInputController.HasInstance)
        {
            SubscribeCursorHoverEvents();
        }
    }

    private void OnDisable()
    {
        UnsubscribeCursorHoverEvents();
        ClearHoveredTile();
    }

    private void OnDestroy()
    {
        UnsubscribeCursorHoverEvents();
        ClearHoveredTile();

        if (PlayerInputController.HasInstance)
        {
            PlayerInputController.instance.ClearCameraPanRayValidator(ValidateCameraPanRay);
        }

        if (current == this)
        {
            current = null;
        }
    }

    private void SubscribeCursorHoverEvents()
    {
        if (_isHoverInputSubscribed) return;
        if (!Application.isPlaying && !PlayerInputController.HasInstance) return;

        PlayerInputController input = PlayerInputController.instance;
        if (input == null) return;

        input.OnWorldPointerHoverEvent -= HandleCursorPointerHover;
        input.OnWorldPointerHoverEvent += HandleCursorPointerHover;
        input.OnPointerHoverExitEvent -= HandleCursorPointerHoverExit;
        input.OnPointerHoverExitEvent += HandleCursorPointerHoverExit;
        _isHoverInputSubscribed = true;
    }

    private void UnsubscribeCursorHoverEvents()
    {
        if (!_isHoverInputSubscribed) return;
        _isHoverInputSubscribed = false;

        if (PlayerInputController.HasInstance)
        {
            PlayerInputController.instance.OnWorldPointerHoverEvent -= HandleCursorPointerHover;
            PlayerInputController.instance.OnPointerHoverExitEvent -= HandleCursorPointerHoverExit;
        }
    }

    /// <summary>
    /// 커서가 올라간 타일에 호버 강조를 적용합니다. null이거나 벽/장애물 타일이면 강조를 해제합니다.
    /// 비전투(육각 호버 억제) 상태에서는 강조를 생략하고 기존 호버 상태를 비웁니다.
    /// </summary>
    public void SetHoveredTile(Tile tile)
    {
        if (moveRangeIndicator != null && !moveRangeIndicator.IsHexHoverEnabled)
        {
            ClearHoveredTile();
            return;
        }

        if (tile == null || tile.isBlocked)
        {
            ClearHoveredTile();
            return;
        }

        _hoveredTile = tile;
        if (moveRangeIndicator != null)
        {
            moveRangeIndicator.SetHoveredTile(tile);
        }
    }

    /// <summary>
    /// 현재 표시 중인 커서 호버 타일 강조를 즉시 해제합니다.
    /// </summary>
    public void ClearHoveredTile()
    {
        _hoveredTile = null;
        if (moveRangeIndicator != null)
        {
            moveRangeIndicator.ClearHoveredTile();
        }
    }

    /// <summary>
    /// 육각 격자 오버레이의 가시성을 즉시 전환하거나 페이드 인·아웃합니다.
    /// </summary>
    public void SetGridVisibility(bool visible, bool immediate = false, float duration = MapMoveRangeIndicator.DefaultGridFadeDuration)
    {
        if (moveRangeIndicator != null)
        {
            moveRangeIndicator.SetGridVisibility(visible, immediate, duration);
        }
    }

    /// <summary>
    /// 비전투(은신처·탐색) 상태에서 육각 타일 호버 강조를 억제하거나 전투 복귀 시 허용합니다.
    /// </summary>
    public void SetHexHoverEnabled(bool enabled)
    {
        if (!enabled)
        {
            _hoveredTile = null;
        }

        if (moveRangeIndicator != null)
        {
            moveRangeIndicator.SetHexHoverEnabled(enabled);
        }
    }

    private Camera _cachedMainCamera;
    private bool _pickMasksInitialized;
    private int _tilePickMask;
    private int _generalPickMask;
    private readonly List<Vector2Int> _aoeCoordsScratch = new List<Vector2Int>(32);
    private readonly List<Vector2Int> _lineCoordsScratch = new List<Vector2Int>(16);
    private readonly List<Vector2Int> _losCheckScratch = new List<Vector2Int>(32);

    private Camera GetCachedMainCamera()
    {
        if (_cachedMainCamera == null || !_cachedMainCamera.isActiveAndEnabled)
        {
            _cachedMainCamera = Camera.main;
        }
        return _cachedMainCamera;
    }

    private void EnsurePickMasksInitialized()
    {
        if (_pickMasksInitialized) return;
        _pickMasksInitialized = true;
        int tileLayer = LayerMask.NameToLayer("Tile");
        int obstacleLayer = LayerMask.NameToLayer("Obstacle");
        _tilePickMask = tileLayer >= 0 ? (1 << tileLayer) : 0;
        int obstacleMask = obstacleLayer >= 0 ? (1 << obstacleLayer) : 0;
        _generalPickMask = Physics.DefaultRaycastLayers & ~obstacleMask;
    }

    /// <summary>
    /// 화면 스크린 좌표로부터 이 맵에 속한 타일을 레이캐스트 및 지면 평면 투영으로 감지합니다.
    /// </summary>
    public Tile PickTileFromScreenPosition(Vector2 screenPos)
    {
        Camera cam = GetCachedMainCamera();
        if (cam == null || tileMap == null || tileMap.Count == 0) return null;
        EnsurePickMasksInitialized();

        Ray ray = cam.ScreenPointToRay(screenPos);
        Tile targetTile = null;

        // 1. Tile 레이어 우선 레이캐스트 (히트 지점 기준 육각 Voronoi 피킹 우선)
        if (_tilePickMask != 0 && Physics.Raycast(ray, out RaycastHit tileHit, 10000.0f, _tilePickMask))
        {
            targetTile = GetTileAtWorldPosition(tileHit.point);
            if (targetTile == null)
            {
                Tile colliderTile = tileHit.collider.GetComponentInParent<Tile>();
                if (colliderTile != null && colliderTile.ownerMap == this)
                {
                    targetTile = colliderTile;
                }
            }
        }

        // 2. Tile 레이어 히트 실패 시 일반 레이캐스트 (장애물 레이어 제외)
        if (targetTile == null)
        {
            if (Physics.Raycast(ray, out RaycastHit generalHit, 10000.0f, _generalPickMask))
            {
                Tile colliderTile = generalHit.collider.GetComponentInParent<Tile>();
                if (colliderTile != null && colliderTile.ownerMap == this)
                {
                    targetTile = colliderTile;
                }
                else
                {
                    targetTile = GetTileAtWorldPosition(generalHit.point);
                }
            }
        }

        // 3. 지면 평면 교차점 폴백 탐색
        if (targetTile == null)
        {
            Plane groundPlane = new Plane(Vector3.up, transform.position);
            if (groundPlane.Raycast(ray, out float enter) && enter >= 0f)
            {
                targetTile = GetTileAtWorldPosition(ray.GetPoint(enter));
            }
        }

        return targetTile;
    }

    private void HandleCursorPointerHover(Vector2 screenPos)
    {
        if (current != this || IsHoverExternallyControlled || moveRangeIndicator == null)
        {
            return;
        }

        if (!moveRangeIndicator.IsHexHoverEnabled)
        {
            ClearHoveredTile();
            return;
        }

        if (PlayerInputController.HasInstance && PlayerInputController.instance.IsPointerHoverBlocked)
        {
            ClearHoveredTile();
            return;
        }

        if (UnityEngine.EventSystems.EventSystem.current != null &&
            UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject())
        {
            ClearHoveredTile();
            return;
        }

        Tile pickedTile = PickTileFromScreenPosition(screenPos);
        SetHoveredTile(pickedTile);
    }

    private void HandleCursorPointerHoverExit()
    {
        ClearHoveredTile();
    }

    public List<List<Tile>> GetTileMap()
    {
        return tileMap;
    }

    public MapMoveRangeIndicator GetMoveRangeIndicator()
    {
        return moveRangeIndicator;
    }

    /// <summary>
    /// 지정된 격자 좌표의 타일을 반환합니다. 유효하지 않은 범위일 경우 null을 반환합니다.
    /// </summary>
    public Tile GetTile(int col, int row)
    {
        if (!IsValidCoordinate(col, row) || tileMap == null) return null;
        return tileMap[col][row];
    }

    /// <summary>
    /// 지정된 격자 좌표의 타일을 반환합니다.
    /// </summary>
    public Tile GetTile(Vector2Int coord) => GetTile(coord.x, coord.y);

    /// <summary>
    /// 월드 3D 좌표에 가장 가까운 타일을 검색하여 반환합니다.
    /// </summary>
    private float _cellSize = 1.0f;
    private Vector3 _gridOffset = Vector3.zero;

    /// <summary>현재 맵 타일 격자의 셀 크기입니다.</summary>
    public float CellSize => _cellSize;

    private readonly Queue<Tile> _bfsCurrentQueue = new Queue<Tile>(32);
    private readonly Queue<Tile> _bfsNextQueue = new Queue<Tile>(32);
    private readonly HashSet<Tile> _bfsVisited = new HashSet<Tile>();
    private readonly List<Vector2Int> _directionalStepBuffer = new List<Vector2Int>(8);

    /// <summary>
    /// 월드 좌표를 그리드 오프셋 및 셀 크기 기반 O(1) 산술 인덱싱으로 변환하여 타일을 반환합니다.
    /// 그리드 범위를 벗어나거나 타일이 null이면 null을 반환합니다.
    /// </summary>
    public Tile GetTileAtWorldPosition(Vector3 worldPos)
    {
        if (tileMap == null || tileMap.Count == 0 || _cellSize <= 0f) return null;

        Vector3 localPos = transform.InverseTransformPoint(worldPos);
        Vector2Int coord = MapDataSO.WorldToCell(localPos, _gridOffset, _cellSize);

        if (!IsValidCoordinate(coord.x, coord.y)) return null;
        if (coord.x >= tileMap.Count || tileMap[coord.x] == null || coord.y >= tileMap[coord.x].Count) return null;

        return tileMap[coord.x][coord.y];
    }

    /// <summary>
    /// 카메라 중앙 시선 Ray가 맵 지면 평면과 전방 교차하며 유효한 카메라 패닝 허용 범위 내에 있는지 검사합니다.
    /// 물리 Raycast 없이 O(1) 평면 교차 및 그리드 영역 판정으로 동작합니다.
    /// </summary>
    public bool ValidateCameraPanRay(Ray centerRay)
    {
        Plane groundPlane = new Plane(Vector3.up, transform.position);
        if (!groundPlane.Raycast(centerRay, out float enter) || enter < 0f)
        {
            return false;
        }

        if (mapColumn <= 0 || mapRow <= 0 || _cellSize <= 0f)
        {
            return true;
        }

        Vector3 localHit = transform.InverseTransformPoint(centerRay.GetPoint(enter));
        float extraX = mapRow > 1 ? 0.5f : 0f;
        float minX = _gridOffset.x - (_cellSize * 0.5f);
        float maxX = _gridOffset.x + ((mapColumn - 0.5f + extraX) * _cellSize);
        float minZ = _gridOffset.z - HexMath.OuterRadius(_cellSize);
        float maxZ = _gridOffset.z + ((mapRow - 1) * HexMath.RowSpacing(_cellSize) + HexMath.OuterRadius(_cellSize));

        // 하단 손패 UI 시야 확보 및 가장자리 여유 패닝을 위한 마진 부여
        float margin = Mathf.Max(12f, Mathf.Max(mapColumn, mapRow) * _cellSize);
        return localHit.x >= (minX - margin) && localHit.x <= (maxX + margin) &&
               localHit.z >= (minZ - margin) && localHit.z <= (maxZ + margin);
    }

    /// <summary>
    /// 현재 생성된 맵 타일 그리드의 월드 공간 경계(Bounds)를 계산합니다.
    /// </summary>
    public bool TryGetWorldBounds(out Bounds worldBounds)
    {
        if (mapColumn <= 0 || mapRow <= 0 || _cellSize <= 0f)
        {
            worldBounds = default;
            return false;
        }

        float extraX = mapRow > 1 ? 0.5f : 0f;
        float minX = _gridOffset.x - (_cellSize * 0.5f);
        float maxX = _gridOffset.x + ((mapColumn - 0.5f + extraX) * _cellSize);
        float minZ = _gridOffset.z - HexMath.OuterRadius(_cellSize);
        float maxZ = _gridOffset.z + ((mapRow - 1) * HexMath.RowSpacing(_cellSize) + HexMath.OuterRadius(_cellSize));
        float y = _gridOffset.y;

        Vector3 c0 = transform.TransformPoint(new Vector3(minX, y, minZ));
        Vector3 c1 = transform.TransformPoint(new Vector3(maxX, y, minZ));
        Vector3 c2 = transform.TransformPoint(new Vector3(minX, y, maxZ));
        Vector3 c3 = transform.TransformPoint(new Vector3(maxX, y, maxZ));

        worldBounds = new Bounds(c0, Vector3.zero);
        worldBounds.Encapsulate(c1);
        worldBounds.Encapsulate(c2);
        worldBounds.Encapsulate(c3);
        return true;
    }

    /// <summary>
    /// 지정된 격자 좌표 타일의 지형(Walkable, Wall, Obstacle)을 안전하게 변경합니다.
    /// </summary>
    public bool SetTerrainType(Vector2Int coord, TerrainType terrain)
    {
        Tile tile = GetTile(coord);
        if (tile == null) return false;
        tile.terrainType = terrain;
        return true;
    }

    /// <summary>
    /// Tile.terrainType이 실제로 변경되었을 때 호출되어 이동 인디케이터 및 지형 변경 이벤트를 전파합니다.
    /// </summary>
    internal void NotifyTileTerrainChanged(Tile tile, TerrainType previousTerrain, TerrainType newTerrain)
    {
        if (tile == null || previousTerrain == newTerrain) return;

        if (moveRangeIndicator != null && tileMap != null)
        {
            moveRangeIndicator.RefreshBaseMap(tileMap);
        }

        OnTileTerrainChanged?.Invoke(tile, previousTerrain, newTerrain);
        OnAnyTileTerrainChanged?.Invoke(this, tile, previousTerrain, newTerrain);
    }

    /// <summary>
    /// 지정된 타일 좌표가 맵 경계 내부의 유효한 격자 범위인지 확인합니다.
    /// </summary>
    public bool IsValidCoordinate(int col, int row)
    {
        return col >= 0 && col < mapColumn && row >= 0 && row < mapRow;
    }

    /// <summary>
    /// 지정된 타일 좌표가 벽(Wall), 장애물(Obstacle)이거나 맵 바깥(장외)인지 판정합니다.
    /// 밀치기(넉백) 시 벽 충돌 여부를 검사할 때 공용으로 사용됩니다.
    /// </summary>
    public bool IsWallOrOutside(int col, int row)
    {
        // 맵 바깥인 경우 벽(장외) 판정
        if (!IsValidCoordinate(col, row))
        {
            return true;
        }

        Tile tile = tileMap[col][row];
        if (tile == null)
        {
            return true;
        }

        // 타일 지형이 Wall 또는 Obstacle이면 벽 판정
        return tile.isBlocked;
    }

    /// <summary>
    /// 지정된 육각 방향(direction) 축에 대한 Odd-R 좌표의 정수 투영값을 반환합니다.
    /// 이동 방향의 끝단(앞쪽)에 위치할수록 더 큰 값을 반환합니다.
    /// </summary>
    public static int GetForcedMoveAxisProjection(Vector2Int coord, LookDirection direction)
    {
        HexMath.OddRToAxial(coord.x, coord.y, out int q, out int r);
        int s = -q - r;
        HexMath.AxialDirection(direction, out int dq, out int dr);
        int ds = -dq - dr;
        return (q * dq) + (r * dr) + (s * ds);
    }

    /// <summary>
    /// 강제 이동 대상 목록을 이동 방향의 끝단(가장 앞에 위치한 유닛) 우선으로 안정 정렬합니다.
    /// 밀기(원→근), 당기기(근→원) 모두 동일 규칙으로 앞 유닛이 먼저 비켜나며 연쇄 막힘을 방지합니다.
    /// </summary>
    public void SortCharactersForForcedMove(List<Character> characters, LookDirection direction)
    {
        if (characters == null || characters.Count <= 1) return;

        // 소규모 전투 유닛 리스트에 대해 안정 삽입 정렬(GC 무할당) 수행
        for (int i = 1; i < characters.Count; i++)
        {
            Character key = characters[i];
            int keyProj = key != null ? GetForcedMoveAxisProjection(GetCharacterCoordinate(key), direction) : int.MinValue;
            int j = i - 1;

            while (j >= 0)
            {
                Character prev = characters[j];
                int prevProj = prev != null ? GetForcedMoveAxisProjection(GetCharacterCoordinate(prev), direction) : int.MinValue;
                if (prevProj >= keyProj)
                {
                    break;
                }

                characters[j + 1] = prev;
                j--;
            }

            characters[j + 1] = key;
        }
    }

    /// <summary>
    /// 여러 대상에 대한 동일 방향 강제 이동을 끝단 우선 정렬 후 단일 정산 배리어 내에서 동기 스텝 시뮬레이션으로 일괄 확정합니다.
    /// </summary>
    public List<ForcedMoveResult> ExecuteForcedMoveBatch(IList<Character> targets, LookDirection direction, int distance, float collisionBaseDamage = 0f, Character collisionCaster = null, float moveSpeedMultiplier = 2.5f)
    {
        List<ForcedMoveResult> results = new List<ForcedMoveResult>();
        if (targets == null || targets.Count == 0) return results;

        List<Character> sortedTargets = new List<Character>(targets.Count);
        for (int i = 0; i < targets.Count; i++)
        {
            Character c = targets[i];
            if (c != null && !c.isDead && !sortedTargets.Contains(c))
            {
                sortedTargets.Add(c);
            }
        }

        SortCharactersForForcedMove(sortedTargets, direction);

        CombatResolutionBarrier.BeginScope();
        try
        {
            for (int i = 0; i < sortedTargets.Count; i++)
            {
                Character target = sortedTargets[i];
                if (target == null || target.isDead) continue;

                Vector2Int startCoord = target.GetGridPosition();
                bool isCollided = target.ForcedMoveInDirection(direction, distance, collisionBaseDamage, collisionCaster, moveSpeedMultiplier, out Character collidedUnit);
                Vector2Int finalCoord = target.GetGridPosition();
                results.Add(new ForcedMoveResult(target, startCoord, finalCoord, isCollided, collidedUnit));
            }
        }
        finally
        {
            CombatResolutionBarrier.EndScope();
        }

        return results;
    }

    /// <summary>
    /// 특정 좌표에서 지정된 6방향으로 밀려날 때, 최종 도달할 타일 좌표와 벽/장외/유닛 충돌 여부를 계산합니다.
    /// </summary>
    /// <param name="startCoord">밀치기가 시작되는 캐릭터의 타일 좌표</param>
    /// <param name="direction">밀려나는 6방향 육각 축</param>
    /// <param name="distance">밀려나는 최대 타일 수</param>
    /// <param name="finalCoord">최종 도달하는 타일 좌표 (벽/장외/유닛 충돌 시 충돌 직전 좌표)</param>
    /// <param name="collidedUnit">밀려나는 경로에서 충돌한 다른 생존 유닛 (없으면 null)</param>
    /// <returns>벽, 장애물, 장외, 또는 다른 생존 유닛에 부딪혔다면 true, 안전하게 밀려났다면 false</returns>
    public bool CalculateKnockbackPosition(Vector2Int startCoord, LookDirection direction, int distance, out Vector2Int finalCoord, out Character collidedUnit)
    {
        finalCoord = startCoord;
        collidedUnit = null;
        bool isCollided = false;

        if (distance <= 0) return false;

        for (int i = 1; i <= distance; i++)
        {
            Vector2Int nextCoord = HexMath.Step(startCoord, direction, i);

            // 1. 벽, 장애물, 맵 바깥 충돌 검사
            if (IsWallOrOutside(nextCoord.x, nextCoord.y))
            {
                isCollided = true;
                break;
            }

            // 2. 다른 생존 유닛 점유 충돌 검사
            Tile nextTile = GetTile(nextCoord);
            if (nextTile != null && nextTile.occupyingCharacter != null && !nextTile.occupyingCharacter.isDead)
            {
                collidedUnit = nextTile.occupyingCharacter;
                isCollided = true;
                break;
            }

            finalCoord = nextCoord;
        }

        return isCollided;
    }

    /// <summary>
    /// 현재 맵에 생성된 모든 타일과 이동 인디케이터를 파괴하고 데이터를 초기화합니다.
    /// 스테이지 전환 시 GameMap 인스턴스를 재사용하기 위해 호출됩니다.
    /// </summary>
    public void ClearTiles()
    {
        // 1. 기존 타일 오브젝트 파괴
        if (tileMap != null)
        {
            for (int col = 0; col < tileMap.Count; col++)
            {
                if (tileMap[col] == null) continue;
                for (int row = 0; row < tileMap[col].Count; row++)
                {
                    Tile tile = tileMap[col][row];
                    if (tile != null)
                    {
                        tile.ClearTile();
                        DestroyMapChildObject(tile.gameObject);
                    }
                }
                tileMap[col].Clear();
            }
            tileMap.Clear();
            tileMap = null;
        }

        // 2. 이동 인디케이터 오브젝트 파괴 및 호버 상태 초기화
        _hoveredTile = null;
        if (moveRangeIndicator != null)
        {
            DestroyMapChildObject(moveRangeIndicator.gameObject);
            moveRangeIndicator = null;
        }

        // 3. 자식 오브젝트 중 혹시 남아있는 타일이나 인디케이터가 있다면 안전하게 정리
        for (int i = transform.childCount - 1; i >= 0; i--)
        {
            Transform child = transform.GetChild(i);
            if (child != null)
            {
                DestroyMapChildObject(child.gameObject);
            }
        }

        // 4. 경로 탐색 인스턴스, BFS 버퍼 및 맵 크기/메트릭 초기화
        _routePathfinding = null;
        _bfsCurrentQueue.Clear();
        _bfsNextQueue.Clear();
        _bfsVisited.Clear();
        _cellSize = 1.0f;
        _gridOffset = Vector3.zero;
        mapColumn = 0;
        mapRow = 0;
    }

    private static void DestroyMapChildObject(GameObject obj)
    {
        if (obj == null) return;
#if UNITY_EDITOR
        if (!Application.isPlaying)
        {
            DestroyImmediate(obj);
            return;
        }
#endif
        Destroy(obj);
    }

    public void TileCreateByMapData(MapDataSO mapData)
    {
        ClearTiles();
        if (mapData == null) return;

        _cellSize = mapData.cellSize;
        _gridOffset = mapData.gridOffset;

        tileMap = new List<List<Tile>>();
        for (int columnIndex = 0; columnIndex < mapData.width; columnIndex++)
        {
            tileMap.Add(new List<Tile>());
            for (int rowIndex = 0; rowIndex < mapData.height; rowIndex++)
            {
                Tile tile = Instantiate(prefabTile, transform).GetComponent<Tile>();
                Vector3 tileLocalPos = mapData.CellToWorld(columnIndex, rowIndex);
                tileLocalPos.y = 0.01f;
                tile.transform.localPosition = tileLocalPos;

                // 타일의 콜라이더 크기를 Pointy-Top 육각 행 간격에 맞춰 동기화 (인접 행 중첩 방지)
                BoxCollider col = tile.GetComponent<BoxCollider>();
                if (col != null)
                {
                    col.size = new Vector3(mapData.cellSize * 0.95f, col.size.y, HexMath.RowSpacing(mapData.cellSize));
                }

                tile.SetCoord(columnIndex, rowIndex);
                tile.ownerMap = this;
                tileMap[columnIndex].Add(tile);
            }
        }

        //맵 크기 저장
        mapColumn = tileMap.Count;
        mapRow = mapColumn > 0 ? tileMap[0].Count : 0;

        Debug.Log($"GameMap Column: {mapColumn}, Row: {mapRow}");

        ProcessTileSetting(mapData);

        if (moveRangeIndicatorPrefab != null)
        {
            GameObject indicatorObj = Instantiate(moveRangeIndicatorPrefab, transform);
            moveRangeIndicator = indicatorObj.GetComponent<MapMoveRangeIndicator>();
            if (moveRangeIndicator != null)
            {
                moveRangeIndicator.Initialize(mapData.width, mapData.height, mapData.cellSize, mapData.gridOffset, tileMap);
            }
        }

        if (Application.isPlaying || PlayerInputController.HasInstance)
        {
            SubscribeCursorHoverEvents();
        }
        //맵의 외각선 생성
        //SetMapOutsideLine();
    }

    private void ProcessTileSetting(MapDataSO mapData)
    {
        // 생성된 타일에 순수 지형(TerrainType) 정보만 설정 (함정/장판은 위험 요소 레이어에서 독립 배치)
        foreach (CellData cell in mapData.cells)
        {
            // eventID가 Trap이거나 objectID가 Trap으로 시작하는 경우 보행 가능 지형(Walkable)
            if (cell.eventID == "Trap" || cell.objectID.StartsWith("Trap"))
            {
                tileMap[cell.position.x][cell.position.y].terrainType = TerrainType.Walkable;
            }
            // 그 외에 objectID가 Empty가 아니거나, terrainID가 Empty이거나, eventID가 Block인 경우 이동 불가 벽(Wall)
            else if (cell.objectID != "Empty" || cell.terrainID == "Empty" || cell.eventID == "Block")
            {
                tileMap[cell.position.x][cell.position.y].terrainType = TerrainType.Wall;
            }
            // 그 외는 일반 이동 가능 타일
            else
            {
                tileMap[cell.position.x][cell.position.y].terrainType = TerrainType.Walkable;
            }
        }
    }

    #region Pathfinding & Spatial Queries (맵 공간 연산 단일 창구)

    /// <summary>
    /// 지정된 시작 타일에서 목표 타일까지의 경로를 A* 알고리즘으로 탐색합니다.
    /// </summary>
    public List<Tile> FindPath(Tile start, Tile target, MoverCapability capabilities = MoverCapability.None)
    {
        if (start == null || target == null || tileMap == null) return null;
        return routePathfinding.TilePathfinding(start, target, tileMap, capabilities);
    }

    /// <summary>
    /// 이동 유닛의 피아 식별 기반 위험 타일(함정·장판) 회피 페널티를 반영해 A* 경로를 탐색합니다.
    /// </summary>
    public List<Tile> FindPath(Tile start, Tile target, MoverCapability capabilities, Character moverCharacter, int hazardPenaltyCost)
    {
        if (start == null || target == null || tileMap == null) return null;
        return routePathfinding.TilePathfinding(start, target, tileMap, capabilities, moverCharacter, hazardPenaltyCost);
    }

    /// <summary>
    /// 지정된 시작 타일에서 목표 타일까지의 최단 경로를 힙 할당 없이 전달받은 리스트에 채웁니다.
    /// </summary>
    public void FindPathNonAlloc(Tile start, Tile target, List<Tile> results, MoverCapability capabilities = MoverCapability.None)
    {
        if (results == null) return;
        results.Clear();
        if (start == null || target == null || tileMap == null) return;
        routePathfinding.TilePathfindingNonAlloc(start, target, tileMap, results, capabilities);
    }

    /// <summary>
    /// 특정 타일에서 이동 능력치(거리, 이동 특성)에 따라 도달 가능한 모든 타일 목록을 BFS로 탐색합니다.
    /// </summary>
    public List<Tile> GetReachableTiles(Tile moveStart, int canMoveDistance, CharacterMove mover)
    {
        List<Tile> checkList = new List<Tile>();
        GetReachableTiles(moveStart, canMoveDistance, mover, checkList);
        return checkList;
    }

    /// <summary>
    /// 이동 가능한 타일 목록을 힙 할당 없이 전달받은 리스트에 채웁니다.
    /// (비주얼 인디케이터 표시는 MapMoveRangeIndicator가 별도로 처리합니다.)
    /// </summary>
    public void GetReachableTiles(Tile moveStart, int canMoveDistance, CharacterMove mover, List<Tile> results)
    {
        if (results == null) return;
        results.Clear();
        if (mover == null || moveStart == null || tileMap == null || canMoveDistance <= 0) return;

        Queue<Tile> currentQueue = _bfsCurrentQueue;
        Queue<Tile> nextQueue = _bfsNextQueue;
        currentQueue.Clear();
        nextQueue.Clear();
        _bfsVisited.Clear();

        try
        {
            currentQueue.Enqueue(moveStart);
            _bfsVisited.Add(moveStart);

            for (int currentDistance = 0; currentDistance < canMoveDistance; currentDistance++)
            {
                while (currentQueue.Count != 0)
                {
                    Tile t = currentQueue.Dequeue();
                    Vector2Int tCoord = t.GetCoord();

                    // 6방향 육각 이웃 순으로 탐색
                    for (int i = 0; i < HexMath.DirectionCount; i++)
                    {
                        HexMath.GetOddRNeighbor(tCoord.x, tCoord.y, i, out int x, out int y);

                        // 맵 범위 검사
                        if (!IsValidCoordinate(x, y)) continue;
                        if (x >= tileMap.Count || tileMap[x] == null || y >= tileMap[x].Count) continue;

                        Tile nextTile = tileMap[x][y];
                        if (nextTile == null || _bfsVisited.Contains(nextTile)) continue;

                        // 이동 및 전파 가능 여부 판단 (HasFlag 박싱 회피용 비트 연산)
                        if (nextTile.terrainType == TerrainType.Wall)
                        {
                            if ((mover.capabilities & MoverCapability.PassWalls) == 0) continue;
                        }
                        else if (nextTile.terrainType == TerrainType.Obstacle)
                        {
                            if ((mover.capabilities & MoverCapability.PassObstacles) == 0) continue;
                        }

                        // 다른 살아있는 유닛이 점유 중인 타일은 통과 및 BFS 전파 모두 차단 (우회 거리 정확도 보장)
                        if (nextTile.occupyingCharacter != null && !nextTile.occupyingCharacter.isDead &&
                            nextTile.occupyingCharacter != mover.character)
                        {
                            continue;
                        }

                        _bfsVisited.Add(nextTile);
                        nextQueue.Enqueue(nextTile);

                        // 멈춰설 수 있는 타일만 최종 이동 범위에 추가 (비주얼 표시는 MapMoveRangeIndicator 전담)
                        if (nextTile.CanEnter(mover))
                        {
                            results.Add(nextTile);
                        }
                    }
                }

                // 큐 참조 스왑으로 힙 할당 없이 다음 깊이 탐색 준비
                Queue<Tile> temp = currentQueue;
                currentQueue = nextQueue;
                nextQueue = temp;
                nextQueue.Clear();
            }
        }
        finally
        {
            _bfsCurrentQueue.Clear();
            _bfsNextQueue.Clear();
            _bfsVisited.Clear();
        }
    }

    #endregion

    #region 카드 효과 범위 타일 제어 (Effect Area Tiles)

    /// <summary>
    /// 지정된 캐릭터의 현재 타일 그리드 좌표를 가져옵니다.
    /// </summary>
    public Vector2Int GetCharacterCoordinate(Character character)
    {
        if (character != null)
        {
            if (character.characterMove != null && character.characterMove.GetCurrentTile() != null)
            {
                return character.characterMove.GetCurrentTile().GetCoord();
            }

            // 폴백: 월드 좌표로부터 현재 타일 탐색
            Tile tileAtPos = GetTileAtWorldPosition(character.transform.position);
            if (tileAtPos != null)
            {
                return tileAtPos.GetCoord();
            }
        }
        return Vector2Int.zero;
    }

    /// <summary>
    /// 카드 데이터와 시전 원점 좌표를 바탕으로 유효 사거리 타일 좌표 목록을 계산합니다.
    /// </summary>
    public List<Vector2Int> CalculateCardRangeCoords(
        Vector2Int originCoord,
        CardData cardData,
        int? minDistanceOverride = null,
        int? maxDistanceOverride = null)
    {
        if (cardData == null) return new List<Vector2Int>();

        TargetType parsedTargetType = cardData.parsedTargetType;
        int minDist = minDistanceOverride ?? cardData.targetMinDistance;
        int maxDist = maxDistanceOverride ?? cardData.targetMaxDistance;
        GridAreaSearch search = new GridAreaSearch();
        return search.GetGridArea(parsedTargetType, new Vector2Int(mapColumn, mapRow), originCoord.x, originCoord.y, minDist, maxDist, GetPlayerFacingDirection());
    }

    /// <summary>
    /// 런타임 카드 인스턴스(강화 사거리 보정 반영)와 시전 원점 좌표를 바탕으로 유효 사거리 타일 좌표 목록을 계산합니다.
    /// </summary>
    public List<Vector2Int> CalculateCardRangeCoords(Vector2Int originCoord, Card card)
    {
        if (card == null || card.cardData == null) return new List<Vector2Int>();
        return CalculateCardRangeCoords(originCoord, card.cardData, card.GetEffectiveMinDistance(), card.GetEffectiveMaxDistance());
    }

    /// <summary>
    /// Hex Cube 선형 보간으로 originCoord에서 targetCoord까지의 육각 직선 좌표 경로를 순서대로 반환합니다.
    /// </summary>
    public static List<Vector2Int> GetLineCoords(Vector2Int originCoord, Vector2Int targetCoord, bool includeOrigin = false)
    {
        return HexMath.GetLine(originCoord, targetCoord, includeOrigin);
    }

    /// <summary>
    /// 두 진영이 아군(동맹) 관계인지 판별합니다. (Neutral은 누구와도 아군이 아니며, Player와 Ally는 상호 아군)
    /// </summary>
    public static bool IsFriendlyFaction(CharacterFaction a, CharacterFaction b)
    {
        if (a == CharacterFaction.Neutral || b == CharacterFaction.Neutral)
        {
            return false;
        }

        if ((a == CharacterFaction.Player || a == CharacterFaction.Ally) &&
            (b == CharacterFaction.Player || b == CharacterFaction.Ally))
        {
            return true;
        }

        return a == b;
    }

    private static bool ContainsCoord(List<Vector2Int> coords, Vector2Int target)
    {
        if (coords == null) return false;
        for (int i = 0; i < coords.Count; i++)
        {
            if (coords[i] == target)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// 지정한 타일이 비관통 직사/투사체 사선을 차단하는지 판정합니다.
    /// 벽·장애물·파괴 가능 오브젝트·적대 유닛은 차단하고, casterFaction과 아군인 생존 유닛은 관통시킵니다.
    /// </summary>
    public bool IsTileBlockingProjectile(Tile tile, CharacterFaction? casterFaction = null)
    {
        if (tile == null) return true;
        if (tile.isBlocked) return true;
        if (tile.occupyingDestructible != null && !tile.occupyingDestructible.isDead) return true;
        if (tile.occupyingCharacter != null && !tile.occupyingCharacter.isDead)
        {
            if (casterFaction.HasValue && IsFriendlyFaction(casterFaction.Value, tile.occupyingCharacter.faction))
            {
                return false;
            }
            return true;
        }
        return false;
    }

    /// <summary>
    /// originCoord에서 targetCoord까지 육각 직선 보간 경로상 중간 타일이 사선을 차단하는지 검사합니다.
    /// 목표 타일 자체의 점유 여부는 차단으로 간주하지 않습니다.
    /// </summary>
    public bool HasDirectLineOfSight(Vector2Int originCoord, Vector2Int targetCoord, CharacterFaction? casterFaction = null)
    {
        if (originCoord == targetCoord)
        {
            return true;
        }

        HexMath.GetLineNonAlloc(originCoord, targetCoord, _lineCoordsScratch, false);
        for (int i = 0; i < _lineCoordsScratch.Count; i++)
        {
            Vector2Int coord = _lineCoordsScratch[i];
            if (!IsValidCoordinate(coord.x, coord.y))
            {
                return false;
            }

            if (coord == targetCoord)
            {
                return true;
            }

            if (IsTileBlockingProjectile(GetTile(coord), casterFaction))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// originTile에서 targetTile의 대상에게 런타임 카드가 사거리 및 직사 사선(LoS) 조건을 만족해 실제 명중 가능한지 판정합니다.
    /// </summary>
    public bool CanCardHitTargetFromTile(Tile originTile, Tile targetTile, Card card, Character caster = null)
    {
        if (originTile == null || targetTile == null || card == null || card.cardData == null)
        {
            return false;
        }

        CharacterFaction? casterFaction = caster != null
            ? (CharacterFaction?)caster.faction
            : (card.owner != null ? (CharacterFaction?)card.owner.faction : null);

        return CanCardHitTargetFromTile(
            originTile,
            targetTile,
            card.cardData,
            casterFaction,
            card.GetEffectiveEffectAreaList(),
            card.GetEffectiveMinDistance(),
            card.GetEffectiveMaxDistance());
    }

    /// <summary>
    /// originTile에서 targetTile의 대상에게 카드 데이터가 사거리 및 직사 사선(LoS) 조건을 만족해 실제 명중 가능한지 판정합니다.
    /// </summary>
    public bool CanCardHitTargetFromTile(
        Tile originTile,
        Tile targetTile,
        CardData cardData,
        CharacterFaction? casterFaction = null,
        IReadOnlyList<EffectArea> effectAreaListOverride = null,
        int? minDistanceOverride = null,
        int? maxDistanceOverride = null)
    {
        if (originTile == null || targetTile == null || cardData == null)
        {
            return false;
        }

        int minDist = minDistanceOverride ?? cardData.targetMinDistance;
        int maxDist = maxDistanceOverride ?? cardData.targetMaxDistance;
        int dist = Tile.GetDistance(originTile, targetTile);
        if (dist < minDist || dist > maxDist)
        {
            return false;
        }

        TargetType targetType = cardData.parsedTargetType;
        if (targetType == TargetType.Self || targetType == TargetType.AllAllies || targetType == TargetType.AllEnemies)
        {
            return true;
        }

        if ((cardData.ignoreObstacles || cardData.isPiercing) && targetType != TargetType.Directional)
        {
            return true;
        }

        Vector2Int originCoord = originTile.GetCoord();
        Vector2Int targetCoord = targetTile.GetCoord();
        LookDirection simFacing = originCoord != targetCoord
            ? HexMath.DirectionFromCoords(originCoord, targetCoord, LookDirection.East)
            : LookDirection.East;
        IReadOnlyList<EffectArea> effectiveAreas = effectAreaListOverride ?? cardData.additionalEffectAreaList;

        if (targetType == TargetType.AreaSelf)
        {
            if (effectiveAreas == null || effectiveAreas.Count == 0 || originCoord == targetCoord)
            {
                return true;
            }

            CalculateCardAoECoordsNonAlloc(
                originCoord,
                originCoord,
                cardData,
                simFacing,
                _losCheckScratch,
                effectiveAreas,
                minDist,
                maxDist,
                casterFaction);
            return ContainsCoord(_losCheckScratch, targetCoord);
        }

        if (targetType == TargetType.Directional)
        {
            CalculateCardAoECoordsNonAlloc(
                originCoord,
                originCoord,
                cardData,
                simFacing,
                _losCheckScratch,
                effectiveAreas,
                minDist,
                maxDist,
                casterFaction);
            return ContainsCoord(_losCheckScratch, targetCoord);
        }

        if (effectiveAreas == null || effectiveAreas.Count == 0)
        {
            CalculateCardAoECoordsNonAlloc(
                originCoord,
                targetCoord,
                cardData,
                simFacing,
                _losCheckScratch,
                effectiveAreas,
                minDist,
                maxDist,
                casterFaction);
            return ContainsCoord(_losCheckScratch, targetCoord);
        }

        if (!HasDirectLineOfSight(originCoord, targetCoord, casterFaction))
        {
            return false;
        }

        CalculateCardAoECoordsNonAlloc(
            originCoord,
            targetCoord,
            cardData,
            simFacing,
            _losCheckScratch,
            effectiveAreas,
            minDist,
            maxDist,
            casterFaction);
        return ContainsCoord(_losCheckScratch, targetCoord);
    }

    /// <summary>
    /// 시전자 좌표, 타깃 좌표, 시선 방향 및 런타임 카드 인스턴스(개조 사거리·AoE 오버라이드 반영)를 바탕으로 효과 범위(AoE) 타일 좌표를 계산합니다.
    /// </summary>
    public List<Vector2Int> CalculateCardAoECoords(Vector2Int originCoord, Vector2Int targetCoord, Card card, LookDirection facing = LookDirection.East, CharacterFaction? casterFaction = null)
    {
        if (card == null || card.cardData == null) return new List<Vector2Int>();
        CharacterFaction? effectiveFaction = casterFaction ?? (card.owner != null ? (CharacterFaction?)card.owner.faction : null);
        return CalculateCardAoECoords(
            originCoord,
            targetCoord,
            card.cardData,
            facing,
            card.GetEffectiveEffectAreaList(),
            card.GetEffectiveMinDistance(),
            card.GetEffectiveMaxDistance(),
            effectiveFaction);
    }

    /// <summary>
    /// 시전자 좌표, 타깃 좌표, 시선 방향 및 카드 데이터를 바탕으로 효과 범위(AoE) 및 투사체 시선(LoS) 타일 좌표 목록을 계산합니다.
    /// </summary>
    public void CalculateCardAoECoordsNonAlloc(
        Vector2Int originCoord,
        Vector2Int targetCoord,
        Card card,
        LookDirection facing,
        List<Vector2Int> results,
        CharacterFaction? casterFaction = null)
    {
        if (results == null) return;
        results.Clear();
        if (card == null || card.cardData == null) return;
        CharacterFaction? effectiveFaction = casterFaction ?? (card.owner != null ? (CharacterFaction?)card.owner.faction : null);
        CalculateCardAoECoordsNonAlloc(
            originCoord,
            targetCoord,
            card.cardData,
            facing,
            results,
            card.GetEffectiveEffectAreaList(),
            card.GetEffectiveMinDistance(),
            card.GetEffectiveMaxDistance(),
            effectiveFaction);
    }

    public void CalculateCardAoECoordsNonAlloc(
        Vector2Int originCoord,
        Vector2Int targetCoord,
        CardData cardData,
        LookDirection facing,
        List<Vector2Int> results,
        IReadOnlyList<EffectArea> effectAreaListOverride = null,
        int? minDistanceOverride = null,
        int? maxDistanceOverride = null,
        CharacterFaction? casterFaction = null)
    {
        if (results == null) return;
        results.Clear();
        if (cardData == null) return;

        int effTargetMinDist = minDistanceOverride ?? cardData.targetMinDistance;
        int effTargetMaxDist = maxDistanceOverride ?? cardData.targetMaxDistance;

        LookDirection effectiveFacing = EffectAreaShapeGenerator.GetDirectionFromCoords(originCoord, targetCoord, facing);
        Vector2Int mapSize = new Vector2Int(mapColumn, mapRow);

        IReadOnlyList<EffectArea> effectAreas = effectAreaListOverride ?? cardData.additionalEffectAreaList;
        if (effectAreas != null && effectAreas.Count > 0)
        {
            for (int areaIndex = 0; areaIndex < effectAreas.Count; areaIndex++)
            {
                EffectArea area = effectAreas[areaIndex];
                if (area == null) continue;

                bool isPiercing = cardData.isPiercing || area.isPiercing;
                bool ignoreObstacles = cardData.ignoreObstacles || area.ignoreObstacles;
                string areaType = area.areaType ?? string.Empty;

                if (areaType == "WholeMap")
                {
                    EffectAreaShapeGenerator.GetWholeMapNonAlloc(mapSize, results);
                }
                else if (areaType == "DirectionalLine")
                {
                    int minDist = effTargetMinDist > 0 ? effTargetMinDist : 1;
                    int maxDist = effTargetMaxDist > 0 ? Mathf.Max(effTargetMaxDist, area.distance) : Mathf.Max(1, area.distance);
                    int width = area.width > 0 ? area.width : 1;

                    if (isPiercing || ignoreObstacles)
                    {
                        EffectAreaShapeGenerator.GetDirectionalLineNonAlloc(mapSize, originCoord, effectiveFacing, minDist, maxDist, width, results);
                    }
                    else
                    {
                        for (int step = minDist; step <= maxDist; step++)
                        {
                            bool blockedAtStep = false;
                            EffectAreaShapeGenerator.GetDirectionalLineStepCoords(originCoord, effectiveFacing, step, width, _directionalStepBuffer);
                            for (int k = 0; k < _directionalStepBuffer.Count; k++)
                            {
                                Vector2Int coord = _directionalStepBuffer[k];
                                if (!IsValidCoordinate(coord.x, coord.y)) continue;

                                results.Add(coord);
                                if (IsTileBlockingProjectile(GetTile(coord), casterFaction))
                                {
                                    blockedAtStep = true;
                                }
                            }

                            if (blockedAtStep)
                            {
                                break;
                            }
                        }
                    }
                }
                else if (areaType == "Pattern")
                {
                    Vector2Int anchor = (cardData.parsedTargetType == TargetType.AreaGround) ? targetCoord : originCoord;
                    EffectAreaShapeGenerator.GetPatternWithRotationNonAlloc(mapSize, anchor, area.pattern, effectiveFacing, results);
                }
                else
                {
                    Vector2Int center = (cardData.parsedTargetType == TargetType.AreaSelf ||
                                         cardData.parsedTargetType == TargetType.Directional ||
                                         cardData.parsedTargetType == TargetType.Self)
                        ? originCoord
                        : targetCoord;
                    int shapeLen = Mathf.Max(1, Mathf.Abs(effTargetMaxDist - effTargetMinDist));
                    EffectAreaShapeGenerator.GetShapePositionsNonAlloc(
                        areaType,
                        mapSize,
                        shapeLen,
                        center.x,
                        center.y,
                        area.distance,
                        effectiveFacing,
                        results);
                }
            }
        }
        else
        {
            if (cardData.parsedTargetType == TargetType.Directional && originCoord == targetCoord)
            {
                int minDist = effTargetMinDist > 0 ? effTargetMinDist : 1;
                int maxDist = effTargetMaxDist > 0 ? effTargetMaxDist : minDist;
                for (int step = minDist; step <= maxDist; step++)
                {
                    Vector2Int coord = HexMath.Step(originCoord, effectiveFacing, step);
                    if (!IsValidCoordinate(coord.x, coord.y)) continue;

                    results.Add(coord);
                    if (!cardData.isPiercing && !cardData.ignoreObstacles && IsTileBlockingProjectile(GetTile(coord), casterFaction))
                    {
                        break;
                    }
                }
            }
            else if (originCoord != targetCoord && !cardData.ignoreObstacles)
            {
                HexMath.GetLineNonAlloc(originCoord, targetCoord, _lineCoordsScratch, false);
                for (int i = 0; i < _lineCoordsScratch.Count; i++)
                {
                    Vector2Int coord = _lineCoordsScratch[i];
                    if (!IsValidCoordinate(coord.x, coord.y)) continue;

                    results.Add(coord);
                    if (!cardData.isPiercing && IsTileBlockingProjectile(GetTile(coord), casterFaction))
                    {
                        break;
                    }
                }
            }
            else if (IsValidCoordinate(targetCoord.x, targetCoord.y))
            {
                results.Add(targetCoord);
            }
        }
    }

    public List<Vector2Int> CalculateCardAoECoords(
        Vector2Int originCoord,
        Vector2Int targetCoord,
        CardData cardData,
        LookDirection facing = LookDirection.East,
        IReadOnlyList<EffectArea> effectAreaListOverride = null,
        int? minDistanceOverride = null,
        int? maxDistanceOverride = null,
        CharacterFaction? casterFaction = null)
    {
        List<Vector2Int> aoeCoords = new List<Vector2Int>();
        CalculateCardAoECoordsNonAlloc(originCoord, targetCoord, cardData, facing, aoeCoords, effectAreaListOverride, minDistanceOverride, maxDistanceOverride, casterFaction);
        return aoeCoords;
    }

    /// <summary>
    /// 원점 좌표를 기준으로 카드 데이터의 사거리를 월드 타일맵에 표시합니다.
    /// </summary>
    public void ShowCardRange(Vector2Int originCoord, CardData cardData)
    {
        if (cardData == null || moveRangeIndicator == null) return;
        if (!moveRangeIndicator.gameObject.activeSelf)
        {
            moveRangeIndicator.gameObject.SetActive(true);
        }
        List<Vector2Int> rangeCoords = CalculateCardRangeCoords(originCoord, cardData);
        moveRangeIndicator.ShowCardRangeTiles(rangeCoords, tileMap);
    }

    /// <summary>
    /// 원점 좌표를 기준으로 런타임 카드 인스턴스(강화 사거리 보정 포함)의 사거리를 월드 타일맵에 표시합니다.
    /// </summary>
    public void ShowCardRange(Vector2Int originCoord, Card card)
    {
        if (card == null || card.cardData == null || moveRangeIndicator == null) return;
        if (!moveRangeIndicator.gameObject.activeSelf)
        {
            moveRangeIndicator.gameObject.SetActive(true);
        }
        List<Vector2Int> rangeCoords = CalculateCardRangeCoords(originCoord, card);
        moveRangeIndicator.ShowCardRangeTiles(rangeCoords, tileMap);
    }

    /// <summary>
    /// 런타임 카드 인스턴스(개조 사거리·AoE 오버라이드 포함)의 사거리와 폭발 범위(AoE)를 월드 타일맵에 실시간 표시합니다.
    /// </summary>
    public void ShowCardAoE(Vector2Int originCoord, Vector2Int targetCoord, Card card, LookDirection facing = LookDirection.East, CharacterFaction? casterFaction = null)
    {
        if (card == null || card.cardData == null || moveRangeIndicator == null) return;
        if (!moveRangeIndicator.gameObject.activeSelf)
        {
            moveRangeIndicator.gameObject.SetActive(true);
        }
        bool skipRange = card.cardData.parsedTargetType == TargetType.AreaSelf || card.cardData.parsedTargetType == TargetType.Directional;
        List<Vector2Int> rangeCoords = skipRange ? null : CalculateCardRangeCoords(originCoord, card);
        CalculateCardAoECoordsNonAlloc(originCoord, targetCoord, card, facing, _aoeCoordsScratch, casterFaction);
        moveRangeIndicator.ShowCardAoETiles(rangeCoords, _aoeCoordsScratch, tileMap);
    }

    /// <summary>
    /// 카드의 사거리를 유지하면서, 마우스가 위치한 대상 타일 중심의 폭발 범위(AoE)를 월드 타일맵에 실시간 표시합니다.
    /// </summary>
    public void ShowCardAoE(Vector2Int originCoord, Vector2Int targetCoord, CardData cardData, LookDirection facing = LookDirection.East, CharacterFaction? casterFaction = null)
    {
        if (cardData == null || moveRangeIndicator == null) return;
        if (!moveRangeIndicator.gameObject.activeSelf)
        {
            moveRangeIndicator.gameObject.SetActive(true);
        }
        bool skipRange = cardData.parsedTargetType == TargetType.AreaSelf || cardData.parsedTargetType == TargetType.Directional;
        List<Vector2Int> rangeCoords = skipRange ? null : CalculateCardRangeCoords(originCoord, cardData);
        CalculateCardAoECoordsNonAlloc(originCoord, targetCoord, cardData, facing, _aoeCoordsScratch, casterFaction: casterFaction);
        moveRangeIndicator.ShowCardAoETiles(rangeCoords, _aoeCoordsScratch, tileMap);
    }

    private CharacterFaction? GetPlayerFaction()
    {
        if (GameSceneManager.instance != null &&
            GameSceneManager.instance.player != null &&
            GameSceneManager.instance.player.character != null)
        {
            return GameSceneManager.instance.player.character.faction;
        }
        return null;
    }

    private LookDirection GetPlayerFacingDirection()
    {
        if (GameSceneManager.instance != null &&
            GameSceneManager.instance.player != null &&
            GameSceneManager.instance.player.character != null &&
            GameSceneManager.instance.player.character.characterMove != null)
        {
            return GameSceneManager.instance.player.character.characterMove.facingDirection;
        }
        return LookDirection.East;
    }

    /// <summary>
    /// 월드 타일맵에 표시 중인 카드 사거리 및 폭발 범위 하이라이트를 제거합니다.
    /// </summary>
    public void ClearCardRange()
    {
        if (moveRangeIndicator != null)
        {
            moveRangeIndicator.ClearCardRange(tileMap);
        }
    }

    /// <summary>
    /// 지정된 시전자 원점 좌표를 기준으로 카드 데이터의 사거리 및 효과 범위를 월드 타일맵과 프리뷰에 시각화합니다.
    /// </summary>
    public void UpdateEffectArea(Vector2Int originCoord, CardData newCardData)
    {
        if (newCardData == null) return;

        // 1. 실제 월드 타일맵에 하이라이트 표시 (즉발 광역/방향형은 즉시 AoE G 채널 표시)
        if (newCardData.parsedTargetType == TargetType.AreaSelf || newCardData.parsedTargetType == TargetType.Directional)
        {
            ShowCardAoE(originCoord, originCoord, newCardData, GetPlayerFacingDirection(), GetPlayerFaction());
        }
        else
        {
            ShowCardRange(originCoord, newCardData);
        }
    }

    /// <summary>
    /// 지정된 시전자 원점 좌표를 기준으로 카드 객체(강화 사거리·범위 반영)로부터 효과 범위를 월드 타일맵에 시각화합니다.
    /// </summary>
    public void UpdateEffectArea(Vector2Int originCoord, Card card)
    {
        if (card == null || card.cardData == null) return;

        if (card.cardData.parsedTargetType == TargetType.AreaSelf || card.cardData.parsedTargetType == TargetType.Directional)
        {
            CharacterFaction? faction = card.owner != null ? (CharacterFaction?)card.owner.faction : GetPlayerFaction();
            ShowCardAoE(originCoord, originCoord, card, GetPlayerFacingDirection(), faction);
        }
        else
        {
            ShowCardRange(originCoord, card);
        }
    }

    /// <summary>
    /// 표시 중인 모든 카드 효과 범위 타일을 초기화(제거)합니다.
    /// </summary>
    public void ClearEffectAreaTiles()
    {
        // 월드 맵 하이라이트 클리어
        ClearCardRange();
    }

    /// <summary>
    /// 전투 중 지정한 빈 Walkable 타일에 파괴 가능 장애물(예: 지각변동 바위 기둥)을 생성합니다.
    /// 생성 성공 시 DestructibleObject 인스턴스를 반환하고, 타일이 유효하지 않거나 점유 중이면 null을 반환합니다.
    /// </summary>
    public DestructibleObject SpawnDestructibleObstacle(
        Vector2Int coord,
        float maxHealth = 20f,
        string prefabAddress = "Obstacle_RockPillar",
        string objectName = "RockPillar")
    {
        Tile tile = GetTile(coord);
        if (tile == null) return null;
        if (tile.terrainType != TerrainType.Walkable) return null;
        if (tile.occupyingCharacter != null && !tile.occupyingCharacter.isDead) return null;
        if (tile.occupyingDestructible != null && !tile.occupyingDestructible.isDead) return null;

        GameObject spawnedGo = null;
        if (AssetCacheManager.instance != null)
        {
            GameObject prefab = null;
            if (!string.IsNullOrEmpty(prefabAddress) && AssetCacheManager.instance.TryGetModel(prefabAddress, out GameObject exactPrefab))
            {
                prefab = exactPrefab;
            }
            else if (AssetCacheManager.instance.TryGetModel("Obstacle_Temple_Pillar", out GameObject fallbackPrefab))
            {
                prefab = fallbackPrefab;
            }

            if (prefab != null)
            {
                spawnedGo = Instantiate(prefab, tile.transform.position, Quaternion.identity, this.transform);
            }
        }

        if (spawnedGo == null)
        {
            // EditMode 테스트 또는 프리팹 미등록 환경 폴백
            spawnedGo = new GameObject(string.IsNullOrEmpty(objectName) ? "RockPillar" : objectName);
            spawnedGo.transform.SetParent(this.transform, false);
            spawnedGo.transform.position = tile.transform.position;
        }
        else if (!string.IsNullOrEmpty(objectName))
        {
            spawnedGo.name = objectName;
        }

        DestructibleObject dest = spawnedGo.GetComponent<DestructibleObject>();
        if (dest == null)
        {
            dest = spawnedGo.AddComponent<DestructibleObject>();
        }

        dest.Initialize(Mathf.Max(1f, maxHealth));
        dest.BindToTile(tile);
        return dest;
    }

    #endregion

    #region Timed Tile Zones & Boss/AI Spatial Helpers

    /// <summary>
    /// 지정 좌표 타일에 시간제 또는 전투 종료까지 유지되는 전술 장판(TimedTileZone)을 설치합니다.
    /// 동일 ID 장판이 이미 존재하면 갱신합니다.
    /// </summary>
    public TimedTileZone SpawnTimedZone(
        Vector2Int coord,
        string hazardId,
        Character owner,
        HazardTargetFaction targetFaction,
        float damageAmount,
        float durationSeconds,
        int moveStaminaCostPenalty = 0,
        string statusEffectId = null,
        int statusEffectStacks = 0,
        float statusEffectDuration = 0f)
    {
        Tile tile = GetTile(coord);
        if (tile == null || !tile.isWalkable) return null;

        TimedTileZone zone = new TimedTileZone(
            hazardId,
            owner,
            targetFaction,
            damageAmount,
            durationSeconds,
            moveStaminaCostPenalty,
            statusEffectId,
            statusEffectStacks,
            statusEffectDuration);

        ITileHazard registered = tile.AddOrRefreshZone(zone);
        if (registered is TimedTileZone registeredTimed)
        {
            if (ReferenceEquals(registeredTimed, zone))
            {
                zone.InitializeOnTile(tile);
                _timedZones.Add(zone);
            }
            return registeredTimed;
        }
        return null;
    }

    /// <summary>
    /// 맵에 설치된 모든 시간제 장판의 지속시간을 갱신하고 만료된 장판을 제거합니다.
    /// </summary>
    public void TickTimedZones(float dt)
    {
        if (dt <= 0f || _timedZones.Count == 0) return;

        for (int i = _timedZones.Count - 1; i >= 0; i--)
        {
            TimedTileZone zone = _timedZones[i];
            if (zone == null || zone.Tick(dt))
            {
                _timedZones.RemoveAt(i);
            }
        }
    }

    /// <summary>
    /// 전투 종료 시 맵에 설치된 모든 시간제 장판을 해제·제거합니다.
    /// </summary>
    public void ClearTimedZones()
    {
        for (int i = _timedZones.Count - 1; i >= 0; i--)
        {
            TimedTileZone zone = _timedZones[i];
            if (zone != null)
            {
                zone.Disarm();
                if (zone.OccupiedTile != null)
                {
                    zone.OccupiedTile.RemoveZone(zone);
                }
            }
        }
        _timedZones.Clear();
    }

    /// <summary>
    /// 맵 외곽 테두리를 제외한 내부의 모든 장애물(Obstacle/DestructibleObject)을 일괄 파괴하여 Walkable로 개방합니다.
    /// (1막 보스 2페이즈 전환 지형 파괴용)
    /// </summary>
    public int DestroyAllInteriorObstacles()
    {
        if (tileMap == null || tileMap.Count == 0) return 0;

        int destroyedCount = 0;
        int cols = tileMap.Count;
        for (int x = 1; x < cols - 1; x++)
        {
            List<Tile> col = tileMap[x];
            if (col == null) continue;
            int rows = col.Count;
            for (int y = 1; y < rows - 1; y++)
            {
                Tile tile = col[y];
                if (tile == null) continue;

                bool hadObstacle = tile.terrainType == TerrainType.Obstacle || tile.occupyingDestructible != null;
                if (!hadObstacle) continue;

                if (tile.occupyingDestructible != null)
                {
                    DestructibleObject dest = tile.occupyingDestructible;
                    tile.occupyingDestructible = null;
                    if (Application.isPlaying)
                    {
                        Destroy(dest.gameObject);
                    }
                    else
                    {
                        DestroyImmediate(dest.gameObject);
                    }
                }

                if (tile.terrainType != TerrainType.Walkable)
                {
                    tile.terrainType = TerrainType.Walkable;
                }
                destroyedCount++;
            }
        }

        return destroyedCount;
    }

    /// <summary>
    /// 맵 외곽 테두리(x == 0, x == cols-1, y == 0, y == rows-1)의 Walkable 타일에 지속 장판을 일괄 배치합니다.
    /// </summary>
    public int SpawnPerimeterZones(string hazardId, Character owner, float damageAmount, float durationSeconds)
    {
        if (tileMap == null || tileMap.Count == 0) return 0;

        int spawnedCount = 0;
        int cols = tileMap.Count;
        for (int x = 0; x < cols; x++)
        {
            List<Tile> col = tileMap[x];
            if (col == null) continue;
            int rows = col.Count;
            for (int y = 0; y < rows; y++)
            {
                bool isPerimeter = (x == 0 || x == cols - 1 || y == 0 || y == rows - 1);
                if (!isPerimeter) continue;

                Tile tile = col[y];
                if (tile == null || !tile.isWalkable) continue;

                TimedTileZone zone = SpawnTimedZone(
                    tile.GetCoord(),
                    hazardId,
                    owner,
                    HazardTargetFaction.HostileOnly,
                    damageAmount,
                    durationSeconds);
                if (zone != null)
                {
                    spawnedCount++;
                }
            }
        }

        return spawnedCount;
    }

    /// <summary>
    /// 대상 캐릭터의 정후면 1칸 타일이 유효하고 진입 가능하면 반환하고, 벽/장애물/유닛 점유 시 null을 반환합니다.
    /// (그림자 처형귀 '그림자 밟기' 순간이동용)
    /// </summary>
    public Tile GetDirectBackTile(Character target, Character mover = null)
    {
        if (target == null || target.characterMove == null) return null;

        Vector2Int targetCoord = target.GetGridPosition();
        LookDirection backDir = HexMath.GetOpposite(target.characterMove.facingDirection);
        Vector2Int backCoord = HexMath.Step(targetCoord, backDir, 1);

        Tile backTile = GetTile(backCoord);
        if (backTile == null) return null;

        if (mover != null && mover.characterMove != null)
        {
            return backTile.CanEnter(mover.characterMove) ? backTile : null;
        }

        return backTile.isWalkable && (backTile.occupyingCharacter == null || backTile.occupyingCharacter.isDead)
            ? backTile
            : null;
    }

    /// <summary>
    /// 현재 맵에서 보행 가능한(Walkable) 타일 중 최대 count개를 중복 없이 무작위 선정합니다.
    /// </summary>
    public List<Tile> PickRandomWalkableTiles(int count)
    {
        List<Tile> result = new List<Tile>();
        if (tileMap == null || count <= 0) return result;

        List<Tile> candidates = new List<Tile>();
        for (int x = 0; x < tileMap.Count; x++)
        {
            List<Tile> col = tileMap[x];
            if (col == null) continue;
            for (int y = 0; y < col.Count; y++)
            {
                Tile tile = col[y];
                if (tile != null && tile.isWalkable)
                {
                    candidates.Add(tile);
                }
            }
        }

        int pickCount = Mathf.Min(count, candidates.Count);
        for (int i = 0; i < pickCount; i++)
        {
            int idx = UnityEngine.Random.Range(0, candidates.Count);
            result.Add(candidates[idx]);
            candidates.RemoveAt(idx);
        }

        return result;
    }

    /// <summary>
    /// 지정 좌표 타일에 물리 바운스 및 순간 섬광 피드백을 재생합니다.
    /// </summary>
    public bool PlayTileImpact(Vector2Int coord, float intensity = 1f, Color? flashColor = null)
    {
        Tile tile = GetTile(coord);
        if (tile == null)
        {
            return false;
        }

        tile.PlayImpactFeedback(intensity, flashColor);
        return true;
    }

    /// <summary>
    /// 광역(AoE) 적중 등 복수 타일 좌표에 물리 바운스 및 순간 섬광 피드백을 일괄 재생합니다.
    /// </summary>
    public int PlayTileImpacts(IReadOnlyList<Vector2Int> coords, float intensity = 1f, Color? flashColor = null)
    {
        if (coords == null || coords.Count == 0)
        {
            return 0;
        }

        int triggered = 0;
        for (int i = 0; i < coords.Count; i++)
        {
            Tile tile = GetTile(coords[i]);
            if (tile != null)
            {
                tile.PlayImpactFeedback(intensity, flashColor);
                triggered++;
            }
        }

        return triggered;
    }

    #endregion
}
