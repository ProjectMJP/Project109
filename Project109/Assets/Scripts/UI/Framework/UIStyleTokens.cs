using GameItem.Types;
using LitMotion;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 프로젝트 전역 UI 타이포그래피 3단계 위계입니다.
/// </summary>
public enum UITypographyRole
{
    /// <summary>화자명, 패널 제목 등 최상위 제목</summary>
    Header = 0,

    /// <summary>본문, 대화 내용, 선택지 등 기본 텍스트</summary>
    Body = 1,

    /// <summary>조건, 보상 태그, 단축키 힌트 등 보조 설명</summary>
    Caption = 2
}

/// <summary>
/// UI 텍스트 및 아이콘의 의미론적 색상 역할입니다.
/// </summary>
public enum UISemanticColorRole
{
    Primary = 0,
    Secondary = 1,
    AccentGold = 2,
    Positive = 3,
    Negative = 4,
    Disabled = 5
}

/// <summary>
/// 공용 패널/카드/구분선 표면의 스타일 역할입니다.
/// </summary>
public enum UISurfaceRole
{
    /// <summary>기본 다크 슬레이트 패널 배경 (#14151A, 알파 92%)</summary>
    Panel = 0,

    /// <summary>패널 내부에 얹히는 카드·슬롯·항목 배경 (#1E2028, 알파 96%)</summary>
    ElevatedCard = 1,

    /// <summary>1~2px 구분선 (#4A443B)</summary>
    Divider = 2,

    /// <summary>이름표·헤더 좌측 강조 세로 바 (#DFB456)</summary>
    AccentBar = 3,

    /// <summary>전체 화면 모달 딤 배경</summary>
    DimOverlay = 4
}

/// <summary>
/// 공용 UI 버튼의 시각 변형(Variant)입니다.
/// </summary>
public enum UIButtonStyleVariant
{
    /// <summary>기본 다크 슬레이트 버튼 (테두리 #4A443B, 호버 시 골드 강조)</summary>
    Secondary = 0,

    /// <summary>핵심 확인·진행용 앤틱 골드 강조 버튼</summary>
    Primary = 1,

    /// <summary>포기·제거·경고용 적대 상태색 버튼</summary>
    Danger = 2,

    /// <summary>배경이 투명하거나 약한 보조 텍스트 버튼</summary>
    Ghost = 3
}

/// <summary>
/// 툴팁 및 본문 키워드 강조의 시맨틱 카테고리입니다.
/// 버프 / 디버프 / 카드 태그 / 전투 행동 키워드(돌진 등) / 카드 / 유물을 고유 색상으로 분리합니다.
/// </summary>
public enum TooltipSemanticCategory
{
    /// <summary>일반 툴팁 (기본 앤틱 골드)</summary>
    Default = 0,

    /// <summary>버프 상태이상 ([effect.*] Buff)</summary>
    Buff = 1,

    /// <summary>디버프 상태이상 ([effect.*] Debuff)</summary>
    Debuff = 2,

    /// <summary>카드 태그 ([cardtag.*]: 소멸, 보존 등)</summary>
    CardTag = 3,

    /// <summary>전투 행동 키워드 ([keyword.*]: 돌진, 밀치기, 충돌 등)</summary>
    CombatAction = 4,

    /// <summary>카드 링크 ([card.*])</summary>
    Card = 5,

    /// <summary>유물 링크 ([relic.*])</summary>
    Relic = 6,

    /// <summary>카드 사거리·범위 전용 최상단 툴팁 박스 (틸 시안 계열)</summary>
    RangeArea = 7,

    /// <summary>유닛 태그 ([unittag.*]: 대형 등)</summary>
    UnitTag = 8
}

/// <summary>
/// 툴팁 패널에 카테고리 시맨틱 컬러를 적용하는 시각 스타일 모드입니다.
/// 인게임 확인 후 단일 설정 전환만으로 박스 전체 강조와 타이틀 강조를 즉시 비교할 수 있습니다.
/// </summary>
public enum TooltipCategoryStyleMode
{
    /// <summary>다크 슬레이트 박스를 유지하고 내부 타이틀(및 액센트 바)에만 카테고리 색상 적용</summary>
    TitleAndAccentOnly = 0,

    /// <summary>툴팁 박스 전체(은은한 틴트 배경 + 카테고리 테두리 + 타이틀·액센트 바)에 카테고리 색상 적용</summary>
    FullBox = 1
}

/// <summary>
/// Project109 전역 UI 스타일(다크 슬레이트 &amp; 골드)의 단일 기준(SSOT) 토큰 상수 및 헬퍼입니다.
/// 컬러 팔레트, 상태색, 8px 여백 그리드, 3단계 타이포그래피, LitMotion 모션 템포를 일원화합니다.
/// </summary>
public static class UIStyleTokens
{
    // -------------------------------------------------------------------------
    // 1. 컬러 팔레트 (다크 슬레이트 & 골드)
    // -------------------------------------------------------------------------

    /// <summary>패널 배경 기본색 (#14151A, 알파 92%)</summary>
    public static readonly Color PanelBackground = new Color(20f / 255f, 21f / 255f, 26f / 255f, 0.92f);

    /// <summary>불투명 패널 배경색 (#14151A, 알파 100%)</summary>
    public static readonly Color PanelBackgroundSolid = new Color(20f / 255f, 21f / 255f, 26f / 255f, 1.0f);

    /// <summary>패널 내부 카드·슬롯·버튼 기본 표면색 (#1E2028, 알파 96%)</summary>
    public static readonly Color SurfaceElevated = new Color(30f / 255f, 32f / 255f, 40f / 255f, 0.96f);

    /// <summary>호버 상태 표면색 (#282B36, 알파 98%)</summary>
    public static readonly Color SurfaceHover = new Color(40f / 255f, 43f / 255f, 54f / 255f, 0.98f);

    /// <summary>눌림 상태 표면색 (#101116, 알파 98%)</summary>
    public static readonly Color SurfacePressed = new Color(16f / 255f, 17f / 255f, 22f / 255f, 0.98f);

    /// <summary>모달 전체 화면 딤 오버레이 (#08090C, 알파 72%)</summary>
    public static readonly Color DimOverlay = new Color(8f / 255f, 9f / 255f, 12f / 255f, 0.72f);

    /// <summary>선택지 집중 등을 위한 소프트 딤 오버레이 (#0F1014, 알파 55%)</summary>
    public static readonly Color DimFocusOverlay = new Color(15f / 255f, 16f / 255f, 20f / 255f, 0.55f);

    /// <summary>테두리 및 구분선 기본색 (#4A443B)</summary>
    public static readonly Color Border = new Color(74f / 255f, 68f / 255f, 59f / 255f, 1.0f);

    /// <summary>1~2px 구분선 색상 (#4A443B)</summary>
    public static readonly Color Divider = Border;

    /// <summary>메인 텍스트 색상 (#F0ECE1, 따뜻한 아이보리)</summary>
    public static readonly Color TextPrimary = new Color(240f / 255f, 236f / 255f, 225f / 255f, 1.0f);

    /// <summary>서브 텍스트 색상 (#9E988C)</summary>
    public static readonly Color TextSecondary = new Color(158f / 255f, 152f / 255f, 140f / 255f, 1.0f);

    /// <summary>강조색 (#DFB456, 앤틱 골드)</summary>
    public static readonly Color AccentGold = new Color(223f / 255f, 180f / 255f, 86f / 255f, 1.0f);

    /// <summary>골드 강조 호버/하이라이트 약한 채움색 (#DFB456, 알파 18%)</summary>
    public static readonly Color AccentGoldTint = new Color(223f / 255f, 180f / 255f, 86f / 255f, 0.18f);

    /// <summary>골드 버튼 기본 채움색 (#DFB456, 알파 24%)</summary>
    public static readonly Color PrimaryButtonBackground = new Color(66f / 255f, 55f / 255f, 34f / 255f, 0.96f);

    /// <summary>골드 버튼 호버 채움색</summary>
    public static readonly Color PrimaryButtonHover = new Color(88f / 255f, 72f / 255f, 41f / 255f, 0.98f);

    /// <summary>위험/적대 버튼 기본 채움색</summary>
    public static readonly Color DangerButtonBackground = new Color(68f / 255f, 28f / 255f, 31f / 255f, 0.96f);

    /// <summary>위험/적대 버튼 호버 채움색</summary>
    public static readonly Color DangerButtonHover = new Color(92f / 255f, 36f / 255f, 40f / 255f, 0.98f);

    /// <summary>투명/고스트 버튼 기본 채움색</summary>
    public static readonly Color GhostButtonBackground = new Color(20f / 255f, 21f / 255f, 26f / 255f, 0.0f);

    // -------------------------------------------------------------------------
    // 2. 상태색 (Semantic Status Colors)
    // -------------------------------------------------------------------------

    /// <summary>긍정/획득 상태색 (#4ADE80)</summary>
    public static readonly Color StatePositive = new Color(74f / 255f, 222f / 255f, 128f / 255f, 1.0f);

    /// <summary>비용/경고/적대 상태색 (#F87171)</summary>
    public static readonly Color StateNegative = new Color(248f / 255f, 113f / 255f, 113f / 255f, 1.0f);

    /// <summary>잠김/비활성 상태색 (회색 #8A8782 + 알파 40%)</summary>
    public static readonly Color StateDisabled = new Color(138f / 255f, 135f / 255f, 130f / 255f, 0.40f);

    /// <summary>잠김/비활성 요소에 적용하는 표준 알파값 (40%)</summary>
    public const float DisabledAlpha = 0.40f;

    // TMP Rich Text 태그용 Hex 문자열 상수
    public const string HEX_PANEL_BACKGROUND = "#14151A";
    public const string HEX_BORDER = "#4A443B";
    public const string HEX_TEXT_PRIMARY = "#F0ECE1";
    public const string HEX_TEXT_SECONDARY = "#9E988C";
    public const string HEX_ACCENT_GOLD = "#DFB456";
    public const string HEX_STATE_POSITIVE = "#4ADE80";
    public const string HEX_STATE_NEGATIVE = "#F87171";
    public const string HEX_STATE_DISABLED = "#8A878266";

    // -------------------------------------------------------------------------
    // 2-1. 툴팁·키워드 카테고리별 시맨틱 컬러 중앙 팔레트
    // -------------------------------------------------------------------------

    /// <summary>버프 카테고리 색상 (#4ADE80, 에메랄드 그린)</summary>
    public static readonly Color TooltipCategoryBuff = StatePositive;

    /// <summary>디버프 카테고리 색상 (#F87171, 코랄 레드)</summary>
    public static readonly Color TooltipCategoryDebuff = StateNegative;

    /// <summary>카드 태그 카테고리 색상 (#FFCC00, 웜 앰버 골드)</summary>
    public static readonly Color TooltipCategoryCardTag = new Color(255f / 255f, 204f / 255f, 0f / 255f, 1.0f);

    /// <summary>전투 행동 키워드 카테고리 색상 (#38BDF8, 스카이 시안)</summary>
    public static readonly Color TooltipCategoryCombatAction = new Color(56f / 255f, 189f / 255f, 248f / 255f, 1.0f);

    /// <summary>카드 링크 카테고리 색상 (#32CD32, 라임 그린)</summary>
    public static readonly Color TooltipCategoryCard = new Color(50f / 255f, 205f / 255f, 50f / 255f, 1.0f);

    /// <summary>유물 링크 카테고리 색상 (#DA70D6, 오키드 퍼플)</summary>
    public static readonly Color TooltipCategoryRelic = new Color(218f / 255f, 112f / 255f, 214f / 255f, 1.0f);

    /// <summary>사거리·범위 전용 최상단 박스 색상 (#2DD4BF, 슬레이트 틸)</summary>
    public static readonly Color TooltipCategoryRangeArea = new Color(45f / 255f, 212f / 255f, 191f / 255f, 1.0f);

    /// <summary>유닛 태그 카테고리 색상 (#FB923C, 웜 앰버 오렌지)</summary>
    public static readonly Color TooltipCategoryUnitTag = new Color(251f / 255f, 146f / 255f, 60f / 255f, 1.0f);

    /// <summary>FullBox 모드에서 다크 슬레이트 배경에 카테고리 색상을 섞는 틴트 비율</summary>
    public const float TooltipBoxTintStrength = 0.16f;

    public const string HEX_TOOLTIP_DEFAULT = HEX_ACCENT_GOLD;
    public const string HEX_TOOLTIP_BUFF = HEX_STATE_POSITIVE;
    public const string HEX_TOOLTIP_DEBUFF = HEX_STATE_NEGATIVE;
    public const string HEX_TOOLTIP_CARD_TAG = "#FFCC00";
    public const string HEX_TOOLTIP_COMBAT_ACTION = "#38BDF8";
    public const string HEX_TOOLTIP_CARD = "#32CD32";
    public const string HEX_TOOLTIP_RELIC = "#DA70D6";
    public const string HEX_TOOLTIP_RANGE_AREA = "#2DD4BF";
    public const string HEX_TOOLTIP_UNIT_TAG = "#FB923C";

    // -------------------------------------------------------------------------
    // 2-2. 카드·유물 공용 3단계 희귀도 컬러 토큰 (Common / Rare / Unique)
    // -------------------------------------------------------------------------

    /// <summary>일반(Common) 희귀도 색상 (#A8B3C7, 슬레이트 실버)</summary>
    public static readonly Color RarityCommon = new Color(168f / 255f, 179f / 255f, 199f / 255f, 1.0f);

    /// <summary>희귀(Rare) 희귀도 색상 (#5CA8FF, 사파이어 블루)</summary>
    public static readonly Color RarityRare = new Color(92f / 255f, 168f / 255f, 255f / 255f, 1.0f);

    /// <summary>유니크(Unique) 희귀도 색상 (#E5B85C, 앤틱 골드)</summary>
    public static readonly Color RarityUnique = new Color(229f / 255f, 184f / 255f, 92f / 255f, 1.0f);

    public const string HEX_RARITY_COMMON = "#A8B3C7";
    public const string HEX_RARITY_RARE = "#5CA8FF";
    public const string HEX_RARITY_UNIQUE = "#E5B85C";

    // -------------------------------------------------------------------------
    // 3. 형태 & 8px 여백 그리드 (Shape & Spacing Grid)
    // -------------------------------------------------------------------------

    /// <summary>기본 여백 그리드 단위 (8px 고정)</summary>
    public const float GridUnit = 8f;

    /// <summary>8px (1x 그리드) — 밀착 간격, 태그 간격</summary>
    public const float SpaceXS = 8f;

    /// <summary>16px (2x 그리드) — 기본 패딩, 요소 간 표준 간격</summary>
    public const float SpaceSM = 16f;

    /// <summary>24px (3x 그리드) — 패널 내부 여백, 섹션 간 간격</summary>
    public const float SpaceMD = 24f;

    /// <summary>32px (4x 그리드) — 대형 패널 외곽 패딩, 주요 그룹 간격</summary>
    public const float SpaceLG = 32f;

    /// <summary>48px (6x 그리드) — 화면 외곽 안전 여백</summary>
    public const float SpaceXL = 48f;

    /// <summary>얇은 테두리/구분선 두께 (1px)</summary>
    public const float BorderThin = 1f;

    /// <summary>강조 테두리/구분선 두께 (2px)</summary>
    public const float BorderThick = 2f;

    /// <summary>직각 모서리 반경 (0px)</summary>
    public const float CornerRadiusSharp = 0f;

    /// <summary>미세 라운드 최소 반경 (2px)</summary>
    public const float CornerRadiusMin = 2f;

    /// <summary>미세 라운드 최대 반경 (4px)</summary>
    public const float CornerRadiusMax = 4f;

    /// <summary>화자명·헤더 좌측 강조 세로 바 기본 너비 (4px)</summary>
    public const float AccentBarWidth = 4f;

    // -------------------------------------------------------------------------
    // 4. 타이포그래피 위계 (3단계 고정: Header / Body / Caption)
    // -------------------------------------------------------------------------

    /// <summary>Header(화자명·패널 제목) 표준 폰트 크기</summary>
    public const float HeaderFontSize = 26f;

    /// <summary>Body(본문·선택지) 표준 폰트 크기</summary>
    public const float BodyFontSize = 18f;

    /// <summary>Caption(조건·보상 태그·보조 설명) 표준 폰트 크기</summary>
    public const float CaptionFontSize = 14f;

    /// <summary>유저 노출 최소 가독 폰트 크기 (14px)</summary>
    public const float MinReadableFontSize = 14f;

    // -------------------------------------------------------------------------
    // 4-1. 해상도 스케일링 및 안전 영역 규격 (1920x1080 기준)
    // -------------------------------------------------------------------------

    /// <summary>전역 스크린 캔버스 기준 해상도 (1920x1080)</summary>
    public static readonly Vector2 ReferenceResolution = new Vector2(1920f, 1080f);

    /// <summary>전역 스크린 캔버스 균형 스케일 매치 (0.5)</summary>
    public const float DefaultMatchWidthOrHeight = 0.5f;

    /// <summary>하단 공용 버튼/푸터 영역 대비 스크롤/리스트 최소 하단 오프셋 (120px)</summary>
    public const float BottomSafeAreaMinOffset = 120f;

    /// <summary>스크롤뷰 Content 최소 하단 패딩 (24px)</summary>
    public const int ScrollContentMinBottomPadding = 24;

    // -------------------------------------------------------------------------
    // 5. 기본 모션 템포 (LitMotion 기준)
    // -------------------------------------------------------------------------

    /// <summary>패널 열림/닫힘 기본 시간 (0.18s)</summary>
    public const float MotionPanelDuration = 0.18f;

    /// <summary>버튼 호버/프레스 반응 기본 시간 (0.08s)</summary>
    public const float MotionButtonHoverDuration = 0.08f;

    /// <summary>리스트/선택지 순차 등장 간격 (0.05s)</summary>
    public const float MotionListStaggerInterval = 0.05f;

    /// <summary>패널 등장 시작/종료 시 스케일 (0.96)</summary>
    public const float MotionPanelHiddenScale = 0.96f;

    /// <summary>버튼 호버 시 미세 강조 스케일 (1.02)</summary>
    public const float MotionButtonHoverScale = 1.02f;

    /// <summary>버튼 눌림 시 미세 축소 스케일 (0.98)</summary>
    public const float MotionButtonPressedScale = 0.98f;

    /// <summary>패널 열림 기본 이징</summary>
    public const Ease MotionPanelOpenEase = Ease.OutCubic;

    /// <summary>패널 닫힘 기본 이징</summary>
    public const Ease MotionPanelCloseEase = Ease.InCubic;

    /// <summary>버튼 호버 기본 이징</summary>
    public const Ease MotionHoverEase = Ease.OutQuad;

    /// <summary>리스트/선택지 순차 등장 기본 이징</summary>
    public const Ease MotionListEnterEase = Ease.OutCubic;

    // -------------------------------------------------------------------------
    // 6. 헬퍼 메서드
    // -------------------------------------------------------------------------

    /// <summary>
    /// 임의 픽셀 수치를 8px 그리드 배수로 스냅합니다.
    /// </summary>
    public static float SnapToGrid(float value)
    {
        return Mathf.Round(value / GridUnit) * GridUnit;
    }

    /// <summary>
    /// 주어진 픽셀 수치가 8px 그리드 배수인지 확인합니다.
    /// </summary>
    public static bool IsGridMultiple(float value, float tolerance = 0.001f)
    {
        float remainder = Mathf.Abs(value % GridUnit);
        return remainder <= tolerance || Mathf.Abs(remainder - GridUnit) <= tolerance;
    }

    /// <summary>
    /// 의미론적 색상 역할에 대응하는 Color를 반환합니다.
    /// </summary>
    public static Color GetSemanticColor(UISemanticColorRole role)
    {
        switch (role)
        {
            case UISemanticColorRole.Primary:
                return TextPrimary;
            case UISemanticColorRole.Secondary:
                return TextSecondary;
            case UISemanticColorRole.AccentGold:
                return AccentGold;
            case UISemanticColorRole.Positive:
                return StatePositive;
            case UISemanticColorRole.Negative:
                return StateNegative;
            case UISemanticColorRole.Disabled:
                return StateDisabled;
            default:
                return TextPrimary;
        }
    }

    /// <summary>
    /// 표면 역할에 대응하는 기본 배경색을 반환합니다.
    /// </summary>
    public static Color GetSurfaceColor(UISurfaceRole role)
    {
        switch (role)
        {
            case UISurfaceRole.Panel:
                return PanelBackground;
            case UISurfaceRole.ElevatedCard:
                return SurfaceElevated;
            case UISurfaceRole.Divider:
                return Divider;
            case UISurfaceRole.AccentBar:
                return AccentGold;
            case UISurfaceRole.DimOverlay:
                return DimOverlay;
            default:
                return PanelBackground;
        }
    }

    /// <summary>
    /// 타이포그래피 3단계 위계에 따른 표준 폰트 크기를 반환합니다.
    /// </summary>
    public static float GetFontSize(UITypographyRole role)
    {
        switch (role)
        {
            case UITypographyRole.Header:
                return HeaderFontSize;
            case UITypographyRole.Body:
                return BodyFontSize;
            case UITypographyRole.Caption:
                return CaptionFontSize;
            default:
                return BodyFontSize;
        }
    }

    /// <summary>
    /// 타이포그래피 3단계 위계에 따른 표준 FontStyles를 반환합니다.
    /// </summary>
    public static FontStyles GetFontStyle(UITypographyRole role)
    {
        return role == UITypographyRole.Header ? FontStyles.Bold : FontStyles.Normal;
    }

    /// <summary>
    /// 타이포그래피 3단계 위계에 따른 기본 텍스트 색상을 반환합니다.
    /// </summary>
    public static Color GetDefaultTextColor(UITypographyRole role)
    {
        return role == UITypographyRole.Caption ? TextSecondary : TextPrimary;
    }

    /// <summary>
    /// 대상 TMP_Text에 프로젝트 표준 3단계 타이포그래피(폰트·크기·굵기·색상)를 적용합니다.
    /// </summary>
    public static void ApplyTypography(
        TMP_Text text,
        UITypographyRole role,
        UISemanticColorRole? colorOverride = null,
        TMP_FontAsset overrideFont = null)
    {
        if (text == null)
        {
            return;
        }

        if (overrideFont != null)
        {
            text.font = overrideFont;
        }
        else if (text.font == null || TMPFontUtility.IsLiberationSans(text.font))
        {
            TMP_FontAsset resolved = TMPFontUtility.ResolveDefaultFont(text);
            if (resolved != null)
            {
                text.font = resolved;
            }
        }

        text.fontSize = GetFontSize(role);
        text.fontStyle = GetFontStyle(role);
        text.color = colorOverride.HasValue ? GetSemanticColor(colorOverride.Value) : GetDefaultTextColor(role);
    }

    /// <summary>
    /// 버튼 변형(Variant)에 따른 기본/호버/눌림/비활성 배경색과 테두리색을 반환합니다.
    /// </summary>
    public static void GetButtonColors(
        UIButtonStyleVariant variant,
        out Color normalBackground,
        out Color hoverBackground,
        out Color pressedBackground,
        out Color normalBorder,
        out Color hoverBorder,
        out Color normalLabel)
    {
        switch (variant)
        {
            case UIButtonStyleVariant.Primary:
                normalBackground = PrimaryButtonBackground;
                hoverBackground = PrimaryButtonHover;
                pressedBackground = SurfacePressed;
                normalBorder = AccentGold;
                hoverBorder = AccentGold;
                normalLabel = TextPrimary;
                break;

            case UIButtonStyleVariant.Danger:
                normalBackground = DangerButtonBackground;
                hoverBackground = DangerButtonHover;
                pressedBackground = SurfacePressed;
                normalBorder = StateNegative;
                hoverBorder = StateNegative;
                normalLabel = TextPrimary;
                break;

            case UIButtonStyleVariant.Ghost:
                normalBackground = GhostButtonBackground;
                hoverBackground = AccentGoldTint;
                pressedBackground = SurfacePressed;
                normalBorder = new Color(Border.r, Border.g, Border.b, 0f);
                hoverBorder = AccentGold;
                normalLabel = TextSecondary;
                break;

            case UIButtonStyleVariant.Secondary:
            default:
                normalBackground = SurfaceElevated;
                hoverBackground = SurfaceHover;
                pressedBackground = SurfacePressed;
                normalBorder = Border;
                hoverBorder = AccentGold;
                normalLabel = TextPrimary;
                break;
        }
    }

    /// <summary>
    /// Unity Button의 ColorBlock을 표준 0.08s 페이드 및 변형 컬러로 생성합니다.
    /// </summary>
    public static ColorBlock CreateButtonColorBlock(UIButtonStyleVariant variant)
    {
        GetButtonColors(
            variant,
            out Color normalBg,
            out Color hoverBg,
            out Color pressedBg,
            out _,
            out _,
            out _);

        ColorBlock block = ColorBlock.defaultColorBlock;
        block.normalColor = normalBg;
        block.highlightedColor = hoverBg;
        block.pressedColor = pressedBg;
        block.selectedColor = hoverBg;
        block.disabledColor = StateDisabled;
        block.colorMultiplier = 1f;
        block.fadeDuration = MotionButtonHoverDuration;
        return block;
    }

    /// <summary>
    /// TMP Rich Text 태그로 감싼 의미론적 색상 문자열을 생성합니다.
    /// </summary>
    public static string FormatSemanticRichText(string content, UISemanticColorRole role)
    {
        if (string.IsNullOrEmpty(content))
        {
            return string.Empty;
        }

        string hex;
        switch (role)
        {
            case UISemanticColorRole.Secondary:
                hex = HEX_TEXT_SECONDARY;
                break;
            case UISemanticColorRole.AccentGold:
                hex = HEX_ACCENT_GOLD;
                break;
            case UISemanticColorRole.Positive:
                hex = HEX_STATE_POSITIVE;
                break;
            case UISemanticColorRole.Negative:
                hex = HEX_STATE_NEGATIVE;
                break;
            case UISemanticColorRole.Disabled:
                hex = HEX_STATE_DISABLED;
                break;
            case UISemanticColorRole.Primary:
            default:
                hex = HEX_TEXT_PRIMARY;
                break;
        }

        return $"<color={hex}>{content}</color>";
    }

    /// <summary>
    /// 툴팁 시맨틱 카테고리에 대응하는 중앙 팔레트 Color를 반환합니다.
    /// </summary>
    public static Color GetTooltipCategoryColor(TooltipSemanticCategory category)
    {
        switch (category)
        {
            case TooltipSemanticCategory.Buff:
                return TooltipCategoryBuff;
            case TooltipSemanticCategory.Debuff:
                return TooltipCategoryDebuff;
            case TooltipSemanticCategory.CardTag:
                return TooltipCategoryCardTag;
            case TooltipSemanticCategory.CombatAction:
                return TooltipCategoryCombatAction;
            case TooltipSemanticCategory.Card:
                return TooltipCategoryCard;
            case TooltipSemanticCategory.Relic:
                return TooltipCategoryRelic;
            case TooltipSemanticCategory.RangeArea:
                return TooltipCategoryRangeArea;
            case TooltipSemanticCategory.UnitTag:
                return TooltipCategoryUnitTag;
            case TooltipSemanticCategory.Default:
            default:
                return AccentGold;
        }
    }

    /// <summary>
    /// 툴팁 시맨틱 카테고리에 대응하는 TMP Rich Text용 Hex 문자열을 반환합니다.
    /// </summary>
    public static string GetTooltipCategoryHex(TooltipSemanticCategory category)
    {
        switch (category)
        {
            case TooltipSemanticCategory.Buff:
                return HEX_TOOLTIP_BUFF;
            case TooltipSemanticCategory.Debuff:
                return HEX_TOOLTIP_DEBUFF;
            case TooltipSemanticCategory.CardTag:
                return HEX_TOOLTIP_CARD_TAG;
            case TooltipSemanticCategory.CombatAction:
                return HEX_TOOLTIP_COMBAT_ACTION;
            case TooltipSemanticCategory.Card:
                return HEX_TOOLTIP_CARD;
            case TooltipSemanticCategory.Relic:
                return HEX_TOOLTIP_RELIC;
            case TooltipSemanticCategory.RangeArea:
                return HEX_TOOLTIP_RANGE_AREA;
            case TooltipSemanticCategory.UnitTag:
                return HEX_TOOLTIP_UNIT_TAG;
            case TooltipSemanticCategory.Default:
            default:
                return HEX_TOOLTIP_DEFAULT;
        }
    }

    /// <summary>
    /// 카드·유물 공용 3단계 희귀도에 대응하는 중앙 팔레트 Color를 반환합니다.
    /// </summary>
    public static Color GetItemRarityColor(ItemRarity rarity)
    {
        switch (rarity)
        {
            case ItemRarity.Rare:
                return RarityRare;
            case ItemRarity.Unique:
                return RarityUnique;
            case ItemRarity.Common:
            default:
                return RarityCommon;
        }
    }

    /// <summary>
    /// 카드·유물 공용 3단계 희귀도에 대응하는 TMP Rich Text / HTML Hex 문자열을 반환합니다.
    /// </summary>
    public static string GetItemRarityHex(ItemRarity rarity)
    {
        switch (rarity)
        {
            case ItemRarity.Rare:
                return HEX_RARITY_RARE;
            case ItemRarity.Unique:
                return HEX_RARITY_UNIQUE;
            case ItemRarity.Common:
            default:
                return HEX_RARITY_COMMON;
        }
    }

    /// <summary>
    /// FullBox 스타일 모드에서 툴팁 박스 배경에 적용할 은은한 카테고리 틴트 색상을 계산합니다.
    /// 본문 가독성을 해치지 않도록 다크 슬레이트 기본 배경 위에 약한 비율로 혼합합니다.
    /// </summary>
    public static Color GetTooltipBoxBackgroundColor(TooltipSemanticCategory category)
    {
        if (category == TooltipSemanticCategory.Default)
        {
            return PanelBackground;
        }

        Color accent = GetTooltipCategoryColor(category);
        Color tinted = Color.Lerp(PanelBackground, accent, TooltipBoxTintStrength);
        tinted.a = PanelBackground.a;
        return tinted;
    }
}
