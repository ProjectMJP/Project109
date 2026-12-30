using System;
using System.Collections.Generic;
using LitMotion;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class CardMasteryUpgradePanel : UIPanelBase
{
    [SerializeField] private GameObject masteryChoicePrefab;
    [SerializeField] private Transform contentTransform;

    [Header("Reroll Controls")]
    [SerializeField] private Button rerollButton;
    [SerializeField] private TextMeshProUGUI rerollButtonText;

    public override bool CanCloseByCancel => true;
    public override bool DestroyOnClose => true;

    private Card selectedCardInstance;
    private int _stageSeed;
    private bool _isHighTierAltar;
    private Action<Card, RolledUpgradeChoice> _onUpgradeSelected;
    private readonly List<MotionHandle> _staggerHandles = new List<MotionHandle>();

    protected override void OnEnable()
    {
        base.OnEnable();
        if (rerollButton != null)
        {
            rerollButton.onClick.RemoveListener(OnRerollButtonClicked);
            rerollButton.onClick.AddListener(OnRerollButtonClicked);
        }
        RefreshRerollUI();
    }

    public override void OnClose()
    {
        CancelStaggerMotions();
        // 부모 SetActive(false)/Destroy 이전에 미리보기 카드 풀 반환(SetParent) 선행 수행
        ClearChoiceItems(allowPoolReturn: true);
        base.OnClose();
    }

    protected override void OnDisable()
    {
        if (rerollButton != null)
        {
            rerollButton.onClick.RemoveListener(OnRerollButtonClicked);
        }
        CancelStaggerMotions();
        // OnDisable() 중 SetParent 풀 반환 금지: 비정상 비활성화 시 안전 폴백 정리만 수행
        ClearChoiceItems(allowPoolReturn: false);
        base.OnDisable();
    }

    private void OnDestroy()
    {
        CancelStaggerMotions();
        ClearChoiceItems(allowPoolReturn: false);
    }

    /// <summary>
    /// stageSeed 및 누적 리롤 횟수(rerollSalt) 기반 1회 분기 강화 선택지를 생성하여 팝업에 표시합니다.
    /// </summary>
    public void CreateUpgradeChoices(
        Card card,
        int stageSeed = 0,
        bool guaranteeSpecialSlot = false,
        Action<Card, RolledUpgradeChoice> onUpgradeSelected = null)
    {
        selectedCardInstance = card;
        _stageSeed = stageSeed;
        _isHighTierAltar = guaranteeSpecialSlot;
        _onUpgradeSelected = onUpgradeSelected;

        RebuildChoiceItems();
        RefreshRerollUI();
    }

    /// <summary>
    /// 런 단위 한정 강화 리롤 횟수를 1회 소모하여 현재 카드의 강화 선택지를 재추첨하고 즉시 저장합니다.
    /// </summary>
    public bool TryRerollChoices()
    {
        if (selectedCardInstance == null || !selectedCardInstance.CanUpgrade)
        {
            return false;
        }

        PlayerStat stat = ResolvePlayerStat();
        if (stat == null || !stat.TryConsumeUpgradeReroll())
        {
            RefreshRerollUI();
            return false;
        }

        RebuildChoiceItems();
        RefreshRerollUI();

        if (Application.isPlaying &&
            GameSceneManager.instance != null &&
            GameSceneManager.instance.isInDungeon &&
            RunManager.instance != null)
        {
            RunManager.instance.SaveGame();
        }

        return true;
    }

    private void OnRerollButtonClicked()
    {
        TryRerollChoices();
    }

    private void ClearChoiceItems(bool allowPoolReturn = true)
    {
        if (contentTransform == null)
        {
            return;
        }

        for (int i = contentTransform.childCount - 1; i >= 0; i--)
        {
            Transform child = contentTransform.GetChild(i);
            if (child == null) continue;

            if (child.TryGetComponent<MasteryChoiceItem>(out MasteryChoiceItem choiceHandler))
            {
                choiceHandler.ClearPreview(allowPoolReturn);
            }

            if (Application.isPlaying)
            {
                child.gameObject.SetActive(false);
                Destroy(child.gameObject);
            }
            else
            {
                DestroyImmediate(child.gameObject);
            }
        }
    }

    private void RebuildChoiceItems()
    {
        CancelStaggerMotions();

        // 기존 선택지 미리보기 카드(풀 반환/Dispose) 정리 후 자식 제거
        ClearChoiceItems();

        if (selectedCardInstance == null || masteryChoicePrefab == null || contentTransform == null)
        {
            return;
        }

        PlayerStat stat = ResolvePlayerStat();
        int baseChoiceCount = Card.ResolveUpgradeChoiceCount(_isHighTierAltar);
        int bonusChoiceCount = stat != null ? stat.UpgradeChoiceCountBonus : 0;
        int choiceCount = Mathf.Max(1, baseChoiceCount + bonusChoiceCount);
        int rerollSalt = stat != null ? stat.UpgradeRerollUsedCount : 0;

        List<RolledUpgradeChoice> rolledChoices = Card.RollBranchUpgradeChoices(
            selectedCardInstance,
            _stageSeed,
            _isHighTierAltar,
            choiceCount,
            rerollSalt);

        int itemIndex = 0;
        for (int i = 0; i < rolledChoices.Count; i++)
        {
            RolledUpgradeChoice choice = rolledChoices[i];
            GameObject choiceObj = Instantiate(masteryChoicePrefab, contentTransform);
            MasteryChoiceItem choiceHandler = choiceObj.GetComponent<MasteryChoiceItem>();
            if (choiceHandler != null)
            {
                choiceHandler.SetUpgradeChoice(selectedCardInstance, choice, _onUpgradeSelected);
            }
            else
            {
                Debug.LogError("MasteryChoiceItem component not found on masteryChoicePrefab.");
            }

            if (Application.isPlaying)
            {
                CanvasGroup cg = choiceObj.GetComponent<CanvasGroup>();
                if (cg != null)
                {
                    MotionHandle fadeHandle = default;
                    MotionHandle moveHandle = default;
                    UIMotionUtility.PlayListItemEnter(cg, null, itemIndex, ref fadeHandle, ref moveHandle, slideOffsetY: 0f);
                    if (fadeHandle.IsActive())
                    {
                        _staggerHandles.Add(fadeHandle);
                    }
                }
            }

            itemIndex++;
        }
    }

    public void RefreshRerollUI()
    {
        PlayerStat stat = ResolvePlayerStat();
        int remaining = stat != null ? stat.RemainingUpgradeRerolls : 0;
        int maxCount = stat != null ? stat.MaxUpgradeRerollCount : PlayerStat.DefaultBaseUpgradeRerollCount;
        bool canReroll = remaining > 0 && selectedCardInstance != null && selectedCardInstance.CanUpgrade;

        if (rerollButton != null)
        {
            rerollButton.interactable = canReroll;
        }

        if (rerollButtonText != null)
        {
            rerollButtonText.SetText($"리롤 ({remaining}/{maxCount})");
            rerollButtonText.color = canReroll ? UIStyleTokens.TextPrimary : UIStyleTokens.TextSecondary;
        }
    }

    private static PlayerStat ResolvePlayerStat()
    {
        if (GameSceneManager.instance != null && GameSceneManager.instance.player != null)
        {
            return GameSceneManager.instance.player.playerStat;
        }
        return null;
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
}
