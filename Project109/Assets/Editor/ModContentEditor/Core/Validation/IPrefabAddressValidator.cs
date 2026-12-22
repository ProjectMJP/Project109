using System.Collections.Generic;

namespace Project109.ModContentEditor.Core.Validation
{
    public sealed class PrefabValidationResult
    {
        public bool ExistsInAddressables { get; set; }
        public bool HasModelLabel { get; set; }
        public bool MatchesPrefabFileName { get; set; }
        public bool HasCharacterComponent { get; set; }
        public string ResolvedAssetPath { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;

        public bool IsValid =>
            ExistsInAddressables &&
            HasModelLabel &&
            MatchesPrefabFileName &&
            HasCharacterComponent;
    }

    /// <summary>
    /// 유닛 프리팹의 Addressables 런타임 계약(AssetCacheManager.TryGetModel 일치) 검증 인터페이스입니다.
    /// </summary>
    public interface IPrefabAddressValidator
    {
        PrefabValidationResult ValidateUnitPrefab(string address);
        IReadOnlyList<string> GetValidModelPrefabAddresses();
        void Refresh();
    }
}
