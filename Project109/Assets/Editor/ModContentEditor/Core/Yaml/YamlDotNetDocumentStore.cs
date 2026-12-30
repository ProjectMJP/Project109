using System;
using System.Collections.Generic;
using Project109.ModContentEditor.Core.IO;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;
using YamlDotNet.Serialization.ObjectGraphVisitors;

namespace Project109.ModContentEditor.Core.Yaml
{
    /// <summary>
    /// 엄격 역직렬화(ModLoader/ModIntegrityEditTests 일치) + 순수 데이터 정규화(PostDeserializeNormalize) +
    /// 표준화된 재직렬화를 제공하는 YamlDotNet 저장소 구현체입니다.
    /// </summary>
    public sealed class YamlDotNetDocumentStore : IYamlDocumentStore
    {
        private readonly IDeserializer _deserializer;
        private readonly ISerializer _serializer;
        private readonly CanonicalScalarQuotingEmitter _quotingEmitter;
        private readonly object _serializeLock = new object();

        public YamlDotNetDocumentStore()
        {
            // ModLoader 및 ModIntegrityEditTests와 동일한 엄격 역직렬화 (IgnoreUnmatchedProperties 미사용)
            _deserializer = new DeserializerBuilder()
                .WithNamingConvention(CamelCaseNamingConvention.Instance)
                .Build();

            CanonicalScalarQuotingEmitter createdEmitter = null;
            _serializer = new SerializerBuilder()
                .WithNamingConvention(CamelCaseNamingConvention.Instance)
                .WithNewLine("\n")
                .WithIndentedSequences()
                .DisableAliases()
                .WithoutEmissionPhaseObjectGraphVisitor<DefaultValuesObjectGraphVisitor>()
                .WithTypeInspector(inner => new CanonicalPropertyTypeInspector(inner), loc => loc.OnTop())
                .WithEmissionPhaseObjectGraphVisitor(args => new PrototypeDefaultValuesVisitor(args.InnerVisitor), loc => loc.OnTop())
                .WithEventEmitter(inner =>
                {
                    createdEmitter = new CanonicalScalarQuotingEmitter(inner);
                    return createdEmitter;
                }, loc => loc.OnTop())
                .Build();

            _quotingEmitter = createdEmitter;
        }

        public T Deserialize<T>(string yaml) where T : class
        {
            if (string.IsNullOrWhiteSpace(yaml))
            {
                return null;
            }

            T model = _deserializer.Deserialize<T>(yaml);
            PostDeserializeNormalize(model);
            return model;
        }

        public string Serialize<T>(T model) where T : class
        {
            if (model == null)
            {
                throw new ArgumentNullException(nameof(model));
            }

            lock (_serializeLock)
            {
                try
                {
                    _quotingEmitter?.Reset();
                    string serialized = _serializer.Serialize(model);
                    return serialized.Replace("\r\n", "\n");
                }
                finally
                {
                    _quotingEmitter?.Reset();
                }
            }
        }

        public T Load<T>(IModFileSystem fileSystem, string path) where T : class
        {
            if (fileSystem == null) throw new ArgumentNullException(nameof(fileSystem));
            string yaml = fileSystem.ReadAllText(path);
            return Deserialize<T>(yaml);
        }

        public void Save<T>(IModFileSystem fileSystem, string path, T model) where T : class
        {
            if (fileSystem == null) throw new ArgumentNullException(nameof(fileSystem));
            string yaml = Serialize(model);
            fileSystem.WriteAllText(path, yaml);
        }

        /// <summary>
        /// LuaEnv 없이 역직렬화되는 에디터 환경에서 CardData.ResolveAndValidate의
        /// 순수 데이터 정규화(specialUpgrades Unique 고정, parsedTargetType 동기화, 컬렉션 널 방어)를 동일하게 수행합니다.
        /// </summary>
        public static void PostDeserializeNormalize<T>(T model) where T : class
        {
            if (model is CardData card)
            {
                if (card.weaponClasses == null) card.weaponClasses = new List<string>();
                if (card.defaultTags == null) card.defaultTags = new List<string>();
                if (card.baseValues == null) card.baseValues = new Dictionary<string, float>();
                if (card.additionalEffectAreaList == null) card.additionalEffectAreaList = new List<EffectArea>();
                if (card.specialUpgrades == null) card.specialUpgrades = new List<CardUpgradeOptionData>();

                card.parsedTargetType = CardData.ParseTargetType(card.targetType);

                for (int i = 0; i < card.specialUpgrades.Count; i++)
                {
                    CardUpgradeOptionData opt = card.specialUpgrades[i];
                    if (opt == null) continue;

                    opt.tier = CardUpgradeTier.Unique;
                    opt.IsCardSignature = true;
                    NormalizeUpgradeOptionCollections(opt);
                }
            }
            else if (model is NPCUnitData unit)
            {
                if (unit.unitTags == null) unit.unitTags = new List<string>();
            }
            else if (model is CardUpgradeOptionData upgradeOption)
            {
                NormalizeUpgradeOptionCollections(upgradeOption);
            }
            else if (model is DialogueData dialogue)
            {
                if (dialogue.dialogueID == null) dialogue.dialogueID = string.Empty;
                if (dialogue.startNodeID == null) dialogue.startNodeID = string.Empty;
                if (dialogue.nodes == null) dialogue.nodes = new List<DialogueNode>();

                for (int i = 0; i < dialogue.nodes.Count; i++)
                {
                    DialogueNode node = dialogue.nodes[i];
                    if (node == null) continue;

                    if (node.nodeID == null) node.nodeID = string.Empty;
                    if (node.speakerName == null) node.speakerName = string.Empty;
                    if (node.lines == null) node.lines = new List<string>();
                    if (node.choices == null) node.choices = new List<ChoiceData>();

                    for (int c = 0; c < node.choices.Count; c++)
                    {
                        ChoiceData choice = node.choices[c];
                        if (choice == null) continue;

                        if (choice.description == null) choice.description = string.Empty;
                        if (choice.nextNodeID == null) choice.nextNodeID = string.Empty;
                        if (choice.luaScript == null) choice.luaScript = string.Empty;
                    }
                }
            }
        }

        private static void NormalizeUpgradeOptionCollections(CardUpgradeOptionData opt)
        {
            if (opt.allowedCardTypes == null) opt.allowedCardTypes = new List<string>();
            if (opt.allowedWeaponClasses == null) opt.allowedWeaponClasses = new List<string>();
            if (opt.allowedTargetTypes == null) opt.allowedTargetTypes = new List<string>();
            if (opt.excludeTargetTypes == null) opt.excludeTargetTypes = new List<string>();
            if (opt.excludeCardIds == null) opt.excludeCardIds = new List<string>();
            if (opt.allowedBaseAreaTypes == null) opt.allowedBaseAreaTypes = new List<string>();
            if (opt.requiredValueKeys == null) opt.requiredValueKeys = new List<string>();
            if (opt.excludeValueKeys == null) opt.excludeValueKeys = new List<string>();
            if (opt.requiredTags == null) opt.requiredTags = new List<string>();
            if (opt.excludeTags == null) opt.excludeTags = new List<string>();
            if (opt.excludeDescriptionKeywords == null) opt.excludeDescriptionKeywords = new List<string>();
            if (opt.percentTargetKeys == null) opt.percentTargetKeys = new List<string>();
            if (opt.valueDeltas == null) opt.valueDeltas = new Dictionary<string, float>();
            if (opt.valuePercentBoosts == null) opt.valuePercentBoosts = new Dictionary<string, float>();
            if (opt.targetValueKeys == null) opt.targetValueKeys = new List<string>();
            if (opt.valueOverrides == null) opt.valueOverrides = new Dictionary<string, float>();
            if (opt.extraStatModifiers == null) opt.extraStatModifiers = new List<CardUpgradeStatModifierData>();
            if (opt.addTags == null) opt.addTags = new List<string>();
            if (opt.removeTags == null) opt.removeTags = new List<string>();
        }
    }
}
