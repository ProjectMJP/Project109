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

    protected override void OnEnable()
    {
        base.OnEnable();
        ClearDescriptionText();
    }

    public override void OnOpen()
    {
        base.OnOpen();
        ClearDescriptionText();
    }

    public override void OnClose()
    {
        ClearDescriptionText();
        base.OnClose();
    }

    protected override void OnDisable()
    {
        ClearDescriptionText();
        base.OnDisable();
    }

    private void ClearDescriptionText()
    {
        if (description != null)
        {
            description.text = string.Empty;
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
                        if (selected != null && selected.Count > 0 && selected[0] != null && RunManager.instance != null)
                        {
                            RunManager.instance.ExecuteRestoreEraseCard(selected[0].runtimeID);
                        }
                    },
                    confirmLabel: "망각하기");
            }
        }

        Close();
    }

    public void HealHP()
    {
        if (RunManager.instance != null)
        {
            RunManager.instance.ExecuteRestoreHeal(0.3f);
        }

        Close();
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
