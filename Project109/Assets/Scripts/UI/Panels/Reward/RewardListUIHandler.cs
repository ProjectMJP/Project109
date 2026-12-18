using System.Collections.Generic;
using GameItem.Types;
using LitMotion;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class RewardListUIHandler : UIPanelBase
{
    public GameObject rewardItemPrefab;
    public Transform rewardItemSpawnTransform;
    [SerializeField] private Button closeButton;

    [Header("Style & Layout References")]
    [SerializeField] private RectTransform windowFrameRect;
    [SerializeField] private LayoutElement scrollViewLayoutElement;
    [SerializeField] private ScrollRect rewardScrollRect;
    [SerializeField] private TextMeshProUGUI titleText;
    [SerializeField] private TextMeshProUGUI countText;
    [SerializeField] private TextMeshProUGUI emptyHintText;

    [Header("Dynamic Height Settings (8px Grid)")]
    [SerializeField] private float itemRowHeight = 80f;
    [SerializeField] private float itemSpacing = UIStyleTokens.SpaceXS;
    [SerializeField] private float minListHeight = 120f;
    [SerializeField] private float maxListHeight = 480f;
    [SerializeField] private float frameChromeHeight = 128f;

    private readonly List<ItemRewardUIHandler> _spawnedItems = new List<ItemRewardUIHandler>();
    private readonly List<MotionHandle> _staggerHandles = new List<MotionHandle>();
    private MotionHandle _closeFadeHandle;
    private MotionHandle _closeScaleHandle;
    private bool _isClosing;

    public bool IsPanelOpen { get; private set; }
    public override bool CanCloseByCancel => true;
    public override bool DestroyOnClose => false;

    private void Awake()
    {
        EnsureCloseButtonBound();
    }

    private void OnDestroy()
    {
        CancelStaggerMotions();
        CancelCloseMotion(restoreImmediateState: false);
        if (closeButton != null)
        {
            closeButton.onClick.RemoveListener(Close);
        }
    }

    protected override void OnDisable()
    {
        CancelStaggerMotions();
        CancelCloseMotion(restoreImmediateState: true);
        base.OnDisable();
    }

    public override void OnOpen()
    {
        CancelCloseMotion(restoreImmediateState: false);
        SetCanvasGroupInteractable(true);
        base.OnOpen();
        IsPanelOpen = true;
        EnsureCloseButtonBound();
        RefreshFromSession();

        if (RunManager.instance != null)
        {
            RunManager.instance.NotifyNodeContextChanged();
        }
    }

    public override void Close()
    {
        if (!Application.isPlaying || !gameObject.activeInHierarchy)
        {
            CancelCloseMotion(restoreImmediateState: false);
            base.Close();
            return;
        }

        if (_isClosing)
        {
            return;
        }

        _isClosing = true;
        SetCanvasGroupInteractable(false);
        CancelStaggerMotions();
        CancelStandardOpenMotion(restoreImmediateState: false);

        if (TooltipManager.HasInstance)
        {
            TooltipManager.Instance.HideTooltip();
        }

        CanvasGroup cg = MotionCanvasGroup != null ? MotionCanvasGroup : GetComponent<CanvasGroup>();
        RectTransform targetRect = MotionTargetRect != null ? MotionTargetRect : windowFrameRect;
        if (targetRect == null)
        {
            targetRect = transform as RectTransform;
        }

        UIMotionUtility.PlayPanelClose(
            cg,
            targetRect,
            ref _closeFadeHandle,
            ref _closeScaleHandle,
            CompleteCloseAfterMotion,
            UIStyleTokens.MotionPanelDuration);
    }

    public override void OnClose()
    {
        CancelCloseMotion(restoreImmediateState: true);
        SetCanvasGroupInteractable(true);
        IsPanelOpen = false;
        if (TooltipManager.HasInstance)
        {
            TooltipManager.Instance.HideTooltip();
        }
        base.OnClose();

        if (RunManager.instance != null)
        {
            RunManager.instance.NotifyPendingRewardUIClosed();
        }
    }

    public void RefreshFromSession()
    {
        ClearSpawnedItems();

        List<PendingRewardEntry> entries = RunManager.instance != null && RunManager.instance.pendingRewardSession != null
            ? RunManager.instance.pendingRewardSession.entries
            : null;

        if (entries != null && entries.Count > 0)
        {
            for (int i = 0; i < entries.Count; i++)
            {
                PendingRewardEntry entry = entries[i];
                if (entry == null) continue;
                AddPendingRewardItem(entry);
            }
        }

        UpdateHeaderAndContainerLayout(_spawnedItems.Count);
        PlaySpawnedItemsStaggerMotion();
    }

    public ItemRewardUIHandler AddPendingRewardItem(PendingRewardEntry entry)
    {
        if (entry == null || rewardItemPrefab == null || rewardItemSpawnTransform == null)
        {
            return null;
        }

        GameObject itemGo = Instantiate(rewardItemPrefab, rewardItemSpawnTransform, false);
        ItemRewardUIHandler item = itemGo != null ? itemGo.GetComponent<ItemRewardUIHandler>() : null;
        if (item == null)
        {
            if (itemGo != null)
            {
                DestroyObjectSafely(itemGo);
            }
            return null;
        }

        item.BindPendingEntry(entry, this);
        _spawnedItems.Add(item);
        return item;
    }

    public void NotifyRewardClaimed()
    {
        RefreshFromSession();

        if (RunManager.instance == null || !RunManager.instance.HasPendingRewards)
        {
            Close();
        }
    }

    public void ClearSpawnedItems()
    {
        CancelStaggerMotions();
        for (int i = 0; i < _spawnedItems.Count; i++)
        {
            ItemRewardUIHandler item = _spawnedItems[i];
            if (item != null && item.gameObject != null)
            {
                DestroyObjectSafely(item.gameObject);
            }
        }
        _spawnedItems.Clear();

        if (rewardItemSpawnTransform != null)
        {
            for (int i = rewardItemSpawnTransform.childCount - 1; i >= 0; i--)
            {
                Transform child = rewardItemSpawnTransform.GetChild(i);
                if (child != null && child.gameObject != null)
                {
                    DestroyObjectSafely(child.gameObject);
                }
            }
        }
    }

    private void PlaySpawnedItemsStaggerMotion()
    {
        CancelStaggerMotions();
        if (!Application.isPlaying)
        {
            return;
        }

        for (int i = 0; i < _spawnedItems.Count; i++)
        {
            ItemRewardUIHandler item = _spawnedItems[i];
            if (item == null) continue;

            CanvasGroup cg = item.GetComponent<CanvasGroup>();
            if (cg == null) continue;

            MotionHandle fadeHandle = default;
            MotionHandle moveHandle = default;
            UIMotionUtility.PlayListItemEnter(cg, null, i, ref fadeHandle, ref moveHandle, slideOffsetY: 0f);
            if (fadeHandle.IsActive())
            {
                _staggerHandles.Add(fadeHandle);
            }
        }
    }

    private void CancelStaggerMotions()
    {
        for (int i = 0; i < _staggerHandles.Count; i++)
        {
            MotionHandle handle = _staggerHandles[i];
            UIMotionUtility.CancelIfActive(ref handle);
        }
        _staggerHandles.Clear();
    }

    private void CancelCloseMotion(bool restoreImmediateState)
    {
        UIMotionUtility.CancelIfActive(ref _closeFadeHandle);
        UIMotionUtility.CancelIfActive(ref _closeScaleHandle);
        _isClosing = false;

        if (!restoreImmediateState)
        {
            return;
        }

        CanvasGroup cg = MotionCanvasGroup != null ? MotionCanvasGroup : GetComponent<CanvasGroup>();
        if (cg != null)
        {
            cg.alpha = 1f;
        }

        RectTransform targetRect = MotionTargetRect != null ? MotionTargetRect : windowFrameRect;
        if (targetRect != null)
        {
            targetRect.localScale = Vector3.one;
        }
    }

    private void CompleteCloseAfterMotion()
    {
        _isClosing = false;
        SetCanvasGroupInteractable(true);
        base.Close();
    }

    private void SetCanvasGroupInteractable(bool interactable)
    {
        CanvasGroup cg = MotionCanvasGroup != null ? MotionCanvasGroup : GetComponent<CanvasGroup>();
        if (cg != null)
        {
            cg.interactable = interactable;
        }
    }

    /// <summary>
    /// 보상 개수에 따라 헤더 카운트, 빈 상태 안내, 리스트/프레임 높이를 8px 그리드 기준으로 갱신합니다.
    /// </summary>
    public void UpdateHeaderAndContainerLayout(int itemCount)
    {
        int safeCount = Mathf.Max(0, itemCount);

        if (titleText != null && string.IsNullOrEmpty(titleText.text))
        {
            titleText.text = "보상";
        }

        if (countText != null)
        {
            countText.text = safeCount > 0 ? $"{safeCount}개 남음" : string.Empty;
            countText.gameObject.SetActive(safeCount > 0);
        }

        if (emptyHintText != null)
        {
            emptyHintText.gameObject.SetActive(safeCount == 0);
        }

        float rawListHeight = safeCount > 0
            ? (safeCount * itemRowHeight) + (Mathf.Max(0, safeCount - 1) * itemSpacing)
            : minListHeight;
        float clampedListHeight = UIStyleTokens.SnapToGrid(Mathf.Clamp(rawListHeight, minListHeight, maxListHeight));

        if (scrollViewLayoutElement != null)
        {
            scrollViewLayoutElement.minHeight = clampedListHeight;
            scrollViewLayoutElement.preferredHeight = clampedListHeight;
        }

        if (windowFrameRect != null)
        {
            float targetFrameHeight = UIStyleTokens.SnapToGrid(frameChromeHeight + clampedListHeight);
            Vector2 size = windowFrameRect.sizeDelta;
            windowFrameRect.sizeDelta = new Vector2(size.x, targetFrameHeight);
        }

        if (rewardScrollRect != null)
        {
            bool needsScroll = rawListHeight > maxListHeight + 0.5f;
            rewardScrollRect.vertical = needsScroll;
            rewardScrollRect.verticalNormalizedPosition = 1f;
        }
    }

    private void EnsureCloseButtonBound()
    {
        if (closeButton != null)
        {
            closeButton.onClick.RemoveListener(Close);
            closeButton.onClick.AddListener(Close);
        }
    }

    private static void DestroyObjectSafely(GameObject target)
    {
        if (target == null) return;
        if (Application.isPlaying)
        {
            Destroy(target);
        }
        else
        {
            DestroyImmediate(target);
        }
    }
}
