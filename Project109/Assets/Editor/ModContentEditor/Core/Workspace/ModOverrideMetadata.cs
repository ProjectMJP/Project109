using System.Collections.Generic;

namespace Project109.ModContentEditor.Core.Workspace
{
    public enum ModOverrideState
    {
        Core,
        Override,
        ModOnly,
        Shadowed
    }

    /// <summary>
    /// 다중 모드 레이어 간 오버라이드 출처 및 다국어 키 마스킹 상태를 보관하는 메타데이터입니다.
    /// </summary>
    public sealed class ModOverrideMetadata
    {
        public List<string> DefinedInMods { get; } = new List<string>();
        public string EffectiveMod { get; set; } = string.Empty;
        public string ShadowedByMod { get; set; } = string.Empty;
        public bool IsOverridden { get; set; }
        public ModOverrideState State { get; set; } = ModOverrideState.Core;

        // 다국어 파일(Localization/*.yaml) 오버라이드 키 존재 여부
        public bool HasLocalizedNameKey { get; set; }
        public string LocalizedNameSource { get; set; } = string.Empty;
        public bool HasLocalizedDescKey { get; set; }
        public string LocalizedDescSource { get; set; } = string.Empty;

        public string GetBadgeText()
        {
            switch (State)
            {
                case ModOverrideState.Shadowed:
                    return string.IsNullOrEmpty(ShadowedByMod) ? "Shadowed" : $"Shadowed (by {ShadowedByMod})";
                case ModOverrideState.Override:
                    return "Override";
                case ModOverrideState.ModOnly:
                    return "Mod Only";
                default:
                    return "Core";
            }
        }
    }
}
