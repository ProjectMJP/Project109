using UnityEngine;
using System.Collections.Generic;

public class MapMoveRangeIndicator : MonoBehaviour
{
    public static readonly Vector2Int InvalidCoord = new Vector2Int(-1, -1);

    public Renderer tileRenderer;
    private Texture2D texture;
    private Material _runtimeMaterial;
    private Material _sourceSharedMaterial;
    private Renderer _trackedRenderer;

    private int gridColumns;
    private int gridRows;
    private Vector2Int _hoveredCoord = InvalidCoord;
    private readonly List<Vector2Int> _previewPathCoords = new List<Vector2Int>(16);

    /// <summary>현재 커서 호버 강조가 적용된 타일 좌표입니다. 없으면 InvalidCoord(-1, -1)입니다.</summary>
    public Vector2Int CurrentHoveredCoord => _hoveredCoord;

    /// <summary>현재 커서 호버 강조가 활성화되어 있는지 여부입니다.</summary>
    public bool HasHoveredTile =>
        _hoveredCoord.x >= 0 && _hoveredCoord.x < gridColumns &&
        _hoveredCoord.y >= 0 && _hoveredCoord.y < gridRows;

    /// <summary>현재 이동 루트 미리보기가 활성화되어 있는지 여부입니다.</summary>
    public bool HasMovePathPreview => _previewPathCoords.Count > 0;

    /// <summary>현재 이동 루트 미리보기가 표시 중인 타일 좌표 목록입니다.</summary>
    public IReadOnlyList<Vector2Int> CurrentMovePathCoords => _previewPathCoords;

    private void OnDestroy()
    {
        ReleaseTexture();
        ReleaseRuntimeMaterial();
        _sourceSharedMaterial = null;
    }

    private void ReleaseTexture()
    {
        if (texture != null)
        {
            DestroyUnityObject(texture);
            texture = null;
        }
    }

    private void ReleaseRuntimeMaterial()
    {
        if (_runtimeMaterial != null)
        {
            if (_trackedRenderer != null && _trackedRenderer.sharedMaterial == _runtimeMaterial)
            {
                _trackedRenderer.sharedMaterial = _sourceSharedMaterial;
            }

            DestroyUnityObject(_runtimeMaterial);
            _runtimeMaterial = null;
        }

        _trackedRenderer = null;
    }

    private static void DestroyUnityObject(Object obj)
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

    private float GetHoverAlpha(int col, int row)
    {
        return (_hoveredCoord.x == col && _hoveredCoord.y == row) ? 1f : 0f;
    }

    /// <summary>
    /// 지정 좌표의 마스크 텍스처 픽셀(R:이동/사거리, G:선택/AoE, B:기본바닥, A:호버)을 반환합니다.
    /// </summary>
    public Color GetMaskPixel(int col, int row)
    {
        if (texture == null || col < 0 || col >= gridColumns || row < 0 || row >= gridRows)
        {
            return Color.clear;
        }
        return texture.GetPixel(col, row);
    }

    public void Initialize(int columns, int rows, float cellSize, Vector3 gridOffset, List<List<Tile>> tileMap)
    {
        gridColumns = columns;
        gridRows = rows;
        _hoveredCoord = InvalidCoord;
        _previewPathCoords.Clear();

        // 외부에서 tileRenderer 또는 sharedMaterial이 교체된 경우 최신 원본 머티리얼을 먼저 확보
        if (tileRenderer != null)
        {
            Material currentShared = tileRenderer.sharedMaterial;
            if (currentShared != null && currentShared != _runtimeMaterial)
            {
                _sourceSharedMaterial = currentShared;
            }
            else if (tileRenderer != _trackedRenderer && currentShared == null)
            {
                _sourceSharedMaterial = null;
            }
        }
        else
        {
            _sourceSharedMaterial = null;
        }

        ReleaseTexture();
        ReleaseRuntimeMaterial();

        // 1. dynamic Texture2D 생성
        texture = new Texture2D(gridColumns, gridRows);
        texture.filterMode = FilterMode.Point;
        texture.wrapMode = TextureWrapMode.Clamp;

        if (tileRenderer != null)
        {
            Material templateMaterial = _sourceSharedMaterial != null
                ? _sourceSharedMaterial
                : tileRenderer.sharedMaterial;
            if (templateMaterial != null)
            {
                _sourceSharedMaterial = templateMaterial;
                _runtimeMaterial = new Material(templateMaterial);
                _runtimeMaterial.name = templateMaterial.name + " (Instance)";
                _runtimeMaterial.SetTexture("_MaskTex", texture);
                _runtimeMaterial.SetFloat("_GridColumns", gridColumns);
                _runtimeMaterial.SetFloat("_GridRows", gridRows);
                tileRenderer.sharedMaterial = _runtimeMaterial;
                _trackedRenderer = tileRenderer;
            }
        }

        // 2. 오버레이 평면 스케일 및 위치 정렬 (Pointy-Top Odd-R 육각 격자 바운딩 박스)
        float extraX = gridRows > 1 ? 0.5f : 0f;
        float quadWidth = (gridColumns + extraX) * cellSize;
        float quadHeight = ((gridRows - 1) * HexMath.HalfSqrt3 + 2f * HexMath.InvSqrt3) * cellSize;
        float centerX = gridOffset.x + ((gridColumns - 1 + extraX) * 0.5f) * cellSize;
        float centerZ = gridOffset.z + ((gridRows - 1) * HexMath.HalfSqrt3 * 0.5f) * cellSize;

        transform.localScale = new Vector3(quadWidth, quadHeight, 1f);
        transform.localPosition = new Vector3(centerX, gridOffset.y + 0.02f, centerZ);
        transform.localRotation = Quaternion.Euler(90, 0, 0);

        // 3. 전체 타일의 이동 가능 여부(B채널)를 칠하여 기본 바닥 렌더링
        RefreshBaseMap(tileMap);
    }

    public void RefreshBaseMap(List<List<Tile>> tileMap)
    {
        if (texture == null || tileMap == null) return;
        _previewPathCoords.Clear();

        // 호버 중인 타일이 지형 변경으로 차단(Wall/Obstacle)되었다면 호버도 함께 해제
        if (HasHoveredTile)
        {
            Tile hoveredTile = (_hoveredCoord.x < tileMap.Count &&
                                tileMap[_hoveredCoord.x] != null &&
                                _hoveredCoord.y < tileMap[_hoveredCoord.x].Count)
                ? tileMap[_hoveredCoord.x][_hoveredCoord.y]
                : null;
            if (hoveredTile == null || hoveredTile.isBlocked)
            {
                _hoveredCoord = InvalidCoord;
            }
        }

        for (int col = 0; col < gridColumns; col++)
        {
            if (col >= tileMap.Count || tileMap[col] == null) continue;
            for (int row = 0; row < gridRows; row++)
            {
                if (row >= tileMap[col].Count) continue;
                Tile tile = tileMap[col][row];
                // 갈 수 없는 장애물/벽(Wall, Obstacle)은 B채널 = 0 (투명), 이동 가능 타일은 1 (기본 텍스처 표시)
                float baseMaskVal = (tile != null && tile.isWalkable) ? 1f : 0f;
                texture.SetPixel(col, row, new Color(0f, 0f, baseMaskVal, GetHoverAlpha(col, row)));
            }
        }
        texture.Apply();
    }

    /// <summary>
    /// 커서가 올라간 타일에 호버 강조(A채널)를 O(1)로 적용합니다.
    /// null이거나 벽/장애물 타일이면 기존 호버 강조를 즉시 해제합니다.
    /// </summary>
    public void SetHoveredTile(Tile hoveredTile)
    {
        if (hoveredTile == null || hoveredTile.isBlocked)
        {
            ClearHoveredTile();
            return;
        }

        SetHoveredCoord(hoveredTile.GetCoord());
    }

    /// <summary>
    /// 지정된 그리드 좌표에 커서 호버 강조(A채널)를 O(1)로 적용합니다.
    /// 기존 R(이동/사거리), G(선택/AoE), B(기본바닥) 채널은 그대로 보존됩니다.
    /// </summary>
    public void SetHoveredCoord(Vector2Int coord)
    {
        if (texture == null) return;

        if (coord.x < 0 || coord.x >= gridColumns || coord.y < 0 || coord.y >= gridRows)
        {
            ClearHoveredTile();
            return;
        }

        if (_hoveredCoord == coord)
        {
            if (!gameObject.activeSelf)
            {
                gameObject.SetActive(true);
            }
            return;
        }

        if (!gameObject.activeSelf)
        {
            gameObject.SetActive(true);
        }

        if (HasHoveredTile)
        {
            Color prev = texture.GetPixel(_hoveredCoord.x, _hoveredCoord.y);
            texture.SetPixel(_hoveredCoord.x, _hoveredCoord.y, new Color(prev.r, prev.g, prev.b, 0f));
        }

        _hoveredCoord = coord;
        Color next = texture.GetPixel(coord.x, coord.y);
        texture.SetPixel(coord.x, coord.y, new Color(next.r, next.g, next.b, 1f));
        texture.Apply();
    }

    /// <summary>
    /// 현재 적용된 커서 호버 강조(A채널)를 즉시 해제합니다.
    /// 기존 R, G, B 채널 상태는 유지됩니다.
    /// </summary>
    public void ClearHoveredTile()
    {
        if (!HasHoveredTile)
        {
            _hoveredCoord = InvalidCoord;
            return;
        }

        if (texture != null)
        {
            Color prev = texture.GetPixel(_hoveredCoord.x, _hoveredCoord.y);
            texture.SetPixel(_hoveredCoord.x, _hoveredCoord.y, new Color(prev.r, prev.g, prev.b, 0f));
            texture.Apply();
        }

        _hoveredCoord = InvalidCoord;
    }

    public void ShowWalkableTiles(List<Tile> walkableTiles, List<List<Tile>> tileMap, bool useTargetStyle = true)
    {
        if (texture == null || tileMap == null) return;
        _previewPathCoords.Clear();

        // R, G 하이라이트 리셋 및 B(기본바닥), A(호버) 채널 유지
        for (int col = 0; col < gridColumns; col++)
        {
            if (col >= tileMap.Count || tileMap[col] == null) continue;
            for (int row = 0; row < gridRows; row++)
            {
                if (row >= tileMap[col].Count) continue;
                Tile tile = tileMap[col][row];
                float baseMaskVal = (tile != null && tile.isWalkable) ? 1f : 0f;
                // 기존의 R, G 상태를 제거한 상태로 리셋 (A 채널 호버 유지)
                texture.SetPixel(col, row, new Color(0f, 0f, baseMaskVal, GetHoverAlpha(col, row)));
            }
        }

        // 이동 범위 타일 R채널 설정
        if (walkableTiles != null)
        foreach (var tile in walkableTiles)
        {
            if (tile == null || tile.isBlocked)
                continue;

            int col = tile.GetCoord().x;
            int row = tile.GetCoord().y;

            if (col >= 0 && col < gridColumns && row >= 0 && row < gridRows)
            {
                Color current = texture.GetPixel(col, row);
                // B, A 채널 유지하며 R채널 활성화
                texture.SetPixel(col, row, new Color(1f, 0f, current.b, current.a));
            }
        }

        texture.Apply();
    }

    /// <summary>
    /// 이동 모드에서 호버 중인 이동 가능 타일까지의 실제 이동 경로(G 채널)를 O(경로 길이)로 증분 표시합니다.
    /// 기존 R(이동 가능 범위), B(기본바닥), A(커서 호버) 채널은 그대로 보존됩니다.
    /// </summary>
    public void ShowMovePathPreview(IReadOnlyList<Tile> pathTiles)
    {
        if (texture == null)
        {
            _previewPathCoords.Clear();
            return;
        }

        if (pathTiles == null || pathTiles.Count == 0)
        {
            ClearMovePathPreview();
            return;
        }

        if (!gameObject.activeSelf)
        {
            gameObject.SetActive(true);
        }

        // 이전 경로 타일들의 G 채널만 0으로 복원
        for (int i = 0; i < _previewPathCoords.Count; i++)
        {
            Vector2Int prevCoord = _previewPathCoords[i];
            if (prevCoord.x >= 0 && prevCoord.x < gridColumns && prevCoord.y >= 0 && prevCoord.y < gridRows)
            {
                Color prev = texture.GetPixel(prevCoord.x, prevCoord.y);
                texture.SetPixel(prevCoord.x, prevCoord.y, new Color(prev.r, 0f, prev.b, prev.a));
            }
        }
        _previewPathCoords.Clear();

        // 신규 경로 타일들의 G 채널 활성화
        for (int i = 0; i < pathTiles.Count; i++)
        {
            Tile tile = pathTiles[i];
            if (tile == null) continue;

            Vector2Int coord = tile.GetCoord();
            if (coord.x >= 0 && coord.x < gridColumns && coord.y >= 0 && coord.y < gridRows)
            {
                Color current = texture.GetPixel(coord.x, coord.y);
                texture.SetPixel(coord.x, coord.y, new Color(current.r, 1f, current.b, current.a));
                _previewPathCoords.Add(coord);
            }
        }

        texture.Apply();
    }

    /// <summary>
    /// 현재 표시 중인 이동 루트 미리보기(G 채널)를 즉시 해제합니다.
    /// 기존 R, B, A 채널 상태는 유지됩니다.
    /// </summary>
    public void ClearMovePathPreview()
    {
        if (_previewPathCoords.Count == 0)
        {
            return;
        }

        if (texture != null)
        {
            for (int i = 0; i < _previewPathCoords.Count; i++)
            {
                Vector2Int prevCoord = _previewPathCoords[i];
                if (prevCoord.x >= 0 && prevCoord.x < gridColumns && prevCoord.y >= 0 && prevCoord.y < gridRows)
                {
                    Color prev = texture.GetPixel(prevCoord.x, prevCoord.y);
                    texture.SetPixel(prevCoord.x, prevCoord.y, new Color(prev.r, 0f, prev.b, prev.a));
                }
            }
            texture.Apply();
        }

        _previewPathCoords.Clear();
    }

    public void SetCharacterSelectedTile(Tile selectedTile, List<List<Tile>> tileMap)
    {
        if (texture == null) return;
        _previewPathCoords.Clear();

        // 모든 칸에서 캐릭터 선택 채널(G)만 리셋 (R, B, A 유지)
        for (int col = 0; col < gridColumns; col++)
        {
            for (int row = 0; row < gridRows; row++)
            {
                Color current = texture.GetPixel(col, row);
                texture.SetPixel(col, row, new Color(current.r, 0f, current.b, current.a));
            }
        }

        // 특정 타일 선택 시 G채널 활성화
        if (selectedTile != null)
        {
            int col = selectedTile.GetCoord().x;
            int row = selectedTile.GetCoord().y;

            if (col >= 0 && col < gridColumns && row >= 0 && row < gridRows)
            {
                Color current = texture.GetPixel(col, row);
                texture.SetPixel(col, row, new Color(current.r, 1f, current.b, current.a));
            }
        }

        texture.Apply();
    }

    public void ClearAllTiles(List<List<Tile>> tileMap)
    {
        if (texture == null) return;
        RefreshBaseMap(tileMap);
    }

    /// <summary>
    /// 카드 시전 가능 사거리 타일들을 R 채널로 하이라이트합니다 (G 채널 초기화, B/A 채널 유지).
    /// </summary>
    public void ShowCardRangeTiles(List<Vector2Int> rangeCoords, List<List<Tile>> tileMap)
    {
        if (texture == null || tileMap == null) return;
        _previewPathCoords.Clear();

        if (!gameObject.activeSelf)
        {
            gameObject.SetActive(true);
        }

        // 1. R, G 하이라이트 리셋 및 B, A 채널 유지
        for (int col = 0; col < gridColumns; col++)
        {
            if (col >= tileMap.Count || tileMap[col] == null) continue;
            for (int row = 0; row < gridRows; row++)
            {
                if (row >= tileMap[col].Count) continue;
                Tile tile = tileMap[col][row];
                float baseMaskVal = (tile != null && tile.isWalkable) ? 1f : 0f;
                texture.SetPixel(col, row, new Color(0f, 0f, baseMaskVal, GetHoverAlpha(col, row)));
            }
        }

        // 2. 사거리 좌표 R 채널 설정
        if (rangeCoords != null)
        {
            for (int i = 0; i < rangeCoords.Count; i++)
            {
                Vector2Int coord = rangeCoords[i];
                if (coord.x >= 0 && coord.x < gridColumns && coord.y >= 0 && coord.y < gridRows)
                {
                    Color current = texture.GetPixel(coord.x, coord.y);
                    texture.SetPixel(coord.x, coord.y, new Color(1f, 0f, current.b, current.a));
                }
            }
        }

        texture.Apply();
    }

    /// <summary>
    /// 카드 사거리(R 채널)를 유지하면서, 마우스가 위치한 타일 중심의 추가 효과 범위(AoE)를 G 채널로 하이라이트합니다 (A 채널 유지).
    /// </summary>
    public void ShowCardAoETiles(List<Vector2Int> rangeCoords, List<Vector2Int> aoeCoords, List<List<Tile>> tileMap)
    {
        if (texture == null || tileMap == null) return;
        _previewPathCoords.Clear();

        if (!gameObject.activeSelf)
        {
            gameObject.SetActive(true);
        }

        // 1. 전체 리셋 후 B, A 채널 유지
        for (int col = 0; col < gridColumns; col++)
        {
            if (col >= tileMap.Count || tileMap[col] == null) continue;
            for (int row = 0; row < gridRows; row++)
            {
                if (row >= tileMap[col].Count) continue;
                Tile tile = tileMap[col][row];
                float baseMaskVal = (tile != null && tile.isWalkable) ? 1f : 0f;
                texture.SetPixel(col, row, new Color(0f, 0f, baseMaskVal, GetHoverAlpha(col, row)));
            }
        }

        // 2. 사거리 좌표 R 채널 활성화
        if (rangeCoords != null)
        {
            for (int i = 0; i < rangeCoords.Count; i++)
            {
                Vector2Int coord = rangeCoords[i];
                if (coord.x >= 0 && coord.x < gridColumns && coord.y >= 0 && coord.y < gridRows)
                {
                    Color current = texture.GetPixel(coord.x, coord.y);
                    texture.SetPixel(coord.x, coord.y, new Color(1f, 0f, current.b, current.a));
                }
            }
        }

        // 3. AoE 폭발 범위 좌표 G 채널 활성화
        if (aoeCoords != null)
        {
            for (int i = 0; i < aoeCoords.Count; i++)
            {
                Vector2Int coord = aoeCoords[i];
                if (coord.x >= 0 && coord.x < gridColumns && coord.y >= 0 && coord.y < gridRows)
                {
                    Color current = texture.GetPixel(coord.x, coord.y);
                    // R, A 채널 유지하면서 G 채널 1.0f 적용 (사거리와 겹치는 폭발 지점은 R=1, G=1로 혼합됨)
                    texture.SetPixel(coord.x, coord.y, new Color(current.r, 1f, current.b, current.a));
                }
            }
        }

        texture.Apply();
    }

    /// <summary>
    /// 카드 사거리 및 효과 범위 하이라이트를 제거하고 기본 바닥 상태로 복원합니다.
    /// </summary>
    public void ClearCardRange(List<List<Tile>> tileMap)
    {
        ClearAllTiles(tileMap);
    }
}
