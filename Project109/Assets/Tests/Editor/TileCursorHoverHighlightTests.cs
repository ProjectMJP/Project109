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
}
