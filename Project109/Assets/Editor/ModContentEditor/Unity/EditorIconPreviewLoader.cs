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
        }

        private readonly Dictionary<string, CacheEntry> _cache =
            new Dictionary<string, CacheEntry>(StringComparer.OrdinalIgnoreCase);

        public Texture2D LoadTexture(string fullPath)
        {
            if (string.IsNullOrEmpty(fullPath) || !File.Exists(fullPath))
            {
                return null;
            }

            DateTime writeTime = File.GetLastWriteTimeUtc(fullPath);
            if (_cache.TryGetValue(fullPath, out CacheEntry existing))
            {
                if (existing.Texture != null && existing.WriteTimeUtc == writeTime)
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
                        WriteTimeUtc = writeTime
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
