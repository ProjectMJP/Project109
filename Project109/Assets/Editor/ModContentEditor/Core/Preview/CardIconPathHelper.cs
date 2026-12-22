using System;
using System.IO;
using Project109.ModContentEditor.Core.IO;
using Project109.ModContentEditor.Core.Validation;

namespace Project109.ModContentEditor.Core.Preview
{
    /// <summary>
    /// 런타임 CardData.ResolveAndValidate 규약(Icons/Cards/&lt;cardName&gt;.png)에 맞춰
    /// 카드 아이콘 경로 검증·매핑을 수행하는 순수 C# 유틸리티입니다.
    /// UnityEditor 및 L3 Managers에 의존하지 않습니다.
    /// </summary>
    public static class CardIconPathHelper
    {
        public const string CardsIconRelativeFolder = "Icons/Cards";
        public const string CanonicalExtension = ".png";
        public const string DefaultIconFileName = "Default.png";

        /// <summary>
        /// 파일 피커 및 드래그&amp;드롭에서 허용하는 원본 이미지 확장자 목록입니다.
        /// 비-PNG 형식(.jpg/.jpeg)은 저장 시 PNG로 변환하여 런타임 규약을 유지합니다.
        /// </summary>
        public static readonly string[] SupportedSourceExtensions = { ".png", ".jpg", ".jpeg" };

        /// <summary>
        /// EditorUtility.OpenFilePanel 필터 문자열입니다.
        /// </summary>
        public const string OpenFilePanelExtensionsFilter = "png,jpg,jpeg";

        /// <summary>
        /// 지정한 카드 ID가 Icons/Cards/&lt;cardId&gt;.png 파일명으로 안전한지 검증합니다.
        /// </summary>
        public static bool IsValidCardIdForIcon(string cardId, out string error)
        {
            if (!ModContentValidator.IsValidIdSyntax(cardId, out error))
            {
                return false;
            }

            if (cardId.Contains("..") || string.Equals(cardId, ".", StringComparison.Ordinal))
            {
                error = "카드 ID에 경로 탐색 문자('.')를 사용할 수 없습니다.";
                return false;
            }

            error = null;
            return true;
        }

        /// <summary>
        /// 확장자가 PNG인지 대소문자 무시로 판별합니다.
        /// </summary>
        public static bool IsPngExtension(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            string ext = Path.GetExtension(path);
            return string.Equals(ext, CanonicalExtension, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 지원되는 원본 이미지 확장자(.png, .jpg, .jpeg)인지 판별합니다.
        /// </summary>
        public static bool IsSupportedImageExtension(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            string ext = Path.GetExtension(path);
            if (string.IsNullOrEmpty(ext)) return false;

            for (int i = 0; i < SupportedSourceExtensions.Length; i++)
            {
                if (string.Equals(ext, SupportedSourceExtensions[i], StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 모드 루트 기준 상대 경로("Icons/Cards/&lt;cardId&gt;.png")를 반환합니다.
        /// </summary>
        public static string BuildRelativeCardIconPath(string cardId)
        {
            return $"{CardsIconRelativeFolder}/{cardId}{CanonicalExtension}";
        }

        /// <summary>
        /// 활성 모드 루트 하위의 표준 카드 아이콘 절대 경로를 계산합니다.
        /// </summary>
        public static bool TryBuildTargetCardIconPath(
            string modRootPath,
            string cardId,
            out string targetFullPath,
            out string error)
        {
            targetFullPath = string.Empty;

            if (string.IsNullOrWhiteSpace(modRootPath))
            {
                error = "활성 모드 루트 경로가 비어 있습니다.";
                return false;
            }

            if (!IsValidCardIdForIcon(cardId, out error))
            {
                return false;
            }

            string iconDir = Path.Combine(modRootPath, "Icons", "Cards");
            string fullIconDir = Path.GetFullPath(iconDir)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string candidate = Path.GetFullPath(Path.Combine(fullIconDir, cardId + CanonicalExtension));
            string prefix = fullIconDir + Path.DirectorySeparatorChar;

            if (!candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                error = "생성된 아이콘 경로가 Icons/Cards 디렉터리를 벗어납니다.";
                return false;
            }

            targetFullPath = candidate;
            error = null;
            return true;
        }

        /// <summary>
        /// 외부(또는 모드 내부) 원본 이미지 경로가 존재하고 지원 확장자인지 검증합니다.
        /// </summary>
        public static bool ValidateSourceImagePath(IModFileSystem fs, string sourcePath, out string error)
        {
            if (fs == null)
            {
                error = "파일시스템이 초기화되지 않았습니다.";
                return false;
            }

            if (string.IsNullOrWhiteSpace(sourcePath))
            {
                error = "원본 이미지 경로가 비어 있습니다.";
                return false;
            }

            if (!IsSupportedImageExtension(sourcePath))
            {
                error = $"지원하지 않는 이미지 형식입니다: '{Path.GetExtension(sourcePath)}' (허용: .png, .jpg, .jpeg)";
                return false;
            }

            if (!fs.FileExists(sourcePath))
            {
                error = $"원본 이미지 파일을 찾을 수 없습니다: {sourcePath}";
                return false;
            }

            error = null;
            return true;
        }

        /// <summary>
        /// 두 경로가 정규화 기준으로 동일한 파일인지 판별합니다.
        /// </summary>
        public static bool AreSameFilePath(string pathA, string pathB)
        {
            if (string.IsNullOrWhiteSpace(pathA) || string.IsNullOrWhiteSpace(pathB))
            {
                return false;
            }

            string normA = Path.GetFullPath(pathA);
            string normB = Path.GetFullPath(pathB);
            return string.Equals(normA, normB, StringComparison.OrdinalIgnoreCase);
        }
    }
}
