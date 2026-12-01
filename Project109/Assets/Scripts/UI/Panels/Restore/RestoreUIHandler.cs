using UnityEngine;
using System.Collections.Generic;
using TMPro;
using UnityEngine.UI;
using UnityEngine.EventSystems;

public enum RestoreUICategory
{
    Heal,
    Erase
}

public class RestoreUIHandler : UIPanelBase
{
    public TextMeshProUGUI description;

    public Button restoreButton;
    public Button upgradeButton;

    void Start()
    {
        if (restoreButton != null)
        {
            restoreButton.onClick.RemoveAllListeners();
            restoreButton.onClick.AddListener(HealHP);
            AddPointerEvent(restoreButton.gameObject, RestoreUICategory.Heal);
        }
        if (upgradeButton != null)
        {
            upgradeButton.onClick.RemoveAllListeners();
            upgradeButton.onClick.AddListener(EnableEraseCardUI);
            AddPointerEvent(upgradeButton.gameObject, RestoreUICategory.Erase);
        }
    }

    public void EnableEraseCardUI()
    {
        if (UIManager.instance != null && GameSceneManager.instance != null && GameSceneManager.instance.player != null)
        {
            Player player = GameSceneManager.instance.player;
            CardDeckViewPanel deckPanel = UIManager.instance.OpenUI<CardDeckViewPanel>(UIConstants.PANEL_CARD_DECK, UILayerType.Popup, true);
            if (deckPanel != null && player.deck != null)
            {
                deckPanel.Open(
                    "망각의 샘 — 제거할 카드 선택",
                    player.deck.GetCards(),
                    CardViewMode.SingleSelect,
                    targetSelectCount: 1,
                    onConfirm: selected =>
                    {
                        if (selected != null && selected.Count > 0 && selected[0] != null)
                        {
                            player.deck.RemoveCard(selected[0].runtimeID);
                            MarkRestoreNodeCompletedAndSave();
                        }
                    },
                    confirmLabel: "망각하기");
            }
        }

        Close();
    }

    public void HealHP()
    {
        // 플레이어의 체력 회복 (최대 체력의 30%)
        Player player = GameSceneManager.instance != null ? GameSceneManager.instance.player : null;
        if (player != null && player.character != null)
        {
            float maxHp = player.character.maxHealth;
            int healAmount = Mathf.RoundToInt(maxHp * 0.3f);
            player.character.TakeHeal(new EventStructs.HealInfo(null, player.character, healAmount, EventStructs.HealFlag.Normal));
            Debug.Log($"[RestoreUIHandler] Player Hp Healed: +{healAmount} (Current: {player.character.curHealth}/{player.character.maxHealth})");
            MarkRestoreNodeCompletedAndSave();
        }

        Close();
    }

    private static void MarkRestoreNodeCompletedAndSave()
    {
        if (RunManager.instance == null) return;

        if (RunManager.instance.currentExploreNode != null)
        {
            RunManager.instance.currentExploreNode.isCleared = true;
        }

        if (GameSceneManager.instance != null && GameSceneManager.instance.isInDungeon)
        {
            RunManager.instance.SaveGame();
        }
    }


    /// <summary>
    /// UI 버튼들에 이벤트를 추가함
    /// </summary>
    void AddPointerEvent(GameObject buttonGameObject, RestoreUICategory uiCategory)
    {
        EventTrigger eventTrigger = buttonGameObject.GetComponent<EventTrigger>();
        if (eventTrigger == null)
        {
            Debug.LogError($"[RestoreUIHandler] {buttonGameObject.name}에 필수 EventTrigger 컴포넌트가 누락되었습니다. RestoreNPCUI.prefab을 확인하세요.", buttonGameObject);
            return;
        }

        // PointerEnter 이벤트 트리거 엔트리 생성
        EventTrigger.Entry entry = new EventTrigger.Entry();
        entry.eventID = EventTriggerType.PointerEnter;
        entry.callback.AddListener((eventData) => { OnPointerEnterAction(eventData, uiCategory); });

        // PointerExit 이벤트 트리거 엔트리 생성
        EventTrigger.Entry exitEntry = new EventTrigger.Entry();
        exitEntry.eventID = EventTriggerType.PointerExit;
        exitEntry.callback.AddListener((eventData) => { OnPointerExitAction(eventData); });

        // EventTrigger에 추가
        eventTrigger.triggers.Add(entry);
        eventTrigger.triggers.Add(exitEntry);

        Debug.Log($"{buttonGameObject.name}에 OnPointer 이벤트가 성공적으로 등록되었습니다.");
    }

    public void OnPointerEnterAction(BaseEventData eventData, RestoreUICategory uiCategory)
    {
        if (description == null)
            return;

        // PointerEventData로 캐스팅 후 정보 획득
        PointerEventData pointerData = eventData as PointerEventData;
        if (pointerData != null)
        {
            switch (uiCategory)
            {
                case RestoreUICategory.Heal:
                    description.text = "씻기 — 체력을 회복합니다. (30%)";
                    break;
                case RestoreUICategory.Erase:
                    description.text = "마시기 — 망각하여 카드 1장을 덱에서 제거합니다.";
                    break;
                default:
                    description.text = "";
                    break;
            }
        }
        else
        {
            Debug.Log("OnPointerEnterAction 호출됨!");
        }
    }

    public void OnPointerExitAction(BaseEventData eventData)
    {
        if (description == null)
            return;

        // PointerEventData로 캐스팅 후 정보 획득
        PointerEventData pointerData = eventData as PointerEventData;
        if (pointerData != null)
        {
            description.text = "";  //글 초기화
        }
        else
        {
            Debug.Log("OnPointerExitAction 호출됨!");
        }
    }
}
