using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public class CardUpgradePanel : UIPanelBase
{
    public CardUpgradeDetailView upgradeCardCheckHandler;
    public CardMasteryUpgradeDetailView upgradeMasteryCardCheckHandler;

    public Transform contentTransform;
    [SerializeField] private Button cancelButton;

    private Dictionary<int, GameObject> activeCardUIs = new Dictionary<int, GameObject>();
    private Action _onUpgradeCompleted;
    private Action _onCanceled;
    private bool _upgradeCompletedThisOpen = false;
    private int _stageSeed = 0;
    private bool _guaranteeSpecialSlot = false;

    public void ConfigureCallbacks(
        Action onUpgradeCompleted,
        Action onCanceled,
        int stageSeed = 0,
        bool guaranteeSpecialSlot = false)
    {
        _onUpgradeCompleted = onUpgradeCompleted;
        _onCanceled = onCanceled;
        _stageSeed = stageSeed;
        _guaranteeSpecialSlot = guaranteeSpecialSlot;
        _upgradeCompletedThisOpen = false;
    }

    public void NotifyUpgradeCompleted()
    {
        _upgradeCompletedThisOpen = true;
    }

    private void Awake()
    {
        EnsureCancelButtonBound();
    }

    public override void OnOpen()
    {
        base.OnOpen();
        EnsureCancelButtonBound();
        _upgradeCompletedThisOpen = false;
        if (GameSceneManager.instance != null && GameSceneManager.instance.player != null)
        {
            RefreshAllCardUIs();
        }
    }

    private void OnDestroy()
    {
        if (cancelButton != null)
        {
            cancelButton.onClick.RemoveListener(Close);
        }
        ClearAllCardUIs();
    }

    private void EnsureCancelButtonBound()
    {
        if (cancelButton != null)
        {
            cancelButton.onClick.RemoveListener(Close);
            cancelButton.onClick.AddListener(Close);
        }
    }

    private void ClearAllCardUIs()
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
        ClearAllCardUIs();

        if (GameSceneManager.instance != null && GameSceneManager.instance.player != null)
        {
            // 개별 카드 인스턴스 단위 1회 분기 강화 지원: 미강화 카드 인스턴스만 개별 표시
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
        if (card == null || card.cardData == null || !card.CanUpgrade)
        {
            Debug.LogWarning("CheckUpgradeCard: card is null or cannot be upgraded");
            return;
        }

        if (UIManager.instance == null)
        {
            Debug.LogWarning("CheckUpgradeCard: UIManager.instance is null");
            return;
        }

        // 기존 3택 분기 선택 팝업 프리팹을 재활용해 즉시 3택 선택지 표시
        CardMasteryUpgradePanel branchPanel = UIManager.instance.OpenUI<CardMasteryUpgradePanel>(
            UIConstants.PANEL_MASTERY_UPGRADE,
            UILayerType.Popup,
            true);
        if (branchPanel == null)
        {
            Debug.LogWarning("CheckUpgradeCard: CardMasteryUpgradePanel을 열 수 없습니다.");
            return;
        }

        branchPanel.CreateUpgradeChoices(card, _stageSeed, _guaranteeSpecialSlot, (selectedCard, rolledChoice) =>
        {
            if (GameSceneManager.instance != null &&
                GameSceneManager.instance.player != null &&
                GameSceneManager.instance.player.deck != null &&
                GameSceneManager.instance.player.deck.UpgradeCard(
                    selectedCard,
                    rolledChoice.UpgradeId,
                    appliedRatio: rolledChoice.rolledRatio))
            {
                NotifyUpgradeCompleted();
                Close();
            }
        });
    }

    public override void OnClose()
    {
        ClearAllCardUIs();

        Action completedCallback = _onUpgradeCompleted;
        Action canceledCallback = _onCanceled;
        bool wasCompleted = _upgradeCompletedThisOpen;

        _onUpgradeCompleted = null;
        _onCanceled = null;
        _upgradeCompletedThisOpen = false;

        base.OnClose();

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
