using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 내 턴 기본(Modeless) 상태에서 마우스 커서가 올라간 타일의 유형에 따라
/// 컴팩트한 조작 힌트([L] 이동 · [R] 회전 / [L] 록온 · [R] 회전 / [R] 회전)를 표시하는 HUD 컴포넌트입니다.
/// 추후 마우스 아이콘 스프라이트(leftMouseIcon / rightMouseIcon)로 즉시 교체할 수 있도록 미니 배지 슬롯을 제공합니다.
/// </summary>
public class BattleTileHoverHintUI : MonoBehaviour
{
    public const string MovableTileHintText = "[L] 이동 · [R] 회전";
    public const string EnemyTileHintText = "[L] 록온 · [R] 회전";
    public const string UnmovableTileHintText = "[R] 회전";

    [Header("Container & Layout")]
    [SerializeField] private RectTransform hintRect;
    [SerializeField] private CanvasGroup canvasGroup;
    [SerializeField] private Image backgroundImage;
    [SerializeField] private Vector2 cursorOffset = new Vector2(18f, -24f);
    [SerializeField] private float screenPadding = 12f;

    [Header("Left Click Hint")]
    [SerializeField] private GameObject leftActionGroup;
    [SerializeField] private Image leftBadgeIconImage;
    [SerializeField] private TextMeshProUGUI leftBadgeText;
    [SerializeField] private TextMeshProUGUI leftActionLabel;

    [Header("Separator")]
    [SerializeField] private GameObject separatorObject;

    [Header("Right Click Hint")]
    [SerializeField] private GameObject rightActionGroup;
    [SerializeField] private Image rightBadgeIconImage;
    [SerializeField] private TextMeshProUGUI rightBadgeText;
    [SerializeField] private TextMeshProUGUI rightActionLabel;

    [Header("Optional Mouse Icon Sprites (추후 아이콘 교체용)")]
    [SerializeField] private Sprite leftMouseIcon;
    [SerializeField] private Sprite rightMouseIcon;

    private TileHoverHintState _currentState;
    private bool _isVisible;

    /// <summary>현재 타일 호버 조작 힌트가 화면에 표시 중인지 여부입니다.</summary>
    public bool IsVisible => _isVisible && gameObject.activeSelf;

    /// <summary>현재 표시 중인 힌트 유형입니다.</summary>
    public TileHoverHintType CurrentHintType => _isVisible ? _currentState.HintType : TileHoverHintType.None;

    /// <summary>현재 표시 중인 힌트의 요약 문자열입니다. (테스트 및 접근성 검증용)</summary>
    public string CurrentHintText => _isVisible ? FormatHintText(_currentState) : string.Empty;

    /// <summary>현재 표시 중인 이동 예상 스태미나 소모량입니다. (이동 가능 타일이 아니면 0)</summary>
    public int CurrentMoveStaminaCost => _isVisible && _currentState.HasMoveCostPreview ? _currentState.MoveStaminaCost : 0;

    /// <summary>
    /// 이동 가능 타일 호버 시 표시할 이동 비용·잔여 스태미나·예상 이월량 라벨을 포매팅합니다.
    /// </summary>
    public static string FormatMovableActionLabel(int moveStaminaCost, int remainingStamina, int predictedCarryStamina)
    {
        if (moveStaminaCost <= 0)
        {
            return "이동";
        }

        string template = LocalizationManager.GetOrDefault(
            "battle.tileHover.moveCostFormat",
            "이동 -{0} (잔여 {1} · 이월 {2})");
        return string.Format(template, moveStaminaCost, Mathf.Max(0, remainingStamina), Mathf.Max(0, predictedCarryStamina));
    }

    /// <summary>
    /// 힌트 스냅샷에 대응하는 표준 표기 문자열을 반환합니다. (이동 가능 타일이면 비용·잔여·이월 포함)
    /// </summary>
    public static string FormatHintText(TileHoverHintState state)
    {
        if (state.HintType == TileHoverHintType.MovableTile && state.HasMoveCostPreview)
        {
            string moveLabel = FormatMovableActionLabel(
                state.MoveStaminaCost,
                state.RemainingStaminaAfterMove,
                state.PredictedCarryStamina);
            return $"[L] {moveLabel} · [R] 회전";
        }

        return FormatHintText(state.HintType);
    }

    /// <summary>
    /// 힌트 유형에 대응하는 표준 컴팩트 표기 문자열을 반환합니다.
    /// </summary>
    public static string FormatHintText(TileHoverHintType hintType)
    {
        switch (hintType)
        {
            case TileHoverHintType.MovableTile:
                return MovableTileHintText;
            case TileHoverHintType.EnemyTile:
                return EnemyTileHintText;
            case TileHoverHintType.UnmovableTile:
                return UnmovableTileHintText;
            default:
                return string.Empty;
        }
    }

    private void Awake()
    {
        if (hintRect == null)
        {
            hintRect = GetComponent<RectTransform>();
        }

        if (canvasGroup != null)
        {
            canvasGroup.blocksRaycasts = false;
            canvasGroup.interactable = false;
        }

        ApplyBadgeIcons();
        Hide();
    }

    /// <summary>
    /// PlayerBattleController의 타일 호버 힌트 스냅샷을 반영하여 표시 내용과 위치를 갱신합니다.
    /// </summary>
    public void ApplyState(TileHoverHintState state)
    {
        _currentState = state;

        if (!state.IsVisible)
        {
            Hide();
            return;
        }

        if (!gameObject.activeSelf)
        {
            gameObject.SetActive(true);
        }

        _isVisible = true;
        ApplyBadgeIcons();

        bool showLeft = state.HintType == TileHoverHintType.MovableTile || state.HintType == TileHoverHintType.EnemyTile;
        if (leftActionGroup != null)
        {
            leftActionGroup.SetActive(showLeft);
        }

        if (leftActionLabel != null && showLeft)
        {
            if (state.HintType == TileHoverHintType.MovableTile)
            {
                leftActionLabel.text = state.HasMoveCostPreview
                    ? FormatMovableActionLabel(state.MoveStaminaCost, state.RemainingStaminaAfterMove, state.PredictedCarryStamina)
                    : "이동";
                leftActionLabel.color = UIStyleTokens.TextPrimary;
            }
            else
            {
                leftActionLabel.text = "록온";
                leftActionLabel.color = UIStyleTokens.AccentGold;
            }
        }

        if (separatorObject != null)
        {
            separatorObject.SetActive(showLeft);
        }

        if (rightActionGroup != null)
        {
            rightActionGroup.SetActive(true);
        }

        if (rightActionLabel != null)
        {
            rightActionLabel.text = "회전";
            rightActionLabel.color = UIStyleTokens.TextPrimary;
        }

        if (hintRect != null)
        {
            LayoutRebuilder.ForceRebuildLayoutImmediate(hintRect);
            UpdateScreenPosition(state.ScreenPosition);
        }
    }

    /// <summary>
    /// 타일 호버 조작 힌트를 즉시 숨깁니다.
    /// </summary>
    public void Hide()
    {
        _currentState = default;
        _isVisible = false;
        if (gameObject.activeSelf)
        {
            gameObject.SetActive(false);
        }
    }

    private void ApplyBadgeIcons()
    {
        bool hasLeftSprite = leftMouseIcon != null;
        if (leftBadgeIconImage != null)
        {
            leftBadgeIconImage.sprite = leftMouseIcon;
            leftBadgeIconImage.enabled = hasLeftSprite;
        }
        if (leftBadgeText != null)
        {
            leftBadgeText.text = "L";
            leftBadgeText.gameObject.SetActive(!hasLeftSprite);
        }

        bool hasRightSprite = rightMouseIcon != null;
        if (rightBadgeIconImage != null)
        {
            rightBadgeIconImage.sprite = rightMouseIcon;
            rightBadgeIconImage.enabled = hasRightSprite;
        }
        if (rightBadgeText != null)
        {
            rightBadgeText.text = "R";
            rightBadgeText.gameObject.SetActive(!hasRightSprite);
        }
    }

    private void UpdateScreenPosition(Vector2 screenPosition)
    {
        if (hintRect == null)
        {
            return;
        }

        RectTransform parentRect = hintRect.parent as RectTransform;
        if (parentRect == null)
        {
            return;
        }

        Canvas parentCanvas = GetComponentInParent<Canvas>();
        Camera uiCamera = (parentCanvas != null && parentCanvas.renderMode != RenderMode.ScreenSpaceOverlay)
            ? parentCanvas.worldCamera
            : null;

        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(parentRect, screenPosition, uiCamera, out Vector2 localPoint))
        {
            return;
        }

        Vector2 targetPos = localPoint + cursorOffset;
        Rect parentBounds = parentRect.rect;
        Vector2 hintSize = hintRect.rect.size;
        Vector2 pivot = hintRect.pivot;

        float minX = parentBounds.xMin + screenPadding + hintSize.x * pivot.x;
        float maxX = parentBounds.xMax - screenPadding - hintSize.x * (1f - pivot.x);
        float minY = parentBounds.yMin + screenPadding + hintSize.y * pivot.y;
        float maxY = parentBounds.yMax - screenPadding - hintSize.y * (1f - pivot.y);

        if (minX <= maxX)
        {
            targetPos.x = Mathf.Clamp(targetPos.x, minX, maxX);
        }
        if (minY <= maxY)
        {
            targetPos.y = Mathf.Clamp(targetPos.y, minY, maxY);
        }

        hintRect.anchoredPosition = targetPos;
    }
}
