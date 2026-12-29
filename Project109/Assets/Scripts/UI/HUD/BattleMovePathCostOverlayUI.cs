using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 내 턴 기본(Modeless) 상태에서 이동 가능한 타일에 마우스를 올렸을 때,
/// 호버된 이동 경로의 각 타일 위에 누적 스태미나 소모량(-4, -8, -12 등)을 표시하는 풀링 오버레이 UI입니다.
/// </summary>
public class BattleMovePathCostOverlayUI : MonoBehaviour
{
    private const int MaxPooledBadges = 32;
    private static readonly string[] CachedNegativeCostStrings = BuildNegativeCostCache(65);

    private sealed class BadgeSlot
    {
        public RectTransform rect;
        public Image bgImage;
        public TMP_Text labelText;
        public Tile targetTile;
        public int lastDisplayedCost;
        public bool lastIsFinalStep;
        public bool hasCachedDisplay;
    }

    [Header("Overlay References")]
    [SerializeField] private RectTransform badgeContainer;
    [SerializeField] private RectTransform badgeTemplate;
    [SerializeField] private CanvasGroup canvasGroup;

    [Header("Position & Style")]
    [SerializeField] private float worldHeightOffset = 0.22f;
    [SerializeField] private Vector2 screenOffset = Vector2.zero;
    [SerializeField] private Color intermediateStepTextColor = new Color(0.90f, 0.96f, 1f, 0.95f);
    [SerializeField] private Color finalStepTextColor = new Color(0.55f, 0.96f, 1f, 1f);
    [SerializeField] private Color intermediateStepBgColor = new Color(0.07f, 0.11f, 0.16f, 0.84f);
    [SerializeField] private Color finalStepBgColor = new Color(0.08f, 0.20f, 0.28f, 0.95f);

    private readonly List<BadgeSlot> _badgePool = new List<BadgeSlot>(8);
    private int _activeCount;
    private Camera _cachedWorldCamera;
    private Canvas _cachedParentCanvas;

    /// <summary>현재 경로 비용 배지가 1개 이상 화면에 표시 중인지 여부입니다.</summary>
    public bool IsVisible => _activeCount > 0 && gameObject.activeSelf;

    /// <summary>현재 활성화된 경로 비용 배지 개수입니다.</summary>
    public int ActiveBadgeCount => _activeCount;

    /// <summary>지정 인덱스의 활성 배지 텍스트를 반환합니다. (테스트 및 검증용)</summary>
    public string GetBadgeText(int index)
    {
        if (index < 0 || index >= _activeCount || index >= _badgePool.Count)
        {
            return string.Empty;
        }

        BadgeSlot slot = _badgePool[index];
        return slot != null && slot.labelText != null ? slot.labelText.text : string.Empty;
    }

    /// <summary>지정 인덱스의 활성 배지에 매핑된 타일을 반환합니다. (테스트 및 검증용)</summary>
    public Tile GetBadgeTile(int index)
    {
        if (index < 0 || index >= _activeCount || index >= _badgePool.Count)
        {
            return null;
        }

        BadgeSlot slot = _badgePool[index];
        return slot != null ? slot.targetTile : null;
    }

    /// <summary>지정 인덱스의 활성 배지가 표시하는 누적 비용을 반환합니다. (테스트 및 검증용)</summary>
    public int GetBadgeCost(int index)
    {
        if (index < 0 || index >= _activeCount || index >= _badgePool.Count)
        {
            return 0;
        }

        BadgeSlot slot = _badgePool[index];
        return slot != null ? slot.lastDisplayedCost : 0;
    }

    private void Awake()
    {
        if (badgeContainer == null)
        {
            badgeContainer = transform as RectTransform;
        }

        if (canvasGroup != null)
        {
            canvasGroup.blocksRaycasts = false;
            canvasGroup.interactable = false;
        }

        if (badgeTemplate != null && badgeTemplate.gameObject.activeSelf)
        {
            badgeTemplate.gameObject.SetActive(false);
        }

        Hide();
    }

    private void OnDisable()
    {
        DeactivateAllSlots();
    }

    private void LateUpdate()
    {
        if (_activeCount <= 0)
        {
            return;
        }

        UpdateBadgeScreenPositions();
    }

    /// <summary>
    /// 호버된 이동 경로 타일 목록과 칸당 이동 단가를 바탕으로 각 타일 위에 누적 비용(-N) 배지를 표시합니다.
    /// </summary>
    public void ShowPath(IReadOnlyList<Tile> pathTiles, int moveCostPerStep)
    {
        if (pathTiles == null || pathTiles.Count == 0 || moveCostPerStep <= 0)
        {
            Hide();
            return;
        }

        if (badgeContainer == null)
        {
            badgeContainer = transform as RectTransform;
        }

        if (badgeTemplate == null)
        {
            Debug.LogError("[BattleMovePathCostOverlayUI] badgeTemplate이 바인딩되지 않았습니다! BattleUIPanel 프리팹 설정을 확인하세요.", this);
            Hide();
            return;
        }

        if (badgeTemplate.gameObject.activeSelf)
        {
            badgeTemplate.gameObject.SetActive(false);
        }

        if (!gameObject.activeSelf)
        {
            gameObject.SetActive(true);
        }

        int stepIndex = 0;
        int validCount = 0;
        for (int i = 0; i < pathTiles.Count; i++)
        {
            if (pathTiles[i] != null)
            {
                validCount++;
            }
        }

        if (validCount <= 0)
        {
            Hide();
            return;
        }

        int cappedCount = Mathf.Min(validCount, MaxPooledBadges);
        for (int i = 0; i < pathTiles.Count && stepIndex < cappedCount; i++)
        {
            Tile tile = pathTiles[i];
            if (tile == null)
            {
                continue;
            }

            BadgeSlot slot = EnsureSlot(stepIndex);
            if (slot == null)
            {
                break;
            }

            int cumulativeCost = (stepIndex + 1) * moveCostPerStep;
            bool isFinalStep = (stepIndex == cappedCount - 1);

            slot.targetTile = tile;
            if (!slot.hasCachedDisplay || slot.lastDisplayedCost != cumulativeCost || slot.lastIsFinalStep != isFinalStep)
            {
                slot.hasCachedDisplay = true;
                slot.lastDisplayedCost = cumulativeCost;
                slot.lastIsFinalStep = isFinalStep;

                if (slot.labelText != null)
                {
                    slot.labelText.text = FormatNegativeCost(cumulativeCost);
                    slot.labelText.color = isFinalStep ? finalStepTextColor : intermediateStepTextColor;
                }

                if (slot.bgImage != null)
                {
                    slot.bgImage.color = isFinalStep ? finalStepBgColor : intermediateStepBgColor;
                }
            }

            if (slot.rect != null && !slot.rect.gameObject.activeSelf)
            {
                slot.rect.gameObject.SetActive(true);
            }

            stepIndex++;
        }

        for (int i = stepIndex; i < _badgePool.Count; i++)
        {
            ResetAndDeactivateSlot(_badgePool[i]);
        }

        _activeCount = stepIndex;
        if (_activeCount <= 0)
        {
            Hide();
            return;
        }

        UpdateBadgeScreenPositions();
    }

    /// <summary>
    /// 표시 중인 모든 경로 비용 배지를 즉시 숨기고 타일 참조 및 차분 캐시를 초기화합니다.
    /// </summary>
    public void Hide()
    {
        DeactivateAllSlots();
        if (gameObject.activeSelf)
        {
            gameObject.SetActive(false);
        }
    }

    private BadgeSlot EnsureSlot(int index)
    {
        while (_badgePool.Count <= index)
        {
            if (badgeTemplate == null || badgeContainer == null)
            {
                return null;
            }

            RectTransform cloned = Instantiate(badgeTemplate, badgeContainer, false);
            cloned.name = $"MoveCostBadge_{_badgePool.Count}";
            cloned.gameObject.SetActive(false);

            Image bg = cloned.GetComponent<Image>();
            if (bg != null)
            {
                bg.raycastTarget = false;
            }

            TMP_Text label = cloned.GetComponentInChildren<TMP_Text>(true);
            if (label != null)
            {
                label.raycastTarget = false;
            }

            _badgePool.Add(new BadgeSlot
            {
                rect = cloned,
                bgImage = bg,
                labelText = label
            });
        }

        return _badgePool[index];
    }

    private void DeactivateAllSlots()
    {
        _activeCount = 0;
        for (int i = 0; i < _badgePool.Count; i++)
        {
            ResetAndDeactivateSlot(_badgePool[i]);
        }
    }

    private static void ResetAndDeactivateSlot(BadgeSlot slot)
    {
        if (slot == null)
        {
            return;
        }

        slot.targetTile = null;
        slot.lastDisplayedCost = 0;
        slot.lastIsFinalStep = false;
        slot.hasCachedDisplay = false;

        if (slot.rect != null && slot.rect.gameObject.activeSelf)
        {
            slot.rect.gameObject.SetActive(false);
        }
    }

    private void UpdateBadgeScreenPositions()
    {
        if (badgeContainer == null)
        {
            return;
        }

        Camera worldCam = ResolveWorldCamera();
        if (worldCam == null)
        {
            return;
        }

        if (_cachedParentCanvas == null)
        {
            _cachedParentCanvas = GetComponentInParent<Canvas>();
        }

        Camera uiCamera = (_cachedParentCanvas != null && _cachedParentCanvas.renderMode != RenderMode.ScreenSpaceOverlay)
            ? _cachedParentCanvas.worldCamera
            : null;

        for (int i = 0; i < _activeCount; i++)
        {
            BadgeSlot slot = _badgePool[i];
            if (slot == null || slot.rect == null || slot.targetTile == null)
            {
                continue;
            }

            Vector3 worldPos = slot.targetTile.transform.position;
            worldPos.y += worldHeightOffset;

            Vector3 screenPos = worldCam.WorldToScreenPoint(worldPos);
            if (screenPos.z < 0f)
            {
                if (slot.rect.gameObject.activeSelf)
                {
                    slot.rect.gameObject.SetActive(false);
                }
                continue;
            }

            if (!slot.rect.gameObject.activeSelf)
            {
                slot.rect.gameObject.SetActive(true);
            }

            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(
                badgeContainer,
                new Vector2(screenPos.x, screenPos.y),
                uiCamera,
                out Vector2 localPoint))
            {
                slot.rect.anchoredPosition = localPoint + screenOffset;
            }
        }
    }

    private Camera ResolveWorldCamera()
    {
        if (_cachedWorldCamera == null || !_cachedWorldCamera.isActiveAndEnabled)
        {
            _cachedWorldCamera = Camera.main;
        }

        return _cachedWorldCamera;
    }

    private static string[] BuildNegativeCostCache(int size)
    {
        string[] cache = new string[size];
        for (int i = 0; i < size; i++)
        {
            cache[i] = "-" + i;
        }
        return cache;
    }

    private static string FormatNegativeCost(int cost)
    {
        int safeCost = Mathf.Max(0, cost);
        if (safeCost < CachedNegativeCostStrings.Length)
        {
            return CachedNegativeCostStrings[safeCost];
        }

        return "-" + safeCost;
    }
}
