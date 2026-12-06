using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 화면 암전(FadeIn) 및 밝아짐(FadeOut) 애니메이션만 순수하게 수행하는 뷰 컴포넌트입니다.
/// Canvas, Sorting Order 등 렌더링 설정은 프리팹에서 담당하며, 스크립트는 Image의 알파값 보간만 전담합니다.
/// </summary>
public class ScreenFader : MonoBehaviour
{
    [SerializeField] private Image fadeImage;

    private CancellationTokenSource _fadeCts;

    private void Awake()
    {
        if (fadeImage != null)
        {
            fadeImage.gameObject.SetActive(false);
        }
    }

    private void OnDestroy()
    {
        CancelActiveFade();
    }

    private void CancelActiveFade()
    {
        if (_fadeCts != null)
        {
            _fadeCts.Cancel();
            _fadeCts.Dispose();
            _fadeCts = null;
        }
    }

    /// <summary>
    /// 진행 중인 페이드를 취소하고 암전 오버레이를 즉시 해제합니다.
    /// </summary>
    public void HideImmediate()
    {
        CancelActiveFade();

        if (fadeImage != null)
        {
            Color color = fadeImage.color;
            color.a = 0f;
            fadeImage.color = color;
            fadeImage.raycastTarget = false;
            fadeImage.gameObject.SetActive(false);
        }
    }

    /// <summary>
    /// 화면을 어둡게 만듭니다 (Alpha: 0 -> 1). 화면 전환 시작 시 호출합니다.
    /// </summary>
    public UniTask FadeInAsync(float duration = 0.35f, CancellationToken cancellationToken = default)
    {
        if (fadeImage == null)
        {
            Debug.LogWarning("[ScreenFader] fadeImage가 바인딩되지 않았습니다.");
            return UniTask.CompletedTask;
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return UniTask.FromCanceled(cancellationToken);
        }

        CancelActiveFade();

        fadeImage.gameObject.SetActive(true);
        fadeImage.raycastTarget = true; // 암전 중 입력 차단
        return FadeCoreAsync(fadeImage.color.a, 1f, duration, hideOnComplete: false, cancellationToken);
    }

    /// <summary>
    /// 화면을 밝게 만듭니다 (Alpha: 1 -> 0). 화면 전환 완료 후 호출합니다.
    /// </summary>
    public UniTask FadeOutAsync(float duration = 0.35f, CancellationToken cancellationToken = default)
    {
        if (fadeImage == null)
        {
            Debug.LogWarning("[ScreenFader] fadeImage가 바인딩되지 않았습니다.");
            return UniTask.CompletedTask;
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return UniTask.FromCanceled(cancellationToken);
        }

        CancelActiveFade();

        return FadeCoreAsync(fadeImage.color.a, 0f, duration, hideOnComplete: true, cancellationToken);
    }

    private async UniTask FadeCoreAsync(float startAlpha, float endAlpha, float duration, bool hideOnComplete, CancellationToken externalToken)
    {
        CancellationToken destroyToken = this.GetCancellationTokenOnDestroy();
        CancellationTokenSource localCts = externalToken.CanBeCanceled
            ? CancellationTokenSource.CreateLinkedTokenSource(destroyToken, externalToken)
            : CancellationTokenSource.CreateLinkedTokenSource(destroyToken);
        _fadeCts = localCts;
        CancellationToken ct = localCts.Token;

        try
        {
            ct.ThrowIfCancellationRequested();

            Color color = fadeImage.color;
            color.a = startAlpha;
            fadeImage.color = color;

            if (duration > 0f)
            {
                float elapsed = 0f;
                while (elapsed < duration)
                {
                    await UniTask.Yield(PlayerLoopTiming.Update, ct);
                    if (fadeImage == null)
                    {
                        return;
                    }

                    elapsed += Time.unscaledDeltaTime;
                    color.a = Mathf.Lerp(startAlpha, endAlpha, Mathf.Clamp01(elapsed / duration));
                    fadeImage.color = color;
                }
            }

            if (fadeImage != null)
            {
                color.a = endAlpha;
                fadeImage.color = color;

                if (hideOnComplete)
                {
                    fadeImage.raycastTarget = false;
                    fadeImage.gameObject.SetActive(false);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // FadeOut 도중 외부 토큰으로 취소되었고 새 페이드가 대체하지 않은 경우 입력 차단 오버레이 잔존 방지
            if (hideOnComplete && ReferenceEquals(_fadeCts, localCts) && fadeImage != null)
            {
                Color color = fadeImage.color;
                color.a = 0f;
                fadeImage.color = color;
                fadeImage.raycastTarget = false;
                fadeImage.gameObject.SetActive(false);
            }
            throw;
        }
        finally
        {
            if (ReferenceEquals(_fadeCts, localCts))
            {
                _fadeCts = null;
            }
            localCts.Dispose();
        }
    }
}
