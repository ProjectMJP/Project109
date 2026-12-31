using UnityEngine;
using System;
using System.Collections.Generic;
using LitMotion;

public class MapMoveRangeIndicator : MonoBehaviour
{
    public static readonly Vector2Int InvalidCoord = new Vector2Int(-1, -1);
    public const float DefaultGridFadeDuration = 0.25f;

    private static readonly int BaseColorPropertyId = Shader.PropertyToID("_BaseColor");
    private static readonly int WalkableColorPropertyId = Shader.PropertyToID("_WalkableColor");
    private static readonly int SelectedColorPropertyId = Shader.PropertyToID("_SelectedColor");
    private static readonly int HoverColorPropertyId = Shader.PropertyToID("_HoverColor");
    private static readonly int HoverBorderColorPropertyId = Shader.PropertyToID("_HoverBorderColor");
    private static readonly int LineColorPropertyId = Shader.PropertyToID("_LineColor");
    private static readonly int LineThicknessPropertyId = Shader.PropertyToID("_LineThickness");

    public Renderer tileRenderer;
    private Texture2D texture;
    private Material _runtimeMaterial;
    private Material _sourceSharedMaterial;
    private Renderer _trackedRenderer;

    private int gridColumns;
    private int gridRows;
    private Vector2Int _hoveredCoord = InvalidCoord;
    private readonly List<Vector2Int> _previewPathCoords = new List<Vector2Int>(16);

    // 원본 머티리얼 기준 시각 프로퍼티 스냅샷 (페이드 보간 시 원본 에셋 무변경 보장)
    private bool _hasBaseMaterialVisuals;
    private bool _hasBaseColorProp;
    private bool _hasWalkableColorProp;
    private bool _hasSelectedColorProp;
    private bool _hasHoverColorProp;
    private bool _hasHoverBorderColorProp;
    private bool _hasLineColorProp;
    private bool _hasLineThicknessProp;
    private Color _baseBaseColor = Color.white;
    private Color _baseWalkableColor = Color.white;
    private Color _baseSelectedColor = Color.white;
    private Color _baseHoverColor = Color.white;
    private Color _baseHoverBorderColor = Color.white;
    private Color _baseLineColor = new Color(0f, 0f, 0f, 0.5f);
    private float _baseLineThickness = 0.01f;

    // 격자 가시성 페이드 및 비전투 육각 호버 억제 상태
    private bool _targetGridVisible = true;
    private float _currentGridVisibility = 1f;
    private bool _isHexHoverEnabled = true;
    private bool _isVisibilityFadeActive;
    private float _fadeStartVisibility = 1f;
    private float _fadeTargetVisibility = 1f;
    private float _fadeDurationCurrent;
    private float _fadeElapsedForTest;
    private MotionHandle _visibilityFadeHandle;
    private Action<float> _onVisibilityFadeUpdate;
    private Action _onVisibilityFadeComplete;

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

    /// <summary>격자 가시성 목표 상태입니다. (true: 전투 표시, false: 비전투 숨김)</summary>
    public bool IsGridVisible => _targetGridVisible;

    /// <summary>현재 격자 가시성 알파/두께 보간 계수입니다. (0: 완전 숨김, 1: 완전 표시)</summary>
    public float CurrentGridVisibility => _currentGridVisibility;

    /// <summary>격자 페이드 인·아웃 보간이 진행 중인지 여부입니다.</summary>
    public bool IsGridFadeActive => _isVisibilityFadeActive;

    /// <summary>육각 타일 호버 테두리/틴트 강조 허용 여부입니다. (비전투 시 false)</summary>
    public bool IsHexHoverEnabled => _isHexHoverEnabled;

    private void OnDisable()
    {
        CancelVisibilityFade(snapToTarget: false);
    }

    private void OnDestroy()
    {
        CancelVisibilityFade(snapToTarget: false);
        ReleaseTexture();
        ReleaseRuntimeMaterial();
        _sourceSharedMaterial = null;
    }

    private void CacheBaseMaterialVisuals(Material material)
    {
        _hasBaseMaterialVisuals = false;
        _hasBaseColorProp = false;
        _hasWalkableColorProp = false;
        _hasSelectedColorProp = false;
        _hasHoverColorProp = false;
        _hasHoverBorderColorProp = false;
        _hasLineColorProp = false;
        _hasLineThicknessProp = false;

        if (material == null)
        {
            return;
        }

        _hasBaseColorProp = material.HasProperty(BaseColorPropertyId);
        if (_hasBaseColorProp) _baseBaseColor = material.GetColor(BaseColorPropertyId);

        _hasWalkableColorProp = material.HasProperty(WalkableColorPropertyId);
        if (_hasWalkableColorProp) _baseWalkableColor = material.GetColor(WalkableColorPropertyId);

        _hasSelectedColorProp = material.HasProperty(SelectedColorPropertyId);
        if (_hasSelectedColorProp) _baseSelectedColor = material.GetColor(SelectedColorPropertyId);

        _hasHoverColorProp = material.HasProperty(HoverColorPropertyId);
        if (_hasHoverColorProp) _baseHoverColor = material.GetColor(HoverColorPropertyId);

        _hasHoverBorderColorProp = material.HasProperty(HoverBorderColorPropertyId);
        if (_hasHoverBorderColorProp) _baseHoverBorderColor = material.GetColor(HoverBorderColorPropertyId);

        _hasLineColorProp = material.HasProperty(LineColorPropertyId);
        if (_hasLineColorProp) _baseLineColor = material.GetColor(LineColorPropertyId);

        _hasLineThicknessProp = material.HasProperty(LineThicknessPropertyId);
        if (_hasLineThicknessProp) _baseLineThickness = material.GetFloat(LineThicknessPropertyId);

        _hasBaseMaterialVisuals = true;
    }

    private void CancelVisibilityFade(bool snapToTarget)
    {
        if (_visibilityFadeHandle.IsActive())
        {
            _visibilityFadeHandle.Cancel();
        }
        _visibilityFadeHandle = default;
        _isVisibilityFadeActive = false;
        _fadeElapsedForTest = 0f;

        if (snapToTarget)
        {
            ApplyGridVisibility(_fadeTargetVisibility);
        }
    }

    private void ApplyGridVisibility(float visibility)
    {
        float clamped = Mathf.Clamp01(visibility);
        _currentGridVisibility = clamped;

        if (_runtimeMaterial != null && _hasBaseMaterialVisuals)
        {
            if (_hasBaseColorProp)
            {
                Color c = _baseBaseColor;
                c.a *= clamped;
                _runtimeMaterial.SetColor(BaseColorPropertyId, c);
            }

            if (_hasWalkableColorProp)
            {
                Color c = _baseWalkableColor;
                c.a *= clamped;
                _runtimeMaterial.SetColor(WalkableColorPropertyId, c);
            }

            if (_hasSelectedColorProp)
            {
                Color c = _baseSelectedColor;
                c.a *= clamped;
                _runtimeMaterial.SetColor(SelectedColorPropertyId, c);
            }

            if (_hasHoverColorProp)
            {
                Color c = _baseHoverColor;
                c.a *= clamped;
                _runtimeMaterial.SetColor(HoverColorPropertyId, c);
            }

            if (_hasHoverBorderColorProp)
            {
                Color c = _baseHoverBorderColor;
                c.a *= clamped;
                _runtimeMaterial.SetColor(HoverBorderColorPropertyId, c);
            }

            if (_hasLineColorProp)
            {
                Color c = _baseLineColor;
                c.a *= clamped;
                _runtimeMaterial.SetColor(LineColorPropertyId, c);
            }

            if (_hasLineThicknessProp)
            {
                _runtimeMaterial.SetFloat(LineThicknessPropertyId, _baseLineThickness * clamped);
            }
        }

        if (tileRenderer != null)
        {
            tileRenderer.enabled = clamped > 0.0001f;
        }
    }

    private void OnVisibilityFadeUpdated(float normalizedTime)
    {
        if (!_isVisibilityFadeActive)
        {
            return;
        }

        float t = Mathf.Clamp01(normalizedTime);
        float value = Mathf.Lerp(_fadeStartVisibility, _fadeTargetVisibility, t);
        ApplyGridVisibility(value);
    }

    private void OnVisibilityFadeCompleted()
    {
        CancelVisibilityFade(snapToTarget: true);
    }

    /// <summary>
    /// 격자선 및 오버레이 가시성을 즉시 전환하거나 Unscaled Time 기준으로 페이드 인·아웃합니다.
    /// 동일 목표 상태로 이미 보간 중이거나 수렴 완료된 경우 불필요하게 트윈을 재시작하지 않습니다.
    /// </summary>
    public void SetGridVisibility(bool visible, bool immediate = false, float duration = DefaultGridFadeDuration)
    {
        float target = visible ? 1f : 0f;

        if (immediate || !isActiveAndEnabled || duration <= 0.0001f)
        {
            _targetGridVisible = visible;
            _fadeTargetVisibility = target;
            CancelVisibilityFade(snapToTarget: false);
            ApplyGridVisibility(target);
            return;
        }

        // 이미 동일 목표로 페이드 중이거나 도달해 있다면 재시작하지 않음 (멱등 보장)
        if (_targetGridVisible == visible)
        {
            if (_isVisibilityFadeActive || Mathf.Abs(_currentGridVisibility - target) <= 0.0001f)
            {
                return;
            }
        }

        _targetGridVisible = visible;
        _fadeStartVisibility = _currentGridVisibility;
        _fadeTargetVisibility = target;
        _fadeDurationCurrent = Mathf.Max(0.01f, duration);
        _fadeElapsedForTest = 0f;

        CancelVisibilityFade(snapToTarget: false);

        if (Mathf.Abs(_fadeStartVisibility - _fadeTargetVisibility) <= 0.0001f)
        {
            ApplyGridVisibility(_fadeTargetVisibility);
            return;
        }

        _isVisibilityFadeActive = true;

        if (Application.isPlaying)
        {
            if (_onVisibilityFadeUpdate == null)
            {
                _onVisibilityFadeUpdate = OnVisibilityFadeUpdated;
            }
            if (_onVisibilityFadeComplete == null)
            {
                _onVisibilityFadeComplete = OnVisibilityFadeCompleted;
            }

            _visibilityFadeHandle = LMotion.Create(0f, 1f, _fadeDurationCurrent)
                .WithEase(visible ? Ease.OutCubic : Ease.InCubic)
                .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale)
                .WithOnComplete(_onVisibilityFadeComplete)
                .Bind(_onVisibilityFadeUpdate);
        }
    }

    /// <summary>
    /// 비전투(은신처·탐색) 상태에서 육각 타일 호버 테두리/틴트 강조를 억제하거나 전투 복귀 시 다시 허용합니다.
    /// 비활성화 시 기존 호버 강조(A 채널)를 즉시 해제합니다.
    /// </summary>
    public void SetHexHoverEnabled(bool enabled)
    {
        _isHexHoverEnabled = enabled;
        if (!enabled)
        {
            ClearHoveredTile();
        }
    }

    /// <summary>
    /// EditMode 단위 테스트에서 격자 페이드 진행을 결정론적으로 검증하기 위한 수동 시간 진행 API입니다.
    /// </summary>
    public void AdvanceVisibilityFadeForTest(float deltaTime)
    {
        if (!_isVisibilityFadeActive)
        {
            return;
        }

        _fadeElapsedForTest += Mathf.Max(0f, deltaTime);
        float t = _fadeDurationCurrent > 0.0001f
            ? Mathf.Clamp01(_fadeElapsedForTest / _fadeDurationCurrent)
            : 1f;

        if (t >= 1f)
        {
            OnVisibilityFadeCompleted();
        }
        else
        {
            OnVisibilityFadeUpdated(t);
        }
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

        CancelVisibilityFade(snapToTarget: false);
        ReleaseTexture();
        ReleaseRuntimeMaterial();
        _hasBaseMaterialVisuals = false;
        _targetGridVisible = true;
        _currentGridVisibility = 1f;
        _fadeStartVisibility = 1f;
        _fadeTargetVisibility = 1f;
        _isHexHoverEnabled = true;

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
                CacheBaseMaterialVisuals(_runtimeMaterial);
                tileRenderer.sharedMaterial = _runtimeMaterial;
                _trackedRenderer = tileRenderer;
            }
            tileRenderer.enabled = true;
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

        if (!_isHexHoverEnabled)
        {
            ClearHoveredTile();
            return;
        }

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
