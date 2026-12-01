using System;
using UnityEngine;

/// <summary>
/// 희귀 특수 개조 슬롯(Mastery Slot) 선택 UI를 여는 브릿지 클래스입니다.
/// 전투 중 경험치(XP) 파밍 및 ReportAction 체계는 [P0-02]에서 전면 폐기되었습니다.
/// </summary>
public class CardMasteryManager : MonoBehaviour
{
    public static CardMasteryManager instance { get; private set; }

    [SerializeField] private GameObject masteryUpgradeUIPrefab;

    private void Awake()
    {
        if (instance == null)
        {
            instance = this;
            if (Application.isPlaying)
            {
                DontDestroyOnLoad(this.gameObject);
            }
        }
        else if (instance != this)
        {
            Destroy(this.gameObject);
        }
    }

    private void OnDestroy()
    {
        if (instance == this)
        {
            instance = null;
        }
    }

    public void ProcessMasteryUpgrade(Card card, Action<Card, string> onMasteryApplied = null)
    {
        if (card == null || !card.CanApplyMastery)
        {
            return;
        }

        if (masteryUpgradeUIPrefab == null)
        {
            Debug.LogError("Mastery Upgrade UI Prefab is not assigned!");
            return;
        }

        GameObject uiObj = Instantiate(masteryUpgradeUIPrefab);
        CardMasteryUpgradePanel uiHandler = uiObj.GetComponent<CardMasteryUpgradePanel>();
        if (uiHandler != null)
        {
            uiObj.SetActive(false);
            uiHandler.Open();
            uiHandler.CreateMasteryChoices(card, onMasteryApplied);
        }
        else
        {
            Debug.LogError("CardMasteryUpgradePanel component not found on masteryUpgradeUIPrefab.");
        }
    }
}
