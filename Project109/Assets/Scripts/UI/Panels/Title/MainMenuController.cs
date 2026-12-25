using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 메인 메뉴(타이틀 씬)의 UI 입력 및 3개 세이브 슬롯 로직을 관리하는 컨트롤러입니다.
/// </summary>
public class MainMenuController : MonoBehaviour
{
    [Header("Menu Buttons")]
    [SerializeField] private Button startButton; // 새로하기 버튼 (또는 시작 버튼)
    [SerializeField] private Button settingsButton; // 설정 버튼
    [SerializeField] private Button quitButton; // 종료 버튼
    [SerializeField] private Button creditsButton; // 제작 크레딧 버튼

    [Header("Save Slot UI")]
    [SerializeField] private GameObject slotSelectionPanel; // 슬롯 선택 패널
    [SerializeField] private Button[] slotButtons = new Button[3]; // 슬롯 1, 2, 3 버튼들
    [SerializeField] private Text[] slotTexts = new Text[3]; // 슬롯들의 상태 텍스트
    [SerializeField] private Button closeButton; // 슬롯 선택 창 닫기 버튼

    // 런타임 동적 빌드 Awake는 제거하고 인스펙터에서 바인딩된 컴포넌트들을 직접 사용합니다.

    private void Start()
    {
        // 1. 에셋 로딩 대기를 위해 시작 시 버튼 비활성화 (AssetCacheManager가 있는 경우)
        SetMenuButtonsInteractable(false);

        // 2. 버튼 리스너 바인딩
        if (startButton != null) startButton.onClick.AddListener(OnStartButtonClicked);
        if (settingsButton != null) settingsButton.onClick.AddListener(OnSettingsButtonClicked);
        if (quitButton != null) quitButton.onClick.AddListener(OnQuitButtonClicked);
        if (creditsButton != null) creditsButton.onClick.AddListener(OnCreditsButtonClicked);

        // 슬롯 선택 패널 초기화 및 버튼 매핑
        if (slotSelectionPanel != null) slotSelectionPanel.SetActive(false);
        if (closeButton != null) closeButton.onClick.AddListener(OnCloseButtonClicked);
        for (int i = 0; i < slotButtons.Length; i++)
        {
            int slotIndex = i + 1; // 1-based index
            if (slotButtons[i] != null)
            {
                slotButtons[i].onClick.AddListener(() => OnSlotClicked(slotIndex));
            }
        }


        // 3. 에셋 로드 완료 감지를 위한 UniTask 비동기 대기
        WaitForAssetLoadCompleteAsync(this.GetCancellationTokenOnDestroy()).Forget();

        if (AudioManager.Instance != null)
        {
            AudioManager.Instance.PlayBGM(AudioCueKeys.BGM_TITLE);
        }
    }

    private async UniTaskVoid WaitForAssetLoadCompleteAsync(CancellationToken cancellationToken)
    {
        try
        {
            // AssetCacheManager가 씬에 배치되었는지 확인하고 대기 (최대 2초 대기 후 없으면 스킵)
            float maxWait = 2.0f;
            float elapsed = 0.0f;
            while (AssetCacheManager.instance == null && elapsed < maxWait)
            {
                await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
                elapsed += Time.unscaledDeltaTime;
            }

            // AssetCacheManager가 존재하면 데이터 로딩이 완전히 완료될 때까지 대기
            if (AssetCacheManager.instance != null)
            {
                await UniTask.WaitUntil(
                    () => AssetCacheManager.instance == null || AssetCacheManager.instance.isLoadComplete,
                    PlayerLoopTiming.Update,
                    cancellationToken);
            }

            await UniTask.Delay(TimeSpan.FromSeconds(0.1f), ignoreTimeScale: true, cancellationToken: cancellationToken);

            if (this == null)
            {
                return;
            }

            SetMenuButtonsInteractable(true);
            RefreshSlotUI();
        }
        catch (OperationCanceledException)
        {
            // 씬 전환 또는 파괴에 의한 정상 취소는 무시
        }
    }

    private void SetMenuButtonsInteractable(bool interactable)
    {
        if (startButton != null) startButton.interactable = interactable;
        if (settingsButton != null) settingsButton.interactable = interactable;
        if (quitButton != null) quitButton.interactable = interactable;
        if (creditsButton != null) creditsButton.interactable = interactable;
    }

    // [시작/새로하기] 버튼 클릭 시 -> 슬롯 선택 창 활성화
    private void OnStartButtonClicked()
    {
        AudioServiceLocator.PlaySFX(AudioCueKeys.SFX_UI_CLICK);
        Debug.Log("[MainMenuController] 시작 버튼 클릭됨. 슬롯 선택 패널을 표시합니다.");
        if (slotSelectionPanel != null)
        {
            slotSelectionPanel.SetActive(true);
            RefreshSlotUI();
        }
        else
        {
            // 슬롯 패널이 설계되지 않은 심플 모드의 경우, 1번 슬롯 강제 연동
            OnSlotClicked(1);
        }
    }

    // 슬롯 UI 상태 새로고침
    private void RefreshSlotUI()
    {
        for (int i = 0; i < slotButtons.Length; i++)
        {
            int slotIndex = i + 1;

            if (slotTexts != null && i < slotTexts.Length && slotTexts[i] != null)
            {
                bool loaded = SaveSystem.TryLoadGameData(slotIndex, out RunSaveData saveData, out SaveLoadStatus loadStatus);
                if (loaded && saveData != null)
                {
                    if (loadStatus == SaveLoadStatus.RecoveredFromBackup)
                    {
                        slotTexts[i].text = $"슬롯 {slotIndex}\n[백업에서 복구 가능]\n스테이지: {saveData.currentStageLevel} / 골드: {saveData.playerGold}";
                    }
                    else
                    {
                        slotTexts[i].text = $"슬롯 {slotIndex}\n[이어서 하기]\n스테이지: {saveData.currentStageLevel} / 골드: {saveData.playerGold}";
                    }
                }
                else if (loadStatus == SaveLoadStatus.Corrupted)
                {
                    slotTexts[i].text = $"슬롯 {slotIndex}\n[세이브 손상됨]\n(클릭 시 보존/초기화 선택)";
                }
                else if (loadStatus == SaveLoadStatus.NewerVersion)
                {
                    slotTexts[i].text = $"슬롯 {slotIndex}\n[상위 버전 세이브]\n(게임 업데이트 필요)";
                }
                else
                {
                    slotTexts[i].text = $"슬롯 {slotIndex}\n[새로 하기] (비어있음)";
                }
            }
        }
    }

    // 특정 슬롯을 클릭했을 때의 제어 로직 (사용자 설계 구현)
    private void OnSlotClicked(int slotIndex)
    {
        AudioServiceLocator.PlaySFX(AudioCueKeys.SFX_UI_CLICK);
        SaveSystem.TryLoadGameData(slotIndex, out _, out SaveLoadStatus loadStatus);
        Debug.Log($"[MainMenuController] 슬롯 {slotIndex} 클릭됨. 세이브 상태: {loadStatus}");

        if (loadStatus == SaveLoadStatus.NewerVersion)
        {
            Debug.LogWarning($"[MainMenuController] 슬롯 {slotIndex}은 상위 버전 세이브여서 덮어쓰기 방지를 위해 진입을 차단했습니다.");
            NotifyNewerVersionBlocked(slotIndex);
            return;
        }

        // 선택한 세이브 슬롯을 GameSceneManager에 전달 (Corrupted인 경우 GameScene에서 경고 복구 팝업 표시)
        GameSceneManager.selectedSaveSlot = slotIndex;

        // 인게임 메인 Persistent 씬(GameScene) 로딩
        string gameScenePath = "Assets/Scenes/Release/GameScene.unity";
        if (SceneLoadManager.instance != null)
        {
            SceneLoadManager.instance.LoadScene(gameScenePath);
        }
        else
        {
            UnityEngine.SceneManagement.SceneManager.LoadScene(gameScenePath);
        }
    }

    private void NotifyNewerVersionBlocked(int slotIndex)
    {
        if (UIManager.instance != null)
        {
            UIManager.instance.ShowConfirmDialog(
                "상위 버전 세이브 감지",
                $"슬롯 {slotIndex}의 세이브 파일은 현재 게임보다 최신 버전에서 저장되었습니다.\n게임을 최신 버전으로 업데이트한 뒤 다시 시도해주세요.",
                onConfirm: null,
                onCancel: null,
                confirmLabel: "확인",
                cancelLabel: "닫기");
            return;
        }

        if (slotSelectionPanel != null)
        {
            RefreshSlotUI();
            return;
        }

        // 슬롯 선택 패널이 없는 심플 모드에서도 사용자가 차단 사유를 인지할 수 있도록 시작 버튼 라벨로 피드백 표시
        if (startButton != null)
        {
            const string blockedLabel = "상위 버전 세이브 (업데이트 필요)";
            TMPro.TMP_Text tmpLabel = startButton.GetComponentInChildren<TMPro.TMP_Text>(true);
            if (tmpLabel != null)
            {
                tmpLabel.text = blockedLabel;
            }
            else
            {
                Text legacyLabel = startButton.GetComponentInChildren<Text>(true);
                if (legacyLabel != null)
                {
                    legacyLabel.text = blockedLabel;
                }
            }
        }
    }

    /// <summary>
    /// 특정 슬롯의 세이브 데이터를 삭제하고 슬롯 UI 텍스트를 갱신합니다.
    /// </summary>
    public void OnDeleteSlotClicked(int slotIndex)
    {
        Debug.Log($"[MainMenuController] 슬롯 {slotIndex} 삭제 요청.");
        SaveSystem.DeleteSaveFile(slotIndex);
        RefreshSlotUI();
    }

    private void OnCloseButtonClicked()
    {
        AudioServiceLocator.PlaySFX(AudioCueKeys.SFX_UI_CLICK);
        Debug.Log("[MainMenuController] 닫기 버튼 클릭됨. 슬롯 선택 패널을 비활성화합니다.");
        if (slotSelectionPanel != null)
        {
            slotSelectionPanel.SetActive(false);
        }
    }

    private void OnSettingsButtonClicked()
    {
        AudioServiceLocator.PlaySFX(AudioCueKeys.SFX_UI_CLICK);
        Debug.Log("[MainMenuController] 설정 창 오픈 시도.");
        // TODO: 설정 패널 활성화
    }


    private void OnQuitButtonClicked()
    {
        AudioServiceLocator.PlaySFX(AudioCueKeys.SFX_UI_CLICK);
        Debug.Log("[MainMenuController] 게임 종료.");
        Application.Quit();
    }

    private void OnCreditsButtonClicked()
    {
        AudioServiceLocator.PlaySFX(AudioCueKeys.SFX_UI_CLICK);
        Debug.Log("[MainMenuController] 크레딧 창 오픈 시도.");
        // TODO: 크레딧 패널 활성화
    }
}

