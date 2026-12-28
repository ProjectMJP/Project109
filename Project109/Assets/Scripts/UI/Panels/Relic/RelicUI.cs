using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public class RelicUI : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerClickHandler
{
    public RelicData relicData;
    public Relic relicInstance;

    public Image relicImage;

    public UnityEvent OnRelicClick; //클릭 시 호출될 이벤트

    private bool _isInteractable = true;
    private bool _isShowingTooltip;
    private Sprite _defaultRelicSprite;
    private bool _defaultRelicImageEnabled = true;
    private bool _defaultIconCaptured;

    public bool IsInteractable => _isInteractable;
    public bool IsShowingTooltip => _isShowingTooltip;

    private void Awake()
    {
        CacheDefaultIconVisuals();
    }

    private void CacheDefaultIconVisuals()
    {
        if (_defaultIconCaptured || relicImage == null) return;

        _defaultRelicSprite = relicImage.sprite;
        _defaultRelicImageEnabled = relicImage.enabled;
        _defaultIconCaptured = true;
    }

    private void ApplyRelicIcon()
    {
        CacheDefaultIconVisuals();
        if (relicImage == null) return;

        if (relicData != null && relicData.iconSprite != null)
        {
            relicImage.sprite = relicData.iconSprite;
            relicImage.enabled = true;
        }
        else
        {
            relicImage.sprite = _defaultRelicSprite;
            relicImage.enabled = _defaultRelicImageEnabled;
        }
    }

    /// <summary>
    /// 이 유물 슬롯이 직접 표시해 소유 중인 툴팁이 있을 때만 닫습니다.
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

    /// <summary>
    /// 유물 슬롯의 포인터 클릭 및 호버 툴팁 상호작용 가능 여부를 설정합니다.
    /// </summary>
    public void SetInteractable(bool interactable)
    {
        _isInteractable = interactable;

        if (relicImage != null)
        {
            relicImage.raycastTarget = interactable;
        }

        if (!interactable)
        {
            HideOwnedTooltip();
        }
    }

    public void UpdateRelicData(RelicData newRelicData)
    {
        CacheDefaultIconVisuals();
        relicData = newRelicData;
        relicInstance = null;

        ApplyRelicIcon();
    }

    public void UpdateRelicData(Relic instance)
    {
        CacheDefaultIconVisuals();
        relicInstance = instance;
        relicData = instance != null ? instance.Data : null;

        ApplyRelicIcon();
    }

    public void OnPointerClick(PointerEventData eventData)
    {
        if (!_isInteractable) return;
        OnRelicClick?.Invoke();
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        if (!_isInteractable || relicData == null) return;

        string descriptionText = relicData.description;
        if (relicInstance != null)
        {
            descriptionText = relicInstance.GetDescription();
        }

        if (TooltipManager.Instance != null &&
            (!string.IsNullOrEmpty(relicData.relicName) || !string.IsNullOrEmpty(descriptionText)))
        {
            TooltipManager.Instance.ShowTooltip(relicData.relicName, descriptionText, transform as RectTransform);
            _isShowingTooltip = true;
        }
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        HideOwnedTooltip();
    }

    private void OnDisable()
    {
        HideOwnedTooltip();
    }
}
