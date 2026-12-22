using System;
using System.IO;
using UnityEngine;

namespace Project109.ModContentEditor.Unity
{
    /// <summary>
    /// Unity 에디터 환경의 Core/User 모드 경로 및 AssetDatabase 경로 정규화 유틸리티입니다.
    /// </summary>
    public static class UnityModEnvironment
    {
        public static string CoreModRoot => Path.Combine(Application.streamingAssetsPath, "Mods", "Core");
        public static string UserModsRoot => Path.Combine(Application.persistentDataPath, "mods");

        public static bool TryToAssetDatabasePath(string fullPath, out string assetPath)
        {
            return TryToAssetDatabasePath(fullPath, Application.dataPath, out assetPath);
        }

        /// <summary>
        /// 슬래시/백슬래시 혼용, 드라이브 대소문자, 형제 폴더(Assets_Backup 등) 오탐을 모두 차단하며
        /// 절대 경로를 AssetDatabase 표준 상대 경로("Assets/...")로 변환합니다.
        /// </summary>
        public static bool TryToAssetDatabasePath(string fullPath, string dataPath, out string assetPath)
        {
            assetPath = null;
            if (string.IsNullOrWhiteSpace(fullPath) || string.IsNullOrWhiteSpace(dataPath))
            {
                return false;
            }

            string normalizedTarget = Path.GetFullPath(fullPath);
            string normalizedData = Path.GetFullPath(dataPath)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

            // 정확히 Assets 폴더 자체인 경우
            if (string.Equals(normalizedTarget, normalizedData, StringComparison.OrdinalIgnoreCase))
            {
                assetPath = "Assets";
                return true;
            }

            // 끝 구분자를 강제해 Assets_Backup 같은 형제 폴더 오탐 차단
            string dataPrefix = normalizedData + Path.DirectorySeparatorChar;
            if (!normalizedTarget.StartsWith(dataPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            string relative = normalizedTarget.Substring(dataPrefix.Length).Replace('\\', '/');
            assetPath = "Assets/" + relative;
            return true;
        }
    }
}
