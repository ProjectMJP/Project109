using UnityEngine;

/// <summary>
/// 손패 카드 배치 및 타깃팅 Y 오프셋 계산에 필요한 불변 설정값 묶음입니다.
/// </summary>
public readonly struct BattleHandLayoutConfig
{
    public readonly float MaxPanelWidth;
    public readonly float DefaultCardSpacing;
    public readonly float RestingCardYOffset;
    public readonly float TargetingSlideDownOffset;
    public readonly float TargetingSelectedCardExtraOffset;

    public BattleHandLayoutConfig(
        float maxPanelWidth,
        float defaultCardSpacing,
        float restingCardYOffset,
        float targetingSlideDownOffset,
        float targetingSelectedCardExtraOffset)
    {
        MaxPanelWidth = maxPanelWidth;
        DefaultCardSpacing = defaultCardSpacing;
        RestingCardYOffset = restingCardYOffset;
        TargetingSlideDownOffset = targetingSlideDownOffset;
        TargetingSelectedCardExtraOffset = targetingSelectedCardExtraOffset;
    }
}

/// <summary>
/// 손패 카드 수량에 따라 산출된 가로 행 배치 메트릭(카드 수, 간격, 시작 X 좌표)입니다.
/// </summary>
public readonly struct BattleHandRowMetrics
{
    public readonly int CardCount;
    public readonly float Spacing;
    public readonly float StartX;

    public bool HasCards => CardCount > 0;

    public BattleHandRowMetrics(int cardCount, float spacing, float startX)
    {
        CardCount = cardCount;
        Spacing = spacing;
        StartX = startX;
    }
}

/// <summary>
/// 단일 손패 카드의 위치·스케일·회전 포즈 값입니다.
/// </summary>
public readonly struct BattleHandCardPose
{
    public readonly Vector2 AnchoredPosition;
    public readonly Vector3 LocalScale;
    public readonly Quaternion LocalRotation;

    public BattleHandCardPose(Vector2 anchoredPosition, Vector3 localScale, Quaternion localRotation)
    {
        AnchoredPosition = anchoredPosition;
        LocalScale = localScale;
        LocalRotation = localRotation;
    }

    public static BattleHandCardPose IdentityAt(Vector2 anchoredPosition)
    {
        return new BattleHandCardPose(anchoredPosition, Vector3.one, Quaternion.identity);
    }
}

/// <summary>
/// 현재 카드 포즈와 목표 포즈 간 트윈 보간이 필요한 채널 판정 결과입니다.
/// </summary>
public readonly struct BattleHandPoseDelta
{
    public readonly bool NeedsMove;
    public readonly bool NeedsScale;
    public readonly bool NeedsRotation;

    public bool NeedsAnyChange => NeedsMove || NeedsScale || NeedsRotation;

    public BattleHandPoseDelta(bool needsMove, bool needsScale, bool needsRotation)
    {
        NeedsMove = needsMove;
        NeedsScale = needsScale;
        NeedsRotation = needsRotation;
    }
}

/// <summary>
/// BattleHandPanel에서 사용하는 손패 카드 배치 좌표, 타깃팅 Y 오프셋, 드로우·시전·버림 포즈 및
/// 스태거 타이밍을 계산하는 MonoBehaviour·Canvas 비의존 순수 C# 정적 헬퍼입니다.
/// 모든 API는 값 타입(struct)만 사용하여 핫패스 GC 할당을 발생시키지 않습니다.
/// </summary>
public static class BattleHandLayoutCalculator
{
    public const float PositionEpsilonSqr = 0.25f;
    public const float ScaleEpsilonSqr = 0.0001f;
    public const float RotationEpsilonDegrees = 0.1f;
    public const float CastFadeDelayRatio = 0.25f;
    public const float MinCastFadeDuration = 0.04f;
    public static readonly Vector2 CenterAnchor = new Vector2(0.5f, 0.5f);

    /// <summary>
    /// 카드 수량과 최대 패널 폭 제약을 반영해 손패 가로 간격과 첫 슬롯 시작 X 좌표를 계산합니다.
    /// </summary>
    public static BattleHandRowMetrics ComputeRowMetrics(int cardCount, in BattleHandLayoutConfig config)
    {
        return ComputeRowMetrics(cardCount, config.DefaultCardSpacing, config.MaxPanelWidth);
    }

    /// <summary>
    /// 카드 수량, 기본 간격, 최대 패널 폭을 바탕으로 가로 행 배치 메트릭을 계산합니다.
    /// </summary>
    public static BattleHandRowMetrics ComputeRowMetrics(int cardCount, float defaultCardSpacing, float maxPanelWidth)
    {
        if (cardCount <= 0)
        {
            return new BattleHandRowMetrics(0, 0f, 0f);
        }

        float safeSpacing = SanitizeNonNegative(defaultCardSpacing);
        if (cardCount == 1)
        {
            return new BattleHandRowMetrics(1, safeSpacing, 0f);
        }

        float safeMaxWidth = SanitizeNonNegative(maxPanelWidth);
        float spacing = safeSpacing;
        float requiredWidth = (cardCount - 1) * safeSpacing;
        if (requiredWidth > safeMaxWidth)
        {
            // 최대 가로 폭을 초과할 경우 겹치도록 간격을 축소
            spacing = safeMaxWidth / (cardCount - 1);
        }

        float startX = -((cardCount - 1) * spacing) / 2f;
        return new BattleHandRowMetrics(cardCount, spacing, startX);
    }

    /// <summary>
    /// 타깃팅 모드 및 현재 카드 선택 여부에 따른 목표 Y 좌표를 계산합니다.
    /// </summary>
    public static float ComputeTargetCardY(
        in BattleHandLayoutConfig config,
        bool isTargetingMode,
        bool isSelectedTargetingCard)
    {
        if (!isTargetingMode)
        {
            return config.RestingCardYOffset;
        }

        if (isSelectedTargetingCard)
        {
            return config.RestingCardYOffset - (config.TargetingSlideDownOffset + config.TargetingSelectedCardExtraOffset);
        }

        return config.RestingCardYOffset - config.TargetingSlideDownOffset;
    }

    /// <summary>
    /// 사전에 산출한 행 메트릭과 슬롯 인덱스를 기반으로 해당 카드의 목표 포즈를 계산합니다.
    /// </summary>
    public static BattleHandCardPose ComputeSlotPose(
        in BattleHandRowMetrics rowMetrics,
        int slotIndex,
        in BattleHandLayoutConfig config,
        bool isTargetingMode,
        bool isSelectedTargetingCard)
    {
        float targetY = ComputeTargetCardY(in config, isTargetingMode, isSelectedTargetingCard);
        if (rowMetrics.CardCount <= 0)
        {
            return BattleHandCardPose.IdentityAt(new Vector2(0f, targetY));
        }

        int clampedIndex = Mathf.Clamp(slotIndex, 0, rowMetrics.CardCount - 1);
        float targetX = rowMetrics.StartX + (clampedIndex * rowMetrics.Spacing);
        return BattleHandCardPose.IdentityAt(new Vector2(targetX, targetY));
    }

    /// <summary>
    /// 카드 수량과 슬롯 인덱스로 단일 카드의 목표 포즈를 즉시 계산합니다.
    /// </summary>
    public static BattleHandCardPose ComputeSlotPose(
        int cardCount,
        int slotIndex,
        in BattleHandLayoutConfig config,
        bool isTargetingMode,
        bool isSelectedTargetingCard)
    {
        BattleHandRowMetrics rowMetrics = ComputeRowMetrics(cardCount, in config);
        return ComputeSlotPose(in rowMetrics, slotIndex, in config, isTargetingMode, isSelectedTargetingCard);
    }

    /// <summary>
    /// 현재 트랜스폼 포즈와 목표 포즈 간 허용 오차 초과 여부를 채널별로 판정합니다.
    /// </summary>
    public static BattleHandPoseDelta EvaluatePoseDelta(
        Vector2 currentPosition,
        Vector3 currentScale,
        Quaternion currentRotation,
        in BattleHandCardPose targetPose)
    {
        bool needsMove = (currentPosition - targetPose.AnchoredPosition).sqrMagnitude > PositionEpsilonSqr;
        bool needsScale = (currentScale - targetPose.LocalScale).sqrMagnitude > ScaleEpsilonSqr;
        bool needsRotation = Quaternion.Angle(currentRotation, targetPose.LocalRotation) > RotationEpsilonDegrees;
        return new BattleHandPoseDelta(needsMove, needsScale, needsRotation);
    }

    /// <summary>
    /// 카드 상태(진입 중 / 타깃팅 모드 / 일반 정렬)에 따른 레이아웃 이동 지속 시간을 선택합니다.
    /// 음수·NaN·무한대 입력은 0으로 정규화해 즉시 스냅 및 진입 완료 경로를 보장합니다.
    /// </summary>
    public static float ComputeLayoutMoveDuration(
        bool isEntering,
        bool isTargetingMode,
        float drawDuration,
        float targetingSlideDuration,
        float layoutDuration)
    {
        float selectedDuration = isEntering
            ? drawDuration
            : (isTargetingMode ? targetingSlideDuration : layoutDuration);
        return SanitizeNonNegative(selectedDuration);
    }

    /// <summary>
    /// 신규 드로우 카드의 시작 포즈(더미 기준 위치, 시작 스케일, Z 회전)를 계산합니다.
    /// </summary>
    public static BattleHandCardPose ComputeDrawStartPose(
        Vector2 pileAnchoredPosition,
        float drawStartScale,
        float drawStartRotationZ)
    {
        return new BattleHandCardPose(
            pileAnchoredPosition,
            new Vector3(drawStartScale, drawStartScale, 1f),
            Quaternion.Euler(0f, 0f, drawStartRotationZ));
    }

    /// <summary>
    /// 순차 드로우 연출 및 SFX 예약용 스태거 지연 시간을 계산합니다.
    /// </summary>
    public static float ComputeDrawStaggerDelay(int drawStaggerIndex, float drawStaggerInterval)
    {
        if (drawStaggerIndex <= 0)
        {
            return 0f;
        }

        float safeInterval = SanitizeNonNegative(drawStaggerInterval);
        return safeInterval <= 0f ? 0f : drawStaggerIndex * safeInterval;
    }

    /// <summary>
    /// 손패 카드 시전 연출의 목표 포즈(상향 튕김 위치, 팝 스케일, 정위치 회전)를 계산합니다.
    /// </summary>
    public static BattleHandCardPose ComputeCastTargetPose(
        Vector2 startPos,
        float castRiseOffsetY,
        float castPopScale)
    {
        float safeRiseOffsetY = float.IsNaN(castRiseOffsetY) || float.IsInfinity(castRiseOffsetY) ? 0f : castRiseOffsetY;
        Vector2 targetPos = new Vector2(startPos.x, startPos.y + safeRiseOffsetY);
        float popScale = float.IsNaN(castPopScale) || float.IsInfinity(castPopScale)
            ? 1f
            : Mathf.Max(1f, castPopScale);
        Vector3 targetScale = new Vector3(popScale, popScale, 1f);
        return new BattleHandCardPose(targetPos, targetScale, Quaternion.identity);
    }

    /// <summary>
    /// 시전 연출 총 길이를 기반으로 알파 페이드 지연 시간과 지속 시간을 계산합니다.
    /// </summary>
    public static void ComputeCastFadeTiming(float castDuration, out float fadeDelay, out float fadeDuration)
    {
        float safeDuration = SanitizeNonNegative(castDuration);
        fadeDelay = safeDuration * CastFadeDelayRatio;
        fadeDuration = Mathf.Max(MinCastFadeDuration, safeDuration - fadeDelay);
    }

    /// <summary>
    /// 카드 버림 연출의 종료 포즈(버림 더미 위치, 종료 스케일, Z 회전)를 계산합니다.
    /// </summary>
    public static BattleHandCardPose ComputeDiscardEndPose(
        Vector2 pileAnchoredPosition,
        float discardEndScale,
        float discardEndRotationZ)
    {
        return new BattleHandCardPose(
            pileAnchoredPosition,
            new Vector3(discardEndScale, discardEndScale, 1f),
            Quaternion.Euler(0f, 0f, discardEndRotationZ));
    }

    /// <summary>
    /// 다수 카드 버림 시 상한이 적용된 스태거 지연 시간을 계산합니다.
    /// </summary>
    public static float ComputeDiscardStaggerDelay(int discardIndex, float discardStaggerInterval, float maxDiscardStagger)
    {
        if (discardIndex <= 0)
        {
            return 0f;
        }

        float safeInterval = SanitizeNonNegative(discardStaggerInterval);
        float safeMaxStagger = SanitizeNonNegative(maxDiscardStagger);
        if (safeInterval <= 0f || safeMaxStagger <= 0f)
        {
            return 0f;
        }

        return Mathf.Min(discardIndex * safeInterval, safeMaxStagger);
    }

    /// <summary>
    /// 부모 Rect 영역 내 로컬 좌표를 자식 RectTransform의 앵커 중심 기준 anchoredPosition으로 보정합니다.
    /// </summary>
    public static Vector2 ConvertParentLocalToAnchoredPosition(
        Vector2 localPoint,
        Rect parentBounds,
        Vector2 anchorMin,
        Vector2 anchorMax)
    {
        float anchorCenterX = Mathf.Lerp(parentBounds.xMin, parentBounds.xMax, (anchorMin.x + anchorMax.x) * 0.5f);
        float anchorCenterY = Mathf.Lerp(parentBounds.yMin, parentBounds.yMax, (anchorMin.y + anchorMax.y) * 0.5f);
        return new Vector2(localPoint.x - anchorCenterX, localPoint.y - anchorCenterY);
    }

    private static float SanitizeNonNegative(float value)
    {
        if (float.IsNaN(value) || float.IsInfinity(value) || value < 0f)
        {
            return 0f;
        }

        return value;
    }
}
