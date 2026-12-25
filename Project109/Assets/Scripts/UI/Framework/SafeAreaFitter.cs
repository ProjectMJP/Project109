using UnityEngine;

/// <summary>
/// Screen.safeArea(노치·펀치홀·홈 인디케이터 영역)를 정규화된 RectTransform 앵커(anchorMin/anchorMax)로
/// 무할당 반영하는 안전 영역 피터 컴포넌트입니다.
/// 해상도 또는 안전 영역이 변경되면 자동으로 재계산합니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(RectTransform))]
public class SafeAreaFitter : MonoBehaviour
{
    private RectTransform _rectTransform;
    private Rect _lastSafeArea;
    private int _lastScreenWidth = -1;
    private int _lastScreenHeight = -1;
    private bool _hasApplied;
    private bool _isApplying;

    public Rect LastAppliedSafeArea => _lastSafeArea;
    public Vector2 LastAppliedAnchorMin => _rectTransform != null ? _rectTransform.anchorMin : Vector2.zero;
    public Vector2 LastAppliedAnchorMax => _rectTransform != null ? _rectTransform.anchorMax : Vector2.one;

    private void Awake()
    {
        _rectTransform = GetComponent<RectTransform>();
        ApplySafeArea();
    }

    private void OnEnable()
    {
        _rectTransform = GetComponent<RectTransform>();
        _hasApplied = false;
        ApplySafeArea();
    }

    private void OnRectTransformDimensionsChange()
    {
        if (!isActiveAndEnabled || _isApplying)
        {
            return;
        }

        Rect currentSafeArea = Screen.safeArea;
        int currentWidth = Screen.width;
        int currentHeight = Screen.height;

        if (!_hasApplied ||
            currentSafeArea != _lastSafeArea ||
            currentWidth != _lastScreenWidth ||
            currentHeight != _lastScreenHeight)
        {
            ApplySafeArea(currentSafeArea, currentWidth, currentHeight);
        }
    }

    private void Update()
    {
        Rect currentSafeArea = Screen.safeArea;
        int currentWidth = Screen.width;
        int currentHeight = Screen.height;

        if (!_hasApplied ||
            currentSafeArea != _lastSafeArea ||
            currentWidth != _lastScreenWidth ||
            currentHeight != _lastScreenHeight)
        {
            ApplySafeArea(currentSafeArea, currentWidth, currentHeight);
        }
    }

    /// <summary>
    /// 현재 Screen.safeArea 및 해상도 기준으로 앵커를 재적용합니다.
    /// </summary>
    public void ApplySafeArea()
    {
        ApplySafeArea(Screen.safeArea, Screen.width, Screen.height);
    }

    /// <summary>
    /// 지정한 safeArea와 해상도 기준으로 정규화 앵커를 적용합니다. (EditMode 결정론 검증 지원)
    /// </summary>
    public void ApplySafeArea(Rect safeArea, int screenWidth, int screenHeight)
    {
        if (_isApplying)
        {
            return;
        }

        if (_rectTransform == null)
        {
            _rectTransform = GetComponent<RectTransform>();
        }
        if (_rectTransform == null || screenWidth <= 0 || screenHeight <= 0)
        {
            return;
        }

        _isApplying = true;
        try
        {
            Vector2 anchorMin = safeArea.position;
            Vector2 anchorMax = safeArea.position + safeArea.size;

            anchorMin.x = Mathf.Clamp01(anchorMin.x / screenWidth);
            anchorMin.y = Mathf.Clamp01(anchorMin.y / screenHeight);
            anchorMax.x = Mathf.Clamp01(anchorMax.x / screenWidth);
            anchorMax.y = Mathf.Clamp01(anchorMax.y / screenHeight);

            if (anchorMax.x < anchorMin.x) anchorMax.x = anchorMin.x;
            if (anchorMax.y < anchorMin.y) anchorMax.y = anchorMin.y;

            _lastSafeArea = safeArea;
            _lastScreenWidth = screenWidth;
            _lastScreenHeight = screenHeight;
            _hasApplied = true;

            _rectTransform.anchorMin = anchorMin;
            _rectTransform.anchorMax = anchorMax;
            _rectTransform.offsetMin = Vector2.zero;
            _rectTransform.offsetMax = Vector2.zero;
        }
        finally
        {
            _isApplying = false;
        }
    }
}
