using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

public class TileCursorHoverHighlightTests
{
    private readonly List<Object> _createdObjects = new List<Object>();
    private PlayerInputController _inputController;

    [TearDown]
    public void TearDown()
    {
        if (_inputController != null)
        {
            _inputController.PointerOverUIOverrideForTest = null;
            _inputController.IsWorldInputBlocked = false;
            Object.DestroyImmediate(_inputController.gameObject);
            _inputController = null;
        }

        for (int i = _createdObjects.Count - 1; i >= 0; i--)
        {
            if (_createdObjects[i] != null)
            {
                Object.DestroyImmediate(_createdObjects[i]);
            }
        }
        _createdObjects.Clear();

        EditorTestResetUtility.ResetTransientSingletons();
    }

    private GameObject Track(GameObject go)
    {
        _createdObjects.Add(go);
        return go;
    }

    private T TrackAsset<T>(T asset) where T : Object
    {
        _createdObjects.Add(asset);
        return asset;
    }

    private (MapMoveRangeIndicator indicator, List<List<Tile>> tileMap) CreateIndicatorGrid(int cols, int rows)
    {
        GameObject root = Track(new GameObject("TestGridRoot"));
        var tileMap = new List<List<Tile>>();

        for (int c = 0; c < cols; c++)
        {
            var colList = new List<Tile>();
            for (int r = 0; r < rows; r++)
            {
                GameObject tileObj = new GameObject($"Tile_{c}_{r}");
                tileObj.transform.SetParent(root.transform);
                Tile tile = tileObj.AddComponent<Tile>();
                tile.SetCoord(c, r);
                tile.terrainType = TerrainType.Walkable;
                colList.Add(tile);
            }
            tileMap.Add(colList);
        }

        GameObject indicatorObj = new GameObject("MoveRangeIndicator");
        indicatorObj.transform.SetParent(root.transform);
        MapMoveRangeIndicator indicator = indicatorObj.AddComponent<MapMoveRangeIndicator>();
        indicator.Initialize(cols, rows, 1.0f, Vector3.zero, tileMap);

        return (indicator, tileMap);
    }

    [Test]
    public void SetHoveredTile_ValidWalkableTile_SetsAlphaChannelAndClearsPrevious()
    {
        var (indicator, tileMap) = CreateIndicatorGrid(4, 4);

        indicator.SetHoveredTile(tileMap[1][1]);
        Assert.IsTrue(indicator.HasHoveredTile);
        Assert.AreEqual(new Vector2Int(1, 1), indicator.CurrentHoveredCoord);
        Assert.AreEqual(1f, indicator.GetMaskPixel(1, 1).a, 0.01f);
        Assert.AreEqual(1f, indicator.GetMaskPixel(1, 1).b, 0.01f);

        indicator.SetHoveredTile(tileMap[2][1]);
        Assert.AreEqual(new Vector2Int(2, 1), indicator.CurrentHoveredCoord);
        Assert.AreEqual(0f, indicator.GetMaskPixel(1, 1).a, 0.01f);
        Assert.AreEqual(1f, indicator.GetMaskPixel(2, 1).a, 0.01f);

        indicator.SetHoveredTile(null);
        Assert.IsFalse(indicator.HasHoveredTile);
        Assert.AreEqual(MapMoveRangeIndicator.InvalidCoord, indicator.CurrentHoveredCoord);
        Assert.AreEqual(0f, indicator.GetMaskPixel(2, 1).a, 0.01f);
    }

    [Test]
    public void SetHoveredTile_BlockedWallOrObstacle_ClearsHover()
    {
        var (indicator, tileMap) = CreateIndicatorGrid(4, 4);
        tileMap[2][2].terrainType = TerrainType.Wall;
        tileMap[3][2].terrainType = TerrainType.Obstacle;
        indicator.RefreshBaseMap(tileMap);

        indicator.SetHoveredTile(tileMap[1][1]);
        Assert.IsTrue(indicator.HasHoveredTile);

        indicator.SetHoveredTile(tileMap[2][2]);
        Assert.IsFalse(indicator.HasHoveredTile);
        Assert.AreEqual(0f, indicator.GetMaskPixel(1, 1).a, 0.01f);
        Assert.AreEqual(0f, indicator.GetMaskPixel(2, 2).a, 0.01f);

        indicator.SetHoveredTile(tileMap[3][2]);
        Assert.IsFalse(indicator.HasHoveredTile);
        Assert.AreEqual(0f, indicator.GetMaskPixel(3, 2).a, 0.01f);
    }

    [Test]
    public void HoverAlphaChannel_PreservedAcrossWalkableCardRangeAndAoE()
    {
        var (indicator, tileMap) = CreateIndicatorGrid(4, 4);
        Tile targetTile = tileMap[1][2];

        indicator.SetHoveredTile(targetTile);

        // 1. 이동 가능 범위(R) 표시 중에도 호버(A) 유지
        indicator.ShowWalkableTiles(new List<Tile> { targetTile, tileMap[2][2] }, tileMap);
        Color pxWalk = indicator.GetMaskPixel(1, 2);
        Assert.AreEqual(1f, pxWalk.r, 0.01f);
        Assert.AreEqual(0f, pxWalk.g, 0.01f);
        Assert.AreEqual(1f, pxWalk.b, 0.01f);
        Assert.AreEqual(1f, pxWalk.a, 0.01f);

        // 2. 카드 사거리(R) + AoE(G) 표시 중에도 호버(A) 유지
        var rangeCoords = new List<Vector2Int> { new Vector2Int(1, 2), new Vector2Int(2, 2) };
        var aoeCoords = new List<Vector2Int> { new Vector2Int(1, 2) };
        indicator.ShowCardAoETiles(rangeCoords, aoeCoords, tileMap);
        Color pxAoe = indicator.GetMaskPixel(1, 2);
        Assert.AreEqual(1f, pxAoe.r, 0.01f);
        Assert.AreEqual(1f, pxAoe.g, 0.01f);
        Assert.AreEqual(1f, pxAoe.b, 0.01f);
        Assert.AreEqual(1f, pxAoe.a, 0.01f);

        // 3. 호버 해제 시 R, G, B 채널은 유지되고 A 채널만 0으로 복구
        indicator.ClearHoveredTile();
        Color pxCleared = indicator.GetMaskPixel(1, 2);
        Assert.AreEqual(1f, pxCleared.r, 0.01f);
        Assert.AreEqual(1f, pxCleared.g, 0.01f);
        Assert.AreEqual(1f, pxCleared.b, 0.01f);
        Assert.AreEqual(0f, pxCleared.a, 0.01f);
    }

    [Test]
    public void RefreshBaseMap_WhenHoveredTileBecomesBlocked_ClearsHover()
    {
        var (indicator, tileMap) = CreateIndicatorGrid(4, 4);
        indicator.SetHoveredTile(tileMap[1][1]);
        Assert.IsTrue(indicator.HasHoveredTile);

        tileMap[1][1].terrainType = TerrainType.Obstacle;
        indicator.RefreshBaseMap(tileMap);

        Assert.IsFalse(indicator.HasHoveredTile);
        Assert.AreEqual(0f, indicator.GetMaskPixel(1, 1).a, 0.01f);
        Assert.AreEqual(0f, indicator.GetMaskPixel(1, 1).b, 0.01f);
    }

    private PlayerInputController CreateIsolatedInputController()
    {
        if (PlayerInputController.HasInstance)
        {
            Object.DestroyImmediate(PlayerInputController.instance.gameObject);
        }

        GameObject inputObj = new GameObject("[TestPlayerInputController]");
        _inputController = inputObj.AddComponent<PlayerInputController>();
        // EditMode에서는 Awake가 자동 호출되지 않으므로 instance getter로 _instance 바인딩을 확정
        Assert.AreSame(_inputController, PlayerInputController.instance);
        return _inputController;
    }

    [Test]
    public void PlayerInputController_PointerOverUIOrWorldBlocked_EmitsHoverExitAndReemitsOnReturn()
    {
        CreateIsolatedInputController();

        bool pointerOverUI = false;
        _inputController.PointerOverUIOverrideForTest = () => pointerOverUI;

        int hoverCount = 0;
        int worldHoverCount = 0;
        int exitCount = 0;
        _inputController.OnPointerHoverEvent += _ => hoverCount++;
        _inputController.OnWorldPointerHoverEvent += _ => worldHoverCount++;
        _inputController.OnPointerHoverExitEvent += () => exitCount++;

        Vector2 pos = new Vector2(320f, 240f);

        // 1. 최초 호버 발행
        _inputController.ProcessPointerHover(pos);
        Assert.AreEqual(1, hoverCount);
        Assert.AreEqual(1, worldHoverCount);
        Assert.AreEqual(0, exitCount);

        // 2. 동일 좌표 재호출 시 중복 발행 없음
        _inputController.ProcessPointerHover(pos);
        Assert.AreEqual(1, hoverCount);
        Assert.AreEqual(1, worldHoverCount);

        // 3. UI 위로 진입 시 즉시 HoverExit 발행
        pointerOverUI = true;
        _inputController.ProcessPointerHover(pos);
        Assert.AreEqual(1, exitCount);

        // 4. UI에서 이탈하여 동일 좌표로 복귀 시 Hover 재발행
        pointerOverUI = false;
        _inputController.ProcessPointerHover(pos);
        Assert.AreEqual(2, hoverCount);
        Assert.AreEqual(2, worldHoverCount);

        // 5. 모달 등으로 월드 입력 차단 시 HoverExit 발행
        _inputController.IsWorldInputBlocked = true;
        _inputController.ProcessPointerHover(pos);
        Assert.AreEqual(2, exitCount);
    }

    [Test]
    public void GameMap_PointerHoverExitEvent_ClearsHoveredTileImmediately()
    {
        CreateIsolatedInputController();

        bool pointerOverUI = false;
        _inputController.PointerOverUIOverrideForTest = () => pointerOverUI;

        GameObject tilePrefab = Track(new GameObject("TilePrefab"));
        tilePrefab.AddComponent<Tile>();
        tilePrefab.AddComponent<BoxCollider>();

        GameObject indicatorPrefab = Track(new GameObject("IndicatorPrefab"));
        indicatorPrefab.AddComponent<MapMoveRangeIndicator>();

        MapDataSO mapData = TrackAsset(ScriptableObject.CreateInstance<MapDataSO>());
        mapData.width = 3;
        mapData.height = 3;
        mapData.cellSize = 1f;
        mapData.gridOffset = Vector3.zero;
        mapData.cells = new List<CellData>();
        for (int x = 0; x < 3; x++)
        {
            for (int y = 0; y < 3; y++)
            {
                mapData.cells.Add(new CellData(new Vector2Int(x, y))
                {
                    terrainID = "Ground",
                    objectID = "Empty",
                    eventID = "Empty"
                });
            }
        }

        GameObject mapObj = Track(new GameObject("TestGameMap"));
        GameMap gameMap = mapObj.AddComponent<GameMap>();
        gameMap.prefabTile = tilePrefab;
        gameMap.moveRangeIndicatorPrefab = indicatorPrefab;
        gameMap.TileCreateByMapData(mapData);

        Tile tile = gameMap.GetTile(1, 1);
        gameMap.SetHoveredTile(tile);
        Assert.AreEqual(tile, gameMap.HoveredTile);
        Assert.IsTrue(gameMap.GetMoveRangeIndicator().HasHoveredTile);

        // 호버 활성 → UI 위 진입으로 OnPointerHoverExitEvent 발행 시 GameMap 호버가 즉시 해제되는지 확인
        _inputController.ProcessPointerHover(new Vector2(10f, 10f));
        gameMap.SetHoveredTile(tile);

        pointerOverUI = true;
        _inputController.ProcessPointerHover(new Vector2(10f, 10f));

        Assert.IsNull(gameMap.HoveredTile);
        Assert.IsFalse(gameMap.GetMoveRangeIndicator().HasHoveredTile);
        Assert.AreEqual(0f, gameMap.GetMoveRangeIndicator().GetMaskPixel(1, 1).a, 0.01f);
    }

    [Test]
    public void MapMoveRangeMaterial_WalkableColor_IsTranslucentAndPreservesVisualHierarchy()
    {
        Material material = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>("Assets/Shader/EffectArea/MapMoveRange.mat");
        Assert.IsNotNull(material, "MapMoveRange.mat 에셋을 찾을 수 없습니다.");
        Assert.IsNotNull(material.shader, "MapMoveRange.mat에 셰이더가 할당되어 있어야 합니다.");
        Assert.AreEqual("Custom/MapGridShader", material.shader.name);
        Assert.IsFalse(UnityEditor.ShaderUtil.ShaderHasError(material.shader), "Custom/MapGridShader에 컴파일 에러가 없어야 합니다.");

        Color baseColor = material.GetColor("_BaseColor");
        Color walkableColor = material.GetColor("_WalkableColor");
        Color selectedColor = material.GetColor("_SelectedColor");
        Color hoverBorderColor = material.GetColor("_HoverBorderColor");

        Assert.GreaterOrEqual(walkableColor.a, 0.2f, "이동 가능 타일 투명도가 지나치게 낮아 경계 식별이 어려우면 안 됩니다.");
        Assert.LessOrEqual(walkableColor.a, 0.6f, "이동 가능 타일은 지형·유닛 가독성을 위해 반투명(<= 0.6)이어야 합니다.");
        Assert.Greater(walkableColor.a, baseColor.a, "이동 가능 타일은 기본 바닥(_BaseColor)보다 명확히 구분되어야 합니다.");
        Assert.Less(walkableColor.a, selectedColor.a, "시각적 위계상 이동 가능 타일은 선택/AoE(_SelectedColor)보다 약해야 합니다.");
        Assert.Less(walkableColor.a, hoverBorderColor.a, "시각적 위계상 이동 가능 타일은 호버 외곽선(_HoverBorderColor)보다 약해야 합니다.");
    }

    [Test]
    public void MapMoveRangeIndicator_ReinitializeAndDestroy_DestroysClonedRuntimeMaterialsAndPreservesSourceAsset()
    {
        Shader gridShader = Shader.Find("Custom/MapGridShader");
        Assert.IsNotNull(gridShader, "Custom/MapGridShader를 찾을 수 없습니다.");

        Material sourceMat = TrackAsset(new Material(gridShader));
        sourceMat.name = "TestSourceMapMoveRange";

        var (_, tileMap1) = CreateIndicatorGrid(3, 3);
        var (_, tileMap2) = CreateIndicatorGrid(4, 4);

        GameObject indicatorObj = Track(GameObject.CreatePrimitive(PrimitiveType.Quad));
        MeshRenderer renderer = indicatorObj.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = sourceMat;

        MapMoveRangeIndicator indicator = indicatorObj.AddComponent<MapMoveRangeIndicator>();
        indicator.tileRenderer = renderer;

        // 1. 최초 Initialize 시 원본 공유 머티리얼과 분리된 런타임 복제 Material과 Texture2D가 생성되어야 함
        indicator.Initialize(3, 3, 1.0f, Vector3.zero, tileMap1);
        Material firstRuntimeMat = renderer.sharedMaterial;
        Assert.IsNotNull(firstRuntimeMat);
        Assert.AreNotSame(sourceMat, firstRuntimeMat, "원본 공유 Material을 직접 수정하지 않고 런타임 복제본을 사용해야 합니다.");
        Texture firstMaskTex = firstRuntimeMat.GetTexture("_MaskTex");
        Assert.IsNotNull(firstMaskTex);
        Assert.AreEqual(3f, firstRuntimeMat.GetFloat("_GridColumns"), 0.001f);
        Assert.AreEqual(3f, firstRuntimeMat.GetFloat("_GridRows"), 0.001f);

        // 2. Initialize 재호출 시 이전 런타임 복제 Material과 Texture2D가 즉시 파괴되고 새 인스턴스로 교체되어야 함
        indicator.Initialize(4, 4, 1.0f, Vector3.zero, tileMap2);
        Assert.IsTrue(firstRuntimeMat == null, "Initialize 재호출 시 이전 런타임 복제 Material이 명시 파괴되어야 합니다.");
        Assert.IsTrue(firstMaskTex == null, "Initialize 재호출 시 이전 마스크 Texture2D가 명시 파괴되어야 합니다.");

        Material secondRuntimeMat = renderer.sharedMaterial;
        Assert.IsNotNull(secondRuntimeMat);
        Assert.AreNotSame(sourceMat, secondRuntimeMat);
        Texture secondMaskTex = secondRuntimeMat.GetTexture("_MaskTex");
        Assert.IsNotNull(secondMaskTex);
        Assert.AreEqual(4f, secondRuntimeMat.GetFloat("_GridColumns"), 0.001f);
        Assert.AreEqual(4f, secondRuntimeMat.GetFloat("_GridRows"), 0.001f);

        // 3. OnDestroy 시 현재 런타임 복제 Material과 Texture2D가 명시 파괴되고 원본 Material로 복원·보존되어야 함
        // (Unity EditMode에서는 AddComponent한 일반 MonoBehaviour의 DestroyImmediate 시 OnDestroy가 자동 호출되지 않으므로 명시 호출 후 파괴)
        MethodInfo onDestroyMethod = typeof(MapMoveRangeIndicator).GetMethod("OnDestroy", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(onDestroyMethod, "MapMoveRangeIndicator.OnDestroy 메서드를 찾을 수 없습니다.");
        onDestroyMethod.Invoke(indicator, null);

        Assert.IsTrue(secondRuntimeMat == null, "OnDestroy 시 현재 런타임 복제 Material이 명시 파괴되어야 합니다.");
        Assert.IsTrue(secondMaskTex == null, "OnDestroy 시 현재 마스크 Texture2D가 명시 파괴되어야 합니다.");
        Assert.AreSame(sourceMat, renderer.sharedMaterial, "OnDestroy 시 렌더러가 원본 공유 Material로 복원되어야 합니다.");
        Assert.IsTrue(sourceMat != null, "원본 공유 Material 에셋은 파괴되지 않고 보존되어야 합니다.");

        Object.DestroyImmediate(indicatorObj);
    }

    private (MapMoveRangeIndicator indicator, MeshRenderer renderer, Material sourceMat, List<List<Tile>> tileMap) CreateMaterialIndicatorGrid(int cols, int rows)
    {
        Shader gridShader = Shader.Find("Custom/MapGridShader");
        Assert.IsNotNull(gridShader, "Custom/MapGridShader를 찾을 수 없습니다.");

        Material sourceMat = TrackAsset(new Material(gridShader));
        sourceMat.name = "TestSourceGridFadeMat";
        sourceMat.SetColor("_BaseColor", new Color(1f, 1f, 1f, 0.2f));
        sourceMat.SetColor("_WalkableColor", new Color(0.18f, 0.82f, 0.56f, 0.6f));
        sourceMat.SetColor("_SelectedColor", new Color(1f, 0.8f, 0.2f, 1f));
        sourceMat.SetColor("_HoverColor", new Color(1f, 1f, 1f, 0.22f));
        sourceMat.SetColor("_HoverBorderColor", new Color(1f, 0.95f, 0.65f, 0.95f));
        sourceMat.SetColor("_LineColor", new Color(0f, 0f, 0f, 0.5f));
        sourceMat.SetFloat("_LineThickness", 0.01f);

        var (_, tileMap) = CreateIndicatorGrid(cols, rows);

        GameObject indicatorObj = Track(GameObject.CreatePrimitive(PrimitiveType.Quad));
        MeshRenderer renderer = indicatorObj.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = sourceMat;

        MapMoveRangeIndicator indicator = indicatorObj.AddComponent<MapMoveRangeIndicator>();
        indicator.tileRenderer = renderer;
        indicator.Initialize(cols, rows, 1.0f, Vector3.zero, tileMap);

        return (indicator, renderer, sourceMat, tileMap);
    }

    private GameMap CreateMinimalGameMap(int cols, int rows, out MapMoveRangeIndicator indicator, out MeshRenderer renderer, out Material sourceMat)
    {
        Shader gridShader = Shader.Find("Custom/MapGridShader");
        Assert.IsNotNull(gridShader, "Custom/MapGridShader를 찾을 수 없습니다.");

        sourceMat = TrackAsset(new Material(gridShader));
        sourceMat.name = "TestSourceMapGridMat";
        sourceMat.SetColor("_BaseColor", new Color(1f, 1f, 1f, 0.2f));
        sourceMat.SetColor("_LineColor", new Color(0f, 0f, 0f, 0.5f));
        sourceMat.SetFloat("_LineThickness", 0.01f);

        GameObject tilePrefab = Track(new GameObject("TestTilePrefab"));
        tilePrefab.AddComponent<Tile>();
        tilePrefab.AddComponent<BoxCollider>();

        GameObject indicatorPrefab = Track(GameObject.CreatePrimitive(PrimitiveType.Quad));
        indicatorPrefab.name = "TestIndicatorPrefab";
        MeshRenderer prefabRenderer = indicatorPrefab.GetComponent<MeshRenderer>();
        prefabRenderer.sharedMaterial = sourceMat;
        MapMoveRangeIndicator prefabIndicator = indicatorPrefab.AddComponent<MapMoveRangeIndicator>();
        prefabIndicator.tileRenderer = prefabRenderer;

        MapDataSO mapData = TrackAsset(ScriptableObject.CreateInstance<MapDataSO>());
        mapData.width = cols;
        mapData.height = rows;
        mapData.cellSize = 1f;
        mapData.gridOffset = Vector3.zero;
        mapData.cells = new List<CellData>();
        for (int x = 0; x < cols; x++)
        {
            for (int y = 0; y < rows; y++)
            {
                mapData.cells.Add(new CellData(new Vector2Int(x, y))
                {
                    terrainID = "Ground",
                    objectID = "Empty",
                    eventID = "Empty"
                });
            }
        }

        GameObject mapObj = Track(new GameObject("TestLifecycleGameMap"));
        GameMap gameMap = mapObj.AddComponent<GameMap>();
        gameMap.prefabTile = tilePrefab;
        gameMap.moveRangeIndicatorPrefab = indicatorPrefab;
        EditorTestResetUtility.SetStaticBackingField<GameMap>("current", gameMap);
        gameMap.TileCreateByMapData(mapData);

        indicator = gameMap.GetMoveRangeIndicator();
        Assert.IsNotNull(indicator);
        renderer = indicator.tileRenderer as MeshRenderer;
        Assert.IsNotNull(renderer);
        return gameMap;
    }

    [Test]
    public void SetGridVisibility_ImmediateHideAndShow_ZeroesAllRuntimeMaterialAlphaAndPreservesSourceAsset()
    {
        var (indicator, renderer, sourceMat, _) = CreateMaterialIndicatorGrid(4, 4);
        Material runtimeMat = renderer.sharedMaterial;
        Assert.AreNotSame(sourceMat, runtimeMat);

        indicator.SetGridVisibility(false, immediate: true);

        Assert.IsFalse(indicator.IsGridVisible);
        Assert.IsFalse(indicator.IsGridFadeActive);
        Assert.AreEqual(0f, indicator.CurrentGridVisibility, 0.0001f);
        Assert.IsFalse(renderer.enabled, "완전 숨김 시 렌더러가 비활성화되어야 합니다.");
        Assert.AreEqual(0f, runtimeMat.GetColor("_BaseColor").a, 0.0001f);
        Assert.AreEqual(0f, runtimeMat.GetColor("_WalkableColor").a, 0.0001f);
        Assert.AreEqual(0f, runtimeMat.GetColor("_SelectedColor").a, 0.0001f);
        Assert.AreEqual(0f, runtimeMat.GetColor("_HoverColor").a, 0.0001f);
        Assert.AreEqual(0f, runtimeMat.GetColor("_HoverBorderColor").a, 0.0001f);
        Assert.AreEqual(0f, runtimeMat.GetColor("_LineColor").a, 0.0001f);
        Assert.AreEqual(0f, runtimeMat.GetFloat("_LineThickness"), 0.0001f);

        // 원본 머티리얼 에셋 무변경 확인
        Assert.AreEqual(0.2f, sourceMat.GetColor("_BaseColor").a, 0.0001f);
        Assert.AreEqual(0.5f, sourceMat.GetColor("_LineColor").a, 0.0001f);
        Assert.AreEqual(0.01f, sourceMat.GetFloat("_LineThickness"), 0.0001f);

        indicator.SetGridVisibility(true, immediate: true);

        Assert.IsTrue(indicator.IsGridVisible);
        Assert.AreEqual(1f, indicator.CurrentGridVisibility, 0.0001f);
        Assert.IsTrue(renderer.enabled);
        Assert.AreEqual(0.2f, runtimeMat.GetColor("_BaseColor").a, 0.0001f);
        Assert.AreEqual(0.6f, runtimeMat.GetColor("_WalkableColor").a, 0.0001f);
        Assert.AreEqual(1f, runtimeMat.GetColor("_SelectedColor").a, 0.0001f);
        Assert.AreEqual(0.5f, runtimeMat.GetColor("_LineColor").a, 0.0001f);
        Assert.AreEqual(0.01f, runtimeMat.GetFloat("_LineThickness"), 0.0001f);
    }

    [Test]
    public void SetGridVisibility_FadeInReverseAndFadeOut_InterpolatesDeterministicallyAndRestoresValues()
    {
        var (indicator, renderer, _, _) = CreateMaterialIndicatorGrid(4, 4);
        Material runtimeMat = renderer.sharedMaterial;

        indicator.SetGridVisibility(false, immediate: true);

        // 1. 전투 진입 페이드 인 (0 -> 1, 0.25s)
        indicator.SetGridVisibility(true, immediate: false);
        Assert.IsTrue(indicator.IsGridVisible);
        Assert.IsTrue(indicator.IsGridFadeActive);

        // 동일 목표 재호출 시 진행 중인 페이드가 초기화되지 않고 유지되어야 함
        indicator.AdvanceVisibilityFadeForTest(MapMoveRangeIndicator.DefaultGridFadeDuration * 0.5f);
        float midFadeIn = indicator.CurrentGridVisibility;
        Assert.Greater(midFadeIn, 0.1f);
        Assert.Less(midFadeIn, 0.9f);
        Assert.IsTrue(renderer.enabled);
        Assert.AreEqual(0.5f * midFadeIn, runtimeMat.GetColor("_LineColor").a, 0.001f);
        Assert.AreEqual(0.01f * midFadeIn, runtimeMat.GetFloat("_LineThickness"), 0.0001f);

        indicator.SetGridVisibility(true, immediate: false);
        Assert.AreEqual(midFadeIn, indicator.CurrentGridVisibility, 0.0001f);

        // 2. 페이드 인 중도 반전 -> 페이드 아웃 (mid -> 0)
        indicator.SetGridVisibility(false, immediate: false);
        Assert.IsFalse(indicator.IsGridVisible);
        Assert.IsTrue(indicator.IsGridFadeActive);

        indicator.AdvanceVisibilityFadeForTest(MapMoveRangeIndicator.DefaultGridFadeDuration * 0.5f);
        Assert.Less(indicator.CurrentGridVisibility, midFadeIn);
        Assert.Greater(indicator.CurrentGridVisibility, 0f);

        indicator.AdvanceVisibilityFadeForTest(MapMoveRangeIndicator.DefaultGridFadeDuration);
        Assert.IsFalse(indicator.IsGridFadeActive);
        Assert.AreEqual(0f, indicator.CurrentGridVisibility, 0.0001f);
        Assert.IsFalse(renderer.enabled);
        Assert.AreEqual(0f, runtimeMat.GetColor("_LineColor").a, 0.0001f);
        Assert.AreEqual(0f, runtimeMat.GetFloat("_LineThickness"), 0.0001f);
    }

    [Test]
    public void SetHexHoverEnabled_FalseSuppressesHoverAndTrueRestoresHover()
    {
        GameMap gameMap = CreateMinimalGameMap(4, 4, out MapMoveRangeIndicator indicator, out _, out _);
        Tile targetTile = gameMap.GetTile(1, 2);

        gameMap.SetHoveredTile(targetTile);
        Assert.IsTrue(indicator.HasHoveredTile);
        Assert.AreEqual(1f, indicator.GetMaskPixel(1, 2).a, 0.01f);

        // 비전투 육각 호버 억제 활성화 시 즉시 기존 강조 제거 및 신규 호버 무시
        gameMap.SetHexHoverEnabled(false);
        Assert.IsFalse(indicator.IsHexHoverEnabled);
        Assert.IsFalse(indicator.HasHoveredTile);
        Assert.IsNull(gameMap.HoveredTile);
        Assert.AreEqual(0f, indicator.GetMaskPixel(1, 2).a, 0.01f);

        gameMap.SetHoveredTile(gameMap.GetTile(2, 2));
        Assert.IsFalse(indicator.HasHoveredTile);
        Assert.IsNull(gameMap.HoveredTile);
        Assert.AreEqual(0f, indicator.GetMaskPixel(2, 2).a, 0.01f);

        indicator.SetHoveredCoord(new Vector2Int(2, 2));
        Assert.IsFalse(indicator.HasHoveredTile);
        Assert.AreEqual(0f, indicator.GetMaskPixel(2, 2).a, 0.01f);

        // 전투 복귀 시 호버 다시 허용
        gameMap.SetHexHoverEnabled(true);
        Assert.IsTrue(indicator.IsHexHoverEnabled);
        gameMap.SetHoveredTile(gameMap.GetTile(2, 2));
        Assert.IsTrue(indicator.HasHoveredTile);
        Assert.AreEqual(new Vector2Int(2, 2), indicator.CurrentHoveredCoord);
        Assert.AreEqual(1f, indicator.GetMaskPixel(2, 2).a, 0.01f);
    }

    [Test]
    public void MapMoveRangeIndicator_ActiveFade_ReinitializeAndDestroyCancelCleanlyAndRestoreSourceMaterial()
    {
        var (indicator, renderer, sourceMat, tileMap) = CreateMaterialIndicatorGrid(3, 3);
        indicator.SetGridVisibility(false, immediate: true);
        indicator.SetGridVisibility(true, immediate: false);
        Assert.IsTrue(indicator.IsGridFadeActive);

        // 재초기화 시 진행 중 페이드가 취소되고 기본 표시 상태로 복원됨
        indicator.Initialize(3, 3, 1.0f, Vector3.zero, tileMap);
        Assert.IsFalse(indicator.IsGridFadeActive);
        Assert.IsTrue(indicator.IsGridVisible);
        Assert.IsTrue(indicator.IsHexHoverEnabled);
        Assert.AreEqual(1f, indicator.CurrentGridVisibility, 0.0001f);

        // 페이드 도중 파괴 시 런타임 머티리얼 해제 및 원본 머티리얼 복원·보존
        indicator.SetGridVisibility(false, immediate: false);
        Assert.IsTrue(indicator.IsGridFadeActive);
        Material runtimeMat = renderer.sharedMaterial;

        MethodInfo onDestroyMethod = typeof(MapMoveRangeIndicator).GetMethod("OnDestroy", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(onDestroyMethod);
        onDestroyMethod.Invoke(indicator, null);

        Assert.IsFalse(indicator.IsGridFadeActive);
        Assert.IsTrue(runtimeMat == null);
        Assert.AreSame(sourceMat, renderer.sharedMaterial);
        Assert.AreEqual(0.5f, sourceMat.GetColor("_LineColor").a, 0.0001f);
        Assert.AreEqual(0.01f, sourceMat.GetFloat("_LineThickness"), 0.0001f);
    }

    [Test]
    public void BattleManagerAndStageManager_Lifecycle_TogglesGridVisibilityAndHoverSuppression()
    {
        GameMap gameMap = CreateMinimalGameMap(4, 4, out MapMoveRangeIndicator indicator, out _, out _);

        // 비전투(탐색) 초기화 상태 시뮬레이션
        gameMap.SetHexHoverEnabled(false);
        gameMap.SetGridVisibility(false, immediate: true);
        Assert.IsFalse(indicator.IsGridVisible);
        Assert.IsFalse(indicator.IsHexHoverEnabled);

        GameObject playerObj = Track(new GameObject("TestBattlePlayer"));
        Character playerChar = playerObj.AddComponent<Character>();
        MethodInfo charAwake = typeof(Character).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic);
        charAwake?.Invoke(playerChar, null);
        playerChar.faction = CharacterFaction.Player;
        playerChar.InitializeStat(new CharacterStat { maxHealth = 50, maxStamina = 100 });
        var playerCtrl = new StubBattleController(playerChar);

        BattleManager battleManager = new BattleManager();
        battleManager.Initialize();
        try
        {
            // 1. 전투 진입 시 호버 허용 + 격자 페이드 인 시작
            battleManager.InitBattle(new List<ICharacterController> { playerCtrl }, new List<ICharacterController>());
            Assert.IsTrue(indicator.IsGridVisible);
            Assert.IsTrue(indicator.IsHexHoverEnabled);
            Assert.IsTrue(indicator.IsGridFadeActive);
            indicator.AdvanceVisibilityFadeForTest(MapMoveRangeIndicator.DefaultGridFadeDuration);
            Assert.AreEqual(1f, indicator.CurrentGridVisibility, 0.0001f);

            // 2. 전투 승리 시 호버 즉시 억제 + 격자 페이드 아웃 시작
            battleManager.WinBattle();
            Assert.IsFalse(indicator.IsGridVisible);
            Assert.IsFalse(indicator.IsHexHoverEnabled);
            Assert.IsTrue(indicator.IsGridFadeActive);

            // preserveDeathFeedback=true 경로는 진행 중인 승리 페이드 아웃을 보존해야 함
            battleManager.ClearBattle(disposePlayerBattleDeck: false, preserveDeathFeedback: true);
            Assert.IsTrue(indicator.IsGridFadeActive);

            // 3. 전투 재시작/중도 초기화(preserveDeathFeedback=false) 시 즉시 숨김 스냅
            battleManager.ClearBattle(disposePlayerBattleDeck: false, preserveDeathFeedback: false);
            Assert.IsFalse(indicator.IsGridFadeActive);
            Assert.AreEqual(0f, indicator.CurrentGridVisibility, 0.0001f);
        }
        finally
        {
            battleManager.Dispose();
        }
    }

    [Test]
    public void CharacterMove_BuildExploreVisualSegments_StraightensOpenPathAndRespectsWalls()
    {
        GameMap gameMap = CreateMinimalGameMap(6, 5, out _, out _, out _);
        List<Tile> openPath = new List<Tile>
        {
            gameMap.GetTile(1, 0),
            gameMap.GetTile(1, 1),
            gameMap.GetTile(2, 2),
            gameMap.GetTile(2, 3),
            gameMap.GetTile(3, 4)
        };
        Vector3 startPos = gameMap.GetTile(0, 0).transform.position;
        var segments = new List<CharacterMove.ExploreVisualSegment>();

        // 1. 시야가 완전히 트인 직선/지그재그 경로는 단일 직선 세그먼트로 병합되며 논리 타일 인덱스 범위 [0..4] 전체 보존
        CharacterMove.BuildExploreVisualSegments(startPos, openPath, gameMap, null, segments);
        Assert.AreEqual(1, segments.Count, "장애물이 없는 개방 경로는 단일 String Pulling 세그먼트로 병합되어야 합니다.");
        Assert.AreEqual(0, segments[0].firstPathIndex);
        Assert.AreEqual(openPath.Count - 1, segments[0].lastPathIndex);

        // 2. 중간 지름길 구간을 벽(Wall)으로 차단하면 직선 병합이 거부되고 벽을 관통하지 않도록 분할되어야 함
        gameMap.SetTerrainType(new Vector2Int(2, 1), TerrainType.Wall);
        gameMap.SetTerrainType(new Vector2Int(2, 2), TerrainType.Wall);
        List<Tile> detourPath = new List<Tile>
        {
            gameMap.GetTile(0, 1),
            gameMap.GetTile(0, 2),
            gameMap.GetTile(1, 3),
            gameMap.GetTile(2, 4),
            gameMap.GetTile(3, 3)
        };
        CharacterMove.BuildExploreVisualSegments(startPos, detourPath, gameMap, null, segments);
        Assert.GreaterOrEqual(segments.Count, 2, "장애물로 가로막힌 우회 경로는 단일 직선으로 단축되지 않아야 합니다.");

        int expectedNext = 0;
        for (int i = 0; i < segments.Count; i++)
        {
            Assert.AreEqual(expectedNext, segments[i].firstPathIndex, "논리 경로 인덱스가 누락/중복 없이 연속 보존되어야 합니다.");
            Assert.GreaterOrEqual(segments[i].lastPathIndex, segments[i].firstPathIndex);
            expectedNext = segments[i].lastPathIndex + 1;
        }
        Assert.AreEqual(detourPath.Count, expectedNext, "마지막 논리 타일까지 빠짐없이 포함되어야 합니다.");
    }

    private sealed class StubBattleController : ICharacterController
    {
        public Character controlledCharacter { get; }
        public StubBattleController(Character character) { controlledCharacter = character; }
        public void OnTurnStart() { }
        public void OnTurnEnd() { }
    }
}
