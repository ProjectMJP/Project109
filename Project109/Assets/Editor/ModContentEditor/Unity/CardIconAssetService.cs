using System;
using System.IO;
using Project109.ModContentEditor.Core.IO;
using Project109.ModContentEditor.Core.Preview;
using UnityEditor;
using UnityEngine;

namespace Project109.ModContentEditor.Unity
{
    /// <summary>
    /// 카드 아이콘 파일 피커 선택, 드래그&amp;드롭 추출, 활성 모드 Icons/Cards/&lt;cardId&gt;.png 복사/저장 및 해제 어댑터입니다.
    /// 저장/삭제 직후 EditorIconPreviewLoader 캐시를 무효화하여 미리보기에 즉시 반영합니다.
    /// </summary>
    public static class CardIconAssetService
    {
        /// <summary>
        /// OS 파일 선택창을 열어 카드 아이콘으로 지정할 이미지 파일 경로를 반환합니다. 취소 시 빈 문자열입니다.
        /// </summary>
        public static string PickImageFile(string initialDirectory = null)
        {
            string startDir = !string.IsNullOrEmpty(initialDirectory) && Directory.Exists(initialDirectory)
                ? initialDirectory
                : string.Empty;

            return EditorUtility.OpenFilePanel(
                "카드 아이콘 이미지 선택",
                startDir,
                CardIconPathHelper.OpenFilePanelExtensionsFilter);
        }

        /// <summary>
        /// 드래그&amp;드롭된 파일 경로 배열에서 지원 확장자(.png, .jpg, .jpeg)를 가진 첫 번째 파일 경로를 추출합니다.
        /// </summary>
        public static bool TryExtractSupportedImagePath(string[] droppedPaths, out string imagePath)
        {
            imagePath = null;
            if (droppedPaths == null || droppedPaths.Length == 0)
            {
                return false;
            }

            for (int i = 0; i < droppedPaths.Length; i++)
            {
                string candidate = droppedPaths[i];
                if (!string.IsNullOrWhiteSpace(candidate) &&
                    CardIconPathHelper.IsSupportedImageExtension(candidate) &&
                    File.Exists(candidate))
                {
                    imagePath = candidate;
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 선택한 이미지 파일을 활성 모드의 Icons/Cards/&lt;cardId&gt;.png 규약 경로로 복사(비-PNG는 PNG 변환) 저장합니다.
        /// </summary>
        public static bool ImportCardIcon(
            IModFileSystem fs,
            string modRootPath,
            string cardId,
            string sourcePath,
            EditorIconPreviewLoader iconLoader,
            out string savedPath,
            out string error)
        {
            savedPath = string.Empty;

            if (!CardIconPathHelper.ValidateSourceImagePath(fs, sourcePath, out error))
            {
                return false;
            }

            if (!CardIconPathHelper.TryBuildTargetCardIconPath(modRootPath, cardId, out string targetPath, out error))
            {
                return false;
            }

            // 동일 파일 자체를 다시 드롭/선택한 경우 불필요한 자기 덮어쓰기 생략
            if (CardIconPathHelper.AreSameFilePath(sourcePath, targetPath))
            {
                iconLoader?.Invalidate(targetPath);
                savedPath = targetPath;
                error = null;
                return true;
            }

            byte[] outputBytes;
            try
            {
                byte[] sourceBytes = fs.ReadAllBytes(sourcePath);
                if (sourceBytes == null || sourceBytes.Length == 0)
                {
                    error = "원본 이미지 파일이 비어 있습니다.";
                    return false;
                }

                if (CardIconPathHelper.IsPngExtension(sourcePath))
                {
                    outputBytes = sourceBytes;
                }
                else
                {
                    // 비-PNG 지원 이미지(.jpg/.jpeg)는 디코딩 후 PNG로 변환해 런타임 규약 준수
                    if (!TryConvertImageBytesToPng(sourceBytes, out outputBytes, out error))
                    {
                        return false;
                    }
                }
            }
            catch (Exception ex)
            {
                error = $"원본 이미지 읽기 실패: {ex.Message}";
                return false;
            }

            try
            {
                string targetDir = Path.GetDirectoryName(targetPath);
                if (!string.IsNullOrEmpty(targetDir))
                {
                    fs.EnsureDirectory(targetDir);
                }

                fs.WriteAllBytes(targetPath, outputBytes);
                iconLoader?.Invalidate(targetPath);
                savedPath = targetPath;
                error = null;
                return true;
            }
            catch (Exception ex)
            {
                error = $"아이콘 저장 실패: {ex.Message}";
                return false;
            }
        }

        /// <summary>
        /// 활성 모드의 Icons/Cards/&lt;cardId&gt;.png 파일을 안전하게 삭제하고 프리뷰 캐시를 무효화합니다.
        /// 하위 레이어(Core 등)의 파일은 건드리지 않습니다.
        /// </summary>
        public static bool RemoveCardIcon(
            IModFileSystem fs,
            string modRootPath,
            string cardId,
            EditorIconPreviewLoader iconLoader,
            out string removedPath,
            out string error)
        {
            removedPath = string.Empty;

            if (fs == null)
            {
                error = "파일시스템이 초기화되지 않았습니다.";
                return false;
            }

            if (!CardIconPathHelper.TryBuildTargetCardIconPath(modRootPath, cardId, out string targetPath, out error))
            {
                return false;
            }

            if (!fs.FileExists(targetPath))
            {
                iconLoader?.Invalidate(targetPath);
                error = null;
                return false;
            }

            try
            {
                fs.DeleteFile(targetPath);
                iconLoader?.Invalidate(targetPath);
                removedPath = targetPath;
                error = null;
                return true;
            }
            catch (Exception ex)
            {
                error = $"아이콘 삭제 실패: {ex.Message}";
                return false;
            }
        }

        private static bool TryConvertImageBytesToPng(byte[] sourceBytes, out byte[] pngBytes, out string error)
        {
            pngBytes = null;
            Texture2D tempTex = new Texture2D(2, 2, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave
            };

            try
            {
                if (!tempTex.LoadImage(sourceBytes, markNonReadable: false))
                {
                    error = "이미지 파일을 디코딩할 수 없습니다. 손상되었거나 지원하지 않는 형식입니다.";
                    return false;
                }

                pngBytes = tempTex.EncodeToPNG();
                if (pngBytes == null || pngBytes.Length == 0)
                {
                    error = "PNG 인코딩에 실패했습니다.";
                    return false;
                }

                error = null;
                return true;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tempTex);
            }
        }
    }
}
