using System.Collections.Generic;
using LitMotion;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 보스 격파 시 유물 3택 혼합 보상(BossOnly 유물 2개 + 희귀 이상 1개)을 표시하고 선택/스킵하는 팝업 패널입니다.
/// </summary>
public class RelicRewardPanel : UIPanelBase
{
    [SerializeField] private Transform relicSpawnTransform;
    [SerializeField] private Button closeButton;
    [SerializeField] private TextMeshProUGUI titleText;
    [SerializeField] private GameObject relicOptionPrefabOverride;

    private readonly List<GameObject> _spawnedRelicObjects = new List<GameObject>();
    private readonly List<MotionHandle> _staggerHandles = new List<MotionHandle>();
    private PendingRewardEntry _boundEntry;
    private RewardListUIHandler _ownerRewardListPanel;

    public int SpawnedOptionCount => _spawnedRelicObjects.Count;
    public override bool CanCloseByCancel => true;
    public override bool DestroyOnClose => false;

    private void Awake()
    {
        uiLayerType = UILayerType.Popup;
        blockWorldInput = true;
        EnsureCloseButtonBound();
    }

    private void OnDestroy()
    {
        CancelStaggerMotions();
        if (closeButton != null)
        {
            closeButton.onClick.RemoveListener(Close);
        }
        ClearSpawnedRelics();
    }

    protected override void OnDisable()
    {
        CancelStaggerMotions();
        base.OnDisable();
    }

    public override void OnOpen()
    {
        base.OnOpen();
        EnsureCloseButtonBound();
    }

    public override void OnClose()
    {
        if (TooltipManager.HasInstance)
        {
            TooltipManager.Instance.HideTooltip();
        }
        base.OnClose();
    }

    public void BindPendingEntry(PendingRewardEntry entry, RewardListUIHandler ownerRewardListPanel = null)
    {
        _boundEntry = entry;
        _ownerRewardListPanel = ownerRewardListPanel;
        ClearSpawnedRelics();

        if (GameItemRewardManager.instance == null || relicSpawnTransform == null)
        {
            return;
        }

        if (titleText != null)
        {
            titleText.text = "유물을 1개 고를 수 있습니다.";
        }

        int fallbackCount = entry != null && entry.amount > 0 ? entry.amount : 3;
        List<RelicData> choices = GameItemRewardManager.instance.ResolveOrRollRelicChoicesForEntry(entry, fallbackCount);
        SpawnRelicOptions(choices);
    }

    public void SpawnRelicOptions(IReadOnlyList<RelicData> choices)
    {
        ClearSpawnedRelics();
        if (choices == null || relicSpawnTransform == null)
        {
            return;
        }

        GameObject itemPrefab = relicOptionPrefabOverride;
        if (itemPrefab == null && AssetCacheManager.instance != null)
        {
            AssetCacheManager.instance.TryGetUI("RelicCompendiumItem", out itemPrefab);
        }

        if (itemPrefab == null)
        {
            Debug.LogError("[RelicRewardPanel] 유물 선택 슬롯 프리팹(RelicCompendiumItem)을 찾을 수 없습니다.");
            return;
        }

        for (int i = 0; i < choices.Count; i++)
        {
            RelicData relicData = choices[i];
            if (relicData == null) continue;

            GameObject itemGo = Instantiate(itemPrefab, relicSpawnTransform, false);
            if (itemGo == null) continue;

            RelicCompendiumItemUI itemUI = itemGo.GetComponent<RelicCompendiumItemUI>();
            if (itemUI != null)
            {
                itemUI.Setup(relicData);
            }

            Button btn = itemGo.GetComponent<Button>();
            if (btn == null)
            {
                btn = itemGo.AddComponent<Button>();
            }
            btn.onClick.RemoveAllListeners();
            RelicData captured = relicData;
            btn.onClick.AddListener(() => SelectRelic(captured));

            _spawnedRelicObjects.Add(itemGo);

            if (Application.isPlaying)
            {
                CanvasGroup cg = itemGo.GetComponent<CanvasGroup>();
                if (cg != null)
                {
                    MotionHandle fadeHandle = default;
                    MotionHandle moveHandle = default;
                    UIMotionUtility.PlayListItemEnter(cg, null, _spawnedRelicObjects.Count - 1, ref fadeHandle, ref moveHandle, slideOffsetY: 0f);
                    if (fadeHandle.IsActive())
                    {
                        _staggerHandles.Add(fadeHandle);
                    }
                }
            }
        }
    }

    private void SelectRelic(RelicData chosenRelic)
    {
        if (chosenRelic == null) return;

        bool claimed = false;
        if (RunManager.instance != null && _boundEntry != null)
        {
            claimed = RunManager.instance.TryClaimPendingReward(_boundEntry.entryId, resolvedRelic: chosenRelic);
        }
        else if (GameSceneManager.instance != null && GameSceneManager.instance.player != null)
        {
            GameSceneManager.instance.player.AddRelic(chosenRelic.relicName);
            claimed = true;
        }

        RewardListUIHandler ownerPanel = _ownerRewardListPanel;
        _boundEntry = null;
        _ownerRewardListPanel = null;

        Close();

        if (claimed && ownerPanel != null && ownerPanel.IsPanelOpen)
        {
            ownerPanel.NotifyRewardClaimed();
        }
    }

    public void ClearSpawnedRelics()
    {
        CancelStaggerMotions();
        for (int i = 0; i < _spawnedRelicObjects.Count; i++)
        {
            GameObject go = _spawnedRelicObjects[i];
            if (go != null)
            {
                DestroyObjectSafely(go);
            }
        }
        _spawnedRelicObjects.Clear();

        if (relicSpawnTransform != null)
        {
            for (int i = relicSpawnTransform.childCount - 1; i >= 0; i--)
            {
                Transform child = relicSpawnTransform.GetChild(i);
                if (child != null && child.gameObject != null)
                {
                    DestroyObjectSafely(child.gameObject);
                }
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
