using System;

namespace Project109.ModContentEditor.Core.IO
{
    /// <summary>
    /// 모드 파일/디렉터리 입출력 추상화 인터페이스입니다.
    /// UnityEditor.AssetDatabase 연동 구현체와 순수 System.IO 구현체를 교체할 수 있도록 분리합니다.
    /// </summary>
    public interface IModFileSystem
    {
        bool FileExists(string path);
        bool DirectoryExists(string path);

        string ReadAllText(string path);
        void WriteAllText(string path, string content);

        byte[] ReadAllBytes(string path);
        void WriteAllBytes(string path, byte[] bytes);

        void EnsureDirectory(string directoryPath);

        string[] GetFiles(string directoryPath, string searchPattern, bool recursive);
        string[] GetDirectories(string directoryPath);

        DateTime GetLastWriteTimeUtc(string path);

        bool ValidateMoveFile(string oldPath, string newPath, out string error);
        void MoveFile(string oldPath, string newPath);
        void DeleteFile(string path);
    }
}
