using UnityEngine;

/// <summary>
/// 일반(카드) 모드에서 시선 록온 대상(유닛 또는 타일)을 바닥 육각 마커로 표시하고,
/// 록온 대상 위에 마우스를 다시 올렸을 때(호버 해제 암시) 마커가 살짝 벌어지며 색상이 변하는 월드 인디케이터입니다.
/// 추후 유지/제거 판단이 쉽도록 독립 컴포넌트로 분리되어 있습니다.
/// </summary>
public class BattleFacingLockIndicator : MonoBehaviour
{
    private const int HexVertexCount = 6;

    /// <summary>
    /// 시선 록온 시각 인디케이터 전역 활성 토글입니다. false로 설정하면 즉시 숨겨집니다.
    /// </summary>
    public static bool IsEnabled { get; set; } = true;

    [Header("Visual Settings")]
    [SerializeField] private float heightOffset = 0.06f;
    [SerializeField] private float lockedRadius = 0.48f;
    [SerializeField] private float hoverUnlockRadius = 0.56f;
    [SerializeField] private float lockedLineWidth = 0.055f;
    [SerializeField] private float hoverUnlockLineWidth = 0.045f;
    [SerializeField] private float pulseAmplitude = 0.015f;
    [SerializeField] private float pulseSpeed = 3.2f;
    [SerializeField] private Color lockedColor = new Color(1f, 0.82f, 0.25f, 0.92f);
    [SerializeField] private Color hoverUnlockColor = new Color(1f, 0.52f, 0.42f, 0.65f);

    private LineRenderer _lineRenderer;
    private Material _runtimeMaterial;
    private FacingLockState _currentState;
    private readonly Vector3[] _hexPoints = new Vector3[HexVertexCount];
    private bool _isVisible;

    /// <summary>현재 인디케이터가 화면에 표시 중인지 여부입니다.</summary>
    public bool IsVisible => _isVisible;

    /// <summary>현재 인디케이터에 적용된 호버 해제 암시 상태 여부입니다.</summary>
    public bool IsShowingUnlockHover => _isVisible && _currentState.IsHoveredForUnlock;

    /// <summary>현재 적용된 링 반경입니다. (테스트 검증용)</summary>
    public float CurrentRadius { get; private set; }

    /// <summary>현재 적용된 링 색상입니다. (테스트 검증용)</summary>
    public Color CurrentColor { get; private set; }

    private void Awake()
    {
        EnsureLineRenderer();
        SetVisible(false);
    }

    private void OnDestroy()
    {
        if (_runtimeMaterial != null)
        {
            if (Application.isPlaying)
            {
                Destroy(_runtimeMaterial);
            }
            else
            {
                DestroyImmediate(_runtimeMaterial);
            }
            _runtimeMaterial = null;
        }
    }

    /// <summary>
    /// PlayerBattleController의 시선 록온 상태 스냅샷을 반영해 인디케이터 표시·위치·호버 암시 스타일을 갱신합니다.
    /// </summary>
    public void ApplyState(FacingLockState state)
    {
        _currentState = state;

        if (!IsEnabled || !state.IsLocked || !TryResolveTargetWorldPosition(out Vector3 centerPos))
        {
            SetVisible(false);
            return;
        }

        EnsureLineRenderer();
        SetVisible(true);
        UpdateRingGeometry(centerPos, pulseOffset: 0f);
    }

    /// <summary>
    /// 인디케이터를 즉시 숨기고 상태를 초기화합니다.
    /// </summary>
    public void Hide()
    {
        _currentState = default;
        SetVisible(false);
    }

    private void LateUpdate()
    {
        if (!_isVisible)
        {
            return;
        }

        if (!IsEnabled || !_currentState.IsLocked || !TryResolveTargetWorldPosition(out Vector3 centerPos))
        {
            SetVisible(false);
            return;
        }

        float pulse = _currentState.IsHoveredForUnlock
            ? 0f
            : Mathf.Sin(Time.unscaledTime * pulseSpeed) * pulseAmplitude;
        UpdateRingGeometry(centerPos, pulse);
    }

    private bool TryResolveTargetWorldPosition(out Vector3 worldPos)
    {
        if (_currentState.LockedCharacter != null && !_currentState.LockedCharacter.isDead)
        {
            Tile charTile = _currentState.LockedCharacter.characterMove != null
                ? _currentState.LockedCharacter.characterMove.GetCurrentTile()
                : null;
            if (charTile != null)
            {
                worldPos = charTile.transform.position;
                return true;
            }

            worldPos = _currentState.LockedCharacter.transform.position;
            return true;
        }

        if (_currentState.LockedTile != null)
        {
            worldPos = _currentState.LockedTile.transform.position;
            return true;
        }

        worldPos = Vector3.zero;
        return false;
    }

    private void EnsureLineRenderer()
    {
        if (_lineRenderer != null)
        {
            return;
        }

        _lineRenderer = GetComponent<LineRenderer>();
        if (_lineRenderer == null)
        {
            _lineRenderer = gameObject.AddComponent<LineRenderer>();
        }

        _lineRenderer.useWorldSpace = true;
        _lineRenderer.loop = true;
        _lineRenderer.positionCount = HexVertexCount;
        _lineRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        _lineRenderer.receiveShadows = false;
        _lineRenderer.alignment = LineAlignment.TransformZ;
        _lineRenderer.numCornerVertices = 2;
        _lineRenderer.numCapVertices = 0;

        if (_runtimeMaterial == null)
        {
            Shader shader = Shader.Find("Sprites/Default");
            if (shader == null)
            {
                shader = Shader.Find("Universal Render Pipeline/Unlit");
            }
            if (shader != null)
            {
                _runtimeMaterial = new Material(shader);
                _runtimeMaterial.name = "BattleFacingLockIndicator_Mat";
                _lineRenderer.sharedMaterial = _runtimeMaterial;
            }
        }
    }

    private void SetVisible(bool visible)
    {
        _isVisible = visible;
        if (_lineRenderer != null)
        {
            _lineRenderer.enabled = visible;
        }
    }

    private void UpdateRingGeometry(Vector3 centerPos, float pulseOffset)
    {
        if (_lineRenderer == null)
        {
            return;
        }

        bool isHoverUnlock = _currentState.IsHoveredForUnlock;
        float radius = (isHoverUnlock ? hoverUnlockRadius : lockedRadius) + pulseOffset;
        float lineWidth = isHoverUnlock ? hoverUnlockLineWidth : lockedLineWidth;
        Color color = isHoverUnlock ? hoverUnlockColor : lockedColor;

        CurrentRadius = radius;
        CurrentColor = color;

        transform.position = new Vector3(centerPos.x, centerPos.y + heightOffset, centerPos.z);
        transform.rotation = Quaternion.Euler(90f, 0f, 0f);

        _lineRenderer.startWidth = lineWidth;
        _lineRenderer.endWidth = lineWidth;
        _lineRenderer.startColor = color;
        _lineRenderer.endColor = color;

        float y = centerPos.y + heightOffset;
        for (int i = 0; i < HexVertexCount; i++)
        {
            // Pointy-Top 육각 격자 방향(30°, 90°, 150°, 210°, 270°, 330°)에 정렬
            float rad = (i * 60f + 30f) * Mathf.Deg2Rad;
            _hexPoints[i] = new Vector3(
                centerPos.x + Mathf.Cos(rad) * radius,
                y,
                centerPos.z + Mathf.Sin(rad) * radius);
        }

        _lineRenderer.SetPositions(_hexPoints);
    }
}
