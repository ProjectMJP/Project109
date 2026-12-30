using System;
using System.Collections.Generic;
using GameItem.Types;

namespace Project109.ModContentEditor.Core.Workspace
{
    public enum CardEditorTabKind
    {
        PlayerCard,
        EnemyCard
    }

    /// <summary>
    /// 동일한 CardData 스키마(YAML/Cards/)를 플레이어 카드 탭과 적 카드 탭으로 분류하고
    /// 탭별 신규 콘텐츠 기본 팩토리를 제공합니다.
    /// </summary>
    public static class CardTabClassifier
    {
        public const string EnemyCardPrefix = "적_";
        public const string LegacyEnemyCardNamePrefix = "몬스터 ";

        public static bool IsEnemyCard(CardData card, ISet<string> enemyReferencedCardIds)
        {
            if (card == null || string.IsNullOrEmpty(card.cardName))
            {
                return false;
            }

            if (card.cardName.StartsWith(EnemyCardPrefix, StringComparison.Ordinal))
            {
                return true;
            }

            if (card.obtainSource == ItemObtainSource.TestOnly)
            {
                if (card.cardName.StartsWith(LegacyEnemyCardNamePrefix, StringComparison.Ordinal))
                {
                    return true;
                }

                if (enemyReferencedCardIds != null && enemyReferencedCardIds.Contains(card.cardName))
                {
                    return true;
                }
            }

            return false;
        }

        public static CardEditorTabKind Classify(CardData card, ISet<string> enemyReferencedCardIds)
        {
            return IsEnemyCard(card, enemyReferencedCardIds)
                ? CardEditorTabKind.EnemyCard
                : CardEditorTabKind.PlayerCard;
        }

        public static CardData CreateNewPlayerCard(string cardName)
        {
            return new CardData
            {
                cardName = cardName ?? string.Empty,
                cardType = "Attack",
                targetType = "SingleEnemy",
                targetMinDistance = 1,
                targetMaxDistance = 1,
                targetCount = 1,
                minTargetCount = 1,
                allowDuplicateTarget = true,
                rarity = ItemRarity.Common,
                obtainSource = ItemObtainSource.Standard,
                stamina = 3,
                description = string.Empty,
                weaponClasses = new List<string>(),
                defaultTags = new List<string>(),
                baseValues = new Dictionary<string, float>(),
                additionalEffectAreaList = new List<EffectArea>(),
                specialUpgrades = new List<CardUpgradeOptionData>()
            };
        }

        public static CardData CreateNewEnemyCard(string cardName)
        {
            string normalizedId = cardName ?? string.Empty;
            if (!string.IsNullOrEmpty(normalizedId) && !normalizedId.StartsWith(EnemyCardPrefix, StringComparison.Ordinal))
            {
                normalizedId = EnemyCardPrefix + normalizedId;
            }

            return new CardData
            {
                cardName = normalizedId,
                cardType = "Attack",
                targetType = "SingleEnemy",
                targetMinDistance = 1,
                targetMaxDistance = 1,
                targetCount = 1,
                minTargetCount = 1,
                allowDuplicateTarget = true,
                rarity = ItemRarity.Common,
                obtainSource = ItemObtainSource.TestOnly,
                stamina = 6,
                description = string.Empty,
                weaponClasses = new List<string> { WeaponClassRegistry.CommonKey },
                defaultTags = new List<string>(),
                baseValues = new Dictionary<string, float>(),
                additionalEffectAreaList = new List<EffectArea>(),
                specialUpgrades = new List<CardUpgradeOptionData>()
            };
        }

        public static NPCUnitData CreateNewUnit(string unitId)
        {
            return new NPCUnitData
            {
                unitId = unitId ?? string.Empty,
                monsterType = "Normal",
                appearLevel = 1,
                threatCost = 1,
                hasATBTurn = true,
                phase2HealthRatioThreshold = 0.5f,
                unitTags = new List<string>(),
                characterStat = new CharacterStat
                {
                    maxHealth = 50f,
                    maxStamina = 8f,
                    staminaRegenPerSecond = 2.5f,
                    moveStaminaCost = 2
                }
            };
        }

        public static DialogueData CreateNewDialogue(string dialogueId)
        {
            return new DialogueData
            {
                dialogueID = dialogueId ?? string.Empty,
                startNodeID = "START",
                nodes = new List<DialogueNode>
                {
                    new DialogueNode
                    {
                        nodeID = "START",
                        speakerName = string.Empty,
                        lines = new List<string> { "대사를 입력하세요." },
                        choices = new List<ChoiceData>
                        {
                            new ChoiceData
                            {
                                description = "대화를 끝마친다.",
                                nextNodeID = string.Empty,
                                luaScript = string.Empty
                            }
                        }
                    }
                }
            };
        }
    }
}
