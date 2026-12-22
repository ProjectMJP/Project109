using System;
using Project109.ModContentEditor.Core.Yaml;

namespace Project109.ModContentEditor.Core.Workspace
{
    /// <summary>
    /// 단일 YAML 콘텐츠 레코드와 원본 스냅샷, 변경(Dirty) 상태, 오버라이드 메타 정보를 보관합니다.
    /// </summary>
    public sealed class ModRecord<T> where T : class
    {
        public string Id { get; set; }
        public string ModId { get; set; }
        public string FilePath { get; set; }
        public T Data { get; set; }
        public string OriginalSnapshotYaml { get; set; }
        public DateTime LastLoadedWriteTimeUtc { get; set; }
        public ModOverrideMetadata OverrideMetadata { get; set; } = new ModOverrideMetadata();
        public bool IsReadOnlyFromLowerLayer { get; set; }
        public bool IsNewUnsaved { get; set; }

        private bool _explicitDirty;

        public bool IsDirty => IsNewUnsaved || _explicitDirty;

        public ModRecord(
            string id,
            string modId,
            string filePath,
            T data,
            string originalSnapshotYaml,
            DateTime lastLoadedWriteTimeUtc)
        {
            Id = id;
            ModId = modId;
            FilePath = filePath;
            Data = data;
            OriginalSnapshotYaml = originalSnapshotYaml ?? string.Empty;
            LastLoadedWriteTimeUtc = lastLoadedWriteTimeUtc;
        }

        public void MarkDirty()
        {
            _explicitDirty = true;
        }

        /// <summary>
        /// 현재 모델의 정규화 YAML과 원본 스냅샷을 비교해 Dirty 플래그를 정밀 동기화합니다.
        /// </summary>
        public void RefreshDirtyState(IYamlDocumentStore store)
        {
            if (IsNewUnsaved)
            {
                _explicitDirty = true;
                return;
            }

            if (store == null || Data == null)
            {
                return;
            }

            string currentYaml = store.Serialize(Data);
            _explicitDirty = !string.Equals(currentYaml, OriginalSnapshotYaml, StringComparison.Ordinal);
        }

        public void MarkClean(string canonicalYaml, DateTime writeTimeUtc)
        {
            OriginalSnapshotYaml = canonicalYaml ?? string.Empty;
            LastLoadedWriteTimeUtc = writeTimeUtc;
            IsNewUnsaved = false;
            _explicitDirty = false;
        }
    }
}
