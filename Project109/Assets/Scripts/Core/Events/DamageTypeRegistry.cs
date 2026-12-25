using System;
using System.Collections.Generic;
using UnityEngine;

namespace EventStructs
{
    /// <summary>
    /// 전투 피해 유형의 문자열 키와 정수 ID(DamageInfo.damageTypeID) 간 양방향 매핑을 관리하는 전역 레지스트리입니다.
    /// - 엔진 구조체(DamageInfo)의 기본값 0("Normal")만 최소 불변식으로 예약하며,
    ///   Core 모드 기본 피해 유형과 유저 모드 커스텀 피해 유형은 모두 각 모드의 YAML/DamageTypes/*.yaml에서
    ///   Core -> 유저 모드(폴더명 오름차순) 순으로 결정론적 등록됩니다.
    /// - 유저 모드 피해 유형은 "modId:type" 네임스페이스 키로 등록해 다중 모드 간 충돌을 방지합니다.
    /// </summary>
    public static class DamageTypeRegistry
    {
        public const int InvalidId = -1;
        public const string CoreModId = "Core";

        public const string NormalKey = "Normal";
        public const int NormalId = 0;

        private static readonly Dictionary<string, int> _keyToId = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private static readonly List<string> _idToKey = new List<string>(16);

        static DamageTypeRegistry()
        {
            Reset();
        }

        public static int Count => _idToKey.Count;

        /// <summary>
        /// 레지스트리를 초기화하고 DamageInfo 기본값(0 = "Normal")만 예약합니다.
        /// Core 및 유저 모드의 나머지 피해 유형은 ModLoader가 YAML/DamageTypes/*.yaml에서 순차 등록합니다.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void Reset()
        {
            _keyToId.Clear();
            _idToKey.Clear();

            Register(NormalKey); // 0 (DamageInfo 구조체 기본값)
        }

        /// <summary>
        /// 피해 유형 키를 정규화합니다. ("Core:Bleeding"은 Core 표준 키 "Bleeding"과 동일 ID로 취급)
        /// </summary>
        public static string NormalizeKey(string rawKey)
        {
            if (string.IsNullOrWhiteSpace(rawKey))
            {
                return string.Empty;
            }

            string trimmed = rawKey.Trim();
            if (trimmed.StartsWith("Core:", StringComparison.OrdinalIgnoreCase))
            {
                return trimmed.Substring(5).Trim();
            }

            return trimmed;
        }

        /// <summary>
        /// 모드 ID와 유형 이름을 결합해 네임스페이스 키("modId:type")를 생성합니다.
        /// Core 모드이거나 이미 ':' 네임스페이스가 포함된 경우 중복 접두사를 붙이지 않습니다.
        /// </summary>
        public static string QualifyKey(string modId, string typeName)
        {
            if (string.IsNullOrWhiteSpace(typeName))
            {
                return string.Empty;
            }

            string trimmedType = typeName.Trim();
            if (trimmedType.IndexOf(':') >= 0)
            {
                return NormalizeKey(trimmedType);
            }

            if (string.IsNullOrWhiteSpace(modId) ||
                string.Equals(modId.Trim(), CoreModId, StringComparison.OrdinalIgnoreCase))
            {
                return trimmedType;
            }

            return $"{modId.Trim()}:{trimmedType}";
        }

        /// <summary>
        /// 피해 유형 키를 등록하고 할당된 정수 ID를 반환합니다. 이미 등록된 키면 기존 ID를 반환합니다.
        /// </summary>
        public static int Register(string damageTypeKey)
        {
            string normalized = NormalizeKey(damageTypeKey);
            if (string.IsNullOrEmpty(normalized))
            {
                return InvalidId;
            }

            if (_keyToId.TryGetValue(normalized, out int existingId))
            {
                return existingId;
            }

            int newId = _idToKey.Count;
            _idToKey.Add(normalized);
            _keyToId[normalized] = newId;
            return newId;
        }

        /// <summary>
        /// 특정 모드 컨텍스트("Core" 또는 유저 모드 폴더명)로 피해 유형을 등록합니다.
        /// 유저 모드의 비네임스페이스 유형명은 자동으로 "modId:typeName"으로 정규화됩니다.
        /// </summary>
        public static int RegisterForMod(string modId, string typeName)
        {
            string qualified = QualifyKey(modId, typeName);
            return Register(qualified);
        }

        /// <summary>
        /// 등록된 피해 유형 키의 정수 ID를 반환합니다. 미등록 키면 InvalidId(-1)를 반환합니다.
        /// </summary>
        public static int GetId(string damageTypeKey)
        {
            string normalized = NormalizeKey(damageTypeKey);
            if (string.IsNullOrEmpty(normalized))
            {
                return InvalidId;
            }

            return _keyToId.TryGetValue(normalized, out int id) ? id : InvalidId;
        }

        /// <summary>
        /// 키가 등록되어 있으면 기존 ID를 반환하고, 미등록이면 즉시 등록한 뒤 신규 ID를 반환합니다.
        /// </summary>
        public static int GetOrRegister(string damageTypeKey)
        {
            return Register(damageTypeKey);
        }

        /// <summary>
        /// 등록된 피해 유형 키의 정수 ID 조회를 시도합니다.
        /// </summary>
        public static bool TryGetId(string damageTypeKey, out int id)
        {
            string normalized = NormalizeKey(damageTypeKey);
            if (string.IsNullOrEmpty(normalized))
            {
                id = InvalidId;
                return false;
            }

            if (_keyToId.TryGetValue(normalized, out id))
            {
                return true;
            }

            id = InvalidId;
            return false;
        }

        /// <summary>
        /// 정수 피해 유형 ID에 대응하는 정규 키 문자열을 반환합니다. 범위 밖이면 빈 문자열을 반환합니다.
        /// </summary>
        public static string GetName(int damageTypeID)
        {
            if (damageTypeID < 0 || damageTypeID >= _idToKey.Count)
            {
                return string.Empty;
            }

            return _idToKey[damageTypeID];
        }

        public static bool IsRegistered(string damageTypeKey)
        {
            return GetId(damageTypeKey) >= 0;
        }

        public static bool IsRegistered(int damageTypeID)
        {
            return damageTypeID >= 0 && damageTypeID < _idToKey.Count;
        }

        public static IReadOnlyList<string> GetAllNames()
        {
            return _idToKey;
        }
    }
}
