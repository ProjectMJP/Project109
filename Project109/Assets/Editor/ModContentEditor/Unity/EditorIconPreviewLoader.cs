using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Project109.ModContentEditor.Unity
{
    /// <summary>
    /// 카드 아이콘 미리보기용 Texture2D를 디스크 변경 타임스탬프 기준으로 캐싱하고,
    /// EditorWindow 종료 시 DestroyImmediate로 누수 없이 해제합니다.
    /// </summary>
    public sealed class EditorIconPreviewLoader : IDisposable
    {
        private struct CacheEntry
        {
            public Texture2D Texture;
            public DateTime WriteTimeUtc;
            public long FileLength;
        }

        private readonly Dictionary<string, CacheEntry> _cache =
            new Dictionary<string, CacheEntry>(StringComparer.OrdinalIgnoreCase);

        public Texture2D LoadTexture(string fullPath)
        {
            if (string.IsNullOrEmpty(fullPath) || !File.Exists(fullPath))
            {
                Invalidate(fullPath);
                return null;
            }

            var fileInfo = new FileInfo(fullPath);
            DateTime writeTime = fileInfo.LastWriteTimeUtc;
            long fileLength = fileInfo.Length;
            if (_cache.TryGetValue(fullPath, out CacheEntry existing))
            {
                if (existing.Texture != null &&
                    existing.WriteTimeUtc == writeTime &&
                    existing.FileLength == fileLength)
                {
                    return existing.Texture;
                }

                if (existing.Texture != null)
                {
                    UnityEngine.Object.DestroyImmediate(existing.Texture);
                }
                _cache.Remove(fullPath);
            }

            try
            {
                byte[] bytes = File.ReadAllBytes(fullPath);
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false)
                {
                    name = $"ModEditorPreview_{Path.GetFileNameWithoutExtension(fullPath)}",
                    hideFlags = HideFlags.HideAndDontSave
                };

                if (tex.LoadImage(bytes, markNonReadable: true))
                {
                    _cache[fullPath] = new CacheEntry
                    {
                        Texture = tex,
                        WriteTimeUtc = writeTime,
                        FileLength = fileLength
                    };
                    return tex;
                }

                UnityEngine.Object.DestroyImmediate(tex);
                return null;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// 지정 경로의 캐시된 미리보기 텍스처를 즉시 해제·제거합니다.
        /// 동일 경로 덮어쓰기 또는 삭제 후 다음 LoadTexture 호출 시 최신 디스크 상태로 갱신됩니다.
        /// </summary>
        public void Invalidate(string fullPath)
        {
            if (string.IsNullOrEmpty(fullPath))
            {
                return;
            }

            if (_cache.TryGetValue(fullPath, out CacheEntry entry))
            {
                if (entry.Texture != null)
                {
                    UnityEngine.Object.DestroyImmediate(entry.Texture);
                }
                _cache.Remove(fullPath);
            }

            string normalized;
            try
            {
                normalized = Path.GetFullPath(fullPath);
            }
            catch
            {
                return;
            }

            if (!string.Equals(normalized, fullPath, StringComparison.OrdinalIgnoreCase) &&
                _cache.TryGetValue(normalized, out CacheEntry normEntry))
            {
                if (normEntry.Texture != null)
                {
                    UnityEngine.Object.DestroyImmediate(normEntry.Texture);
                }
                _cache.Remove(normalized);
            }
        }

        public void Clear()
        {
            foreach (CacheEntry entry in _cache.Values)
            {
                if (entry.Texture != null)
                {
                    UnityEngine.Object.DestroyImmediate(entry.Texture);
                }
            }
            _cache.Clear();
        }

        public void Dispose()
        {
            Clear();
        }
    }
}
