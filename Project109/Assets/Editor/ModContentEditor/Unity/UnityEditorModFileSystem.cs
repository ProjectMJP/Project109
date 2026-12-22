using System;
using System.IO;
using System.Text;
using Project109.ModContentEditor.Core.IO;
using UnityEditor;

namespace Project109.ModContentEditor.Unity
{
    /// <summary>
    /// Assets/ 하위(Core 모드)는 AssetDatabase(.meta GUID 동기화 및 ValidateMoveAsset 선검증)로,
    /// persistentDataPath/mods/ 하위(유저 모드)는 LocalModFileSystem으로 자동 라우팅하는 파일시스템 어댑터입니다.
    /// </summary>
    public sealed class UnityEditorModFileSystem : IModFileSystem
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);
        private readonly LocalModFileSystem _localFs = new LocalModFileSystem();

        public bool FileExists(string path) => _localFs.FileExists(path);
        public bool DirectoryExists(string path) => _localFs.DirectoryExists(path);
        public string ReadAllText(string path) => _localFs.ReadAllText(path);
        public byte[] ReadAllBytes(string path) => _localFs.ReadAllBytes(path);
        public string[] GetFiles(string directoryPath, string searchPattern, bool recursive) =>
            _localFs.GetFiles(directoryPath, searchPattern, recursive);
        public string[] GetDirectories(string directoryPath) => _localFs.GetDirectories(directoryPath);
        public DateTime GetLastWriteTimeUtc(string path) => _localFs.GetLastWriteTimeUtc(path);

        public void EnsureDirectory(string directoryPath)
        {
            if (string.IsNullOrEmpty(directoryPath)) return;

            bool existed = Directory.Exists(directoryPath);
            _localFs.EnsureDirectory(directoryPath);

            if (!existed && UnityModEnvironment.TryToAssetDatabasePath(directoryPath, out string assetFolderPath))
            {
                AssetDatabase.ImportAsset(assetFolderPath, ImportAssetOptions.ForceSynchronousImport);
            }
        }

        public void WriteAllText(string path, string content)
        {
            if (!UnityModEnvironment.TryToAssetDatabasePath(path, out string assetPath))
            {
                _localFs.WriteAllText(path, content);
                return;
            }

            bool isNewFile = !File.Exists(path);
            EnsureDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            File.WriteAllText(path, content ?? string.Empty, Utf8NoBom);

            if (isNewFile)
            {
                AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);
            }
            else
            {
                AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.Default);
            }
        }

        public void WriteAllBytes(string path, byte[] bytes)
        {
            if (!UnityModEnvironment.TryToAssetDatabasePath(path, out string assetPath))
            {
                _localFs.WriteAllBytes(path, bytes);
                return;
            }

            bool isNewFile = !File.Exists(path);
            EnsureDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            File.WriteAllBytes(path, bytes ?? Array.Empty<byte>());

            AssetDatabase.ImportAsset(
                assetPath,
                isNewFile ? ImportAssetOptions.ForceSynchronousImport : ImportAssetOptions.Default);
        }

        public bool ValidateMoveFile(string oldPath, string newPath, out string error)
        {
            if (!UnityModEnvironment.TryToAssetDatabasePath(oldPath, out string oldAssetPath) ||
                !UnityModEnvironment.TryToAssetDatabasePath(newPath, out string newAssetPath))
            {
                return _localFs.ValidateMoveFile(oldPath, newPath, out error);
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

            if (isCaseOnlyRename)
            {
                string tempAssetPath = oldAssetPath + ".__renaming_tmp__";
                string tempErr = AssetDatabase.ValidateMoveAsset(oldAssetPath, tempAssetPath);
                if (!string.IsNullOrEmpty(tempErr))
                {
                    error = tempErr;
                    return false;
                }

                error = null;
                return true;
            }

            if (File.Exists(newPath))
            {
                error = $"대상 경로에 이미 파일이 존재합니다: {newAssetPath}";
                return false;
            }

            string targetDir = Path.GetDirectoryName(fullNew);
            if (!string.IsNullOrEmpty(targetDir))
            {
                EnsureDirectory(targetDir);
            }

            string validateErr = AssetDatabase.ValidateMoveAsset(oldAssetPath, newAssetPath);
            if (!string.IsNullOrEmpty(validateErr))
            {
                error = validateErr;
                return false;
            }

            error = null;
            return true;
        }

        public void MoveFile(string oldPath, string newPath)
        {
            if (!UnityModEnvironment.TryToAssetDatabasePath(oldPath, out string oldAssetPath) ||
                !UnityModEnvironment.TryToAssetDatabasePath(newPath, out string newAssetPath))
            {
                _localFs.MoveFile(oldPath, newPath);
                return;
            }

            EnsureDirectory(Path.GetDirectoryName(Path.GetFullPath(newPath)));

            string fullOld = Path.GetFullPath(oldPath);
            string fullNew = Path.GetFullPath(newPath);
            bool isCaseOnlyRename = string.Equals(fullOld, fullNew, StringComparison.OrdinalIgnoreCase) &&
                                    !string.Equals(fullOld, fullNew, StringComparison.Ordinal);

            if (isCaseOnlyRename)
            {
                string tempAssetPath = BuildUniqueTempAssetPath(oldAssetPath, fullOld);
                string step1Err = AssetDatabase.MoveAsset(oldAssetPath, tempAssetPath);
                if (!string.IsNullOrEmpty(step1Err))
                {
                    throw new IOException($"AssetDatabase 1단계 대소문자 이동 실패: {step1Err}");
                }

                string step2Err = AssetDatabase.MoveAsset(tempAssetPath, newAssetPath);
                if (!string.IsNullOrEmpty(step2Err))
                {
                    AssetDatabase.MoveAsset(tempAssetPath, oldAssetPath);
                    throw new IOException($"AssetDatabase 2단계 대소문자 이동 실패: {step2Err}");
                }
                return;
            }

            string err = AssetDatabase.MoveAsset(oldAssetPath, newAssetPath);
            if (!string.IsNullOrEmpty(err))
            {
                throw new IOException($"AssetDatabase.MoveAsset 실패 ({oldAssetPath} -> {newAssetPath}): {err}");
            }
        }

        public void DeleteFile(string path)
        {
            if (string.IsNullOrEmpty(path)) return;

            if (!UnityModEnvironment.TryToAssetDatabasePath(path, out string assetPath))
            {
                _localFs.DeleteFile(path);
                return;
            }

            if (File.Exists(path))
            {
                AssetDatabase.DeleteAsset(assetPath);
            }
        }

        private static string BuildUniqueTempAssetPath(string oldAssetPath, string oldFullPath)
        {
            string candidateAsset = oldAssetPath + ".__renaming_tmp__";
            string candidateFull = oldFullPath + ".__renaming_tmp__";
            int suffix = 0;
            while (File.Exists(candidateFull))
            {
                suffix++;
                candidateAsset = $"{oldAssetPath}.__renaming_tmp_{suffix}__";
                candidateFull = $"{oldFullPath}.__renaming_tmp_{suffix}__";
            }
            return candidateAsset;
        }
    }
}
