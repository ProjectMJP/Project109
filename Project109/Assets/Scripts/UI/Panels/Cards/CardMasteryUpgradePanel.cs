using System;
using System.Collections.Generic;
using UnityEngine;

public class CardMasteryUpgradePanel : UIPanelBase
{
    [SerializeField] private GameObject masteryChoicePrefab;
    [SerializeField] private Transform contentTransform;

    public override bool CanCloseByCancel => false;
    public override bool DestroyOnClose => true;

    private Card selectedCardInstance;

    public void CreateMasteryChoices(Card card, Action<Card, string> onMasteryApplied = null)
    {
        selectedCardInstance = card;

        //선택지를 생성할 위치의 자식들 제거
        foreach (Transform child in contentTransform)
        {
            Destroy(child.gameObject);
        }

        if (card == null) return;

        int choiceCount = GameSceneManager.instance != null && GameSceneManager.instance.player != null && GameSceneManager.instance.player.playerStat != null
            ? GameSceneManager.instance.player.playerStat.MasteryChoiceCount
            : 3;
        List<CardMasteryOptionData> availableOptions = card.GetAvailableMasteryOptions(choiceCount);

        foreach (CardMasteryOptionData option in availableOptions)
        {
            GameObject choiceObj = Instantiate(masteryChoicePrefab, contentTransform);
            MasteryChoiceItem choiceHandler = choiceObj.GetComponent<MasteryChoiceItem>();
            if (choiceHandler != null)
            {
                choiceHandler.SetChoice(card, option.masteryId, onMasteryApplied);
            }
            else
            {
                Debug.LogError("MasteryChoiceItem component not found on masteryChoicePrefab.");
            }
        }
    }
}
