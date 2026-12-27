using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// 월드 UI 풀 반납 전 내부 상태(바인딩·미리보기·이펙트·인텐트 등)를 초기화하는 인터페이스입니다.
/// </summary>
public interface IWorldUIPoolable
{
    void ResetForPool();
}

/// <summary>
/// 월드 공간 UI(WorldUILayer / WorldDepthUILayer)의 생성·해제, URP 장애물 깊이 초기화 패스 주입,
/// Overlay/DepthTest 레이어 전환 및 카메라 회전 기반 Y-Order 깊이 정렬을 전담하는 컨트롤러입니다.
/// </summary>
public sealed class WorldUIRenderController : IDisposable
{
    private struct WorldUISortMeta
    {
        public Component component;
        public IWorldFollowUI followUI;
        public int typeOrder;
    }

    private struct WorldUISortEntry
    {
        public Transform child;
        public float rotatedDepth;
        public int typeOrder;
        public bool isHighlighted;
        public int originalIndex;
    }

    private const int MaxPoolPerPrefabKey = 24;
    private static readonly Comparison<WorldUISortEntry> WorldUISortComparison = CompareWorldUISortEntries;

    private readonly Func<Canvas> _getWorldUILayer;
    private readonly Func<Canvas> _getWorldDepthUILayer;
    private readonly Func<RectTransform> _getWorldLayerRect;
    private readonly Func<Transform> _getFallbackParent;
    private readonly UnityEngine.Object _logContext;

    private readonly List<Component> _activeWorldUIs = new List<Component>();
    private readonly Dictionary<Transform, WorldUISortMeta> _worldUIMetaByTransform = new Dictionary<Transform, WorldUISortMeta>();
    private readonly HashSet<Component> _highlightedWorldUIs = new HashSet<Component>();
    private readonly List<WorldUISortEntry> _worldUISortBuffer = new List<WorldUISortEntry>(32);
    private readonly Dictionary<string, Stack<Component>> _worldUIPools = new Dictionary<string, Stack<Component>>(8, StringComparer.Ordinal);
    private readonly Dictionary<Component, string> _worldUIPrefabKeys = new Dictionary<Component, string>(32);
    private readonly HashSet<Transform> _pooledTransforms = new HashSet<Transform>();
    private Camera _cachedRenderCamera;
    private UniversalAdditionalCameraData _cachedRenderCameraData;

    private Canvas _resolvedWorldDepthUILayer;
    private ObstacleDepthClearRenderPass _obstacleDepthClearPass;
    private int _cachedWorldUiLayer = -1;
    private int _cachedWorldDepthLayer = -1;

    public event Action OnWorldUILayerCleared;
    public event Action<Component> OnWorldUIReleased;

    public int ActiveCount => _activeWorldUIs.Count;
    public int PooledCount
    {
        get
        {
            int total = 0;
            foreach (var kvp in _worldUIPools)
            {
                if (kvp.Value != null) total += kvp.Value.Count;
            }
            return total;
        }
    }

    public WorldUIRenderController(
        Func<Canvas> getWorldUILayer,
        Func<Canvas> getWorldDepthUILayer,
        Func<RectTransform> getWorldLayerRect,
        Func<Transform> getFallbackParent,
        UnityEngine.Object logContext)
    {
        _getWorldUILayer = getWorldUILayer;
        _getWorldDepthUILayer = getWorldDepthUILayer;
        _getWorldLayerRect = getWorldLayerRect;
        _getFallbackParent = getFallbackParent;
        _logContext = logContext;
    }

    public void Enable()
    {
        RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
        RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
    }

    public void Disable()
    {
        RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
    }

    public void Dispose()
    {
        Disable();
        if (_obstacleDepthClearPass != null)
        {
            _obstacleDepthClearPass.Dispose();
            _obstacleDepthClearPass = null;
        }
        _activeWorldUIs.Clear();
        _worldUIMetaByTransform.Clear();
        _highlightedWorldUIs.Clear();
        DestroyAllPooledWorldUIs();
        _cachedRenderCamera = null;
        _cachedRenderCameraData = null;

        Action clearedHandlers = OnWorldUILayerCleared;
        OnWorldUILayerCleared = null;
        OnWorldUIReleased = null;
        clearedHandlers?.Invoke();
    }

    /// <summary>
    /// 지정된 월드 UI 컴포넌트가 현재 비활성 풀에 반납되어 대기 중인 상태인지 확인합니다.
    /// </summary>
    public bool IsPooled(Component uiComponent)
    {
        return uiComponent != null && uiComponent.transform != null && _pooledTransforms.Contains(uiComponent.transform);
    }

    /// <summary>
    /// 테스트 또는 외부 생성 월드 UI의 정렬 메타데이터를 등록합니다.
    /// </summary>
    public void RegisterWorldUIMeta(Component uiComponent, int typeOrder)
    {
        if (uiComponent == null || uiComponent.transform == null)
        {
            return;
        }

        _worldUIMetaByTransform[uiComponent.transform] = new WorldUISortMeta
        {
            component = uiComponent,
            followUI = uiComponent as IWorldFollowUI,
            typeOrder = typeOrder
        };
    }

    public void RegisterManagedWorldUI(Component uiComponent, string prefabKey)
    {
        if (uiComponent == null || uiComponent.transform == null || string.IsNullOrEmpty(prefabKey))
        {
            return;
        }

        _worldUIPrefabKeys[uiComponent] = prefabKey;
        RegisterWorldUIMeta(uiComponent, ResolveWorldUITypeOrder(uiComponent));
        if (!_activeWorldUIs.Contains(uiComponent))
        {
            _activeWorldUIs.Add(uiComponent);
        }
    }

    private void OnBeginCameraRendering(ScriptableRenderContext context, Camera cam)
    {
        if (cam == null || (cam.cameraType != CameraType.Game && cam.cameraType != CameraType.SceneView))
        {
            return;
        }

        if (!HasActiveDepthWorldUI())
        {
            return;
        }

        if (_cachedRenderCamera != cam || _cachedRenderCameraData == null)
        {
            _cachedRenderCamera = cam;
            _cachedRenderCameraData = cam.GetUniversalAdditionalCameraData();
        }
        UniversalAdditionalCameraData cameraData = _cachedRenderCameraData;
        if (cameraData == null || cameraData.renderType != CameraRenderType.Base || cameraData.scriptableRenderer == null)
        {
            return;
        }

        if (_obstacleDepthClearPass == null)
        {
            _obstacleDepthClearPass = new ObstacleDepthClearRenderPass();
        }

        if (_obstacleDepthClearPass.IsReady)
        {
            cameraData.scriptableRenderer.EnqueuePass(_obstacleDepthClearPass);
        }
    }

    private bool HasActiveDepthWorldUI()
    {
        Canvas depthCanvas = _resolvedWorldDepthUILayer != null ? _resolvedWorldDepthUILayer : _getWorldDepthUILayer();
        if (depthCanvas == null)
        {
            return false;
        }

        Transform depthParent = depthCanvas.transform;
        int childCount = depthParent.childCount;
        for (int i = 0; i < childCount; i++)
        {
            Transform child = depthParent.GetChild(i);
            if (child != null && child.gameObject.activeInHierarchy)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 월드 UI의 호버·타깃팅 강조 상태를 등록합니다. 강조된 UI는 회전 Y-Order 정렬 시 최상단에 배치됩니다.
    /// </summary>
    public void SetWorldUIHighlighted(Component uiComponent, bool highlighted)
    {
        if (uiComponent == null)
        {
            return;
        }

        if (highlighted)
        {
            _highlightedWorldUIs.Add(uiComponent);
        }
        else
        {
            _highlightedWorldUIs.Remove(uiComponent);
        }
    }

    /// <summary>
    /// 카메라 회전에 맞춘 수평 전방 벡터(camForwardXZ) 내적 기준으로
    /// WorldUILayer 및 WorldDepthUILayer의 활성 월드 UI를 회전 Y-Order(멀리 있는 유닛 → 가까운 유닛 순)로 정렬합니다.
    /// 실제 순서 변경이 발생한 경우에만 SetSiblingIndex를 호출하여 정지 상태의 캔버스 리빌드를 방지합니다.
    /// </summary>
    public void SortWorldUILayersByRotatedDepth(Camera cam)
    {
        if (cam == null)
        {
            return;
        }

        Vector3 camForward = cam.transform.forward;
        Vector3 sortAxis = new Vector3(camForward.x, 0f, camForward.z);
        if (sortAxis.sqrMagnitude < 0.0001f)
        {
            sortAxis = camForward;
        }
        else
        {
            sortAxis.Normalize();
        }

        Canvas worldUILayer = _getWorldUILayer();
        if (worldUILayer != null)
        {
            SortLayerChildrenByRotatedDepth(worldUILayer.transform, sortAxis);
        }

        Canvas depthLayer = _resolvedWorldDepthUILayer != null ? _resolvedWorldDepthUILayer : _getWorldDepthUILayer();
        if (depthLayer != null)
        {
            SortLayerChildrenByRotatedDepth(depthLayer.transform, sortAxis);
        }
    }

    private void SortLayerChildrenByRotatedDepth(Transform layerTransform, Vector3 sortAxis)
    {
        if (layerTransform == null)
        {
            return;
        }

        int childCount = layerTransform.childCount;
        if (childCount <= 1)
        {
            return;
        }

        _worldUISortBuffer.Clear();
        for (int i = 0; i < childCount; i++)
        {
            Transform child = layerTransform.GetChild(i);
            if (child == null || !child.gameObject.activeSelf || _pooledTransforms.Contains(child))
            {
                continue;
            }

            Vector3 refPos = child.position;
            int typeOrder = 1;
            bool isHighlighted = false;

            if (_worldUIMetaByTransform.TryGetValue(child, out WorldUISortMeta meta))
            {
                if (meta.followUI != null && meta.followUI.TargetTransform != null)
                {
                    refPos = meta.followUI.TargetTransform.position;
                }
                typeOrder = meta.typeOrder;
                isHighlighted = meta.component != null && _highlightedWorldUIs.Contains(meta.component);
            }

            _worldUISortBuffer.Add(new WorldUISortEntry
            {
                child = child,
                rotatedDepth = Vector3.Dot(refPos, sortAxis),
                typeOrder = typeOrder,
                isHighlighted = isHighlighted,
                originalIndex = i
            });
        }

        if (_worldUISortBuffer.Count <= 1)
        {
            return;
        }

        _worldUISortBuffer.Sort(WorldUISortComparison);

        for (int i = 0; i < _worldUISortBuffer.Count; i++)
        {
            Transform child = _worldUISortBuffer[i].child;
            if (child != null && child.GetSiblingIndex() != i)
            {
                child.SetSiblingIndex(i);
            }
        }
    }

    private static int CompareWorldUISortEntries(WorldUISortEntry a, WorldUISortEntry b)
    {
        if (a.isHighlighted != b.isHighlighted)
        {
            return a.isHighlighted ? 1 : -1;
        }

        // 내림차순: 카메라 수평 전방 벡터 방향(화면 위쪽/먼 유닛)이 먼저, 가까운 유닛이 나중에 그려짐
        const float depthEpsilon = 0.0005f;
        float depthDiff = b.rotatedDepth - a.rotatedDepth;
        if (depthDiff > depthEpsilon) return 1;
        if (depthDiff < -depthEpsilon) return -1;

        int typeCmp = a.typeOrder.CompareTo(b.typeOrder);
        if (typeCmp != 0)
        {
            return typeCmp;
        }

        return a.originalIndex.CompareTo(b.originalIndex);
    }

    private static int ResolveWorldUITypeOrder(Component uiComponent)
    {
        if (uiComponent is CharacterEffectListUI) return 0;
        if (uiComponent is CharacterStatusBarUI) return 1;
        if (uiComponent is CharacterIntentUI) return 2;
        return 1;
    }

    private int GetWorldUIOverlayLayer()
    {
        if (_cachedWorldUiLayer < 0)
        {
            _cachedWorldUiLayer = LayerMask.NameToLayer("WorldUI");
        }
        return _cachedWorldUiLayer;
    }

    private int GetWorldUIDepthLayer()
    {
        if (_cachedWorldDepthLayer < 0)
        {
            _cachedWorldDepthLayer = LayerMask.NameToLayer(ObstacleDepthClearRenderPass.WorldDepthUILayerName);
            if (_cachedWorldDepthLayer < 0)
            {
                _cachedWorldDepthLayer = LayerMask.NameToLayer("UI");
            }
            if (_cachedWorldDepthLayer < 0)
            {
                _cachedWorldDepthLayer = 0;
            }
        }
        return _cachedWorldDepthLayer;
    }

    /// <summary>
    /// 3D 깊이 테스트(Main Camera)를 적용받는 월드 공간 UI 전용 캔버스를 지연 확보합니다.
    /// UGUI는 가장 가까운 상위 Canvas의 레이어로 배치를 렌더링하므로, Overlay용 worldUILayer와 분리해 관리합니다.
    /// </summary>
    private Canvas EnsureWorldDepthUILayer()
    {
        if (_resolvedWorldDepthUILayer != null)
        {
            return _resolvedWorldDepthUILayer;
        }

        Canvas serializedDepthLayer = _getWorldDepthUILayer();
        if (serializedDepthLayer != null)
        {
            _resolvedWorldDepthUILayer = serializedDepthLayer;
            return _resolvedWorldDepthUILayer;
        }

        Debug.LogError("[WorldUIRenderController] worldDepthUILayer가 바인딩되지 않았습니다! UIManager.prefab 설정을 확인하세요.", _logContext);
        return null;
    }

    /// <summary>
    /// 개별 월드 UI의 렌더링 모드를 Overlay(WorldUICamera, 3D 통과) 또는 DepthTest(Main Camera, 3D 깊이 가림)로 전환합니다.
    /// </summary>
    public void SetWorldUIOverlay(Component uiComponent, bool useOverlay)
    {
        if (uiComponent == null || uiComponent.gameObject == null)
        {
            return;
        }

        Canvas worldUILayer = _getWorldUILayer();
        Canvas depthLayer = useOverlay ? null : EnsureWorldDepthUILayer();
        Transform targetParent = useOverlay
            ? (worldUILayer != null ? worldUILayer.transform : null)
            : (depthLayer != null ? depthLayer.transform : null);

        int targetLayer = useOverlay ? GetWorldUIOverlayLayer() : GetWorldUIDepthLayer();

        if (targetParent != null && uiComponent.transform.parent != targetParent)
        {
            uiComponent.transform.SetParent(targetParent, worldPositionStays: true);
            uiComponent.transform.localScale = Vector3.one;
        }

        if (targetLayer >= 0 && uiComponent.gameObject.layer != targetLayer)
        {
            SetLayerRecursively(uiComponent.gameObject, targetLayer);
        }

        if (useOverlay)
        {
            uiComponent.transform.SetAsLastSibling();
        }
    }

    public static void SetLayerRecursively(GameObject obj, int newLayer)
    {
        if (obj == null || newLayer < 0) return;
        obj.layer = newLayer;
        Transform t = obj.transform;
        int childCount = t.childCount;
        for (int i = 0; i < childCount; i++)
        {
            Transform child = t.GetChild(i);
            if (child != null)
            {
                SetLayerRecursively(child.gameObject, newLayer);
            }
        }
    }

    /// <summary>
    /// 월드 UI 레이어에 지정한 프리팹을 풀에서 재사용하거나 생성하고 공통 설정을 적용합니다.
    /// </summary>
    public T CreateWorldUI<T>(string prefabKey, Transform target, Vector3 offset) where T : Component
    {
        if (string.IsNullOrEmpty(prefabKey))
        {
            Debug.LogError("[WorldUIRenderController] CreateWorldUI에 전달된 prefabKey가 비어 있습니다.");
            return null;
        }

        RectTransform worldLayerRect = _getWorldLayerRect();
        Canvas worldUILayer = _getWorldUILayer();
        Transform parentTransform = (worldLayerRect != null)
            ? worldLayerRect
            : ((worldUILayer != null) ? worldUILayer.transform : _getFallbackParent());

        T uiComponent = TryDequeuePooledWorldUI<T>(prefabKey);
        GameObject go;
        if (uiComponent != null)
        {
            go = uiComponent.gameObject;
            _pooledTransforms.Remove(go.transform);
            if (go.transform.parent != parentTransform)
            {
                go.transform.SetParent(parentTransform, false);
            }
            go.SetActive(true);
        }
        else
        {
            GameObject prefab = null;
            if (AssetCacheManager.instance != null)
            {
                AssetCacheManager.instance.TryGetUI(prefabKey, out prefab);
            }

            if (prefab == null)
            {
                Debug.LogError($"[WorldUIRenderController] 필수 프리팹({prefabKey})이 AssetCacheManager에 로드되지 않았습니다.");
                return null;
            }

            go = UnityEngine.Object.Instantiate(prefab, parentTransform);
            uiComponent = go.GetComponent<T>();
            if (uiComponent == null)
            {
                Debug.LogError($"[WorldUIRenderController] 프리팹({prefabKey})에 {typeof(T).Name} 컴포넌트가 누락되어 있습니다!");
                UnityEngine.Object.Destroy(go);
                return null;
            }
            _worldUIPrefabKeys[uiComponent] = prefabKey;
        }

        string targetName = target != null ? target.name : "Target";
        go.name = $"{typeof(T).Name}_{targetName}";
        int overlayLayer = GetWorldUIOverlayLayer();
        if (go.layer != overlayLayer)
        {
            SetLayerRecursively(go, overlayLayer);
        }

        // World Space 캔버스의 scale이 0.01f이므로 자식 UI의 기본 scale을 (1, 1, 1)로 보장합니다.
        uiComponent.transform.localScale = Vector3.one;
        IWorldFollowUI followUI = uiComponent as IWorldFollowUI;
        if (followUI != null)
        {
            followUI.SetTarget(target, offset);
        }

        _worldUIMetaByTransform[go.transform] = new WorldUISortMeta
        {
            component = uiComponent,
            followUI = followUI,
            typeOrder = ResolveWorldUITypeOrder(uiComponent)
        };

        if (!_activeWorldUIs.Contains(uiComponent))
        {
            _activeWorldUIs.Add(uiComponent);
        }
        return uiComponent;
    }

    private T TryDequeuePooledWorldUI<T>(string prefabKey) where T : Component
    {
        if (!_worldUIPools.TryGetValue(prefabKey, out Stack<Component> pool) || pool == null)
        {
            return null;
        }

        while (pool.Count > 0)
        {
            Component candidate = pool.Pop();
            if (candidate != null && candidate.gameObject != null)
            {
                T typed = candidate as T;
                if (typed != null)
                {
                    if (_activeWorldUIs.Contains(candidate))
                    {
                        continue;
                    }
                    return typed;
                }
                _worldUIPrefabKeys.Remove(candidate);
                _pooledTransforms.Remove(candidate.transform);
                DestroyGameObjectSafe(candidate.gameObject);
            }
        }
        return null;
    }

    private void ReturnToPoolOrDestroy(Component uiComponent)
    {
        if (uiComponent == null || uiComponent.gameObject == null) return;

        // 이미 풀에 반납된 인스턴스의 중복 반환을 차단하여 스택 오염 방지
        if (_pooledTransforms.Contains(uiComponent.transform))
        {
            return;
        }

        if (_worldUIPrefabKeys.TryGetValue(uiComponent, out string prefabKey))
        {
            if (!_worldUIPools.TryGetValue(prefabKey, out Stack<Component> pool))
            {
                pool = new Stack<Component>(8);
                _worldUIPools[prefabKey] = pool;
            }

            if (pool.Count < MaxPoolPerPrefabKey)
            {
                if (uiComponent is IWorldUIPoolable poolable)
                {
                    poolable.ResetForPool();
                }
                else if (uiComponent is IWorldFollowUI followUI)
                {
                    followUI.SetTarget(null, null);
                }
                uiComponent.gameObject.SetActive(false);
                _pooledTransforms.Add(uiComponent.transform);
                pool.Push(uiComponent);
                return;
            }
        }

        if (uiComponent is IWorldUIPoolable destroyPoolable)
        {
            destroyPoolable.ResetForPool();
        }
        _worldUIPrefabKeys.Remove(uiComponent);
        _pooledTransforms.Remove(uiComponent.transform);
        DestroyGameObjectSafe(uiComponent.gameObject);
    }

    private void DestroyAllPooledWorldUIs()
    {
        foreach (var kvp in _worldUIPools)
        {
            Stack<Component> pool = kvp.Value;
            if (pool == null) continue;
            while (pool.Count > 0)
            {
                Component c = pool.Pop();
                if (c != null && c.gameObject != null)
                {
                    DestroyGameObjectSafe(c.gameObject);
                }
            }
        }
        _worldUIPools.Clear();
        _worldUIPrefabKeys.Clear();
        _pooledTransforms.Clear();
    }

    private static void DestroyGameObjectSafe(GameObject go)
    {
        if (go == null) return;
        if (Application.isPlaying) UnityEngine.Object.Destroy(go);
        else UnityEngine.Object.DestroyImmediate(go);
    }

    /// <summary>
    /// 지정된 월드 UI 컴포넌트를 관리 목록에서 제거하고 풀에 반납(또는 파괴)합니다.
    /// </summary>
    public void ReleaseWorldUI(Component uiComponent)
    {
        if (uiComponent == null) return;

        _activeWorldUIs.Remove(uiComponent);
        _highlightedWorldUIs.Remove(uiComponent);
        if (uiComponent.transform != null)
        {
            _worldUIMetaByTransform.Remove(uiComponent.transform);
        }
        ReturnToPoolOrDestroy(uiComponent);
        OnWorldUIReleased?.Invoke(uiComponent);
    }

    /// <summary>
    /// World UI Layer의 활성 월드 공간 UI 객체를 풀로 반납(미관리 잔여 자식만 파괴)하고
    /// 구독 중인 컨트롤러에게 참조 해제를 통지합니다.
    /// </summary>
    public void ClearWorldUILayer()
    {
        for (int i = _activeWorldUIs.Count - 1; i >= 0; i--)
        {
            Component active = _activeWorldUIs[i];
            if (active != null)
            {
                ReturnToPoolOrDestroy(active);
            }
        }
        _activeWorldUIs.Clear();
        _worldUIMetaByTransform.Clear();
        _highlightedWorldUIs.Clear();

        Canvas worldUILayer = _getWorldUILayer();
        if (worldUILayer != null)
        {
            Transform parent = worldUILayer.transform;
            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                Transform child = parent.GetChild(i);
                if (child != null && !_pooledTransforms.Contains(child))
                {
                    DestroyGameObjectSafe(child.gameObject);
                }
            }
        }

        Canvas depthLayer = _resolvedWorldDepthUILayer != null ? _resolvedWorldDepthUILayer : _getWorldDepthUILayer();
        if (depthLayer != null)
        {
            Transform depthParent = depthLayer.transform;
            for (int i = depthParent.childCount - 1; i >= 0; i--)
            {
                Transform child = depthParent.GetChild(i);
                if (child != null && !_pooledTransforms.Contains(child))
                {
                    DestroyGameObjectSafe(child.gameObject);
                }
            }
        }

        OnWorldUILayerCleared?.Invoke();
    }
}
