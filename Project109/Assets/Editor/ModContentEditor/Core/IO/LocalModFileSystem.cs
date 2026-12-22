using System;
using System.IO;
using System.Text;

namespace Project109.ModContentEditor.Core.IO
{
    /// <summary>
    /// 순수 System.IO 기반의 모드 파일시스템 구현체입니다.
    /// 유저 모드(persistentDataPath/mods) 및 단위 테스트 환경에서 사용됩니다.
    /// </summary>
    public sealed class LocalModFileSystem : IModFileSystem
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        public bool FileExists(string path)
        {
            return !string.IsNullOrEmpty(path) && File.Exists(path);
        }

        public bool DirectoryExists(string path)
        {
            return !string.IsNullOrEmpty(path) && Directory.Exists(path);
        }

        public string ReadAllText(string path)
        {
            return File.ReadAllText(path, Utf8NoBom);
        }

        public void WriteAllText(string path, string content)
        {
            WriteAtomically(path, tmpPath => File.WriteAllText(tmpPath, content ?? string.Empty, Utf8NoBom));
        }

        public byte[] ReadAllBytes(string path)
        {
            return File.ReadAllBytes(path);
        }

        public void WriteAllBytes(string path, byte[] bytes)
        {
            WriteAtomically(path, tmpPath => File.WriteAllBytes(tmpPath, bytes ?? Array.Empty<byte>()));
        }

        public void EnsureDirectory(string directoryPath)
        {
            if (string.IsNullOrEmpty(directoryPath))
            {
                return;
            }

            if (!Directory.Exists(directoryPath))
            {
                Directory.CreateDirectory(directoryPath);
            }
        }

        public string[] GetFiles(string directoryPath, string searchPattern, bool recursive)
        {
            if (string.IsNullOrEmpty(directoryPath) || !Directory.Exists(directoryPath))
            {
                return Array.Empty<string>();
            }

            SearchOption option = recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
            string[] files = Directory.GetFiles(directoryPath, searchPattern, option);
            Array.Sort(files, StringComparer.Ordinal);
            return files;
        }

        public string[] GetDirectories(string directoryPath)
        {
            if (string.IsNullOrEmpty(directoryPath) || !Directory.Exists(directoryPath))
            {
                return Array.Empty<string>();
            }

            string[] dirs = Directory.GetDirectories(directoryPath);
            Array.Sort(dirs, (a, b) => StringComparer.Ordinal.Compare(Path.GetFileName(a), Path.GetFileName(b)));
            return dirs;
        }

        public DateTime GetLastWriteTimeUtc(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return DateTime.MinValue;
            }

            return File.GetLastWriteTimeUtc(path);
        }

        public bool ValidateMoveFile(string oldPath, string newPath, out string error)
        {
            if (string.IsNullOrWhiteSpace(oldPath) || string.IsNullOrWhiteSpace(newPath))
            {
                error = "이동 경로가 비어 있습니다.";
                return false;
            }

            if (!File.Exists(oldPath))
            {
                error = $"원본 파일이 존재하지 않습니다: {oldPath}";
                return false;
            }

            string fullOld = Path.GetFullPath(oldPath);
            string fullNew = Path.GetFullPath(newPath);
            bool isCaseOnlyRename = string.Equals(fullOld, fullNew, StringComparison.OrdinalIgnoreCase) &&
                                    !string.Equals(fullOld, fullNew, StringComparison.Ordinal);

            if (!isCaseOnlyRename && string.Equals(fullOld, fullNew, StringComparison.Ordinal))
            {
                error = "원본과 대상 경로가 동일합니다.";
                return false;
            }

            if (!isCaseOnlyRename && File.Exists(fullNew))
            {
                error = $"대상 경로에 이미 파일이 존재합니다: {newPath}";
                return false;
            }

            string newDir = Path.GetDirectoryName(fullNew);
            if (string.IsNullOrEmpty(newDir))
            {
                error = $"유효하지 않은 대상 디렉터리입니다: {newPath}";
                return false;
            }

            error = null;
            return true;
        }

        public void MoveFile(string oldPath, string newPath)
        {
            if (!ValidateMoveFile(oldPath, newPath, out string error))
            {
                throw new IOException(error);
            }

            string fullOld = Path.GetFullPath(oldPath);
            string fullNew = Path.GetFullPath(newPath);
            string targetDir = Path.GetDirectoryName(fullNew);
            EnsureDirectory(targetDir);

            // Windows NTFS에서 대소문자만 다른 파일명 변경(foo -> Foo)은 임시 파일명을 경유하는 2단계 이동으로 충돌 방지
            bool isCaseOnlyRename = string.Equals(fullOld, fullNew, StringComparison.OrdinalIgnoreCase) &&
                                    !string.Equals(fullOld, fullNew, StringComparison.Ordinal);
            if (isCaseOnlyRename)
            {
                string tempPath = BuildUniqueTempPath(fullOld);
                File.Move(fullOld, tempPath);
                try
                {
                    File.Move(tempPath, fullNew);
                }
                catch
                {
                    if (File.Exists(tempPath) && !File.Exists(fullOld))
                    {
                        File.Move(tempPath, fullOld);
                    }
                    throw;
                }
                return;
            }

            File.Move(fullOld, fullNew);
        }

        public void DeleteFile(string path)
        {
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
            {
                File.Delete(path);
            }
        }

        private void WriteAtomically(string path, Action<string> writeAction)
        {
            string fullPath = Path.GetFullPath(path);
            string dir = Path.GetDirectoryName(fullPath);
            EnsureDirectory(dir);

            string tempPath = Path.Combine(dir, $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");
            try
            {
                writeAction(tempPath);
                if (File.Exists(fullPath))
                {
                    try
                    {
                        File.Replace(tempPath, fullPath, destinationBackupFileName: null);
                    }
                    catch (PlatformNotSupportedException)
                    {
                        File.Delete(fullPath);
                        File.Move(tempPath, fullPath);
                    }
                }
                else
                {
                    File.Move(tempPath, fullPath);
                }
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    try
                    {
                        File.Delete(tempPath);
                    }
                    catch
                    {
                        // 임시 파일 정리 실패는 원본 저장 성공을 방해하지 않음
                    }
                }
            }
        }

        private static string BuildUniqueTempPath(string sourceFullPath)
        {
            string dir = Path.GetDirectoryName(sourceFullPath);
            string name = Path.GetFileName(sourceFullPath);
            string candidate = Path.Combine(dir, $"{name}.__renaming_tmp__");
            int suffix = 0;
            while (File.Exists(candidate))
            {
                suffix++;
                candidate = Path.Combine(dir, $"{name}.__renaming_tmp_{suffix}__");
            }
            return candidate;
        }
    }
}
