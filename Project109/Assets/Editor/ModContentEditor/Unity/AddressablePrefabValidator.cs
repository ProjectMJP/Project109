using System;
using System.Collections.Generic;
using System.Linq;
using Project109.ModContentEditor.Core.Validation;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;
using UnityEngine;

namespace Project109.ModContentEditor.Unity
{
    /// <summary>
    /// AddressableAssetSettings에서 AssetCacheManager.TryGetModel의 실제 런타임 계약:
    /// 1) Addressables 등록 여부, 2) "Model" 라벨 보유, 3) 프리팹 파일명(mainAsset.name) 일치,
    /// 4) Character 컴포넌트 포함 여부를 통합 검증합니다.
    /// </summary>
    public sealed class AddressablePrefabValidator : IPrefabAddressValidator
    {
        public const string RequiredModelLabel = "Model";

        private readonly Dictionary<string, PrefabValidationResult> _cacheByAddress =
            new Dictionary<string, PrefabValidationResult>(StringComparer.Ordinal);
        private readonly List<string> _validAddresses = new List<string>();
        private bool _initialized;

        public void Refresh()
        {
            _cacheByAddress.Clear();
            _validAddresses.Clear();
            _initialized = true;

            AddressableAssetSettings settings = AddressableAssetSettingsDefaultObject.Settings;
            if (settings == null || settings.groups == null)
            {
                return;
            }

            var validSet = new HashSet<string>(StringComparer.Ordinal);
            foreach (AddressableAssetGroup group in settings.groups)
            {
                if (group == null || group.entries == null) continue;

                foreach (AddressableAssetEntry entry in group.entries)
                {
                    if (entry == null) continue;

                    string assetName = entry.MainAsset != null ? entry.MainAsset.name : string.Empty;
                    string key = !string.IsNullOrEmpty(entry.address) ? entry.address : assetName;
                    if (string.IsNullOrEmpty(key)) continue;

                    bool hasModelLabel = entry.labels != null && entry.labels.Contains(RequiredModelLabel);
                    GameObject go = entry.MainAsset as GameObject;
                    bool matchesName = go != null && string.Equals(go.name, key, StringComparison.Ordinal);
                    bool hasCharacter = go != null && go.GetComponent<Character>() != null;

                    var res = new PrefabValidationResult
                    {
                        ExistsInAddressables = true,
                        HasModelLabel = hasModelLabel,
                        MatchesPrefabFileName = matchesName,
                        HasCharacterComponent = hasCharacter,
                        ResolvedAssetPath = entry.AssetPath ?? string.Empty
                    };

                    if (res.IsValid)
                    {
                        res.Message = "유효한 Model 프리팹입니다.";
                        validSet.Add(key);
                    }
                    else
                    {
                        var reasons = new List<string>();
                        if (!hasModelLabel) reasons.Add("\"Model\" 라벨 누락");
                        if (go == null) reasons.Add("GameObject 프리팹 아님");
                        else if (!matchesName) reasons.Add($"파일명('{go.name}') != 주소('{key}')");
                        if (!hasCharacter) reasons.Add("Character 컴포넌트 누락");
                        res.Message = string.Join(", ", reasons);
                    }

                    _cacheByAddress[key] = res;

                    // Address가 파일명과 다른 경우에도 TryGetModel(mainAsset.name) 조회 가능성을 기록
                    if (!string.IsNullOrEmpty(assetName) && !string.Equals(assetName, key, StringComparison.Ordinal) &&
                        !_cacheByAddress.ContainsKey(assetName))
                    {
                        _cacheByAddress[assetName] = new PrefabValidationResult
                        {
                            ExistsInAddressables = true,
                            HasModelLabel = hasModelLabel,
                            MatchesPrefabFileName = go != null,
                            HasCharacterComponent = hasCharacter,
                            ResolvedAssetPath = entry.AssetPath ?? string.Empty,
                            Message = res.IsValid
                                ? "유효한 Model 프리팹입니다."
                                : $"Address('{key}')와 파일명('{assetName}') 불일치: {res.Message}"
                        };

                        if (hasModelLabel && go != null && hasCharacter)
                        {
                            validSet.Add(assetName);
                        }
                    }
                }
            }

            _validAddresses.AddRange(validSet.OrderBy(a => a, StringComparer.Ordinal));
        }

        public PrefabValidationResult ValidateUnitPrefab(string address)
        {
            if (!_initialized)
            {
                Refresh();
            }

            if (string.IsNullOrWhiteSpace(address))
            {
                return new PrefabValidationResult
                {
                    Message = "프리팹 주소가 비어 있습니다."
                };
            }

            if (_cacheByAddress.TryGetValue(address.Trim(), out PrefabValidationResult cached))
            {
                return cached;
            }

            return new PrefabValidationResult
            {
                ExistsInAddressables = false,
                Message = "Addressables에 등록되지 않았습니다."
            };
        }

        public IReadOnlyList<string> GetValidModelPrefabAddresses()
        {
            if (!_initialized)
            {
                Refresh();
            }

            return _validAddresses;
        }
    }
}
