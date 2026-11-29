using TMPro;
using UnityEngine;

/// <summary>
/// 상점 상품 슬롯(카드/유물)에 부착되어 가격 배지, 세일 배지, 품절 오버레이 표시를 제어하는 정적 프리팹 컴포넌트입니다.
/// </summary>
public class ShopSlotOverlayUI : MonoBehaviour
{
    [SerializeField] private GameObject priceBadgeRoot;
    [SerializeField] private TextMeshProUGUI priceText;
    [SerializeField] private GameObject saleBadgeRoot;
    [SerializeField] private GameObject soldOverlayRoot;

    public void SetPrice(string formattedPrice, Color textColor, bool isDiscounted)
    {
        if (priceText != null)
        {
            priceText.richText = true;
            priceText.textWrappingMode = TextWrappingModes.NoWrap;
            priceText.text = formattedPrice;
            priceText.color = textColor;
        }

        if (saleBadgeRoot != null)
        {
            saleBadgeRoot.SetActive(isDiscounted);
        }
    }

    public void SetSold(bool isSold)
    {
        if (soldOverlayRoot != null)
        {
            soldOverlayRoot.SetActive(isSold);
        }

        if (priceBadgeRoot != null)
        {
            priceBadgeRoot.SetActive(!isSold);
        }

        if (isSold && saleBadgeRoot != null)
        {
            saleBadgeRoot.SetActive(false);
        }
    }
}
