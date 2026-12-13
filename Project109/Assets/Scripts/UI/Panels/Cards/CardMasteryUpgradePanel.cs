using System;
using System.Collections.Generic;
using LitMotion;
using UnityEngine;

public class CardMasteryUpgradePanel : UIPanelBase
{
    [SerializeField] private GameObject masteryChoicePrefab;
    [SerializeField] private Transform contentTransform;

    public override bool CanCloseByCancel => true;
    public override bool DestroyOnClose => true;

    private Card selectedCardInstance;
    private readonly List<MotionHandle> _staggerHandles = new List<MotionHandle>();

    protected override void OnDisable()
    {
        CancelStaggerMotions();
        base.OnDisable();
    }

    private void OnDestroy()
    {
        CancelStaggerMotions();
    }

    /// <summary>
    /// stageSeed 기반 1회 분기 강화 3택 선택지를 생성하여 팝업에 표시합니다.
    /// </summary>
    public void CreateUpgradeChoices(
        Card card,
        int stageSeed = 0,
        bool guaranteeSpecialSlot = false,
        Action<Card, string> onUpgradeSelected = null)
    {
        selectedCardInstance = card;
        CancelStaggerMotions();

        // 선택지를 생성할 위치의 자식들 제거
        if (contentTransform != null)
        {
            foreach (Transform child in contentTransform)
            {
                Destroy(child.gameObject);
            }
        }

        if (card == null || masteryChoicePrefab == null || contentTransform == null) return;

        int choiceCount = GameSceneManager.instance != null && GameSceneManager.instance.player != null && GameSceneManager.instance.player.playerStat != null
            ? GameSceneManager.instance.player.playerStat.UpgradeChoiceCount
            : 3;

        List<CardUpgradeOptionData> rolledOptions = Card.RollBranchUpgradeChoices(
            card,
            stageSeed,
            guaranteeSpecialSlot,
            choiceCount);

        int itemIndex = 0;
        foreach (CardUpgradeOptionData option in rolledOptions)
        {
            GameObject choiceObj = Instantiate(masteryChoicePrefab, contentTransform);
            MasteryChoiceItem choiceHandler = choiceObj.GetComponent<MasteryChoiceItem>();
            if (choiceHandler != null)
            {
                choiceHandler.SetUpgradeChoice(card, option, onUpgradeSelected);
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
