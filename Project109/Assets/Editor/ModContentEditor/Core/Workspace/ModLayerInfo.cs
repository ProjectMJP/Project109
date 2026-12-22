namespace Project109.ModContentEditor.Core.Workspace
{
    /// <summary>
    /// 로드된 단일 모드 레이어(Core 또는 유저 모드)의 메타 정보입니다.
    /// </summary>
    public sealed class ModLayerInfo
    {
        public string ModId { get; }
        public string RootPath { get; }
        public bool IsCore { get; }
        public int OrderIndex { get; }

        public ModLayerInfo(string modId, string rootPath, bool isCore, int orderIndex)
        {
            ModId = modId;
            RootPath = rootPath;
            IsCore = isCore;
            OrderIndex = orderIndex;
        }
    }
}
