using CardTypes;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Random = UnityEngine.Random;


public enum MapState
{
    None,
    Battle,
    Secret
}

public class StageManager : IInitializable, System.IDisposable
{
    public void Initialize()
    {
        // 초기화가 필요한 멤버 변수가 있다면 여기서 처리
    }

    public void Initialize(GameMap gameMap = null)
    {
        this.currentGameMap = gameMap;
    }

    public void Dispose()
    {
        ClearStage();

        _npcUnitDataCache.Clear();
        _monsterPrefabCache.Clear();

        if (currentGameMap != null)
        {
            currentGameMap.ClearTiles();
            currentGameMap = null;
        }
    }

    public MapDataSO currentMapData;
    public MapState currentMapState;
    public GameMap currentGameMap;

    private readonly Dictionary<string, NPCUnitData> _npcUnitDataCache = new Dictionary<string, NPCUnitData>();
    private readonly Dictionary<string, GameObject> _monsterPrefabCache = new Dictionary<string, GameObject>();

    private List<CellData> spawnEnemyCells = new List<CellData>();
    private List<CellData> spawnPlayerCells = new List<CellData>();
    private List<CellData> spawnNPCCells = new List<CellData>();

    // 맵 이동 시 제거할 오브젝트 컬렉션 (IReadOnlyList로 캡슐화)
    private readonly List<GameObject> _currentSpawnEnemyList = new List<GameObject>();
    private readonly List<ICharacterController> _currentEnemyControllers = new List<ICharacterController>();
    private readonly List<GameObject> _currentSpawnNPCList = new List<GameObject>();
    private readonly List<GameObject> _currentSpawnEtcList = new List<GameObject>();
    private int _stageGeneration;

    private const int EnemySpawnSeedSalt = 1;
    private const int PlayerSpawnSeedSalt = 2;
    private const int MapSelectionSeedSalt = 3;

    public IReadOnlyList<GameObject> currentSpawnEnemyList => _currentSpawnEnemyList;
    public IReadOnlyList<ICharacterController> currentEnemyControllers => _currentEnemyControllers;
    public IReadOnlyList<GameObject> currentSpawnNPCList => _currentSpawnNPCList;
    public IReadOnlyList<GameObject> currentSpawnEtcList => _currentSpawnEtcList;
    public IReadOnlyList<CellData> currentSpawnEnemyCells => spawnEnemyCells;
    public IReadOnlyList<CellData> currentSpawnPlayerCells => spawnPlayerCells;

    /// <summary>
    /// 스테이지 정리(ClearStage) 또는 신규 스테이지 생성(GenerateStage)이 완료될 때마다 단조 증가하는 세대 카운터입니다.
    /// 동일 StageManager 인스턴스가 재사용되고 etc 수량이 같더라도 스테이지 전환을 안정적으로 감지할 수 있습니다.
    /// </summary>
    public int StageGeneration => _stageGeneration;

    public void RegisterSpawnEnemy(GameObject enemy, ICharacterController controller = null)
    {
        if (enemy != null && !_currentSpawnEnemyList.Contains(enemy))
        {
            _currentSpawnEnemyList.Add(enemy);
        }
        if (controller != null && !_currentEnemyControllers.Contains(controller))
        {
            _currentEnemyControllers.Add(controller);
        }
    }

    public void RegisterSpawnNPC(GameObject npc)
    {
        if (npc != null && !_currentSpawnNPCList.Contains(npc))
        {
            _currentSpawnNPCList.Add(npc);
        }
    }

    public void RegisterSpawnEtc(GameObject etc)
    {
        if (etc != null && !_currentSpawnEtcList.Contains(etc))
        {
            _currentSpawnEtcList.Add(etc);
        }
    }

    /// <summary>
    /// ExploreNode에 사전 정의된 EncounterData 메타데이터를 기반으로 스테이지를 생성합니다.
    /// </summary>
    public void GenerateStage(ExploreNode node)
    {
        if (node == null || node.encounterData == null)
        {
            Debug.LogError("[StageManager] GenerateStage: node or encounterData is null!");
            return;
        }

        EncounterData enc = node.encounterData;

        // 1. 배틀 데이터 획득 (전투 노드일 경우)
        BattleData battleData = null;
        if (!string.IsNullOrEmpty(enc.battleDataId) && ModLoader.Instance != null && ModLoader.Instance.BattleDatabase != null)
        {
            ModLoader.Instance.BattleDatabase.TryGetValue(enc.battleDataId, out battleData);
        }

        if (enc.encountType.IsCombat() && battleData == null)
        {
            Debug.LogError($"[StageManager] 전투 노드({enc.encountType})에 해당하는 BattleData를 찾을 수 없습니다! (battleDataId='{enc.battleDataId}')");
        }

        // 2. 인터랙터블/이벤트 데이터 획득
        InteractableData eventData = null;
        if (!string.IsNullOrEmpty(enc.interactableDataId) && ModLoader.Instance != null && ModLoader.Instance.InteractableDatabase != null)
        {
            ModLoader.Instance.InteractableDatabase.TryGetValue(enc.interactableDataId, out eventData);
        }

        // 3. 플레이어 캐릭터 참조 (GameSceneManager 세션 루트)
        Character playerChar = GameSceneManager.instance != null && GameSceneManager.instance.player != null
            ? GameSceneManager.instance.player.character
            : null;

        // 4. 스폰 배치 및 맵 선택 재현을 위한 결정론적 시드 확정 (기존 세이브 호환)
        if (enc.stageSeed == 0)
        {
            enc.stageSeed = ComputeDeterministicStageSeed(node.floor, node.index, enc.mapDataId, enc.battleDataId);
        }

        // 5. 스테이지 생성 실행 (저장된 맵 ID 우선 로드 및 결정론적 시드·층 진행도 적용)
        GenerateStage(enc.locationType, enc.encountType, playerChar, eventData, battleData, enc.mapDataId, enc.stageSeed, isNodeCleared: node.isCleared, floor: node.floor);

        // 6. 최초 진입이거나 저장된 맵 ID가 유효하지 않아 폴백된 경우 선택된 맵 ID를 노드에 영속화
        if (currentMapData != null && !string.Equals(enc.mapDataId, currentMapData.ID, StringComparison.Ordinal))
        {
            enc.mapDataId = currentMapData.ID;
        }
    }

    // 이 함수는 노드에 진입할 때 호출됩니다.
    public void GenerateStage(
        string mapLocation,
        EncountType EncountType,
        Character playerCharacter = null,
        InteractableData secretEventData = null,
        BattleData battleData = null,
        string preferredMapDataId = null,
        int stageSeed = 0,
        bool isNodeCleared = false,
        int floor = -1)
    {
        string resolvedLocation = LocationTypeRegistry.GetCanonicalKey(mapLocation);
        if (string.IsNullOrEmpty(resolvedLocation))
        {
            resolvedLocation = LocationTypeRegistry.DefaultLocationKey;
        }

        // 플레이어 캐릭터가 인자로 오지 않은 경우 GameSceneManager에서 자동 조회
        Character targetPlayer = playerCharacter != null ? playerCharacter
            : (GameSceneManager.instance != null && GameSceneManager.instance.player != null ? GameSceneManager.instance.player.character : null);
        //플레이어를 제외한 생성된 모든 요소 제거
        ClearStage();

        //이전의 맵 타일 및 생성된 오브젝트 제거 후 새롭게 맵 데이터 업데이트 및 타일 생성하도록 코딩 진행
        UpdateMapData(resolvedLocation, EncountType, preferredMapDataId, stageSeed);

        // 1. 이미 존재하는 currentGameMap 인스턴스가 있다면 재사용
        if (currentGameMap == null)
        {
            // 2. 씬에 이미 배치된 GameMap이 있다면 우선 탐색하여 바인딩
            currentGameMap = GameMap.current != null ? GameMap.current : UnityEngine.Object.FindFirstObjectByType<GameMap>();

            if (currentGameMap == null)
            {
                Debug.LogError("[StageManager] 씬에서 GameMap을 찾을 수 없습니다! GameMap을 씬에 배치해주세요.");
                return;
            }
        }

        if (currentMapData == null || currentMapData.cells == null)
        {
            Debug.LogError($"[StageManager] 스테이지 생성 중단: currentMapData 또는 cells가 null입니다! (Location: {mapLocation}, Encount: {EncountType})");
            return;
        }

        // 1. 바닥 타일 및 이동 인디케이터 생성 (기존 타일/자식 정리 후 새로 생성)
        currentGameMap.TileCreateByMapData(currentMapData);
        if (PlayerInputController.instance != null)
        {
            PlayerInputController.instance.SetCameraPanRayValidator(currentGameMap.ValidateCameraPanRay);
        }
        if (CameraController.instance != null && currentGameMap.TryGetWorldBounds(out Bounds mapBounds))
        {
            CameraController.instance.SetBounds(mapBounds);
        }

        spawnEnemyCells.Clear();
        spawnPlayerCells.Clear();
        spawnNPCCells.Clear();

        // 2. 타일 생성 후 지형(Terrain_Temple_Floor 등) 및 오브젝트 스폰
        foreach (var cell in currentMapData.cells)
        {
            if (cell.terrainID != "Empty")
            {
                GameObject terrainObj = GenerateObjectInMap(cell.terrainID, cell.position);
                if (terrainObj != null && currentGameMap != null)
                {
                    Tile terrainTile = currentGameMap.GetTile(cell.position);
                    if (terrainTile != null)
                    {
                        terrainTile.BindTerrainVisual(terrainObj);
                    }
                }
            }

            GameObject spawnedObj = null;
            if (cell.objectID != "Empty")
            {
                spawnedObj = GenerateObjectInMap(cell.objectID, cell.position);

                // 장애물 타일 상태 동기화 (Trap 계열은 제외)
                bool isTrapObj = !string.IsNullOrEmpty(cell.objectID) && cell.objectID.StartsWith("Trap", StringComparison.OrdinalIgnoreCase);
                if (!isTrapObj)
                {
                    bool isObstacle = (!string.IsNullOrEmpty(cell.objectID) && cell.objectID.StartsWith("Obstacle", StringComparison.OrdinalIgnoreCase))
                                      || (spawnedObj != null && spawnedObj.GetComponent<DestructibleObject>() != null);
                    if (isObstacle && currentGameMap != null)
                    {
                        currentGameMap.SetTerrainType(cell.position, TerrainType.Obstacle);
                    }
                }
            }

            bool isTrapCell = (!string.IsNullOrEmpty(cell.objectID) && cell.objectID.StartsWith("Trap", StringComparison.OrdinalIgnoreCase))
                              || string.Equals(cell.eventID, "Trap", StringComparison.OrdinalIgnoreCase);
            if (isTrapCell && currentGameMap != null)
            {
                currentGameMap.SetTerrainType(cell.position, TerrainType.Walkable);
                if (spawnedObj != null)
                {
                    BindTrapToTile(spawnedObj, cell.position);
                }
            }

            switch (cell.eventID)
            {
                case "EnemySpawn":
                case "BossSpawn":
                    spawnEnemyCells.Add(cell);
                    break;
                case "PlayerSpawn":
                    spawnPlayerCells.Add(cell);
                    break;
                case "NPCSpawn":
                    spawnNPCCells.Add(cell);
                    break;
                case "Block":
                    if (currentGameMap != null)
                    {
                        currentGameMap.SetTerrainType(cell.position, TerrainType.Obstacle);
                    }
                    break;
            }
        }

        if (currentGameMap != null)
        {
            MapMoveRangeIndicator rangeIndicator = currentGameMap.GetMoveRangeIndicator();
            if (rangeIndicator != null)
            {
                rangeIndicator.RefreshBaseMap(currentGameMap.GetTileMap());
            }
        }

        if (!isNodeCleared && battleData != null && battleData.monsterNames != null && EncountType.IsCombat())
        {
            IReadOnlyDictionary<string, NPCUnitData> npcDb = ModLoader.Instance != null ? ModLoader.Instance.NPCUnitDatabase : null;
            List<string> resolvedMonsters = EncounterSpawnResolver.ResolveSpawnList(battleData, EncountType, floor, stageSeed, npcDb);
            ShuffleWithSeed(spawnEnemyCells, stageSeed, EnemySpawnSeedSalt);
            int spawnEnemyCount = Mathf.Min(spawnEnemyCells.Count, resolvedMonsters.Count);
            GenerateEnemy(currentMapData, resolvedMonsters, spawnEnemyCount);
        }

        SpawnPlayerInMap(currentMapData, targetPlayer, spawnPlayerCells.Count, stageSeed);

        if (!EncountType.IsCombat())
        {
            InteractableData eventData = secretEventData;
            if (eventData == null && EncountType == EncountType.Restore)
            {
                if (ModLoader.Instance != null && ModLoader.Instance.InteractableDatabase.TryGetValue("Restore_Bonfire_Data", out var restoreData))
                {
                    eventData = restoreData;
                }
            }
            else if (eventData == null && EncountType == EncountType.Forge)
            {
                if (ModLoader.Instance != null && ModLoader.Instance.InteractableDatabase.TryGetValue("Forge_Altar_Data", out var forgeData))
                {
                    eventData = forgeData;
                }
            }
            else if (eventData == null && EncountType == EncountType.None)
            {
                if (ModLoader.Instance != null && ModLoader.Instance.InteractableDatabase.TryGetValue("Region_Start_Shrine_Data", out var shrineData))
                {
                    eventData = shrineData;
                }
            }

            if (eventData != null || EncountType != EncountType.None)
            {
                GenerateNPC(currentMapData, EncountType, eventData, isNodeCleared);
            }
        }

        // 맵 상태 설정 자동화 (이미 클리어된 전투 노드는 비전투 탐색 상태 유지, 스폰된 적이 0명이면 전투 소프트락 방지)
        if (EncountType.IsCombat() && !isNodeCleared)
        {
            if (currentEnemyControllers != null && currentEnemyControllers.Count > 0)
            {
                currentMapState = MapState.Battle;
            }
            else
            {
                Debug.LogError($"[StageManager] 전투 노드({EncountType})에 스폰된 적이 0명입니다. 영구 전투 소프트락을 방지하기 위해 MapState.None으로 전환합니다.");
                currentMapState = MapState.None;
            }
        }
        else if (EncountType == EncountType.Secret)
        {
            currentMapState = MapState.Secret;
        }
        else
        {
            currentMapState = MapState.None;
        }

        // 맵 생성 직후에는 격자/호버를 즉시 숨김 상태로 두고, 전투 전환 시 RunManager/BattleManager에서 페이드 인합니다.
        if (currentGameMap != null)
        {
            currentGameMap.SetHexHoverEnabled(false);
            currentGameMap.SetGridVisibility(false, immediate: true);
        }

        _stageGeneration++;
        Debug.Log($"Map Generated Done : {EncountType}");
    }

    private GameObject GenerateObjectInMap(string objectID, Vector2Int pos)
    {
        if (AssetCacheManager.instance != null && AssetCacheManager.instance.TryGetModel(objectID, out GameObject prefab))
        {
            GameObject spawned = UnityEngine.Object.Instantiate(prefab);

            Vector3 worldPos = currentMapData.CellToWorld(pos);

            spawned.transform.position = worldPos;
            spawned.transform.SetParent(currentGameMap.transform);
            RegisterSpawnEtc(spawned);

            // 파괴 가능한 오브젝트인 경우, 타일에 바인딩하여 파괴 시 점유 해제 및 Walkable 복구가 자동 전파되도록 연결
            DestructibleObject destructible = spawned.GetComponent<DestructibleObject>();
            if (destructible != null)
            {
                if (currentGameMap != null)
                {
                    Tile tile = currentGameMap.GetTile(pos);
                    if (tile != null)
                    {
                        destructible.BindToTile(tile);
                    }
                }

                destructible.OnDestroyed += (obj) =>
                {
                    if (currentGameMap != null)
                    {
                        Tile t = currentGameMap.GetTile(pos);
                        if (t != null && t.occupyingDestructible == obj)
                        {
                            t.occupyingDestructible = null;
                        }
                        currentGameMap.SetTerrainType(pos, TerrainType.Walkable);
                    }
                };
            }

            // 함정 오브젝트인 경우 보행 가능 지형 유지 및 단일 함정 슬롯 바인딩
            if ((!string.IsNullOrEmpty(objectID) && objectID.StartsWith("Trap", StringComparison.OrdinalIgnoreCase))
                || spawned.GetComponent<TrapObject>() != null)
            {
                if (currentGameMap != null)
                {
                    currentGameMap.SetTerrainType(pos, TerrainType.Walkable);
                }
                BindTrapToTile(spawned, pos);
            }

            return spawned;
        }

        return null;
    }

    private void BindTrapToTile(GameObject spawnedObj, Vector2Int pos)
    {
        if (spawnedObj == null || currentGameMap == null) return;

        Tile tile = currentGameMap.GetTile(pos);
        if (tile == null) return;

        TrapObject trap = spawnedObj.GetComponent<TrapObject>();
        if (trap == null)
        {
            Debug.LogError($"[StageManager] 함정 프리팹 '{spawnedObj.name}'에 TrapObject 컴포넌트가 누락되었습니다! 프리팹 구성을 확인하세요.", spawnedObj);
            return;
        }

        if (!ReferenceEquals(tile.occupyingTrap, trap))
        {
            trap.InitializeOnTile(tile);
        }
        trap.SetTriggerCondition(IsBattleTrapActive);
    }

    private bool IsBattleTrapActive()
    {
        if (currentMapState != MapState.Battle) return false;
        if (RunManager.instance != null && RunManager.instance.battleManager != null)
        {
            BattleState state = RunManager.instance.battleManager.battleState;
            return state != BattleState.None && state != BattleState.BattleEnd;
        }
        return true;
    }

    public void GenerateEnemy(MapDataSO mapData, List<string> spawnMonsterList, int spawnCount)
    {
        int count = Mathf.Min(spawnCount, Mathf.Min(spawnEnemyCells.Count, spawnMonsterList.Count));
        List<List<Tile>> tileMap = currentGameMap != null ? currentGameMap.GetTileMap() : null;

        for (int i = 0; i < count; i++)
        {
            CellData cell = spawnEnemyCells[i];
            string monsterId = spawnMonsterList[i];

            NPCUnitData aiData = ResolveNPCUnitData(monsterId);
            if (aiData == null || aiData.characterStat == null)
            {
                Debug.LogError($"[StageManager] 몬스터 데이터(NPCUnitData 또는 CharacterStat)를 찾을 수 없어 스폰을 건너뜁니다: {monsterId}");
                continue;
            }

            string modelAddress = !string.IsNullOrEmpty(aiData.prefabAddress)
                ? aiData.prefabAddress
                : monsterId;

            GameObject monsterPrefab = ResolveMonsterPrefab(modelAddress);
            if (monsterPrefab == null)
            {
                Debug.LogError($"[StageManager] 몬스터 프리팹 로드 실패: {modelAddress}");
                continue;
            }

            Vector3 worldPos = mapData.CellToWorld(cell.position);

            GameObject newMonster = UnityEngine.Object.Instantiate(monsterPrefab, worldPos, Quaternion.identity);
            Character enemyCharacter = newMonster.GetComponent<Character>();
            if (enemyCharacter == null)
            {
                var controller = newMonster.GetComponent<ICharacterController>();
                if (controller != null) enemyCharacter = controller.controlledCharacter;
            }

            ICharacterController enemyController = null;
            if (enemyCharacter != null)
            {
                enemyCharacter.faction = CharacterFaction.Enemy;
                enemyCharacter.InitializeStat(aiData.characterStat);
                enemyController = new NPCUnitController(enemyCharacter, aiData);

                if (enemyCharacter.characterMove != null)
                {
                    enemyCharacter.characterMove.SetFacingDirection(LookDirection.West);
                    if (tileMap != null &&
                        cell.position.x >= 0 && cell.position.x < tileMap.Count &&
                        cell.position.y >= 0 && cell.position.y < tileMap[cell.position.x].Count)
                    {
                        enemyCharacter.characterMove.SetCurrentTile(tileMap[cell.position.x][cell.position.y]);
                    }
                }
            }

            RegisterSpawnEnemy(newMonster, enemyController);
        }
    }

    public void GenerateNPC(MapDataSO mapData, EncountType EncountType, InteractableData eventData = null, bool isNodeCleared = false)
    {
        if (spawnNPCCells.Count == 0)
        {
            Debug.LogWarning("No NPC Spawn Cells Found in Map Data!");
            return;
        }

        CellData cell = spawnNPCCells[0];
        spawnNPCCells.RemoveAt(0);

        Vector3 worldPos = mapData.CellToWorld(cell.position);

        InteractableType resolvedType = InteractableData.ResolveType(EncountType, eventData);
        string prefabAddress = InteractableObject.GetPrefabAddress(resolvedType);

        GameObject basePrefab = null;
        if (AssetCacheManager.instance != null)
        {
            AssetCacheManager.instance.TryGetModel(prefabAddress, out basePrefab);
        }

        if (basePrefab == null)
        {
            Debug.LogError($"[StageManager] '{prefabAddress}' 프리팹을 Addressables 캐시에서 찾을 수 없습니다! (InteractableType: {resolvedType})");
            return;
        }

        GameObject spawned = UnityEngine.Object.Instantiate(basePrefab, worldPos, Quaternion.identity);
        InteractableObject newNPC = InteractableObject.InitializeSpawned(spawned, resolvedType, eventData);

        if (newNPC != null)
        {
            if (isNodeCleared && !(newNPC is ShopNPC))
            {
                newNPC.MarkAsUsed();
            }

            RegisterSpawnNPC(spawned);
        }
    }
    public void SpawnPlayerInMap(MapDataSO mapData, Character playerCharacter, int spawnCount, int stageSeed = 0)
    {
        if (playerCharacter == null || mapData == null)
        {
            Debug.LogError("[StageManager] SpawnPlayerInMap: playerCharacter 또는 mapData가 null입니다.");
            return;
        }

        if (spawnPlayerCells.Count == 0)
        {
            Debug.LogWarning("No Player Spawn Cells Found in Map Data!");
            return;
        }
        ShuffleWithSeed(spawnPlayerCells, stageSeed, PlayerSpawnSeedSalt);

        Vector2Int spawnCoord = spawnPlayerCells[0].position;

        // 셀의 그리드 좌표를 실제 월드 좌표로 변환 (셀 크기 및 오프셋 적용)
        Vector3 worldPos = mapData.CellToWorld(spawnCoord);
        // 플레이어 진영 설정
        playerCharacter.faction = CharacterFaction.Player;

        //플레이어 이동 및 타일 정보 업데이트
        if (playerCharacter.characterMove != null)
        {
            playerCharacter.characterMove.StopMoving();
        }
        playerCharacter.transform.position = worldPos;
        if (playerCharacter.characterMove != null && currentGameMap != null)
        {
            List<List<Tile>> tileMap = currentGameMap.GetTileMap();
            if (tileMap != null &&
                spawnCoord.x >= 0 && spawnCoord.x < tileMap.Count &&
                spawnCoord.y >= 0 && spawnCoord.y < tileMap[spawnCoord.x].Count)
            {
                playerCharacter.characterMove.SetCurrentTile(tileMap[spawnCoord.x][spawnCoord.y]);
            }
        }

        // 카메라를 새로운 스테이지의 플레이어 위치로 이동/포커싱 (Input 이벤트 경유)
        bool focusedViaInput = PlayerInputController.HasInstance &&
                               PlayerInputController.instance.RequestCameraFocus(worldPos);
        if (!focusedViaInput)
        {
            if (CameraController.instance != null)
            {
                CameraController.instance.FocusOnPosition(worldPos);
            }
            else if (Camera.main != null)
            {
                Vector3 camPos = Camera.main.transform.position;
                Camera.main.transform.position = new Vector3(worldPos.x, camPos.y, worldPos.z - 7f);
            }
        }
    }

    void UpdateMapData(string stageName, EncountType EncountType, string preferredMapDataId = null, int stageSeed = 0)
    {
        currentMapData = ResolveMapData(stageName, EncountType, preferredMapDataId, stageSeed, logDiagnostics: true);

        if (currentMapData != null)
        {
            Debug.Log($"[StageManager] Selected MapData: {currentMapData.stageName} (Location: {stageName}, Encount: {EncountType})");
        }
    }

    /// <summary>
    /// 지정된 위치·조우 타입·저장된 맵 ID·시드를 기반으로 스테이지에 사용할 MapDataSO를 결정합니다.
    /// 저장된 선호 맵 ID가 유효하면 최우선 복원하고, 미존재 시 스테이지 번들 풀 및 글로벌 폴백 규칙을 따릅니다.
    /// </summary>
    public static MapDataSO ResolveMapData(
        string stageName,
        EncountType encountType,
        string preferredMapDataId = null,
        int stageSeed = 0,
        bool logDiagnostics = true)
    {
        if (AssetCacheManager.instance == null)
        {
            if (logDiagnostics)
            {
                Debug.LogError($"[StageManager] AssetCacheManager.instance가 없어 MapData를 조회할 수 없습니다! (Location: {stageName}, Encount: {encountType})");
            }
            return null;
        }

        // 1. 저장된 선호 맵 ID가 유효한 경우 우선 조회
        if (!string.IsNullOrEmpty(preferredMapDataId))
        {
            if (AssetCacheManager.instance.TryGetMap(preferredMapDataId, out MapDataSO savedMap) && savedMap != null)
            {
                return savedMap;
            }

            if (AssetCacheManager.instance.mapList != null)
            {
                for (int i = 0; i < AssetCacheManager.instance.mapList.Count; i++)
                {
                    MapDataSO candidate = AssetCacheManager.instance.mapList[i];
                    if (candidate != null && string.Equals(candidate.ID, preferredMapDataId, StringComparison.Ordinal))
                    {
                        return candidate;
                    }
                }
            }

            if (logDiagnostics)
            {
                Debug.LogWarning($"[StageManager] 저장된 맵 ID('{preferredMapDataId}')를 찾을 수 없어 기본 풀 선택으로 폴백합니다. (Location: {stageName}, Encount: {encountType})");
            }
        }

        string canonicalStage = LocationTypeRegistry.GetCanonicalKey(stageName);
        if (string.IsNullOrEmpty(canonicalStage))
        {
            canonicalStage = LocationTypeRegistry.DefaultLocationKey;
        }

        // 2. 스테이지 번들에서 해당 EncountType 맵 풀 조회 (미등록 지역 번들 부재 시 기본 지역으로 안전 폴백)
        bool hasBundle = AssetCacheManager.instance.TryGetStageMapData(canonicalStage, out StageMapDataBundle stageMapData);
        if (!hasBundle && !LocationTypeRegistry.AreEqual(canonicalStage, LocationTypeRegistry.DefaultLocationKey))
        {
            if (AssetCacheManager.instance.TryGetStageMapData(LocationTypeRegistry.DefaultLocationKey, out stageMapData))
            {
                hasBundle = true;
                if (logDiagnostics)
                {
                    Debug.LogWarning($"[StageManager] 지역('{canonicalStage}')에 등록된 맵 번들이 없어 기본 지역('{LocationTypeRegistry.DefaultLocationKey}') 번들로 폴백합니다.");
                }
            }
        }

        if (hasBundle)
        {
            List<MapDataSO> targetList = GetMapPoolForEncounter(stageMapData, encountType);
            if (targetList != null && targetList.Count > 0)
            {
                int selectedIndex = 0;
                if (targetList.Count > 1)
                {
                    if (stageSeed != 0)
                    {
                        System.Random rng = new System.Random(DeriveSubSeed(stageSeed, MapSelectionSeedSalt));
                        selectedIndex = rng.Next(0, targetList.Count);
                    }
                    else
                    {
                        selectedIndex = Random.Range(0, targetList.Count);
                    }
                }

                MapDataSO selected = targetList[selectedIndex];
                if (selected != null)
                {
                    return selected;
                }
            }

            if (stageMapData.battleMapDataList != null && stageMapData.battleMapDataList.Count > 0)
            {
                MapDataSO battleFallback = stageMapData.battleMapDataList[0];
                if (battleFallback != null)
                {
                    if (logDiagnostics)
                    {
                        Debug.LogWarning($"[StageManager] {encountType} 맵이 없어 기본 전투 맵({battleFallback.stageName})으로 Fallback합니다.");
                    }
                    return battleFallback;
                }
            }
        }

        // 3. 번들에서 찾지 못했을 경우 전체 mapList에서 동일 locationType 또는 첫 유효 맵으로 Fallback
        if (AssetCacheManager.instance.mapList != null && AssetCacheManager.instance.mapList.Count > 0)
        {
            MapDataSO fallbackMap = null;
            for (int i = 0; i < AssetCacheManager.instance.mapList.Count; i++)
            {
                MapDataSO m = AssetCacheManager.instance.mapList[i];
                if (m != null && LocationTypeRegistry.AreEqual(m.locationType, canonicalStage))
                {
                    fallbackMap = m;
                    break;
                }
            }

            if (fallbackMap == null)
            {
                for (int i = 0; i < AssetCacheManager.instance.mapList.Count; i++)
                {
                    if (AssetCacheManager.instance.mapList[i] != null)
                    {
                        fallbackMap = AssetCacheManager.instance.mapList[i];
                        break;
                    }
                }
            }

            if (fallbackMap != null)
            {
                if (logDiagnostics)
                {
                    Debug.LogWarning($"[StageManager] StageMapDataBundle에서 맵을 찾지 못해 글로벌 맵 리스트({fallbackMap.stageName})에서 Fallback했습니다.");
                }
                return fallbackMap;
            }
        }

        if (logDiagnostics)
        {
            Debug.LogError($"[StageManager] MapData를 전혀 찾을 수 없습니다! (Location: {stageName}, Encount: {encountType})");
        }
        return null;
    }

    private static List<MapDataSO> GetMapPoolForEncounter(StageMapDataBundle stageMapData, EncountType encountType)
    {
        switch (encountType)
        {
            case EncountType.None:
                if (stageMapData.startMapDataList != null && stageMapData.startMapDataList.Count > 0)
                {
                    return stageMapData.startMapDataList;
                }
                if (stageMapData.secretMapDataList != null && stageMapData.secretMapDataList.Count > 0)
                {
                    return stageMapData.secretMapDataList;
                }
                return stageMapData.battleMapDataList;
            case EncountType.Battle:
                return stageMapData.battleMapDataList;
            case EncountType.Elite:
                return stageMapData.eliteMapDataList;
            case EncountType.Boss:
                return stageMapData.bossMapDataList;
            case EncountType.Secret:
            case EncountType.SecretBox:
                return stageMapData.secretMapDataList;
            case EncountType.Store:
                return stageMapData.storeMapDataList;
            case EncountType.Restore:
                return stageMapData.restoreMapDataList;
            case EncountType.Forge:
                if (stageMapData.forgeMapDataList != null && stageMapData.forgeMapDataList.Count > 0)
                {
                    return stageMapData.forgeMapDataList;
                }
                if (stageMapData.restoreMapDataList != null && stageMapData.restoreMapDataList.Count > 0)
                {
                    return stageMapData.restoreMapDataList;
                }
                if (stageMapData.secretMapDataList != null && stageMapData.secretMapDataList.Count > 0)
                {
                    return stageMapData.secretMapDataList;
                }
                return stageMapData.battleMapDataList;
            default:
                return null;
        }
    }

    /// <summary>
    /// 새 노드 배정용 비영(Non-Zero) 난수 스테이지 시드를 생성합니다.
    /// </summary>
    public static int GenerateRandomStageSeed()
    {
        return Random.Range(1, int.MaxValue);
    }

    /// <summary>
    /// 시드가 기록되지 않은 기존 세이브나 수동 생성 노드를 위해 노드 좌표 및 식별자 기반의 안정적인 결정론적 시드를 계산합니다.
    /// </summary>
    public static int ComputeDeterministicStageSeed(int floor, int index, string mapDataId, string battleDataId)
    {
        unchecked
        {
            uint hash = 2166136261u;
            hash = (hash ^ (uint)floor) * 16777619u;
            hash = (hash ^ (uint)index) * 16777619u;
            hash = (hash ^ ComputeStableHash(mapDataId)) * 16777619u;
            hash = (hash ^ ComputeStableHash(battleDataId)) * 16777619u;
            return NormalizeNonZeroSeed(hash);
        }
    }

    private static void ShuffleWithSeed<T>(IList<T> list, int stageSeed, int salt)
    {
        if (list == null || list.Count <= 1) return;

        if (stageSeed != 0)
        {
            list.Shuffle(new System.Random(DeriveSubSeed(stageSeed, salt)));
        }
        else
        {
            list.Shuffle();
        }
    }

    private static int DeriveSubSeed(int baseSeed, int salt)
    {
        unchecked
        {
            uint x = (uint)baseSeed ^ ((uint)salt * 0x9E3779B9u);
            x ^= x >> 16;
            x *= 0x85EBCA6Bu;
            x ^= x >> 13;
            x *= 0xC2B2AE35u;
            x ^= x >> 16;
            return NormalizeNonZeroSeed(x);
        }
    }

    private static uint ComputeStableHash(string text)
    {
        unchecked
        {
            uint hash = 2166136261u;
            if (!string.IsNullOrEmpty(text))
            {
                for (int i = 0; i < text.Length; i++)
                {
                    hash ^= text[i];
                    hash *= 16777619u;
                }
            }
            return hash;
        }
    }

    private static int NormalizeNonZeroSeed(uint rawHash)
    {
        int masked = (int)(rawHash & 0x7FFFFFFFu);
        return masked == 0 ? 1 : masked;
    }

    public void ClearStage()
    {
        // 살아남은 적 컨트롤러들의 루아 리소스 및 이벤트 바인딩 해제
        for (int i = 0; i < _currentEnemyControllers.Count; i++)
        {
            if (_currentEnemyControllers[i] is IDisposable disposable)
            {
                disposable.Dispose();
            }
        }
        _currentEnemyControllers.Clear();

        // 현재 씬에 존재하는 적 오브젝트를 모두 제거
        foreach (GameObject enemy in _currentSpawnEnemyList)
        {
            DestroySceneObject(enemy);
        }
        _currentSpawnEnemyList.Clear();


        // 현재 씬에 존재하는 NPC 오브젝트를 모두 제거
        foreach (GameObject obj in _currentSpawnNPCList)
        {
            DestroySceneObject(obj);
        }
        _currentSpawnNPCList.Clear();

        // 현재 씬에 존재하는 장애물, 함정 오브젝트를 모두 제거
        foreach (GameObject etc in _currentSpawnEtcList)
        {
            DestroySceneObject(etc);
        }
        _currentSpawnEtcList.Clear();

        // GameMap 게임오브젝트를 파괴하지 않고 타일들만 정리하여 인스턴스를 재사용합니다.
        if (CameraController.instance != null)
        {
            CameraController.instance.StopFollow();
            CameraController.instance.ClearBounds();
        }
        if (currentGameMap != null)
        {
            currentGameMap.SetHexHoverEnabled(false);
            currentGameMap.SetGridVisibility(false, immediate: true);
            if (PlayerInputController.HasInstance)
            {
                PlayerInputController.instance.ClearCameraPanRayValidator(currentGameMap.ValidateCameraPanRay);
            }
            currentGameMap.ClearTiles();
        }

        _stageGeneration++;
    }

    private static void DestroySceneObject(GameObject obj)
    {
        if (obj == null) return;
#if UNITY_EDITOR
        if (!Application.isPlaying)
        {
            UnityEngine.Object.DestroyImmediate(obj);
            return;
        }
#endif
        UnityEngine.Object.Destroy(obj);
    }

    #region Monster & NPC Resolution Helpers (O(1) Cached)

    private NPCUnitData ResolveNPCUnitData(string monsterId)
    {
        if (string.IsNullOrEmpty(monsterId) || ModLoader.Instance == null || ModLoader.Instance.NPCUnitDatabase == null)
            return null;

        if (_npcUnitDataCache.TryGetValue(monsterId, out var cachedData))
            return cachedData;

        if (ModLoader.Instance.NPCUnitDatabase.TryGetValue(monsterId, out var aiData))
        {
            _npcUnitDataCache[monsterId] = aiData;
            return aiData;
        }

        Debug.LogError($"[StageManager] ModLoader.NPCUnitDatabase에서 적 데이터를 찾을 수 없습니다: '{monsterId}'");
        _npcUnitDataCache[monsterId] = null;
        return null;
    }

    private GameObject ResolveMonsterPrefab(string modelAddress)
    {
        if (string.IsNullOrEmpty(modelAddress) || AssetCacheManager.instance == null)
            return null;

        if (_monsterPrefabCache.TryGetValue(modelAddress, out var cachedPrefab))
            return cachedPrefab;

        if (AssetCacheManager.instance.TryGetModel(modelAddress, out GameObject prefab))
        {
            _monsterPrefabCache[modelAddress] = prefab;
            return prefab;
        }

        Debug.LogError($"[StageManager] AssetCacheManager에서 몬스터 프리팹을 찾을 수 없습니다: '{modelAddress}'");
        _monsterPrefabCache[modelAddress] = null;
        return null;
    }

    #endregion
}
