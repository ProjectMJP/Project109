using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public class CardUpgradePanel : UIPanelBase
{
    public CardUpgradeDetailView upgradeCardCheckHandler;
    public CardMasteryUpgradeDetailView upgradeMasteryCardCheckHandler;

    public Transform contentTransform;

    private Dictionary<int, GameObject> activeCardUIs = new Dictionary<int, GameObject>();
    private Action _onUpgradeCompleted;
    private Action _onCanceled;
    private bool _upgradeCompletedThisOpen = false;

    public void ConfigureCallbacks(Action onUpgradeCompleted, Action onCanceled)
    {
        _onUpgradeCompleted = onUpgradeCompleted;
        _onCanceled = onCanceled;
        _upgradeCompletedThisOpen = false;
    }

    public void NotifyUpgradeCompleted()
    {
        _upgradeCompletedThisOpen = true;
    }

    public override void OnOpen()
    {
        base.OnOpen();
        _upgradeCompletedThisOpen = false;
        if (GameSceneManager.instance != null && GameSceneManager.instance.player != null)
        {
            RefreshAllCardUIs();
        }
    }

    private void OnDestroy()
    {
        foreach (GameObject uiObject in activeCardUIs.Values)
        {
            if (uiObject == null) continue;

            if (ObjectPoolManager.HasInstance && gameObject.scene.isLoaded)
            {
                ObjectPoolManager.instance.ReturnCardUI(uiObject);
            }
            else
            {
                Destroy(uiObject);
            }
        }
        activeCardUIs.Clear();
    }

    private void HandleCardAdded(Card card)
    {
        if (ObjectPoolManager.instance == null)
        {
            Debug.LogError("ObjectPoolManager is not initialized. Check ObjewctPoolManager In Hierarchy");
            return;
        }

        CardUI cardUI = ObjectPoolManager.instance.GetCardUI(contentTransform).GetComponent<CardUI>();

        if (cardUI != null)
        {
            cardUI.UpdateCardInstance(card);
            AddCardClickEvent(cardUI);

            activeCardUIs.Add(card.runtimeID, cardUI.gameObject);
        }
    }

    private void RefreshAllCardUIs()
    {
        foreach (GameObject cardUIObject in activeCardUIs.Values)
        {
            if (cardUIObject == null) continue;

            if (ObjectPoolManager.HasInstance && gameObject.scene.isLoaded)
            {
                ObjectPoolManager.instance.ReturnCardUI(cardUIObject);
            }
            else
            {
                Destroy(cardUIObject);
            }
        }
        activeCardUIs.Clear();

        if (GameSceneManager.instance != null && GameSceneManager.instance.player != null)
        {
            // 개별 카드 인스턴스 단위 독립 강화(+1~+3) 지원: 동명 카드도 모두 개별 표시
            foreach (Card card in GameSceneManager.instance.player.deck.GetCards())
            {
                if (card != null && card.CanUpgrade)
                {
                    HandleCardAdded(card);
                }
            }
        }

        Debug.Log("현재 가진 카드들 등록 완료");
    }

    void AddCardClickEvent(CardUI cardUI)
    {
        //이전에 등록했던 클릭 이벤트 제거
        cardUI.OnCardClick.RemoveAllListeners();

        Debug.Log($"AddCardClickEvent {cardUI.GetCardInstance().cardData.cardName}");

        //카드가 눌리면 카드 데이터를 전달과 동시에 함수 실행
        Card cardInstance = cardUI.GetCardInstance();
        cardUI.OnCardClick.AddListener(() => CheckUpgradeCard(cardInstance));
    }

    void CheckUpgradeCard(Card card)
    {
        if (card == null || card.cardData == null)
        {
            Debug.LogWarning("CheckUpgradeCard: card or cardData is null");
            return;
        }

        if (upgradeCardCheckHandler == null)
        {
            Debug.LogWarning("CheckUpgradeCard: upgradeCardCheckHandler is null");
            return;
        }
        upgradeCardCheckHandler.OnCardCheckUI(card);
    }

    protected override void OnDisable()
    {
        base.OnDisable();

        Action completedCallback = _onUpgradeCompleted;
        Action canceledCallback = _onCanceled;
        bool wasCompleted = _upgradeCompletedThisOpen;

        _onUpgradeCompleted = null;
        _onCanceled = null;
        _upgradeCompletedThisOpen = false;

        if (wasCompleted)
        {
            if (completedCallback != null)
            {
                completedCallback.Invoke();
            }
            else if (DialogueManager.Instance != null && DialogueManager.Instance.IsDialogueActive && DialogueManager.Instance.IsDialoguePaused)
            {
                DialogueManager.Instance.ResumeDialogue();
            }
        }
        else
        {
            if (canceledCallback != null)
            {
                canceledCallback.Invoke();
            }
            else if (DialogueManager.Instance != null && DialogueManager.Instance.IsDialogueActive && DialogueManager.Instance.IsDialoguePaused)
            {
                DialogueManager.Instance.CancelPausedChoice();
            }
        }
    }
}
