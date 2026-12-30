using System;
using System.Collections.Generic;
using System.Linq;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.TypeInspectors;

namespace Project109.ModContentEditor.Core.Yaml
{
    /// <summary>
    /// SerializerBuilder의 내부 CompositeTypeInspector(public 필드 + 프로퍼티)를 래핑하여:
    /// 1) public 필드(CharacterStat, EffectArea 등)를 모두 보존하고,
    /// 2) 쓰기 불가능한 getter-only 프로퍼티(IIdentifiable.ID 등)를 제외하며,
    /// 3) 스키마 타입별 표준 YAML 키 순서를 강제합니다.
    /// </summary>
    public sealed class CanonicalPropertyTypeInspector : TypeInspectorSkeleton
    {
        private static readonly Dictionary<Type, Dictionary<string, int>> CanonicalOrderMaps =
            new Dictionary<Type, Dictionary<string, int>>
            {
                {
                    typeof(CardData), BuildOrderMap(new[]
                    {
                        "cardName",
                        "displayName",
                        "weaponClasses",
                        "cardType",
                        "intentType",
                        "vfxPreset",
                        "vfxColor",
                        "targetType",
                        "targetMinDistance",
                        "targetMaxDistance",
                        "targetCount",
                        "minTargetCount",
                        "allowDuplicateTarget",
                        "isPiercing",
                        "ignoreObstacles",
                        "rarity",
                        "obtainSource",
                        "stamina",
                        "consumesFrenzy",
                        "defaultTags",
                        "description",
                        "baseValues",
                        "additionalEffectAreaList",
                        "specialUpgrades"
                    })
                },
                {
                    typeof(NPCUnitData), BuildOrderMap(new[]
                    {
                        "unitId",
                        "prefabAddress",
                        "className",
                        "monsterType",
                        "appearLevel",
                        "threatCost",
                        "displayName",
                        "isBoss",
                        "phase2HealthRatioThreshold",
                        "hasATBTurn",
                        "isTaunt",
                        "unitTags",
                        "characterStat",
                        "minDropGoldAmount",
                        "maxDropGoldAmount"
                    })
                },
                {
                    typeof(EffectArea), BuildOrderMap(new[]
                    {
                        "areaType",
                        "distance",
                        "width",
                        "isPiercing",
                        "ignoreObstacles",
                        "pattern"
                    })
                },
                {
                    typeof(CharacterStat), BuildOrderMap(new[]
                    {
                        "maxHealth",
                        "maxStamina",
                        "staminaRegenPerSecond",
                        "moveStaminaCost"
                    })
                },
                {
                    typeof(CardUpgradeOptionData), BuildOrderMap(new[]
                    {
                        // 기본 메타
                        "upgradeId",
                        "displayName",
                        "description",
                        "tier",
                        "weight",
                        // 필터 계열
                        "allowedCardTypes",
                        "allowedWeaponClasses",
                        "allowedTargetTypes",
                        "excludeTargetTypes",
                        "excludeCardIds",
                        "minCost",
                        "maxCost",
                        "minBaseMaxDistance",
                        "maxBaseMaxDistance",
                        "minBaseTargetCount",
                        "requireEmptyBaseEffectArea",
                        "allowedBaseAreaTypes",
                        "requiredValueKeys",
                        "excludeValueKeys",
                        "requiredTags",
                        "excludeTags",
                        "excludeDescriptionKeywords",
                        // 코스트 계열
                        "costDelta",
                        "costDiscountPercentMin",
                        "costDiscountPercentMax",
                        "costDiscountPercentStep",
                        "costDiscountSnapUnit",
                        // 수치 계열
                        "dynamicPercentMin",
                        "dynamicPercentMax",
                        "dynamicPercentStep",
                        "percentTargetKeys",
                        "valueDeltas",
                        "valuePercentBoosts",
                        "targetValueKeys",
                        "targetKeyFlatDelta",
                        "valueOverrides",
                        // 공간/태그 계열
                        "minDistanceDelta",
                        "maxDistanceDelta",
                        "targetCountDelta",
                        "areaDistanceDelta",
                        "overrideEffectAreaList",
                        "extraDraw",
                        "extraShield",
                        "extraStamina",
                        "extraEffect",
                        "extraStatModifiers",
                        "duplicateCard",
                        "addTags",
                        "removeTags"
                    })
                },
                {
                    typeof(DialogueData), BuildOrderMap(new[]
                    {
                        "dialogueID",
                        "startNodeID",
                        "nodes"
                    })
                },
                {
                    typeof(DialogueNode), BuildOrderMap(new[]
                    {
                        "nodeID",
                        "speakerName",
                        "lines",
                        "choices"
                    })
                },
                {
                    typeof(ChoiceData), BuildOrderMap(new[]
                    {
                        "description",
                        "nextNodeID",
                        "luaScript"
                    })
                }
            };

        private readonly ITypeInspector _inner;

        public CanonicalPropertyTypeInspector(ITypeInspector inner)
        {
            _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        }

        public override string GetEnumName(Type enumType, string name)
        {
            return _inner.GetEnumName(enumType, name);
        }

        public override string GetEnumValue(object enumValue)
        {
            return _inner.GetEnumValue(enumValue);
        }

        public override IEnumerable<IPropertyDescriptor> GetProperties(Type type, object container)
        {
            List<IPropertyDescriptor> writable = _inner.GetProperties(type, container)
                .Where(p => p.CanWrite)
                .ToList();

            if (!CanonicalOrderMaps.TryGetValue(type, out Dictionary<string, int> orderMap))
            {
                return writable;
            }

            // 알려진 키는 지정된 표준 순서로, 미지정 키는 원래 상대 순서를 유지하여 뒤에 배치
            return writable
                .Select((prop, idx) => (prop, idx, rank: orderMap.TryGetValue(prop.Name, out int r) ? r : int.MaxValue))
                .OrderBy(x => x.rank)
                .ThenBy(x => x.idx)
                .Select(x => x.prop)
                .ToList();
        }

        private static Dictionary<string, int> BuildOrderMap(string[] orderedKeys)
        {
            var map = new Dictionary<string, int>(orderedKeys.Length, StringComparer.Ordinal);
            for (int i = 0; i < orderedKeys.Length; i++)
            {
                map[orderedKeys[i]] = i;
            }
            return map;
        }
    }
}
