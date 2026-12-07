using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 전투 패배 시 표시되는 게임 오버 및 런 정산 모달 패널입니다.
/// 고정 텍스트(타이틀, 안내문 등)는 프리팹에 정적으로 배치하고,
/// 코드에서는 동적 탐험 통계 데이터 바인딩 및 씬 전환 액션만 전담합니다.
/// </summary>
public class GameOverPanel : UIPanelBase
{
    [Header("Dynamic Statistics")]
    [SerializeField] private TextMeshProUGUI resultStatsText;

    [Header("Action Buttons")]
    [SerializeField] private Button returnToHideoutButton;
    [SerializeField] private Button returnToTitleButton;

    private bool _isActionProcessing = false;

    private void Awake()
    {
        uiLayerType = UILayerType.Popup;
        blockWorldInput = true;
    }

    protected override void OnEnable()
    {
        base.OnEnable();
        _isActionProcessing = false;

        if (returnToHideoutButton != null)
        {
            returnToHideoutButton.onClick.RemoveAllListeners();
            returnToHideoutButton.onClick.AddListener(OnReturnToHideoutClicked);
        }

        if (returnToTitleButton != null)
        {
            returnToTitleButton.onClick.RemoveAllListeners();
            returnToTitleButton.onClick.AddListener(OnReturnToTitleClicked);
        }
    }

    public override bool CanCloseByCancel => false;
    public override bool DestroyOnClose => true;

    /// <summary>
    /// 동적 탐험 결과(도달 층수, 맵 이름, 골드, 정산 기억의 조각)만 텍스트로 바인딩합니다.
    /// </summary>
    public void Setup(int currentFloor, string mapName, int? snapshotGold = null, int? snapshotMemoryShards = null)
    {
        int gold = snapshotGold ?? (
            (GameSceneManager.instance != null && GameSceneManager.instance.player != null && GameSceneManager.instance.player.playerStat != null)
                ? GameSceneManager.instance.player.playerStat.InGameCurrencyGold
                : 0);

        string mapDisplayName = string.IsNullOrEmpty(mapName) ? "알 수 없는 구역" : mapName;
        int displayFloor = Mathf.Max(1, currentFloor);

        if (resultStatsText != null)
        {
            if (snapshotMemoryShards.HasValue)
            {
                resultStatsText.text = $"• 도달 층수: {displayFloor}F ({mapDisplayName})\n• 보유 골드: {gold:N0} G\n• 보존 기억의 조각: {snapshotMemoryShards.Value:N0}";
            }
            else
            {
                resultStatsText.text = $"• 도달 층수: {displayFloor}F ({mapDisplayName})\n• 보유 골드: {gold:N0} G";
            }
        }
    }

    private void OnReturnToHideoutClicked()
    {
        if (_isActionProcessing) return;
        _isActionProcessing = true;

        if (returnToHideoutButton != null) returnToHideoutButton.interactable = false;
        if (returnToTitleButton != null) returnToTitleButton.interactable = false;

        Close();

        if (GameSceneManager.instance != null)
        {
            GameSceneManager.instance.ReturnToHideoutAfterGameOver();
        }
        else
        {
            Debug.LogError("[GameOverPanel] GameSceneManager.instance is null!");
        }
    }

    private void OnReturnToTitleClicked()
    {
        if (_isActionProcessing) return;
        _isActionProcessing = true;

        if (returnToHideoutButton != null) returnToHideoutButton.interactable = false;
        if (returnToTitleButton != null) returnToTitleButton.interactable = false;

        Close();

        if (GameSceneManager.instance != null)
        {
            GameSceneManager.instance.ReturnToTitleAfterGameOver();
        }
        else if (SceneLoadManager.instance != null)
        {
            SceneLoadManager.instance.LoadScene("MainMenu");
        }
        else
        {
            UnityEngine.SceneManagement.SceneManager.LoadScene("MainMenu");
        }
    }
}
