using System;
using System.Collections.Generic;
using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.EventEmitters;

namespace Project109.ModContentEditor.Core.Yaml
{
    /// <summary>
    /// YAML 이벤트 스트림에서 Mapping Key와 Value/Sequence 원소 문맥을 구분하여:
    /// - Mapping Key(예: baseValues의 damage:, valueDeltas의 shield:)는 안전한 경우 Plain 유지
    /// - Value/Sequence 위치의 typeof(string) 스칼라는 DoubleQuoted 고정(#RRGGBB, "0, 0", 한글 보호)
    /// - Enum 스칼라(- Sword 등)는 기존 스타일 유지
    /// </summary>
    public sealed class CanonicalScalarQuotingEmitter : ChainedEventEmitter
    {
        private struct ContainerFrame
        {
            public bool IsMapping;
            public bool ExpectingKey;
        }

        private readonly Stack<ContainerFrame> _stack = new Stack<ContainerFrame>();

        public CanonicalScalarQuotingEmitter(IEventEmitter nextEmitter)
            : base(nextEmitter)
        {
        }

        public void Reset()
        {
            _stack.Clear();
        }

        public override void Emit(MappingStartEventInfo eventInfo, IEmitter emitter)
        {
            ConsumeParentMappingValueSlot();
            _stack.Push(new ContainerFrame { IsMapping = true, ExpectingKey = true });
            base.Emit(eventInfo, emitter);
        }

        public override void Emit(MappingEndEventInfo eventInfo, IEmitter emitter)
        {
            if (_stack.Count > 0)
            {
                _stack.Pop();
            }
            base.Emit(eventInfo, emitter);
        }

        public override void Emit(SequenceStartEventInfo eventInfo, IEmitter emitter)
        {
            ConsumeParentMappingValueSlot();
            _stack.Push(new ContainerFrame { IsMapping = false, ExpectingKey = false });
            base.Emit(eventInfo, emitter);
        }

        public override void Emit(SequenceEndEventInfo eventInfo, IEmitter emitter)
        {
            if (_stack.Count > 0)
            {
                _stack.Pop();
            }
            base.Emit(eventInfo, emitter);
        }

        public override void Emit(AliasEventInfo eventInfo, IEmitter emitter)
        {
            ToggleTopMappingState();
            base.Emit(eventInfo, emitter);
        }

        public override void Emit(ScalarEventInfo eventInfo, IEmitter emitter)
        {
            bool isMappingKey = _stack.Count > 0 && _stack.Peek().IsMapping && _stack.Peek().ExpectingKey;
            ToggleTopMappingState();

            if (isMappingKey)
            {
                if (eventInfo.Source.Type == typeof(string) && eventInfo.Source.Value is string keyText)
                {
                    eventInfo.Style = IsSafePlainKey(keyText)
                        ? ScalarStyle.Plain
                        : ScalarStyle.DoubleQuoted;
                }
            }
            else
            {
                // typeof(string) 값 및 문자열 시퀀스 원소만 DoubleQuoted 강제 (Enum은 Type.IsEnum이므로 제외)
                if (eventInfo.Source.Type == typeof(string) && eventInfo.Source.Value != null)
                {
                    eventInfo.Style = ScalarStyle.DoubleQuoted;
                }
            }

            base.Emit(eventInfo, emitter);
        }

        private void ConsumeParentMappingValueSlot()
        {
            if (_stack.Count == 0) return;

            ContainerFrame top = _stack.Peek();
            if (top.IsMapping && !top.ExpectingKey)
            {
                _stack.Pop();
                top.ExpectingKey = true;
                _stack.Push(top);
            }
        }

        private void ToggleTopMappingState()
        {
            if (_stack.Count == 0) return;

            ContainerFrame top = _stack.Peek();
            if (top.IsMapping)
            {
                _stack.Pop();
                top.ExpectingKey = !top.ExpectingKey;
                _stack.Push(top);
            }
        }

        private static bool IsSafePlainKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            if (char.IsWhiteSpace(key[0]) || char.IsWhiteSpace(key[key.Length - 1])) return false;

            for (int i = 0; i < key.Length; i++)
            {
                char c = key[i];
                if (char.IsLetterOrDigit(c) || c == '_' || c == '.' || c == '-')
                {
                    continue;
                }
                return false;
            }

            return true;
        }
    }
}
