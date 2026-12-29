using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 무장 진열대 패널 내 개별 시작 무장 카드 및 인접한 무기 역사 보드를 제어하는 슬롯 UI 컴포넌트입니다.
/// </summary>
public class StarterKitSlotUI : MonoBehaviour
{
    [Header("Main Weapon Card")]
    [SerializeField] private Image selectionOutlineImage;
    [SerializeField] private TextMeshProUGUI weaponNameText;
    [SerializeField] private Button historyToggleButton;
    [SerializeField] private Button weaponSelectButton;
    [SerializeField] private Image weaponImage;
    [SerializeField] private TextMeshProUGUI weaponPlaceholderText;
    [SerializeField] private GameObject equippedBadgeRoot;

    [Header("Starting Relic Badge")]
    [SerializeField] private GameObject relicBadgeRoot;
    [SerializeField] private Image relicIconImage;
    [SerializeField] private TooltipTrigger relicTooltipTrigger;

    [Header("Lock Overlay & Bottom Controls")]
    [SerializeField] private GameObject lockOverlayRoot;
    [SerializeField] private TextMeshProUGUI lockCostText;
    [SerializeField] private TextMeshProUGUI statsSummaryText;
    [SerializeField] private Button viewStartCardsButton;

    [Header("Collapsible History Drawer")]
    [SerializeField] private GameObject historyBoardRoot;
    [SerializeField] private TextMeshProUGUI historyTitleText;
    [SerializeField] private Button historyCloseButton;
    [SerializeField] private RectTransform historyContentRoot;
    [SerializeField] private StarterKitLoreEntryUI loreEntryPrefab;

    private StarterKitData _kitData;
    private Player _boundPlayer;
    private Action<StarterKitData> _onWeaponClicked;
    private Action<StarterKitData> _onViewCardsClicked;
    private Action<StarterKitSlotUI> _onLayoutChanged;
    private bool _isHistoryOpen;
    private readonly List<GameObject> _loreEntryObjects = new List<GameObject>();

    public string LoadoutId => _kitData != null ? _kitData.loadoutId : string.Empty;
    public bool IsHistoryOpen => _isHistoryOpen;

    /// <summary>
    /// 슬롯에 무장 데이터와 콜백을 바인딩하고 UI 상태를 초기화합니다.
    /// </summary>
    public void Bind(
        StarterKitData kitData,
        Player player,
        TMP_FontAsset sharedFontAsset,
        Action<StarterKitData> onWeaponClicked,
        Action<StarterKitData> onViewCardsClicked,
        Action<StarterKitSlotUI> onLayoutChanged)
    {
        _kitData = kitData;
        _boundPlayer = player;
        _onWeaponClicked = onWeaponClicked;
        _onViewCardsClicked = onViewCardsClicked;
        _onLayoutChanged = onLayoutChanged;

        ValidateRequiredReferences();
        RegisterButtonListeners();
        SetHistoryOpen(false, notifyLayout: false);
        RefreshState(player);
    }

    /// <summary>
    /// 장착 여부, 해금 여부, 유물 툴팁, 스탯 요약 등 동적 상태를 갱신합니다.
    /// </summary>
    public void RefreshState(Player player)
    {
        _boundPlayer = player;
        if (_kitData == null) return;

        bool isUnlocked = player != null
            ? player.IsStarterKitUnlocked(_kitData)
            : (_kitData.isDefaultUnlocked || _kitData.unlockShardCost <= 0);
        bool isEquipped = player != null &&
            string.Equals(player.selectedStarterKitId, _kitData.loadoutId, StringComparison.Ordinal);

        if (selectionOutlineImage != null)
        {
            selectionOutlineImage.enabled = isEquipped;
        }

        if (equippedBadgeRoot != null)
        {
            equippedBadgeRoot.SetActive(isEquipped);
        }

        if (weaponNameText != null)
        {
            weaponNameText.text = _kitData.LocalizedDisplayName;
        }

        UpdateWeaponVisual(isUnlocked);
        UpdateRelicBadge();
        UpdateLockOverlay(player, isUnlocked);
        UpdateStatsSummary();

        bool hasLore = _kitData.loreEntries != null && _kitData.loreEntries.Count > 0;
        if (historyToggleButton != null)
        {
            historyToggleButton.gameObject.SetActive(hasLore);
        }

        if (!hasLore && _isHistoryOpen)
        {
            SetHistoryOpen(false, notifyLayout: true);
        }
        else if (_isHistoryOpen)
        {
            RebuildHistoryEntries();
        }
    }

    /// <summary>
    /// 무기 역사 보드의 열림/닫힘 상태를 전환합니다.
    /// </summary>
    public void SetHistoryOpen(bool open, bool notifyLayout = true)
    {
        bool hasLore = _kitData != null && _kitData.loreEntries != null && _kitData.loreEntries.Count > 0;
        _isHistoryOpen = open && hasLore;

        if (historyBoardRoot != null)
        {
            historyBoardRoot.SetActive(_isHistoryOpen);
        }

        if (_isHistoryOpen)
        {
            if (historyTitleText != null)
            {
                historyTitleText.text = "무기 역사";
            }

            RebuildHistoryEntries();

            if (historyContentRoot != null)
            {
                LayoutRebuilder.ForceRebuildLayoutImmediate(historyContentRoot);
            }

            if (historyBoardRoot != null)
            {
                RectTransform boardRect = historyBoardRoot.GetComponent<RectTransform>();
                if (boardRect != null)
                {
                    LayoutRebuilder.ForceRebuildLayoutImmediate(boardRect);
                }
            }
        }

        RectTransform selfRect = transform as RectTransform;
        if (selfRect != null)
        {
            LayoutRebuilder.ForceRebuildLayoutImmediate(selfRect);
        }

        if (notifyLayout)
        {
            _onLayoutChanged?.Invoke(this);
        }
    }

    /// <summary>
    /// 슬롯 반환/제거 전 동적 리스너와 자식 오브젝트를 정리합니다.
    /// </summary>
    public void Clear()
    {
        if (weaponSelectButton != null) weaponSelectButton.onClick.RemoveAllListeners();
        if (historyToggleButton != null) historyToggleButton.onClick.RemoveAllListeners();
        if (historyCloseButton != null) historyCloseButton.onClick.RemoveAllListeners();
        if (viewStartCardsButton != null) viewStartCardsButton.onClick.RemoveAllListeners();

        ClearLoreEntries();
        _kitData = null;
        _boundPlayer = null;
        _onWeaponClicked = null;
        _onViewCardsClicked = null;
        _onLayoutChanged = null;
    }

    private void RegisterButtonListeners()
    {
        if (weaponSelectButton != null)
        {
            weaponSelectButton.onClick.RemoveAllListeners();
            weaponSelectButton.onClick.AddListener(HandleWeaponClicked);
        }

        if (historyToggleButton != null)
        {
            historyToggleButton.onClick.RemoveAllListeners();
            historyToggleButton.onClick.AddListener(HandleHistoryToggleClicked);
        }

        if (historyCloseButton != null)
        {
            historyCloseButton.onClick.RemoveAllListeners();
            historyCloseButton.onClick.AddListener(HandleHistoryCloseClicked);
        }

        if (viewStartCardsButton != null)
        {
            viewStartCardsButton.onClick.RemoveAllListeners();
            viewStartCardsButton.onClick.AddListener(HandleViewStartCardsClicked);
        }
    }

    private void HandleWeaponClicked()
    {
        if (_kitData != null)
        {
            _onWeaponClicked?.Invoke(_kitData);
        }
    }

    private void HandleHistoryToggleClicked()
    {
        SetHistoryOpen(!_isHistoryOpen, notifyLayout: true);
    }

    private void HandleHistoryCloseClicked()
    {
        SetHistoryOpen(false, notifyLayout: true);
    }

    private void HandleViewStartCardsClicked()
    {
        if (_kitData != null)
        {
            _onViewCardsClicked?.Invoke(_kitData);
        }
    }

    private void UpdateWeaponVisual(bool isUnlocked)
    {
        if (weaponImage == null) return;

        if (_kitData.weaponSprite != null)
        {
            weaponImage.sprite = _kitData.weaponSprite;
            weaponImage.preserveAspect = true;
            weaponImage.color = isUnlocked ? Color.white : new Color(0.45f, 0.45f, 0.48f, 1f);

            if (weaponPlaceholderText != null)
            {
                weaponPlaceholderText.gameObject.SetActive(false);
            }
        }
        else
        {
            weaponImage.sprite = null;
            weaponImage.color = isUnlocked
                ? new Color(0.18f, 0.22f, 0.30f, 1f)
                : new Color(0.11f, 0.12f, 0.16f, 1f);

            if (weaponPlaceholderText != null)
            {
                weaponPlaceholderText.gameObject.SetActive(true);
                string weaponClassName = GameItem.Types.WeaponClassRegistry.GetDisplayName(_kitData.weaponClass);
                string classLabel = !string.IsNullOrEmpty(weaponClassName) ? $"\n<size=70%><color=#9FB2C9>[{weaponClassName}]</color></size>" : string.Empty;
                weaponPlaceholderText.text = $"{_kitData.LocalizedDisplayName}{classLabel}";
            }
        }
    }

    private void UpdateRelicBadge()
    {
        if (relicBadgeRoot == null) return;

        if (_kitData.startRelics == null || _kitData.startRelics.Count == 0 ||
            ModLoader.Instance == null || ModLoader.Instance.RelicDatabase == null)
        {
            relicBadgeRoot.SetActive(false);
            return;
        }

        string primaryRelicId = _kitData.startRelics[0];
        if (string.IsNullOrEmpty(primaryRelicId) ||
            !ModLoader.Instance.RelicDatabase.TryGetValue(primaryRelicId, out RelicData primaryRelic) ||
            primaryRelic == null)
        {
            relicBadgeRoot.SetActive(false);
            return;
        }

        relicBadgeRoot.SetActive(true);

        if (relicIconImage != null)
        {
            relicIconImage.sprite = primaryRelic.iconSprite;
            relicIconImage.color = primaryRelic.iconSprite != null
                ? Color.white
                : new Color(0.75f, 0.65f, 0.35f, 1f);
        }

        if (relicTooltipTrigger != null)
        {
            string body = primaryRelic.LocalizedDescription;
            if (_kitData.startRelics.Count > 1)
            {
                body = $"{body}\n\n<color=#8FB8FF>추가 시작 유물:</color>";
                for (int i = 1; i < _kitData.startRelics.Count; i++)
                {
                    string extraId = _kitData.startRelics[i];
                    if (ModLoader.Instance.RelicDatabase.TryGetValue(extraId, out RelicData extraRelic) && extraRelic != null)
                    {
                        body += $"\n• {extraRelic.LocalizedName}: {extraRelic.LocalizedDescription}";
                    }
                    else if (!string.IsNullOrEmpty(extraId))
                    {
                        body += $"\n• {extraId}";
                    }
                }
            }

            relicTooltipTrigger.SetStaticContent(primaryRelic.LocalizedName, body);
        }
    }

    private void UpdateLockOverlay(Player player, bool isUnlocked)
    {
        if (lockOverlayRoot != null)
        {
            lockOverlayRoot.SetActive(!isUnlocked);
        }

        if (isUnlocked || lockCostText == null) return;

        int cost = Mathf.Max(0, _kitData.unlockShardCost);
        int playerShards = (player != null && player.playerStat != null)
            ? player.playerStat.InGameCurrencyMemorySharp
            : 0;
        bool canAfford = playerShards >= cost;

        string colorHex = canAfford ? "#FFE066" : "#FF7A7A";
        string actionHint = canAfford ? "클릭하여 해금 및 장착" : "기억의 조각 부족";
        lockCostText.text = $"[잠금 상태]\n<color={colorHex}>기억의 조각 {cost}개 필요</color>\n<size=78%><color=#D0D7E2>{actionHint}</color></size>";
    }

    private void UpdateStatsSummary()
    {
        if (statsSummaryText == null) return;

        CharacterStat stat = _kitData.characterStat;
        int maxHp = stat != null ? Mathf.RoundToInt(stat.maxHealth) : 100;
        int maxStamina = stat != null ? Mathf.RoundToInt(stat.maxStamina) : Mathf.RoundToInt(Character.DefaultMaxStamina);
        float regenRate = stat != null ? stat.staminaRegenPerSecond : Character.DefaultStaminaRegenPerSecond;
        int moveCost = stat != null && stat.moveStaminaCost > 0 ? stat.moveStaminaCost : CharacterStat.DefaultMoveStaminaCost;
        int drawCount = _kitData.baseDrawCount > 0 ? _kitData.baseDrawCount : 5;

        string hpLabel = StatTargetRegistry.GetDisplayName(StatTargetRegistry.MaxHealthId);
        string staminaLabel = StatTargetRegistry.GetDisplayName(StatTargetRegistry.MaxStaminaId);
        string moveLabel = StatTargetRegistry.GetDisplayName(StatTargetRegistry.MoveStaminaCostId);

        var sb = new System.Text.StringBuilder(128);
        sb.Append(hpLabel).Append(' ').Append(maxHp)
          .Append("  |  ").Append(staminaLabel).Append(' ').Append(maxStamina)
          .Append("  |  ").Append(moveLabel).Append(' ').Append(moveCost);

        if (stat != null && stat.CustomStatEntries != null && stat.CustomStatEntries.Count > 0)
        {
            for (int i = 0; i < stat.CustomStatEntries.Count; i++)
            {
                CustomStatEntry entry = stat.CustomStatEntries[i];
                if (entry == null || string.IsNullOrWhiteSpace(entry.statId)) continue;

                bool isInt = StatTargetRegistry.TryGetMetadata(entry.statId, out StatTargetMetadata meta) && meta.IsInteger;
                string label = StatTargetRegistry.GetDisplayName(entry.statId);
                string formatted = isInt ? Mathf.RoundToInt(entry.value).ToString() : entry.value.ToString("0.##");
                sb.Append("  |  ").Append(label).Append(' ').Append(formatted);
            }
        }

        sb.Append('\n')
          .Append(StaminaDisplayFormatter.FormatRegenRateLabel()).Append(' ')
          .Append(StaminaDisplayFormatter.FormatRegenRateText(regenRate))
          .Append("  |  기본 드로우 ").Append(drawCount).Append("장  |  시작 골드 ").Append(_kitData.startGold).Append('G');

        statsSummaryText.text = sb.ToString();
    }

    private void RebuildHistoryEntries()
    {
        ClearLoreEntries();
        if (historyContentRoot == null || _kitData == null || _kitData.loreEntries == null) return;

        if (loreEntryPrefab == null)
        {
            Debug.LogError("[StarterKitSlotUI] loreEntryPrefab이 할당되지 않았습니다. StarterKitShowcasePanel.prefab을 확인하세요.", this);
            return;
        }

        for (int i = 0; i < _kitData.loreEntries.Count; i++)
        {
            WeaponLoreEntry entry = _kitData.loreEntries[i];
            if (entry == null) continue;

            bool isLoreUnlocked = _boundPlayer != null
                ? _boundPlayer.IsLoreUnlocked(_kitData.loadoutId, i, entry)
                : entry.isUnlockedByDefault;

            StarterKitLoreEntryUI itemUI = Instantiate(loreEntryPrefab, historyContentRoot, false);
            if (itemUI != null)
            {
                itemUI.Setup(entry, isLoreUnlocked, i);
                _loreEntryObjects.Add(itemUI.gameObject);
            }
        }
    }

    private void ClearLoreEntries()
    {
        for (int i = 0; i < _loreEntryObjects.Count; i++)
        {
            if (_loreEntryObjects[i] != null)
            {
                if (Application.isPlaying)
                {
                    Destroy(_loreEntryObjects[i]);
                }
                else
                {
                    DestroyImmediate(_loreEntryObjects[i]);
                }
            }
        }
        _loreEntryObjects.Clear();
    }

    private void ValidateRequiredReferences()
    {
        if (weaponNameText == null || weaponSelectButton == null || historyToggleButton == null ||
            viewStartCardsButton == null || historyBoardRoot == null || historyContentRoot == null)
        {
            Debug.LogError("[StarterKitSlotUI] 필수 직렬화 슬롯 참조가 누락되었습니다. StarterKitShowcasePanel.prefab을 확인하세요.", this);
        }
    }
}
