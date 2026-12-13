using System;
using LitMotion;
using LitMotion.Extensions;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// UI 공통 스타일 가이드의 LitMotion 모션 템포(열림/닫힘 0.18s, 호버 0.08s, 순차 등장 0.05s)를
/// TimeScale 영향을 받지 않도록 일관 실행하는 정적 헬퍼입니다.
/// </summary>
public static class UIMotionUtility
{
    /// <summary>
    /// 실행 중인 MotionHandle이 있으면 안전하게 취소하고 기본값으로 초기화합니다.
    /// </summary>
    public static void CancelIfActive(ref MotionHandle handle)
    {
        if (handle.IsActive())
        {
            handle.Cancel();
        }

        handle = default;
    }

    /// <summary>
    /// 패널 열림 연출(0.18s 알파 페이드인 + 미세 스케일인)을 재생합니다.
    /// </summary>
    public static void PlayPanelOpen(
        CanvasGroup canvasGroup,
        RectTransform targetRect,
        ref MotionHandle fadeHandle,
        ref MotionHandle scaleHandle,
        float duration = UIStyleTokens.MotionPanelDuration)
    {
        CancelIfActive(ref fadeHandle);
        CancelIfActive(ref scaleHandle);

        float safeDuration = Mathf.Max(0.01f, duration);

        if (canvasGroup != null)
        {
            canvasGroup.alpha = 0f;
            fadeHandle = LMotion.Create(0f, 1f, safeDuration)
                .WithEase(UIStyleTokens.MotionPanelOpenEase)
                .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale)
                .BindToAlpha(canvasGroup);
        }

        if (targetRect != null)
        {
            Vector3 startScale = Vector3.one * UIStyleTokens.MotionPanelHiddenScale;
            targetRect.localScale = startScale;
            scaleHandle = LMotion.Create(startScale, Vector3.one, safeDuration)
                .WithEase(UIStyleTokens.MotionPanelOpenEase)
                .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale)
                .BindToLocalScale(targetRect);
        }
    }

    /// <summary>
    /// 패널 닫힘 연출(0.18s 알파 페이드아웃 + 미세 스케일아웃)을 재생합니다.
    /// </summary>
    public static void PlayPanelClose(
        CanvasGroup canvasGroup,
        RectTransform targetRect,
        ref MotionHandle fadeHandle,
        ref MotionHandle scaleHandle,
        Action onComplete = null,
        float duration = UIStyleTokens.MotionPanelDuration)
    {
        CancelIfActive(ref fadeHandle);
        CancelIfActive(ref scaleHandle);

        float safeDuration = Mathf.Max(0.01f, duration);
        bool completionBound = false;

        if (canvasGroup != null)
        {
            var fadeBuilder = LMotion.Create(canvasGroup.alpha, 0f, safeDuration)
                .WithEase(UIStyleTokens.MotionPanelCloseEase)
                .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale);

            if (onComplete != null)
            {
                fadeBuilder = fadeBuilder.WithOnComplete(onComplete);
                completionBound = true;
            }

            fadeHandle = fadeBuilder.BindToAlpha(canvasGroup);
        }

        if (targetRect != null)
        {
            Vector3 targetScale = Vector3.one * UIStyleTokens.MotionPanelHiddenScale;
            var scaleBuilder = LMotion.Create(targetRect.localScale, targetScale, safeDuration)
                .WithEase(UIStyleTokens.MotionPanelCloseEase)
                .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale);

            if (!completionBound && onComplete != null)
            {
                scaleBuilder = scaleBuilder.WithOnComplete(onComplete);
                completionBound = true;
            }

            scaleHandle = scaleBuilder.BindToLocalScale(targetRect);
        }

        if (!completionBound && onComplete != null)
        {
            onComplete.Invoke();
        }
    }

    /// <summary>
    /// 리스트 또는 선택지 항목의 순차 등장 연출(0.05s 간격 스태거 + 0.18s 페이드/슬라이드)을 재생합니다.
    /// </summary>
    public static void PlayListItemEnter(
        CanvasGroup canvasGroup,
        RectTransform targetRect,
        int itemIndex,
        ref MotionHandle fadeHandle,
        ref MotionHandle moveHandle,
        float slideOffsetY = -UIStyleTokens.SpaceXS,
        float duration = UIStyleTokens.MotionPanelDuration,
        float staggerInterval = UIStyleTokens.MotionListStaggerInterval)
    {
        CancelIfActive(ref fadeHandle);
        CancelIfActive(ref moveHandle);

        float delay = Mathf.Max(0, itemIndex) * Mathf.Max(0f, staggerInterval);
        float safeDuration = Mathf.Max(0.01f, duration);

        if (canvasGroup != null)
        {
            canvasGroup.alpha = 0f;
            var fadeBuilder = LMotion.Create(0f, 1f, safeDuration)
                .WithEase(UIStyleTokens.MotionListEnterEase)
                .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale);

            if (delay > 0f)
            {
                fadeBuilder = fadeBuilder.WithDelay(delay, DelayType.FirstLoop, skipValuesDuringDelay: false);
            }

            fadeHandle = fadeBuilder.BindToAlpha(canvasGroup);
        }

        if (targetRect != null && !Mathf.Approximately(slideOffsetY, 0f))
        {
            Vector2 targetPos = targetRect.anchoredPosition;
            Vector2 startPos = new Vector2(targetPos.x, targetPos.y + slideOffsetY);
            targetRect.anchoredPosition = startPos;

            var moveBuilder = LMotion.Create(startPos, targetPos, safeDuration)
                .WithEase(UIStyleTokens.MotionListEnterEase)
                .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale);

            if (delay > 0f)
            {
                moveBuilder = moveBuilder.WithDelay(delay, DelayType.FirstLoop, skipValuesDuringDelay: false);
            }

            moveHandle = moveBuilder.BindToAnchoredPosition(targetRect);
        }
    }

    /// <summary>
    /// Graphic(Image, TMP_Text 등)의 색상을 지정 시간(기본 0.08s) 동안 보간합니다.
    /// </summary>
    public static void PlayGraphicColor(
        Graphic target,
        Color targetColor,
        ref MotionHandle handle,
        float duration = UIStyleTokens.MotionButtonHoverDuration,
        Ease ease = UIStyleTokens.MotionHoverEase)
    {
        CancelIfActive(ref handle);

        if (target == null)
        {
            return;
        }

        float safeDuration = Mathf.Max(0.01f, duration);
        handle = LMotion.Create(target.color, targetColor, safeDuration)
            .WithEase(ease)
            .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale)
            .BindToColor(target);
    }

    /// <summary>
    /// Transform의 로컬 스케일을 지정 시간(기본 0.08s) 동안 보간합니다.
    /// </summary>
    public static void PlayScale(
        Transform target,
        Vector3 targetScale,
        ref MotionHandle handle,
        float duration = UIStyleTokens.MotionButtonHoverDuration,
        Ease ease = UIStyleTokens.MotionHoverEase)
    {
        CancelIfActive(ref handle);

        if (target == null)
        {
            return;
        }

        float safeDuration = Mathf.Max(0.01f, duration);
        handle = LMotion.Create(target.localScale, targetScale, safeDuration)
            .WithEase(ease)
            .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale)
            .BindToLocalScale(target);
    }
}
