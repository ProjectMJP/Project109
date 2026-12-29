using System;
using UnityEngine;

/// <summary>
/// UI 패널에서 공용으로 사용하는 안전 파괴(Destroy/DestroyImmediate) 및
/// CardUI 풀 반환·파괴 폴백 정적 유틸리티입니다.
/// OnDisable/OnDestroy 경로의 SetParent 금지 정책(allowPoolReturn: false)과
/// Fake Null(== null) 안전 검사를 일관되게 강제합니다.
/// </summary>
public static class UIObjectCleanupUtility
{
    /// <summary>
    /// PlayMode에서는 Destroy, EditMode에서는 DestroyImmediate로 대상 GameObject를 안전하게 파괴합니다.
    /// null 또는 이미 파괴된(Fake Null) 대상은 무시합니다.
    /// </summary>
    public static void DestroyOrImmediate(GameObject target)
    {
        if (target == null) return;
        if (Application.isPlaying)
        {
            UnityEngine.Object.Destroy(target);
        }
        else
        {
            UnityEngine.Object.DestroyImmediate(target);
        }
    }

    /// <summary>
    /// CardUI 오브젝트를 풀에 안전하게 반환하거나, 풀 반환이 금지(allowPoolReturn: false)되었거나
    /// 소유자 씬이 언로드·파괴되었거나 ObjectPoolManager가 없는 경우 ResetForPool() 후 직접 파괴합니다.
    /// </summary>
    public static void ReturnOrDestroyCardUI(
        GameObject cardUIObject,
        bool allowPoolReturn,
        GameObject owner,
        CardUI cachedCardUI = null,
        Action<GameObject> returnOverrideForTest = null)
    {
        bool isOwnerSceneLoaded = owner != null && owner.scene.isLoaded;
        ReturnOrDestroyCardUI(cardUIObject, allowPoolReturn, isOwnerSceneLoaded, cachedCardUI, returnOverrideForTest);
    }

    /// <summary>
    /// 씬 로드 여부(isOwnerSceneLoaded)를 명시적으로 전달받아 CardUI 풀 반환 또는 파괴 폴백을 수행합니다.
    /// </summary>
    public static void ReturnOrDestroyCardUI(
        GameObject cardUIObject,
        bool allowPoolReturn,
        bool isOwnerSceneLoaded = true,
        CardUI cachedCardUI = null,
        Action<GameObject> returnOverrideForTest = null)
    {
        if (cardUIObject == null) return;

        if (allowPoolReturn)
        {
            if (returnOverrideForTest != null)
            {
                ResetCardUIForPool(cardUIObject, cachedCardUI);
                returnOverrideForTest(cardUIObject);
                return;
            }

            if (ObjectPoolManager.HasInstance && ObjectPoolManager.instance != null && isOwnerSceneLoaded)
            {
                ObjectPoolManager.instance.ReturnCardUI(cardUIObject);
                return;
            }
        }

        ResetCardUIForPool(cardUIObject, cachedCardUI);
        DestroyOrImmediate(cardUIObject);
    }

    private static void ResetCardUIForPool(GameObject cardUIObject, CardUI cachedCardUI)
    {
        CardUI cardUI = cachedCardUI;
        if (cardUI == null && cardUIObject != null)
        {
            cardUIObject.TryGetComponent<CardUI>(out cardUI);
        }

        if (cardUI != null)
        {
            cardUI.ResetForPool();
        }
    }
}
