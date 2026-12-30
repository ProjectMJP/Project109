using UnityEngine;
using UnityEngine.UI;

public class CardDetailPanel : UIPanelBase
{
    public CardUI cardUI;

    [SerializeField] private GameObject detailDescriptionUIPrefab;
    [SerializeField] private Transform detailDescriptionUITransform;
    [SerializeField] private Button closeBackgroundButton;

    private void Awake()
    {
        if (cardUI == null)
        {
            cardUI = GetComponentInChildren<CardUI>(true);
            if (cardUI == null)
            {
                Debug.LogError("[CardDetailPanel] cardUI가 바인딩되지 않았습니다! CardDetailUI 프리팹 설정을 확인하세요.", this);
            }
        }

        if (closeBackgroundButton == null)
        {
            Debug.LogError("[CardDetailPanel] closeBackgroundButton이 바인딩되지 않았습니다! CardDetailUI 프리팹 설정을 확인하세요.", this);
        }
        else
        {
            closeBackgroundButton.onClick.RemoveListener(Close);
            closeBackgroundButton.onClick.AddListener(Close);
        }
    }


    //클릭한 카드 데이터를 확인하고 화면 상에 보여줌 (CardData 오버로드)
    public void OnCardCheckUI(CardData newCardData)
    {
        if (cardUI == null)
        {
            cardUI = GetComponentInChildren<CardUI>(true);
        }
        if (cardUI == null)
            return;

        cardUI.UpdateCardData(newCardData);
        cardUI.bIsCardHighlight = false;
        cardUI.bShowEffectAreaUI = false;

        Open();

        //이전에 있던 상세 설명 UI 삭제
        if (detailDescriptionUITransform != null)
        {
            for (int i = detailDescriptionUITransform.childCount - 1; i >= 0; i--)
            {
                UIObjectCleanupUtility.DestroyOrImmediate(detailDescriptionUITransform.GetChild(i).gameObject);
            }

            //레이아웃 갱신
            RectTransform detailRect = detailDescriptionUITransform.GetComponent<RectTransform>();
            if (detailRect != null)
            {
                LayoutRebuilder.ForceRebuildLayoutImmediate(detailRect);
            }
        }
    }

    //클릭한 카드 데이터를 확인하고 화면 상에 보여줌 (Card 오버로드)
    public void OnCardCheckUI(Card card)
    {
        if (cardUI == null)
        {
            cardUI = GetComponentInChildren<CardUI>(true);
        }
        if (card == null || cardUI == null)
            return;

        cardUI.UpdateCardInstance(card);
        cardUI.bIsCardHighlight = false;
        cardUI.bShowEffectAreaUI = false;

        Open();

        //이전에 있던 상세 설명 UI 삭제
        if (detailDescriptionUITransform != null)
        {
            for (int i = detailDescriptionUITransform.childCount - 1; i >= 0; i--)
            {
                UIObjectCleanupUtility.DestroyOrImmediate(detailDescriptionUITransform.GetChild(i).gameObject);
            }
        }

        // 1회 분기 강화 적용 정보 표시 (분기명 + 구체 설명)
        if (card.IsUpgraded && card.cardData != null && detailDescriptionUIPrefab != null && detailDescriptionUITransform != null)
        {
            CardUpgradeOptionData option = card.AppliedUpgradeOption;
            string displayName = (option != null && !string.IsNullOrEmpty(option.displayName))
                ? option.displayName
                : card.appliedUpgradeId;
            string descBody = option != null ? CardUpgradePreviewFormatter.BuildPreviewDescription(option, card.cardData, card.appliedUpgradeRatio) : string.Empty;
            string descText = !string.IsNullOrEmpty(descBody)
                ? $"[강화 분기] {displayName}\n{descBody}"
                : $"[강화 분기] {displayName}";

            GameObject detailDescriptionUIObj = Instantiate(detailDescriptionUIPrefab, detailDescriptionUITransform);
            MasteryUpgradeDescriptionUI detailDescriptionUI = detailDescriptionUIObj.GetComponent<MasteryUpgradeDescriptionUI>();
            if (detailDescriptionUI != null)
            {
                detailDescriptionUI.SetDescriptionText(descText);
            }
        }

        //레이아웃 갱신
        if (detailDescriptionUITransform != null)
        {
            RectTransform detailRect = detailDescriptionUITransform.GetComponent<RectTransform>();
            if (detailRect != null)
            {
                LayoutRebuilder.ForceRebuildLayoutImmediate(detailRect);
            }
        }
    }
}
