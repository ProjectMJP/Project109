using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

/// <summary>
/// 은신처(Hideout) 서브씬의 생명주기와 맵 생성, 던전 출격을 주관하는 매니저입니다.
/// MapDataSO(Map_Hideout) 데이터를 기반으로 타일과 사물을 동적 생성하고 플레이어 위치를 동기화합니다.
/// </summary>
public class HideoutManager : MonoBehaviour
{
    public static HideoutManager instance { get; private set; }

    [Header("Dungeon Entry Settings")]
    public string dungeonSceneName = "Assets/Scenes/Release/DungeonScene.unity";

    [Header("Hideout Map Settings")]
    [SerializeField] private MapDataSO _hideoutMapData;
    [SerializeField] private GameObject _mapSpawnRootPrefab;

    public GameMap currentGameMap { get; private set; }
    public PlayerExploreController playerExploreController { get; private set; }

    private const float PlayerSetupTimeoutSeconds = 10f;

    private List<GameObject> _spawnedObjects = new List<GameObject>();
    private Vector2Int _playerSpawnCellCoord = Vector2Int.zero;

    private void Awake()
    {
        if (instance == null)
        {
            instance = this;
        }
        else
        {
            Destroy(gameObject);
        }
    }

    private void Start()
    {
        SyncHideoutHUDMode();
        InitializeHideoutStage();
        if (AudioManager.Instance != null)
        {
            AudioManager.Instance.PlayBGM(AudioCueKeys.BGM_HIDEOUT);
        }
    }

    private void SyncHideoutHUDMode()
    {
        if (GameSceneManager.instance != null)
        {
            GameSceneManager.instance.SyncTopHUDMode(TopHUDDisplayMode.Hideout);
            return;
        }

        if (UIManager.instance != null)
        {
            UIManager.instance.SetTopHUDMode(TopHUDDisplayMode.Hideout);
        }
    }

    private void OnDestroy()
    {
        if (instance != null && instance != this)
        {
            return;
        }

        ClearHideoutStage();
        if (instance == this)
        {
            instance = null;
        }
    }

    /// <summary>
    /// 은신처 맵 데이터를 기반으로 타일 및 사물을 동적 생성하고 플레이어를 스폰합니다.
    /// </summary>
    public void InitializeHideoutStage()
    {
        if (_hideoutMapData == null)
        {
            Debug.LogWarning("[HideoutManager] HideoutMapData가 지정되지 않았습니다.");
            return;
        }

        if (_mapSpawnRootPrefab == null)
        {
            Debug.LogWarning("[HideoutManager] MapSpawnRootPrefab이 지정되지 않았습니다.");
            return;
        }

        // 1. GameMap 루트 생성
        GameObject mapRootObj = Instantiate(_mapSpawnRootPrefab, transform);
        currentGameMap = mapRootObj.GetComponent<GameMap>();
        if (currentGameMap == null)
        {
            Debug.LogError("[HideoutManager] MapSpawnRootPrefab에 GameMap 컴포넌트가 없습니다.");
            return;
        }

        // 2. 바닥 타일 생성 (은신처는 비전투 공간이므로 육각 격자선 및 호버 강조 즉시 비표시)
        currentGameMap.TileCreateByMapData(_hideoutMapData);
        currentGameMap.SetHexHoverEnabled(false);
        currentGameMap.SetGridVisibility(false, immediate: true);
        if (PlayerInputController.instance != null)
        {
            PlayerInputController.instance.SetCameraPanRayValidator(currentGameMap.ValidateCameraPanRay);
        }
        if (CameraController.instance != null && currentGameMap.TryGetWorldBounds(out Bounds hideoutBounds))
        {
            CameraController.instance.SetBounds(hideoutBounds);
        }

        // 3. 셀 데이터 순회하며 지형/오브젝트 스폰 및 이벤트 셀 탐색
        _spawnedObjects.Clear();
        bool hasSpawnPoint = false;

        foreach (var cell in _hideoutMapData.cells)
        {
            // 지형 스폰 (벽, 기둥 등)
            if (!string.IsNullOrEmpty(cell.terrainID) && cell.terrainID != "Empty")
            {
                SpawnObjectAtCell(cell.terrainID, cell.position);
            }

            // 오브젝트 스폰 (던전 게이트, 무기 진열대, 기억의 제단, 기록 보관소 등)
            if (!string.IsNullOrEmpty(cell.objectID) && cell.objectID != "Empty")
            {
                GameObject spawned = SpawnObjectAtCell(cell.objectID, cell.position);
                if (spawned != null)
                {
                    // 스폰된 사물 타일은 플레이어가 겹쳐 걷지 못하도록 Obstacle로 마킹
                    currentGameMap.SetTerrainType(cell.position, TerrainType.Obstacle);
                }
                else
                {
                    Debug.LogError($"[HideoutManager] '{cell.objectID}' 프리팹을 AssetCacheManager('Model')에서 찾지 못해 스폰할 수 없습니다. 셀({cell.position.x}, {cell.position.y})", this);
                }
            }

            // 플레이어 스폰 이벤트 셀 감지
            if (cell.eventID == "PlayerSpawn")
            {
                _playerSpawnCellCoord = cell.position;
                hasSpawnPoint = true;
            }
        }

        // 4. 플레이어 위치 동기화 및 탐색 모드 초기화
        SetupPlayer(hasSpawnPoint ? _playerSpawnCellCoord : Vector2Int.zero);
    }

    /// <summary>
    /// 특정 셀 좌표에 3D 모델/프리팹을 스폰하고 부모를 GameMap으로 설정합니다.
    /// </summary>
    private GameObject SpawnObjectAtCell(string objectID, Vector2Int cellPos)
    {
        if (AssetCacheManager.instance == null || !AssetCacheManager.instance.TryGetModel(objectID, out GameObject prefab))
        {
            return null;
        }

        GameObject spawned = Instantiate(prefab, currentGameMap.transform);
        spawned.transform.position = GetCellWorldPosition(cellPos);
        _spawnedObjects.Add(spawned);
        return spawned;
    }

    private Vector3 GetCellWorldPosition(Vector2Int cellPos)
    {
        return _hideoutMapData.CellToWorld(cellPos);
    }

    /// <summary>
    /// 세션에 상주하는 플레이어를 은신처 스폰 타일 위치로 이동시키고 탐색 컨트롤러를 초기화합니다.
    /// </summary>
    private void SetupPlayer(Vector2Int spawnCoord)
    {
        Player player = GameSceneManager.instance != null ? GameSceneManager.instance.player : null;
        if (player == null || player.character == null)
        {
            Debug.Log("[HideoutManager] 세션 플레이어가 아직 준비되지 않았습니다. 플레이어 생성 완료를 대기합니다.");
            WaitAndSetupPlayerAsync(spawnCoord, this.GetCancellationTokenOnDestroy()).Forget();
            return;
        }

        ApplyPlayerSetup(player, spawnCoord);
    }

    private async UniTaskVoid WaitAndSetupPlayerAsync(Vector2Int spawnCoord, CancellationToken cancellationToken)
    {
        float deadline = Time.unscaledTime + PlayerSetupTimeoutSeconds;

        while (GameSceneManager.instance == null || GameSceneManager.instance.player == null || GameSceneManager.instance.player.character == null)
        {
            if (Time.unscaledTime >= deadline)
            {
                Debug.LogError($"[HideoutManager] 세션 플레이어 초기화 대기가 타임아웃({PlayerSetupTimeoutSeconds:0.#}초)을 초과했습니다.");
                return;
            }

            await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
        }

        if (cancellationToken.IsCancellationRequested || this == null)
        {
            return;
        }

        ApplyPlayerSetup(GameSceneManager.instance.player, spawnCoord);
    }

    private void ApplyPlayerSetup(Player player, Vector2Int spawnCoord)
    {
        Vector3 spawnWorldPos = _hideoutMapData.CellToWorld(spawnCoord);

        player.character.transform.position = spawnWorldPos;

        if (currentGameMap != null)
        {
            Tile spawnTile = currentGameMap.GetTile(spawnCoord.x, spawnCoord.y);
            if (spawnTile != null && player.character.characterMove != null)
            {
                player.character.characterMove.SetCurrentTile(spawnTile);
            }
        }

        // 기존 컨트롤러가 있다면 해제
        playerExploreController?.Dispose();

        // 은신처 탐색 전담 컨트롤러 생성 및 활성화
        playerExploreController = new PlayerExploreController(player);
        playerExploreController.Activate();

        // 카메라 포커스 이동 (Input 이벤트 경유)
        bool focusedViaInput = PlayerInputController.HasInstance &&
                               PlayerInputController.instance.RequestCameraFocus(spawnWorldPos);
        if (!focusedViaInput)
        {
            if (CameraController.instance != null)
            {
                CameraController.instance.FocusOnPosition(spawnWorldPos);
            }
            else if (Camera.main != null)
            {
                // CameraController가 없거나 초기화 전인 경우 메인 카메라를 플레이어 위치로 즉시 이동
                Vector3 camPos = Camera.main.transform.position;
                Camera.main.transform.position = new Vector3(spawnWorldPos.x, camPos.y, spawnWorldPos.z - 7f);
            }
        }

        SyncHideoutHUDMode();
        Debug.Log($"[HideoutManager] 플레이어가 은신처 스폰 좌표({spawnCoord})로 배치 및 ExploreController 활성화 완료.");
    }

    /// <summary>
    /// 은신처 맵 및 스폰 오브젝트 정리
    /// </summary>
    private void ClearHideoutStage()
    {
        if (CameraController.instance != null)
        {
            CameraController.instance.StopFollow();
            CameraController.instance.ClearBounds();
        }
        playerExploreController?.Dispose();
        playerExploreController = null;
        foreach (var obj in _spawnedObjects)
        {
            if (obj != null) Destroy(obj);
        }
        _spawnedObjects.Clear();

        if (currentGameMap != null)
        {
            currentGameMap.SetHexHoverEnabled(false);
            currentGameMap.SetGridVisibility(false, immediate: true);
            if (PlayerInputController.HasInstance)
            {
                PlayerInputController.instance.ClearCameraPanRayValidator(currentGameMap.ValidateCameraPanRay);
            }
            Destroy(currentGameMap.gameObject);
            currentGameMap = null;
        }
    }

    /// <summary>
    /// 던전 진입 게이트 등에서 출격을 요청할 때 호출됩니다.
    /// 출격 전 확인 절차 또는 검사를 거친 후 GameSceneManager를 통해 던전 서브씬으로 전환합니다.
    /// </summary>
    public void EnterDungeon()
    {
        // HideoutManager는 HideoutScene 언로드 시 함께 파괴되므로, 자신의 Destroy 토큰을 전달하면
        // 서브씬 전환 도중 자가 취소가 발생한다. 상주 매니저(GameSceneManager / SceneLoadManager)의 수명을 따르도록 기본 토큰을 사용한다.
        EnterDungeonAsync().Forget();
    }

    /// <summary>
    /// 던전 서브씬 전환을 비동기로 요청합니다.
    /// 호출자는 언로드 대상 서브씬(HideoutScene) 소속 오브젝트의 Destroy 토큰을 전달하지 않도록 주의합니다.
    /// </summary>
    public async UniTask EnterDungeonAsync(CancellationToken cancellationToken = default)
    {
        Debug.Log("[HideoutManager] 던전 출격을 요청받았습니다. TransitionToDungeonAsync를 진행합니다.");

        // 최상위 GameSceneManager의 단일 출격 창구를 통해 서브씬 전환 및 던전 런 개시
        if (GameSceneManager.instance != null)
        {
            await GameSceneManager.instance.TransitionToDungeonAsync(cancellationToken);
            Debug.Log("[HideoutManager] 던전 서브씬 전환 완료.");
        }
        else if (SceneLoadManager.instance != null)
        {
            // Fallback: GameSceneManager가 없는 경우 직접 전환
            await SceneLoadManager.instance.TransitionToSubSceneAsync(dungeonSceneName, cancellationToken);
        }
        else
        {
            UnityEngine.SceneManagement.SceneManager.LoadScene(dungeonSceneName);
        }
    }
}
