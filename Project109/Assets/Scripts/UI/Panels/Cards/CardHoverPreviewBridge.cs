using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 카드 호버 연동 프리뷰 3종(키워드·사거리 툴팁, 타임라인·즉시 시전 예상 피해 프리뷰, 전장 효과 범위)을
/// 표시하는 데 필요한 읽기 전용 입력 스냅샷입니다.
/// CardUI(this) 전체 참조 대신 필요한 데이터·플래그·앵커 RectTransform만 명시적으로 전달합니다.
/// </summary>
public readonly struct CardHoverPreviewContext
{
    public readonly Card CardInstance;
    public readonly CardData CardData;
    public readonly RectTransform TargetRect;
    public readonly bool ShowEffectAreaUI;

    public CardHoverPreviewContext(
        Card cardInstance,
        CardData cardData,
        RectTransform targetRect,
        bool showEffectAreaUI)
    {
        CardInstance = cardInstance;
        CardData = cardData;
        TargetRect = targetRect;
        ShowEffectAreaUI = showEffectAreaUI;
    }
}

/// <summary>
/// CardUI에서 외부 전역 싱글턴과 연동되는 호버 프리뷰 3종
/// (키워드 툴팁, 타임라인 및 즉시 시전형 예상 피해 미리보기, 전장 효과 범위 표시/복원)과
/// 단일 소유권 추적 및 타깃팅 가드를 단일 정리 진입점(ClearAll)으로 관리하는 순수 C# 브리지입니다.
/// </summary>
public sealed class CardHoverPreviewBridge
{
    private static CardHoverPreviewBridge _activeEffectAreaOwner;
    private static CardHoverPreviewBridge _activeTooltipOwner;
    private static CardHoverPreviewBridge _activeTimelinePreviewOwner;
    private static CardHoverPreviewBridge _activeImmediateDamagePreviewOwner;

    /// <summary>
    /// 도메인 리로드 비활성화(Enter Play Mode Options) 환경에서도 정적 프리뷰 소유권이 잔류하지 않도록 초기화합니다.
    /// </summary>
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    public static void ResetStaticState()
    {
        _activeEffectAreaOwner = null;
        _activeTooltipOwner = null;
        _activeTimelinePreviewOwner = null;
        _activeImmediateDamagePreviewOwner = null;
    }

    public static bool HasActiveEffectAreaOwner => _activeEffectAreaOwner != null;
    public static bool HasAnyStaticOwner =>
        _activeEffectAreaOwner != null ||
        _activeTooltipOwner != null ||
        _activeTimelinePreviewOwner != null ||
        _activeImmediateDamagePreviewOwner != null;

    public bool IsShowingTooltip => ReferenceEquals(_activeTooltipOwner, this);
    public bool IsShowingTimelinePreview => ReferenceEquals(_activeTimelinePreviewOwner, this);
    public bool IsShowingImmediateDamagePreview => ReferenceEquals(_activeImmediateDamagePreviewOwner, this);
    public bool IsEffectAreaPreviewOwner => ReferenceEquals(_activeEffectAreaOwner, this);
    public bool HasAnyActivePreview =>
        IsShowingTooltip ||
        IsShowingTimelinePreview ||
        IsShowingImmediateDamagePreview ||
        IsEffectAreaPreviewOwner;

    /// <summary>
    /// 현재 플레이어가 카드 타깃팅(TargetSelection) 모드에 진입해 있는지 여부를 반환합니다.
    /// </summary>
    public static bool IsPlayerTargetSelectionActive()
    {
        return RunManager.instance != null &&
               RunManager.instance.playerBattleController != null &&
               RunManager.instance.playerBattleController.controlState == PlayerControlState.TargetSelection;
    }

    /// <summary>
    /// 카드의 사거리·범위 요약 및 키워드 툴팁 스택을 표시하고 실제 표시 여부에 따라 단일 툴팁 소유권을 갱신합니다.
    /// 표시 결과가 비활성(빈 툴팁 등)인 경우 이전 카드 툴팁 소유권도 함께 무효화합니다.
    /// </summary>
    public void ShowKeywordTooltips(in CardHoverPreviewContext context)
    {
        if (TooltipManager.Instance == null)
        {
            return;
        }

        CardData targetCardData = context.CardInstance != null ? context.CardInstance.cardData : context.CardData;
        string rawDescription = string.Empty;
        IReadOnlyList<EffectArea> effectAreaOverride = null;
        bool? isUnplayableOverride = null;
        int? minDistanceOverride = null;
        int? maxDistanceOverride = null;
        int? targetCountOverride = null;

        if (context.CardInstance != null)
        {
            rawDescription = context.CardInstance.GetDescription();
            effectAreaOverride = context.CardInstance.GetEffectiveEffectAreaList();
            isUnplayableOverride = context.CardInstance.IsUnplayable;
            minDistanceOverride = context.CardInstance.GetEffectiveMinDistance();
            maxDistanceOverride = context.CardInstance.GetEffectiveMaxDistance();
            targetCountOverride = context.CardInstance.GetEffectiveTargetCount();
        }
        else if (context.CardData != null)
        {
            rawDescription = ModObjectFactory.GetCardDescription(context.CardData);
            effectAreaOverride = context.CardData.additionalEffectAreaList;
        }

        if (targetCardData != null || !string.IsNullOrEmpty(rawDescription))
        {
            TooltipManager.Instance.ShowCardTooltips(
                targetCardData,
                rawDescription,
                effectAreaOverride,
                isUnplayableOverride,
                context.TargetRect,
                minDistanceOverride: minDistanceOverride,
                maxDistanceOverride: maxDistanceOverride,
                targetCountOverride: targetCountOverride);
            _activeTooltipOwner = TooltipManager.Instance.gameObject.activeSelf ? this : null;
        }
    }

    /// <summary>
    /// 본 인스턴스가 현재 툴팁 소유자인 경우에만 카드 툴팁을 닫습니다.
    /// 타 카드나 외부 UI가 표시 중인 비소유 툴팁은 가로채지 않습니다.
    /// </summary>
    public void HideKeywordTooltips()
    {
        if (!ReferenceEquals(_activeTooltipOwner, this))
        {
            return;
        }

        _activeTooltipOwner = null;

        if (TooltipManager.HasInstance)
        {
            TooltipManager.Instance.HideTooltip();
        }
    }

    /// <summary>
    /// 타임라인 고스트 슬롯 프리뷰와 비타깃팅 상태의 즉시 시전형 예상 피해 미리보기를 표시하고 단일 소유권을 획득합니다.
    /// </summary>
    public void ShowTimelinePreview(in CardHoverPreviewContext context)
    {
        if (!context.ShowEffectAreaUI || context.CardInstance == null)
        {
            return;
        }

        if (BattleTimelinePanel.Instance != null)
        {
            _activeTimelinePreviewOwner = this;
            BattleTimelinePanel.Instance.SetCardHoverPreview(context.CardInstance);
        }

        if (!IsPlayerTargetSelectionActive()
            && RunManager.instance != null
            && RunManager.instance.playerBattleController != null)
        {
            _activeImmediateDamagePreviewOwner = this;
            RunManager.instance.playerBattleController.PreviewImmediateCardHover(context.CardInstance);
        }
    }

    /// <summary>
    /// 본 인스턴스가 현재 소유 중인 타임라인 프리뷰 및 즉시 시전형 예상 피해 미리보기만 해제합니다.
    /// 다른 카드가 프리뷰를 이어받은 경우 뒤늦은 이탈이 타 카드의 프리뷰를 지우지 않습니다.
    /// </summary>
    public void ClearTimelinePreview()
    {
        if (ReferenceEquals(_activeTimelinePreviewOwner, this))
        {
            _activeTimelinePreviewOwner = null;
            if (BattleTimelinePanel.Instance != null)
            {
                BattleTimelinePanel.Instance.ClearCardHoverPreview();
            }
        }

        if (ReferenceEquals(_activeImmediateDamagePreviewOwner, this))
        {
            _activeImmediateDamagePreviewOwner = null;
            if (!IsPlayerTargetSelectionActive()
                && RunManager.instance != null
                && RunManager.instance.playerBattleController != null)
            {
                RunManager.instance.playerBattleController.ClearImmediateCardHoverPreview();
            }
        }
    }

    /// <summary>
    /// 전장 효과 범위 타일은 건드리지 않고 키워드 툴팁과 타임라인·즉시 피해 프리뷰만 해제합니다.
    /// </summary>
    public void ClearTooltipAndTimelinePreview()
    {
        HideKeywordTooltips();
        ClearTimelinePreview();
    }

    /// <summary>
    /// 전장 효과 범위 타일을 표시하고 본 인스턴스를 활성 전장 효과 범위 프리뷰 소유자로 등록합니다.
    /// </summary>
    public void ShowEffectArea(in CardHoverPreviewContext context, bool skipIfTargetSelectionActive = true)
    {
        if (skipIfTargetSelectionActive && IsPlayerTargetSelectionActive())
        {
            return;
        }

        CardData resolvedCardData = context.CardData != null
            ? context.CardData
            : (context.CardInstance != null ? context.CardInstance.cardData : null);

        if (!context.ShowEffectAreaUI || resolvedCardData == null || UIManager.instance == null)
        {
            return;
        }

        _activeEffectAreaOwner = this;
        UIManager.instance.UpdateEffectAreaUI(resolvedCardData);
    }

    /// <summary>
    /// 전장 효과 범위 타일을 해제하고 비타깃팅 상태에서 이동 가능 범위를 복원합니다.
    /// showEffectAreaUI가 이미 false로 내려간 뒤라도 현재 인스턴스가 소유자라면 소유권 해제 및 정리를 수행하며,
    /// 다른 카드가 활성 소유자인 경우 타 카드의 프리뷰를 보존합니다.
    /// </summary>
    public void ClearEffectAreaAndRestoreMoveRange(bool showEffectAreaUI)
    {
        if (!showEffectAreaUI && !IsEffectAreaPreviewOwner)
        {
            return;
        }

        if (_activeEffectAreaOwner != null && !ReferenceEquals(_activeEffectAreaOwner, this))
        {
            return;
        }

        if (ReferenceEquals(_activeEffectAreaOwner, this))
        {
            _activeEffectAreaOwner = null;
        }

        if (IsPlayerTargetSelectionActive())
        {
            return;
        }

        if (UIManager.instance != null)
        {
            UIManager.instance.ClearEffectAreaTiles();
        }
        else if (GameMap.current != null)
        {
            GameMap.current.ClearEffectAreaTiles();
        }

        if (RunManager.instance != null && RunManager.instance.playerBattleController != null)
        {
            RunManager.instance.playerBattleController.RestoreModelessMoveTilesIfApplicable();
        }
    }

    /// <summary>
    /// 호버 연동 프리뷰 3종(전장 효과 범위, 키워드 툴팁, 타임라인·즉시 피해 프리뷰)을
    /// 단일 진입점으로 일괄 정리합니다.
    /// </summary>
    /// <param name="includeEffectArea">
    /// true이면 전장 효과 범위 타일 해제 및 이동 범위 복원을 함께 평가합니다.
    /// false이면 본 인스턴스가 현재 전장 효과 범위 소유자인 경우에만 소유권 정리 및 해제를 수행합니다.
    /// </param>
    public void ClearAll(bool includeEffectArea = true)
    {
        // 호출부에서 bShowEffectAreaUI = false 대입 전 전장 범위 타일 정리가 선행 평가되도록 먼저 정리
        ClearEffectAreaAndRestoreMoveRange(includeEffectArea);
        HideKeywordTooltips();
        ClearTimelinePreview();
    }

    /// <summary>
    /// 호스트 파괴(OnDestroy) 등 씬/싱글턴 호출을 피해야 하는 경로에서
    /// 본 인스턴스가 보유한 모든 정적 프리뷰 소유권 참조를 안전하게 해제합니다.
    /// </summary>
    public void ReleaseAllOwnership()
    {
        if (ReferenceEquals(_activeEffectAreaOwner, this))
        {
            _activeEffectAreaOwner = null;
        }
        if (ReferenceEquals(_activeTooltipOwner, this))
        {
            _activeTooltipOwner = null;
        }
        if (ReferenceEquals(_activeTimelinePreviewOwner, this))
        {
            _activeTimelinePreviewOwner = null;
        }
        if (ReferenceEquals(_activeImmediateDamagePreviewOwner, this))
        {
            _activeImmediateDamagePreviewOwner = null;
        }
    }
}
