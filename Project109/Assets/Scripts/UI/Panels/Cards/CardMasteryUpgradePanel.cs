using System;
using System.Collections.Generic;
using UnityEngine;

public class CardMasteryUpgradePanel : UIPanelBase
{
    [SerializeField] private GameObject masteryChoicePrefab;
    [SerializeField] private Transform contentTransform;

    public override bool CanCloseByCancel => true;
    public override bool DestroyOnClose => true;

    private Card selectedCardInstance;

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
        }
    }
}
