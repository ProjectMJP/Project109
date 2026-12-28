using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

public enum ShopItems
{
    Card,
    Relic,
    Potion
}

public class ShopItemTrigger : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    public ShopItems ShopItemType;

    public CardUI cardHandler;
    public RelicUI relicHandler;
    //포션 데이터 나중에 추가

    private bool _isShowingTooltip;
    public bool IsShowingTooltip => _isShowingTooltip;

    void Start()
    {

    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        Debug.Log($"{gameObject.name} is enter!");

        switch (ShopItemType)
        {
            case ShopItems.Card:
                if (cardHandler != null)
                {
                    cardHandler.OnSelectHighlight();
                }
                break;
            case ShopItems.Relic:
                //유물 설명 출력
                if (relicHandler != null && relicHandler.relicData != null)
                {
                    if (TooltipManager.Instance != null &&
                        (!string.IsNullOrEmpty(relicHandler.relicData.relicName) || !string.IsNullOrEmpty(relicHandler.relicData.description)))
                    {
                        TooltipManager.Instance.ShowTooltip(relicHandler.relicData.relicName, relicHandler.relicData.description, transform as RectTransform);
                        _isShowingTooltip = true;
                    }
                }
                break;
            case ShopItems.Potion:
                //포션 설명 출력
                break;
        }
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        Debug.Log($"{gameObject.name} is Exit!");

        switch (ShopItemType)
        {
            case ShopItems.Card:
                if (cardHandler != null)
                {
                    cardHandler.OffSelectHighlight();
                }
                break;
            case ShopItems.Relic:
                HideOwnedTooltip();
                break;
            case ShopItems.Potion:
                //포션 설명 출력
                break;
        }

        // 호버 중 ShopItemType이 전환된 경우에도 본인 소유 툴팁이 남지 않도록 정리
        HideOwnedTooltip();
    }

    private void OnDisable()
    {
        // 본인이 표시해 소유 중인 툴팁만 닫아 타 UI의 활성 툴팁 간섭을 방지
        HideOwnedTooltip();
    }

    /// <summary>
    /// 이 상점 슬롯이 직접 표시해 소유 중인 툴팁이 있을 때만 닫습니다.
    /// </summary>
    public void HideOwnedTooltip()
    {
        if (!_isShowingTooltip) return;

        _isShowingTooltip = false;
        if (TooltipManager.HasInstance && TooltipManager.Instance.gameObject.activeSelf)
        {
            TooltipManager.Instance.HideTooltip();
        }
    }
}
