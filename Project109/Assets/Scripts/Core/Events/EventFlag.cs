using System;
using UnityEngine;

namespace EventStructs
{
    [Flags]
    public enum DamageFlag
    {
        Normal = 0,
        IgnoreShield = 1 << 0,    // 실드 블록 무시 (ex. 관통/체력 상실)
        NoCasterEvents = 1 << 1,  // 공격자의 콜백 이벤트 (힘/약화/흡혈 등) 무발생
        NoTargetEvents = 1 << 2,  // 피격자의 콜백 이벤트 (취약/가시 반사 등) 무발생
        Reflected = 1 << 3,       // 가시/반사 데미지 (독립 비트 — 재반사·방향 보정·피격 회전 차단)
        Collision = 1 << 4,       // 넉백 벽/유닛 충돌 데미지 (독립 비트 — 실드 상쇄, 힘·취약·정후면·가시·피격 회전 제외)
        Preview = 1 << 5,         // 마우스 호버/인텐트 예상 피해 시뮬레이션 전용 (1회성 유물·버프 카운터 소모 차단)
        Charge = 1 << 6,          // 돌진 공격 피해 (0칸 인접 시전 포함, 가시 추가 피해 및 돌진 유물 트리거 대상)
        Cancel = 1 << 7,          // 시스템 면역·피해 유형 면역·무적 등에 의한 피해 자체 무효화(취소)

        // --- 조합 프리셋(Presets) ---
        NoEvents = NoCasterEvents | NoTargetEvents,                       // 비공격성 지속피해 등 (실드 상쇄, 공격/피격 이벤트 제외)
        HPLoss = IgnoreShield | NoCasterEvents | NoTargetEvents,          // 순수 체력 상실 (직접, 실드 관통)
    }

    [Flags]
    public enum HealFlag
    {
        Normal = 0,
        OverHeal = 1 << 0,       // 최대 생명력을 초과해서 회복
        NoCasterEvents = 1 << 1, // 시전자의 회복 증가 버프 등 무시
        NoTargetEvents = 1 << 2, // 대상자의 피격/회복 유물 등 무시

        // --- 임의의 조합 프리셋 ---
        Regen = NoCasterEvents | NoTargetEvents, // 일반 회복이 아닌 재생/지속회복
    }

    [Flags]
    public enum StaminaFlag
    {
        Normal = 0,
        OverStamina = 1 << 0,
        NoCasterEvents = 1 << 1,
        NoTargetEvents = 1 << 2,
        Drain = 1 << 3,

        // --- 임의의 조합 프리셋 ---
        Regen = NoCasterEvents | NoTargetEvents,
    }

    [Flags]
    public enum ShieldFlag
    {
        Normal = 0,
        NoCasterEvents = 1 << 1,
        NoTargetEvents = 1 << 2,
    }

    [Flags]
    public enum CardFlag
    {
        Normal = 0,
        NoExhaust = 1 << 0,      // 카드가 원래 가지고 있는 소멸 무시
        NoDiscard = 1 << 1,      // 사용 후 묘지로 가지 않음 (특수 처리용)
        NoCasterEvents = 1 << 2, // 카드 사용 관련 이벤트 발동 안함
        FreeToPlay = 1 << 3,         // 코스트 소모 없이 사용 (조건 성립 플래그로 쓰임)
        Exhaust = 1 << 4,        // 이번 카드 사용 시 강제 소멸
        Cancel = 1 << 5,         // 버프/디버프 등에 의해 카드 사용 시도 차단

        // --- 임의의 조합 프리셋 ---
        AutoPlayed = NoCasterEvents, // 강제 시전
    }

    [Flags]
    public enum MoveFlag
    {
        Normal = 0,
        Teleport = 1 << 0,       // 이동 경로의 함정/효과 무시 (순간이동)
        Forced = 1 << 1,         // 밀치기, 당기기 등 강제 이동
        NoCasterEvents = 1 << 2,
        Dash = 1 << 3,           // 돌진/대시 이동 (DashToTile/DashTo/폭주기관차 전진 전용 — 돌격수의 박차 스택 누적 대상)
    }

    [Flags]
    public enum EffectFlag
    {
        Normal = 0,
        Unremovable = 1 << 0,    // '모든 버프 해제' 계열로 지워지지 않는 고유/영구 버프
        NoTargetEvents = 1 << 1, // 대상자의 "버프를 받을 때" 등의 이벤트/유물 등 무시
        Cancel = 1 << 2,         // 캐스팅 중인 기술 취소 / 이펙트 부여 무효화
        AddDuration = 1 << 3,    // 동명 Time 상태이상 재부여 시 지속시간 합산 (기본은 Max, Stun은 항상 Max 고정)
    }
}
