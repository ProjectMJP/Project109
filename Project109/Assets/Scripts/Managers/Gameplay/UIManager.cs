using CardTypes;
using Cysharp.Threading.Tasks;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

/// <summary>
/// 타깃 트랜스폼을 추적하는 월드 UI 컴포넌트 공통 인터페이스입니다.
/// </summary>
public interface IWorldFollowUI
{
    Transform TargetTransform { get; }
    void SetTarget(Transform target, Vector3? offset = null);
}

public class UIManager : MonoBehaviour
{
    public static UIManager instance { get; private set; }

    private void Awake()
    {
        if (instance == null)
        {
            instance = this;

            // DontDestroyOnLoad(this.gameObject);
            InitializeLayers();
        }
        else
        {
            Destroy(this.gameObject);
        }
    }

    // UI 부모 레이어 관리 (UIManager 프리팹에서 사전에 바인딩됨)
    [Header("UI Parent Layers (Pre-bound in Prefab)")]
    public Canvas worldUILayer;
    public Canvas worldDepthUILayer;
    public Canvas normalUILayer;
    public Canvas topUILayer;
    public Canvas popupUILayer;

    [Header("Safe Area Containers (Pre-bound in Prefab)")]
    public RectTransform normalSafeAreaRoot;
    public RectTransform topSafeAreaRoot;
    public RectTransform popupSafeAreaRoot;

    // 슬더스식 단일 메인 캔버스 기반 하위 레이어 캐시
    private RectTransform _hudLayerRect;
    private RectTransform _topLayerRect;
    private RectTransform _popupLayerRect;
    private RectTransform _worldLayerRect;

    /// <summary>
    /// 프리팹에서 사전 바인딩된 각 캔버스 레이어의 RectTransform(안전 영역 컨테이너 우선)을 캐싱하고 무결성을 검증합니다.
    /// 동적 생성/폴백 땜질 없이, 프리팹 에셋 설정에 기반하여 Fail-Fast 원칙을 준수합니다.
    /// </summary>
    public void InitializeLayers()
    {
        if (normalUILayer != null)
        {
            _hudLayerRect = normalSafeAreaRoot != null ? normalSafeAreaRoot : (normalUILayer.transform as RectTransform);
        }
        else Debug.LogError("[UIManager] normalUILayer가 바인딩되지 않았습니다! UIManager 프리팹 설정을 확인하세요.");

        if (topUILayer != null)
        {
            _topLayerRect = topSafeAreaRoot != null ? topSafeAreaRoot : (topUILayer.transform as RectTransform);
        }
        else Debug.LogError("[UIManager] topUILayer가 바인딩되지 않았습니다! UIManager 프리팹 설정을 확인하세요.");

        if (popupUILayer != null)
        {
            _popupLayerRect = popupSafeAreaRoot != null ? popupSafeAreaRoot : (popupUILayer.transform as RectTransform);
        }
        else Debug.LogError("[UIManager] popupUILayer가 바인딩되지 않았습니다! UIManager 프리팹 설정을 확인하세요.");

        if (worldUILayer != null) _worldLayerRect = worldUILayer.transform as RectTransform;
        else Debug.LogError("[UIManager] worldUILayer가 바인딩되지 않았습니다! UIManager 프리팹 설정을 확인하세요.");
    }

    /// <summary>
    /// 지정한 UI 레이어의 실제 패널 부착 컨테이너(SafeAreaContainer 우선, 미바인딩 시 Canvas RectTransform)를 반환합니다.
    /// </summary>
    public RectTransform GetLayerContainer(UILayerType layerType)
    {
        return GetLayerTransform(layerType);
    }


    // 1. 인스턴스 캐시 풀 (동일 UI 재사용, 무할당 최적화)
    private readonly Dictionary<string, UIPanelBase> _cachedPanels = new Dictionary<string, UIPanelBase>();

    // 2. 현재 화면에 떠 있는 모달 팝업 스택 (LIFO)
    private readonly Stack<UIPanelBase> _popupStack = new Stack<UIPanelBase>();

    /// <summary>
    /// 모달 팝업 스택(열림/닫힘/파괴)이 변동되었을 때 발행되는 이벤트입니다.
    /// TopHUDPanel 등 상시 HUD가 전면 모달 중 플로팅 액션 버튼을 차단·동기화하는 데 사용합니다.
    /// </summary>
    public static event Action OnModalStackChanged;

    private int _asyncLoadLockCount = 0;
    private int _lastCancelConsumedFrame = -1;

    /// <summary>
    /// 현재 화면에 활성화된 모달 팝업이 하나라도 열려 있는지 여부입니다.
    /// </summary>
    public bool HasActivePopup
    {
        get
        {
            if (_popupStack.Count > 0)
            {
                foreach (var panel in _popupStack)
                {
                    if (panel != null && panel.gameObject.activeInHierarchy)
                    {
                        return true;
                    }
                }
            }
            return false;
        }
    }

    /// <summary>
    /// 이번 프레임에 팝업이 취소(ESC) 입력을 소비하여 닫기 동작을 수행했는지 여부입니다.
    /// </summary>
    public bool IsCancelConsumedThisFrame => _lastCancelConsumedFrame == Time.frameCount;

    /// <summary>
    /// 모달 팝업 스택에 입력을 차단하는 창(blockWorldInput == true)이 떠 있거나 비동기 UI 로딩 중이어서 배경 월드 입력이 차단되어야 하는지 여부입니다.
    /// </summary>
    public bool IsWorldInputBlocked
    {
        get
        {
            if (_asyncLoadLockCount > 0) return true;

            if (_popupStack.Count > 0)
            {
                foreach (var panel in _popupStack)
                {
                    if (panel != null && panel.blockWorldInput && panel.gameObject.activeInHierarchy)
                    {
                        return true;
                    }
                }
            }
            return false;
        }
    }

    private void Start()
    {
        SubscribeCancelEvent();
    }

    private void OnEnable()
    {
        SubscribeCancelEvent();
        WorldUIRender.Enable();
    }

    private void OnDisable()
    {
        UnsubscribeCancelEvent();
        _worldUIRenderController?.Disable();
    }

    private void OnDestroy()
    {
        UnsubscribeCancelEvent();
        if (_worldUIRenderController != null)
        {
            _worldUIRenderController.Dispose();
            _worldUIRenderController = null;
        }

        if (instance == this)
        {
            if (PlayerInputController.HasInstance)
            {
                PlayerInputController.instance.IsWorldInputBlocked = false;
            }
            instance = null;
        }
    }

    private void Update()
    {
        // 전역 [T] 단축키로 툴팁 표시 On/Off 토글 (입력 필드 포커스 중에는 무시)
        if (Keyboard.current != null && Keyboard.current.tKey.wasPressedThisFrame)
        {
            if (EventSystem.current != null)
            {
                GameObject selected = EventSystem.current.currentSelectedGameObject;
                if (selected != null && selected.GetComponent<TMP_InputField>() != null)
                {
                    return;
                }
            }

            TooltipManager.ToggleGlobalTooltipEnabled();
        }
    }

    private Camera _cachedMainCamera;

    private void LateUpdate()
    {
        if (_worldUIRenderController != null && _worldUIRenderController.ActiveCount > 1)
        {
            _worldUIRenderController.SortWorldUILayersByRotatedDepth(GetCachedMainCamera());
        }
    }

    private Camera GetCachedMainCamera()
    {
        if (_cachedMainCamera == null || !_cachedMainCamera.isActiveAndEnabled)
        {
            _cachedMainCamera = Camera.main;
        }
        return _cachedMainCamera;
    }

    private void SubscribeCancelEvent()
    {
        if (PlayerInputController.instance != null)
        {
            PlayerInputController.instance.OnCancelEvent -= HandleCancelEvent;
            PlayerInputController.instance.OnCancelEvent += HandleCancelEvent;
        }
    }

    private void UnsubscribeCancelEvent()
    {
        if (PlayerInputController.HasInstance)
        {
            PlayerInputController.instance.OnCancelEvent -= HandleCancelEvent;
        }
    }

    private void HandleCancelEvent()
    {
        // 우클릭(월드 조작 취소)이 아닌 ESC 키 입력일 때만 UI 취소/일시정지 메뉴 처리를 수행
        if (PlayerInputController.HasInstance && !PlayerInputController.instance.IsEscapeCancel)
        {
            return;
        }

        // 0순위: 카드 등 UI 드래그 진행 중이거나 동일 프레임에 드래그/취소가 이미 소비된 경우 팝업 닫기·일시정지 오픈 차단
        if (UIDragInputGuard.IsAnyUIDragging ||
            UIDragInputGuard.WasDragCanceledThisFrame ||
            (PlayerInputController.HasInstance && PlayerInputController.instance.WasCancelConsumed))
        {
            return;
        }

        // 1순위: 현재 열린 팝업/모달 스택 최상위 패널 닫기
        if (TryHandleTopPopupCancel())
        {
            return;
        }

        // 2순위: 전투 중 이동/타깃 선택 취소 대상이 있거나 동일 프레임에 이미 취소된 경우 일시정지 메뉴를 열지 않음
        if (IsBattleCancelActiveOrConsumedThisFrame())
        {
            return;
        }

        // 3순위: 활성 대화 중이거나 비동기 로딩/월드 입력 차단 상태에서는 일시정지 메뉴를 겹쳐 열지 않음
        if ((DialogueManager.Instance != null && DialogueManager.Instance.IsDialogueActive) ||
            _asyncLoadLockCount > 0 ||
            IsWorldInputBlocked ||
            GameSceneManager.instance == null)
        {
            return;
        }

        // 4순위: 유휴 상태(은신처 / 탐험 / 전투 유휴)에서 ESC 입력 시 일시정지 메뉴 열기
        OpenPauseMenu();
    }

    /// <summary>
    /// 최상위 모달 팝업에게 ESC 취소 입력을 전달합니다.
    /// </summary>
    public void CloseTopPopup()
    {
        TryHandleTopPopupCancel();
    }

    private bool TryHandleTopPopupCancel()
    {
        while (_popupStack.Count > 0)
        {
            UIPanelBase topPanel = _popupStack.Peek();
            if (topPanel == null || !topPanel.gameObject.activeInHierarchy)
            {
                _popupStack.Pop();
                continue;
            }

            if (!topPanel.CanCloseByCancel)
            {
                // 강제 모달(GameOverPanel, CardMasteryUpgradePanel 등)이 최상단에 떠 있을 때는
                // 스택에서 무단 제거하지 않고 ESC 입력을 소비하여 하위로 관통(PauseMenu 중첩 오픈 등)을 차단한다.
                _lastCancelConsumedFrame = Time.frameCount;
                topPanel.OnCancelInput();
                return true;
            }

            _lastCancelConsumedFrame = Time.frameCount;

            // 활성 대화 진행 중에는 ESC로 DialogueUI만 단독 종료되어 대화가 고착되지 않도록 보호합니다.
            if (topPanel is DialogueUI && DialogueManager.Instance != null && DialogueManager.Instance.IsDialogueActive)
            {
                return true;
            }

            topPanel.OnCancelInput();
            return true;
        }

        return false;
    }

    private bool IsBattleCancelActiveOrConsumedThisFrame()
    {
        if (RunManager.instance == null || RunManager.instance.activePlayerController == null)
        {
            return false;
        }

        PlayerBattleController battleController = RunManager.instance.activePlayerController as PlayerBattleController;
        if (battleController == null)
        {
            return false;
        }

        return battleController.HasActiveBattleCancelTarget || battleController.IsBattleCancelConsumedThisFrame;
    }

    /// <summary>
    /// 일시정지/설정 메뉴(PauseMenuPanel)를 Popup 레이어에 엽니다.
    /// </summary>
    public void OpenPauseMenu()
    {
        OpenUI(UIConstants.PANEL_PAUSE_MENU, UILayerType.Popup, true);
    }

    /// <summary>
    /// 캐시된 TopHUDPanel의 표시 모드(은신처 / 던전)를 동기화합니다.
    /// </summary>
    public void SetTopHUDMode(TopHUDDisplayMode mode)
    {
        TopHUDPanel topHud = GetUI<TopHUDPanel>(UIConstants.PANEL_TOP_HUD);
        if (topHud != null)
        {
            topHud.SetDisplayMode(mode);
        }
    }



    #region UI Stack & Caching Lifecycle

    /// <summary>
    /// UI를 열거나 인스턴스를 가져옵니다. 캐시에 존재하면 재사용하고, 없으면 최초 1회 생성합니다.
    /// </summary>
    public GameObject OpenUI(string uiName, UILayerType layerType = UILayerType.Normal, bool startActive = true)
    {
        // 1. 캐시 풀에서 기존 인스턴스 확인 (무할당 재사용)
        if (_cachedPanels.TryGetValue(uiName, out UIPanelBase cachedPanel) && cachedPanel != null)
        {
            if (layerType != UILayerType.Normal)
            {
                cachedPanel.uiLayerType = layerType;
            }

            if (startActive)
            {
                PushActiveUIPanel(cachedPanel);
            }
            return cachedPanel.gameObject;
        }

        // 2. 캐시에 없으면 에셋 캐시에서 프리팹 탐색
        if (AssetCacheManager.instance == null)
        {
            Debug.LogError("[UIManager] AssetCacheManager is null!");
            return null;
        }

        if (!AssetCacheManager.instance.TryGetUI(uiName, out GameObject prefab))
        {
            Debug.LogError($"[UIManager] Failed to find UI prefab in AssetCacheManager cache: {uiName}");
            return null;
        }

        // 프리팹 단계에서 UIPanelBase의 레이어 타입을 먼저 체크합니다.
        UILayerType targetLayerType = layerType;
        if (layerType == UILayerType.Normal && prefab.TryGetComponent<UIPanelBase>(out var panelPrefab))
        {
            targetLayerType = panelPrefab.uiLayerType;
        }

        RectTransform targetLayer = GetLayerTransform(targetLayerType);

        // 생성과 동시에 부모를 명시해 스케일 1,1,1 및 앵커가 프리팹 세팅 그대로 자연스럽게 자리 잡도록 합니다.
        GameObject uiInstance = Instantiate(prefab, targetLayer, false);
        uiInstance.name = uiName;

        if (uiInstance.TryGetComponent<UIPanelBase>(out var panel))
        {
            // 호출자가 명시적으로 Non-Normal 레이어를 요청한 경우 이를 우선 적용하고,
            // 그렇지 않으면 Awake()에서 설정한 레이어(프리팹 기본값보다 우선)를 존중합니다.
            UILayerType resolvedLayerType = layerType != UILayerType.Normal ? layerType : panel.uiLayerType;
            panel.uiLayerType = resolvedLayerType;

            RectTransform resolvedLayerRect = GetLayerTransform(resolvedLayerType);
            if (resolvedLayerRect != null && panel.transform.parent != resolvedLayerRect)
            {
                panel.transform.SetParent(resolvedLayerRect, false);
            }

            _cachedPanels[uiName] = panel;

            if (startActive)
            {
                PushActiveUIPanel(panel);
            }
            else
            {
                uiInstance.SetActive(false);
            }
        }
        else
        {
            if (!startActive)
            {
                uiInstance.SetActive(false);
            }
        }

        return uiInstance;
    }

    public T OpenUI<T>(string uiName, UILayerType layerType = UILayerType.Normal, bool startActive = true) where T : UIPanelBase
    {
        GameObject obj = OpenUI(uiName, layerType, startActive);
        return obj != null ? obj.GetComponent<T>() : null;
    }

    /// <summary>
    /// 지정된 UI 패널이 열려있으면 닫고, 닫혀있거나 생성되지 않았으면 엽니다.
    /// </summary>
    public T ToggleUI<T>(string uiName, UILayerType layerType = UILayerType.Normal, Action<T> onFirstCreated = null) where T : UIPanelBase
    {
        // 1. 이미 캐시된 인스턴스가 있는지 확인
        if (_cachedPanels.TryGetValue(uiName, out UIPanelBase cachedPanel) && cachedPanel != null)
        {
            if (cachedPanel.gameObject.activeSelf)
            {
                CloseUI(cachedPanel);
                return cachedPanel as T;
            }
            else
            {
                PushActiveUIPanel(cachedPanel);
                return cachedPanel as T;
            }
        }

        // 2. 캐시에 없으면 새로 생성하여 열기
        T newPanel = OpenUI<T>(uiName, layerType, true);
        if (newPanel != null && onFirstCreated != null)
        {
            onFirstCreated.Invoke(newPanel);
        }
        return newPanel;
    }

    /// <summary>
    /// 현재 캐시되어 있는 지정된 UI 패널을 가져옵니다.
    /// </summary>
    public T GetUI<T>(string uiName) where T : UIPanelBase
    {
        if (_cachedPanels.TryGetValue(uiName, out UIPanelBase panel) && panel != null)
        {
            return panel as T;
        }
        return null;
    }

    private RectTransform GetLayerTransform(UILayerType layerType)
    {

        switch (layerType)
        {
            case UILayerType.World:
                return _worldLayerRect != null ? _worldLayerRect : (worldUILayer != null ? worldUILayer.transform as RectTransform : null);
            case UILayerType.Normal:
                if (_hudLayerRect != null) return _hudLayerRect;
                if (normalSafeAreaRoot != null) return normalSafeAreaRoot;
                return normalUILayer != null ? normalUILayer.transform as RectTransform : null;
            case UILayerType.Top:
                if (_topLayerRect != null) return _topLayerRect;
                if (topSafeAreaRoot != null) return topSafeAreaRoot;
                return topUILayer != null ? topUILayer.transform as RectTransform : null;
            case UILayerType.Popup:
                if (_popupLayerRect != null) return _popupLayerRect;
                if (popupSafeAreaRoot != null) return popupSafeAreaRoot;
                return popupUILayer != null ? popupUILayer.transform as RectTransform : null;
            default:
                return transform as RectTransform;
        }
    }

    private WorldUIRenderController _worldUIRenderController;
    public WorldUIRenderController WorldUIRender => _worldUIRenderController ??= new WorldUIRenderController(
        getWorldUILayer: () => worldUILayer,
        getWorldDepthUILayer: () => worldDepthUILayer,
        getWorldLayerRect: () => _worldLayerRect,
        getFallbackParent: () => transform,
        logContext: this);

    #region World UI Factory & Lifecycle (WorldUIRenderController 위임)

    /// <summary>
    /// 월드 UI의 호버·타깃팅 강조 상태를 등록합니다. 강조된 UI는 회전 Y-Order 정렬 시 최상단에 배치됩니다.
    /// </summary>
    public void SetWorldUIHighlighted(Component uiComponent, bool highlighted)
        => WorldUIRender.SetWorldUIHighlighted(uiComponent, highlighted);

    /// <summary>
    /// 카메라 회전에 맞춘 수평 전방 벡터(camForwardXZ) 내적 기준으로
    /// WorldUILayer 및 WorldDepthUILayer의 활성 월드 UI를 회전 Y-Order(멀리 있는 유닛 → 가까운 유닛 순)로 정렬합니다.
    /// </summary>
    public void SortWorldUILayersByRotatedDepth(Camera cam)
        => WorldUIRender.SortWorldUILayersByRotatedDepth(cam);

    /// <summary>
    /// 개별 월드 UI의 렌더링 모드를 Overlay(WorldUICamera, 3D 통과) 또는 DepthTest(Main Camera, 3D 깊이 가림)로 전환합니다.
    /// </summary>
    public void SetWorldUIOverlay(Component uiComponent, bool useOverlay)
        => WorldUIRender.SetWorldUIOverlay(uiComponent, useOverlay);

    public static void SetLayerRecursively(GameObject obj, int newLayer)
        => WorldUIRenderController.SetLayerRecursively(obj, newLayer);

    /// <summary>
    /// 월드 UI 레이어에 지정한 프리팹을 생성하고 공통 설정(레이어, 스케일, 추적 타깃, 활성 목록 등록)을 적용합니다.
    /// </summary>
    public T CreateWorldUI<T>(string prefabKey, Transform target, Vector3 offset) where T : Component
        => WorldUIRender.CreateWorldUI<T>(prefabKey, target, offset);

    public CharacterStatusBarUI CreateStatusBarUI(Transform target, Vector3 offset)
    {
        return CreateWorldUI<CharacterStatusBarUI>(UIConstants.PREFAB_CHARACTER_STATUS_BAR, target, offset);
    }

    /// <summary>
    /// 캐릭터의 머리 위 이펙트 목록(CharacterEffectListUI)을 World UI Layer 하위에 생성하여 반환합니다.
    /// </summary>
    public CharacterEffectListUI CreateEffectListUI(Transform target, Vector3 offset)
    {
        return CreateWorldUI<CharacterEffectListUI>(UIConstants.PREFAB_CHARACTER_EFFECT_LIST, target, offset);
    }

    /// <summary>
    /// 적 캐릭터의 머리 위 행동 예고 UI(CharacterIntentUI)를 World UI Layer 하위에 생성하여 반환합니다.
    /// </summary>
    public CharacterIntentUI CreateIntentUI(Transform target, Vector3 offset)
    {
        return CreateWorldUI<CharacterIntentUI>(UIConstants.PREFAB_CHARACTER_INTENT, target, offset);
    }

    /// <summary>
    /// 지정된 월드 UI 컴포넌트를 관리 목록에서 제거하고 안전하게 파괴합니다.
    /// </summary>
    public void ReleaseWorldUI(Component uiComponent)
        => WorldUIRender.ReleaseWorldUI(uiComponent);

    /// <summary>
    /// World UI Layer에 생성된 모든 월드 공간 UI 객체를 제거합니다.
    /// </summary>
    public void ClearWorldUILayer()
        => WorldUIRender.ClearWorldUILayer();

    #endregion

    /// <summary>
    /// UI 패널을 활성화하고 모달 스택에 등록합니다.
    /// </summary>
    public void PushActiveUIPanel(UIPanelBase panel)
    {
        if (panel == null) return;

        RectTransform targetLayer = GetLayerTransform(panel.uiLayerType);
        if (targetLayer != null && panel.transform.parent != targetLayer)
        {
            panel.transform.SetParent(targetLayer, false);
        }

        panel.transform.SetAsLastSibling();

        // Normal 또는 Popup 레이어이면서 입력을 차단하거나 닫기 가능(또는 활성 대화창)인 패널을 모달 스택으로 관리
        if ((panel.uiLayerType == UILayerType.Normal || panel.uiLayerType == UILayerType.Popup) &&
            (panel.blockWorldInput || panel.CanCloseByCancel || panel is DialogueUI))
        {
            if (_popupStack.Contains(panel))
            {
                RemovePanelFromStack(panel);
            }
            _popupStack.Push(panel);
            Debug.Log($"[UIManager] Pushed Modal Popup: {panel.name}. Stack Count: {_popupStack.Count}");
        }

        panel.gameObject.SetActive(true);
        panel.OnOpen();

        EvaluateWorldInputLock();
        OnModalStackChanged?.Invoke();
    }

    public void PushActiveUIPanel(GameObject newObject)
    {
        if (newObject != null && newObject.TryGetComponent<UIPanelBase>(out var panel))
        {
            PushActiveUIPanel(panel);
        }
        else if (newObject != null)
        {
            newObject.SetActive(true);
            newObject.transform.SetAsLastSibling();
        }
    }

    /// <summary>
    /// 지정된 패널을 닫고 모달 스택에서 제거하며, 정책에 따라 비활성화하거나 파괴합니다.
    /// </summary>
    public void CloseUI(UIPanelBase panel)
    {
        if (panel == null) return;

        RemovePanelFromStack(panel);
        panel.OnClose();

        if (panel.DestroyOnClose)
        {
            string panelName = panel.name;
            _cachedPanels.Remove(panelName);
            if (Application.isPlaying)
            {
                Destroy(panel.gameObject);
            }
            else
            {
                DestroyImmediate(panel.gameObject);
            }
            Debug.Log($"[UIManager] Destroyed 1-time panel: {panelName}. Stack Count: {_popupStack.Count}");
        }
        else
        {
            panel.gameObject.SetActive(false);
            Debug.Log($"[UIManager] Deactivated reusable panel: {panel.name}. Stack Count: {_popupStack.Count}");
        }

        EvaluateWorldInputLock();
        OnModalStackChanged?.Invoke();
    }

    public void CloseUI(GameObject targetObject)
    {
        if (targetObject != null && targetObject.TryGetComponent<UIPanelBase>(out var panel))
        {
            CloseUI(panel);
        }
        else if (targetObject != null)
        {
            targetObject.SetActive(false);
        }
    }

    /// <summary>
    /// UI 이름으로 패널을 찾아 닫습니다.
    /// </summary>
    public void CloseUI(string uiName)
    {
        if (_cachedPanels.TryGetValue(uiName, out UIPanelBase panel) && panel != null)
        {
            CloseUI(panel);
        }
    }

    /// <summary>
    /// 특정 패널을 모달 스택 및 캐시 풀에서 완전히 제거하고 파괴합니다.
    /// </summary>
    public void DestroyUI(string uiName)
    {
        if (_cachedPanels.TryGetValue(uiName, out UIPanelBase panel))
        {
            _cachedPanels.Remove(uiName);
            if (panel != null)
            {
                RemovePanelFromStack(panel);
                panel.OnClose();
                if (panel.gameObject != null)
                {
                    if (Application.isPlaying)
                    {
                        Destroy(panel.gameObject);
                    }
                    else
                    {
                        DestroyImmediate(panel.gameObject);
                    }
                }
            }
            EvaluateWorldInputLock();
            OnModalStackChanged?.Invoke();
        }
    }

    private void RemovePanelFromStack(UIPanelBase targetPanel)
    {
        if (_popupStack.Count == 0 || targetPanel == null) return;

        if (_popupStack.Peek() == targetPanel)
        {
            _popupStack.Pop();
        }
        else
        {
            Stack<UIPanelBase> tempStack = new Stack<UIPanelBase>();
            while (_popupStack.Count > 0)
            {
                UIPanelBase current = _popupStack.Pop();
                if (current == targetPanel) break;
                tempStack.Push(current);
            }
            while (tempStack.Count > 0)
            {
                _popupStack.Push(tempStack.Pop());
            }
        }
    }

    /// <summary>
    /// 모달 팝업 스택 상태에 따라 배경 월드 입력을 100% 안전하게 동기화합니다.
    /// </summary>
    private void EvaluateWorldInputLock()
    {
        bool shouldBlock = this != null && IsWorldInputBlocked;
        if (shouldBlock)
        {
            if (PlayerInputController.instance != null)
            {
                PlayerInputController.instance.IsWorldInputBlocked = true;
            }
        }
        else if (PlayerInputController.HasInstance)
        {
            PlayerInputController.instance.IsWorldInputBlocked = false;
        }
    }

    #endregion
    #region 카드 범위확인 UI (GameMap으로 위임)

    private Vector2Int GetPlayerOriginCoord()
    {
        if (GameMap.current != null && GameSceneManager.instance != null && GameSceneManager.instance.player != null)
        {
            return GameMap.current.GetCharacterCoordinate(GameSceneManager.instance.player.character);
        }
        return Vector2Int.zero;
    }

    /// <summary>
    /// 카드 데이터의 효과 범위를 표시합니다. 실제 타일맵 제어는 World 계층인 GameMap.current가 전담합니다.
    /// </summary>
    public void UpdateEffectAreaUI(CardData newCardData)
    {
        UpdateEffectAreaUI(GetPlayerOriginCoord(), newCardData);
    }

    public void UpdateEffectAreaUI(Vector2Int originCoord, CardData newCardData)
    {
        if (GameMap.current != null)
        {
            GameMap.current.UpdateEffectArea(originCoord, newCardData);
        }
    }

    public void UpdateEffectAreaUI(Card card)
    {
        UpdateEffectAreaUI(GetPlayerOriginCoord(), card);
    }

    public void UpdateEffectAreaUI(Vector2Int originCoord, Card card)
    {
        if (GameMap.current != null)
        {
            GameMap.current.UpdateEffectArea(originCoord, card);
        }
    }

    public void ClearEffectAreaTiles()
    {
        if (GameMap.current != null)
        {
            GameMap.current.ClearEffectAreaTiles();
        }
    }

    #endregion


    /// <summary>
    /// 스테이지 리셋 시 활성화된 ExploreMap을 정리합니다.
    /// </summary>
    public void DestroyExploreMap()
    {
        DestroyUI(UIConstants.PANEL_EXPLORE_MAP);
        Debug.Log("[UIManager] Existing ExploreMap instance destroyed for stage reset.");
    }

    #region Async UI & Dialog Support
    /// <summary>
    /// UI 프리팹을 비동기로 로드하여 인스턴스화하고 모달 스택에 등록합니다.
    /// 로드 실패·취소 시에도 try-finally를 통해 _asyncLoadLockCount 입력 잠금이 안전 복구됩니다.
    /// </summary>
    public async UniTask<T> OpenUIAsync<T>(string uiName, UILayerType layerType = UILayerType.Normal, bool blockWorldInput = true, CancellationToken cancellationToken = default) where T : UIPanelBase
    {
        cancellationToken.ThrowIfCancellationRequested();

        // 1. 캐시 풀에서 기존 인스턴스 확인 (무할당 재사용)
        if (_cachedPanels.TryGetValue(uiName, out UIPanelBase cachedPanel) && cachedPanel != null)
        {
            cachedPanel.blockWorldInput = blockWorldInput;
            if (layerType != UILayerType.Normal)
            {
                cachedPanel.uiLayerType = layerType;
            }
            PushActiveUIPanel(cachedPanel);
            return cachedPanel as T;
        }

        CancellationToken destroyToken = this.GetCancellationTokenOnDestroy();
        CancellationTokenSource linkedCts = null;
        CancellationToken effectiveToken = destroyToken;
        if (cancellationToken.CanBeCanceled)
        {
            linkedCts = CancellationTokenSource.CreateLinkedTokenSource(destroyToken, cancellationToken);
            effectiveToken = linkedCts.Token;
        }

        bool acquiredPreLock = false;
        try
        {
            // 2. 에셋 비동기 로딩을 시작하기 전에 '선제적'으로 터치 입력 차단
            if (blockWorldInput)
            {
                _asyncLoadLockCount++;
                acquiredPreLock = true;
                EvaluateWorldInputLock();
                OnModalStackChanged?.Invoke();
            }

            if (AssetCacheManager.instance == null)
            {
                Debug.LogError($"[UIManager] AssetCacheManager is null while loading UI async: {uiName}");
                return null;
            }

            // 3. 비동기 에셋 캐시 획득 및 인스턴스화
            GameObject prefab = await AssetCacheManager.instance.GetUIAsync(uiName, effectiveToken);
            effectiveToken.ThrowIfCancellationRequested();

            if (this == null)
            {
                return null;
            }

            if (prefab == null)
            {
                Debug.LogError($"[UIManager] Failed to load UI async: {uiName}");
                return null;
            }

            // 동시 비동기 요청으로 대기 도중 이미 캐시에 생성된 경우 재사용
            if (_cachedPanels.TryGetValue(uiName, out UIPanelBase racedPanel) && racedPanel != null)
            {
                racedPanel.blockWorldInput = blockWorldInput;
                if (layerType != UILayerType.Normal)
                {
                    racedPanel.uiLayerType = layerType;
                }
                PushActiveUIPanel(racedPanel);
                return racedPanel as T;
            }

            UILayerType targetLayerType = layerType;
            if (layerType == UILayerType.Normal && prefab.TryGetComponent<UIPanelBase>(out var panelPrefab))
            {
                targetLayerType = panelPrefab.uiLayerType;
            }

            RectTransform targetLayer = GetLayerTransform(targetLayerType);
            GameObject uiInstance = Instantiate(prefab, targetLayer, false);
            uiInstance.name = uiName;

            T panel = uiInstance.GetComponent<T>();
            if (panel != null)
            {
                panel.blockWorldInput = blockWorldInput;
                UILayerType resolvedLayerType = layerType != UILayerType.Normal ? layerType : panel.uiLayerType;
                panel.uiLayerType = resolvedLayerType;

                RectTransform resolvedLayerRect = GetLayerTransform(resolvedLayerType);
                if (resolvedLayerRect != null && panel.transform.parent != resolvedLayerRect)
                {
                    panel.transform.SetParent(resolvedLayerRect, false);
                }

                _cachedPanels[uiName] = panel;
                PushActiveUIPanel(panel);
            }
            else if (uiInstance != null)
            {
                PushActiveUIPanel(uiInstance);
            }

            return panel;
        }
        finally
        {
            // 선제 락을 예외/취소 여부와 무관하게 안전 해제합니다.
            if (acquiredPreLock)
            {
                _asyncLoadLockCount = Mathf.Max(0, _asyncLoadLockCount - 1);
                EvaluateWorldInputLock();
                OnModalStackChanged?.Invoke();
            }

            if (linkedCts != null)
            {
                linkedCts.Dispose();
            }
        }
    }

    public void ShowConfirmDialog(string title, string message, Action onConfirm, Action onCancel)
    {
        ShowConfirmDialog(title, message, onConfirm, onCancel, "확인", "취소");
    }

    public void ShowConfirmDialog(string title, string message, Action onConfirm, Action onCancel, string confirmLabel, string cancelLabel)
    {
        // 팝업 레이어(popupUILayer)에 띄우도록 설정
        GameObject dialogObj = OpenUI(UIConstants.PANEL_CONFIRM_DIALOG, UILayerType.Popup, true);
        if (dialogObj != null)
        {
            UIDialogPanel dialogPanel = dialogObj.GetComponent<UIDialogPanel>();
            if (dialogPanel != null)
            {
                dialogPanel.Setup(title, message, onConfirm, onCancel, confirmLabel, cancelLabel);
            }
            else
            {
                Debug.LogError("[UIManager] ConfirmDialog prefab does not have UIDialogPanel component!");
            }
        }
        else
        {
            Debug.LogError($"[UIManager] ConfirmDialog 프리팹('{UIConstants.PANEL_CONFIRM_DIALOG}')을 캐시에서 찾을 수 없어 다이얼로그를 표시하지 못했습니다.");
        }
    }

    private BattleUIPanel _activeBattleUI;
    private BattleTimelinePanel _activeTimelineUI;
    private BattleSideUnitHUDPanel _activeSideUnitHUD;

    /// <summary>
    /// 전투 시작 시 BattleUIPanel, BattleTimelinePanel, BattleSideUnitHUDPanel을 열고 바인딩하는 L3 브릿지입니다.
    /// </summary>
    public void OpenBattleHUD(Player player, PlayerBattleController controller, BattleManager battleManager)
    {
        _activeBattleUI = GetOrSpawnBattleUI();
        if (_activeBattleUI != null)
        {
            _activeBattleUI.BindPlayer(player, controller);
            _activeBattleUI.SetTurnActive(false);
        }

        _activeTimelineUI = GetOrSpawnBattleTimelineUI();
        if (_activeTimelineUI != null)
        {
            _activeTimelineUI.BindBattle(battleManager);
            _activeTimelineUI.Open();
        }

        _activeSideUnitHUD = GetOrSpawnBattleSideUnitHUD();
        if (_activeSideUnitHUD != null)
        {
            _activeSideUnitHUD.BindBattle(battleManager);
            _activeSideUnitHUD.Open();
        }
    }

    /// <summary>
    /// 테스트 또는 외부에서 이미 생성된 전투 HUD 패널을 활성 전투 HUD로 등록합니다.
    /// </summary>
    public void RegisterActiveBattleHUD(BattleUIPanel battleUI, BattleTimelinePanel timelineUI = null, BattleSideUnitHUDPanel sideUnitHUD = null)
    {
        _activeBattleUI = battleUI;
        _activeTimelineUI = timelineUI;
        _activeSideUnitHUD = sideUnitHUD;
    }

    /// <summary>
    /// 전투 종료 시 활성화된 모든 전투 HUD 패널을 언바인딩하고 닫는 L3 브릿지입니다.
    /// </summary>
    public void CloseBattleHUD()
    {
        if (_activeBattleUI != null)
        {
            _activeBattleUI.SetTurnActive(false);
            _activeBattleUI.BindPlayer(null, null);
            _activeBattleUI.Close();
            _activeBattleUI = null;
        }

        if (_activeTimelineUI != null)
        {
            _activeTimelineUI.BindBattle(null);
            _activeTimelineUI.Close();
            _activeTimelineUI = null;
        }

        if (_activeSideUnitHUD != null)
        {
            _activeSideUnitHUD.BindBattle(null);
            _activeSideUnitHUD.Close();
            _activeSideUnitHUD = null;
        }
    }

    public BattleUIPanel GetOrSpawnBattleUI()
    {
        GameObject spawned = OpenUI(UIConstants.PANEL_BATTLE_UI, UILayerType.Top, true);
        return spawned != null ? spawned.GetComponent<BattleUIPanel>() : null;
    }

    public BattleTimelinePanel GetOrSpawnBattleTimelineUI()
    {
        return OpenUI<BattleTimelinePanel>(UIConstants.PANEL_BATTLE_TIMELINE, UILayerType.Top, false);
    }

    public BattleSideUnitHUDPanel GetOrSpawnBattleSideUnitHUD()
    {
        return OpenUI<BattleSideUnitHUDPanel>(UIConstants.PANEL_BATTLE_SIDE_UNIT_HUD, UILayerType.Top, false);
    }
    #endregion
}
