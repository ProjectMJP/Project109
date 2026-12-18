using System.Collections.Generic;
using GameItem.Types;
using LitMotion;
using UnityEngine;
using UnityEngine.UI;

public class RewardListUIHandler : UIPanelBase
{
    public GameObject rewardItemPrefab;
    public Transform rewardItemSpawnTransform;
    [SerializeField] private Button closeButton;

    private readonly List<ItemRewardUIHandler> _spawnedItems = new List<ItemRewardUIHandler>();
    private readonly List<MotionHandle> _staggerHandles = new List<MotionHandle>();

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
        if (closeButton != null)
        {
            closeButton.onClick.RemoveListener(Close);
        }
    }

    protected override void OnDisable()
    {
        CancelStaggerMotions();
        base.OnDisable();
    }

    public override void OnOpen()
    {
        base.OnOpen();
        IsPanelOpen = true;
        EnsureCloseButtonBound();
        RefreshFromSession();

        if (RunManager.instance != null)
        {
            RunManager.instance.NotifyNodeContextChanged();
        }
    }

    public override void OnClose()
    {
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

        if (RunManager.instance == null || RunManager.instance.pendingRewardSession == null)
        {
            return;
        }

        List<PendingRewardEntry> entries = RunManager.instance.pendingRewardSession.entries;
        if (entries == null || entries.Count == 0)
        {
            return;
        }

        for (int i = 0; i < entries.Count; i++)
        {
            PendingRewardEntry entry = entries[i];
            if (entry == null) continue;
            AddPendingRewardItem(entry);
        }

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
