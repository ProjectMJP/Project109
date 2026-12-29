using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.ObjectGraphVisitors;

namespace Project109.ModContentEditor.Core.Yaml
{
    /// <summary>
    /// 순회 중인 컨테이너 타입을 스택으로 추적하여,
    /// C# 프로토타입 인스턴스의 실제 초기값(비-0 기본값 포함)과 동일한 멤버만 생략하는 Visitor입니다.
    /// (IDictionary 엔트리는 EnterMapping(IObjectDescriptor, ...) 경로로 진입하므로 0 값도 보존됩니다.)
    /// </summary>
    public sealed class PrototypeDefaultValuesVisitor : ChainedObjectGraphVisitor
    {
        private static readonly ConcurrentDictionary<Type, object> PrototypeCache =
            new ConcurrentDictionary<Type, object>();

        private static readonly HashSet<(Type, string)> AlwaysEmitKeys = new HashSet<(Type, string)>
        {
            // CardData 기본 출력 키
            (typeof(CardData), "cardName"),
            (typeof(CardData), "cardType"),
            (typeof(CardData), "targetType"),
            (typeof(CardData), "targetMinDistance"),
            (typeof(CardData), "targetMaxDistance"),
            (typeof(CardData), "rarity"),
            (typeof(CardData), "obtainSource"),
            (typeof(CardData), "stamina"),
            (typeof(CardData), "description"),

            // NPCUnitData 기본 출력 키
            (typeof(NPCUnitData), "unitId"),
            (typeof(NPCUnitData), "monsterType"),
            (typeof(NPCUnitData), "appearLevel"),
            (typeof(NPCUnitData), "threatCost"),
            (typeof(NPCUnitData), "characterStat"),

            // CharacterStat 기본 출력 키
            (typeof(CharacterStat), "maxHealth"),
            (typeof(CharacterStat), "maxStamina"),
            (typeof(CharacterStat), "staminaRegenPerSecond"),
            (typeof(CharacterStat), "moveStaminaCost"),

            // DialogueData / DialogueNode / ChoiceData 기본 출력 키
            (typeof(DialogueData), "dialogueID"),
            (typeof(DialogueData), "startNodeID"),
            (typeof(DialogueData), "nodes"),
            (typeof(DialogueNode), "nodeID"),
            (typeof(DialogueNode), "speakerName"),
            (typeof(DialogueNode), "lines"),
            (typeof(ChoiceData), "description"),
            (typeof(ChoiceData), "nextNodeID"),
            (typeof(ChoiceData), "luaScript")
        };

        private readonly Stack<Type> _containerTypeStack = new Stack<Type>();

        public PrototypeDefaultValuesVisitor(IObjectGraphVisitor<IEmitter> nextVisitor)
            : base(nextVisitor)
        {
        }

        public override void VisitMappingStart(IObjectDescriptor mapping, Type keyType, Type valueType, IEmitter context, ObjectSerializer serializer)
        {
            _containerTypeStack.Push(mapping.Type);
            base.VisitMappingStart(mapping, keyType, valueType, context, serializer);
        }

        public override void VisitMappingEnd(IObjectDescriptor mapping, IEmitter context, ObjectSerializer serializer)
        {
            base.VisitMappingEnd(mapping, context, serializer);
            if (_containerTypeStack.Count > 0)
            {
                _containerTypeStack.Pop();
            }
        }

        public override bool EnterMapping(IPropertyDescriptor key, IObjectDescriptor value, IEmitter context, ObjectSerializer serializer)
        {
            object actualValue = value.Value;
            if (actualValue == null)
            {
                return false;
            }

            Type containerType = _containerTypeStack.Count > 0 ? _containerTypeStack.Peek() : null;
            bool alwaysEmit = containerType != null && AlwaysEmitKeys.Contains((containerType, key.Name));

            // 빈 컬렉션/딕셔너리 생략 (문자열 제외)
            if (!alwaysEmit && actualValue is IEnumerable enumerable && !(actualValue is string))
            {
                if (!HasAnyElement(enumerable))
                {
                    return false;
                }
            }

            if (alwaysEmit)
            {
                return base.EnterMapping(key, value, context, serializer);
            }

            if (containerType != null)
            {
                object prototype = GetOrCreatePrototype(containerType);
                if (prototype != null)
                {
                    IObjectDescriptor defaultDescriptor = key.Read(prototype);
                    object defaultValue = defaultDescriptor != null ? defaultDescriptor.Value : null;
                    if (ValuesEqual(actualValue, defaultValue))
                    {
                        return false;
                    }
                }
            }

            return base.EnterMapping(key, value, context, serializer);
        }

        private static object GetOrCreatePrototype(Type type)
        {
            return PrototypeCache.GetOrAdd(type, t =>
            {
                if (t == null || t.IsAbstract || t.IsInterface || t == typeof(string))
                {
                    return null;
                }

                if (typeof(IDictionary).IsAssignableFrom(t) || typeof(IList).IsAssignableFrom(t))
                {
                    return null;
                }

                if (!t.IsValueType && t.GetConstructor(Type.EmptyTypes) == null)
                {
                    return null;
                }

                try
                {
                    return Activator.CreateInstance(t);
                }
                catch
                {
                    return null;
                }
            });
        }

        private static bool HasAnyElement(IEnumerable enumerable)
        {
            IEnumerator enumerator = enumerable.GetEnumerator();
            try
            {
                return enumerator.MoveNext();
            }
            finally
            {
                if (enumerator is IDisposable disposable)
                {
                    disposable.Dispose();
                }
            }
        }

        private static bool ValuesEqual(object actual, object prototypeDefault)
        {
            if (actual == null && prototypeDefault == null) return true;
            if (actual == null || prototypeDefault == null) return false;

            if (actual is float af && prototypeDefault is float df)
            {
                return Math.Abs(af - df) < 1e-6f;
            }

            if (actual is double ad && prototypeDefault is double dd)
            {
                return Math.Abs(ad - dd) < 1e-9;
            }

            // 컬렉션/딕셔너리는 빈 여부만 위에서 검사하므로, 비어있지 않으면 항상 출력
            if (actual is IEnumerable && !(actual is string))
            {
                return false;
            }

            return Equals(actual, prototypeDefault);
        }
    }
}
