using System;
using System.Collections.Generic;
using System.IO;
using Project109.ModContentEditor.Core.IO;
using Project109.ModContentEditor.Core.Workspace;

namespace Project109.ModContentEditor.Core.Validation
{
    public sealed class RenameRequest
    {
        public bool IsCard { get; set; }
        public string ModId { get; set; }
        public string OldId { get; set; }
        public string NewId { get; set; }
        public bool RenameCompanionLua { get; set; } = true;
        public bool RenameCompanionIcon { get; set; } = true;
    }

    public sealed class RenameResult
    {
        public bool Success { get; set; }
        public string ErrorMessage { get; set; } = string.Empty;
        public List<string> MovedFiles { get; } = new List<string>();
        public List<string> Warnings { get; } = new List<string>();
    }

    /// <summary>
    /// 선검증(ValidateMoveFile 전수 통과) + 짝 에셋(Lua/Icon) 동반 이동 + 롤백 +
    /// 내부 ID 갱신을 수행하는 안전한 ID 변경 서비스입니다.
    /// </summary>
    public sealed class ModIdRenameService
    {
        private readonly ModWorkspaceRepository _repo;

        public ModIdRenameService(ModWorkspaceRepository repo)
        {
            _repo = repo ?? throw new ArgumentNullException(nameof(repo));
        }

        public RenameResult RenameCard(ModRecord<CardData> record, RenameRequest request)
        {
            var result = new RenameResult();
            if (record == null || record.Data == null || request == null)
            {
                result.ErrorMessage = "유효하지 않은 리네임 요청입니다.";
                return result;
            }

            if (!ValidateCommon(record.ModId, isCard: true, record.Id, request.NewId, out ModLayerInfo layer, out string err))
            {
                result.ErrorMessage = err;
                return result;
            }

            var movePlan = new List<(string oldPath, string newPath)>();
            if (!record.IsNewUnsaved)
            {
                string targetYamlPath = Path.Combine(Path.GetDirectoryName(record.FilePath), request.NewId + ".yaml");
                movePlan.Add((record.FilePath, targetYamlPath));
            }

            if (request.RenameCompanionLua)
            {
                string oldLua = Path.Combine(layer.RootPath, "Scripts", "Cards", record.Id + ".lua");
                if (_repo.FileSystem.FileExists(oldLua))
                {
                    string newLua = Path.Combine(layer.RootPath, "Scripts", "Cards", request.NewId + ".lua");
                    movePlan.Add((oldLua, newLua));
                }
            }

            if (request.RenameCompanionIcon)
            {
                string oldIcon = Path.Combine(layer.RootPath, "Icons", "Cards", record.Id + ".png");
                if (_repo.FileSystem.FileExists(oldIcon))
                {
                    string newIcon = Path.Combine(layer.RootPath, "Icons", "Cards", request.NewId + ".png");
                    movePlan.Add((oldIcon, newIcon));
                }
            }

            if (!ExecuteMovePlanAtomic(movePlan, result))
            {
                return result;
            }

            string oldId = record.Id;
            record.Id = request.NewId;
            record.Data.cardName = request.NewId;
            if (!record.IsNewUnsaved)
            {
                record.FilePath = movePlan[0].newPath;
                _repo.SaveRecord(record);
            }
            else
            {
                record.FilePath = Path.Combine(layer.RootPath, "YAML", "Cards", request.NewId + ".yaml");
            }

            _repo.RegisterRenamedCard(record.ModId, oldId, record);
            result.Success = true;
            return result;
        }

        public RenameResult RenameUnit(ModRecord<NPCUnitData> record, RenameRequest request)
        {
            var result = new RenameResult();
            if (record == null || record.Data == null || request == null)
            {
                result.ErrorMessage = "유효하지 않은 리네임 요청입니다.";
                return result;
            }

            if (!ValidateCommon(record.ModId, isCard: false, record.Id, request.NewId, out ModLayerInfo layer, out string err))
            {
                result.ErrorMessage = err;
                return result;
            }

            var movePlan = new List<(string oldPath, string newPath)>();
            if (!record.IsNewUnsaved)
            {
                string targetYamlPath = Path.Combine(Path.GetDirectoryName(record.FilePath), request.NewId + ".yaml");
                movePlan.Add((record.FilePath, targetYamlPath));
            }

            if (request.RenameCompanionLua)
            {
                string npcLua = Path.Combine(layer.RootPath, "Scripts", "NPCs", record.Id + ".lua");
                if (_repo.FileSystem.FileExists(npcLua))
                {
                    movePlan.Add((npcLua, Path.Combine(layer.RootPath, "Scripts", "NPCs", request.NewId + ".lua")));
                }
                else
                {
                    string enemyLua = Path.Combine(layer.RootPath, "Scripts", "Enemies", record.Id + ".lua");
                    if (_repo.FileSystem.FileExists(enemyLua))
                    {
                        movePlan.Add((enemyLua, Path.Combine(layer.RootPath, "Scripts", "Enemies", request.NewId + ".lua")));
                    }
                }
            }

            if (!ExecuteMovePlanAtomic(movePlan, result))
            {
                return result;
            }

            string oldId = record.Id;
            record.Id = request.NewId;
            record.Data.unitId = request.NewId;
            if (!record.IsNewUnsaved)
            {
                record.FilePath = movePlan[0].newPath;
                _repo.SaveRecord(record);
            }
            else
            {
                record.FilePath = Path.Combine(layer.RootPath, "YAML", "Enemies", request.NewId + ".yaml");
            }

            _repo.RegisterRenamedUnit(record.ModId, oldId, record);
            result.Success = true;
            return result;
        }

        private bool ValidateCommon(string modId, bool isCard, string oldId, string newId, out ModLayerInfo layer, out string error)
        {
            layer = _repo.GetLayer(modId);
            if (layer == null)
            {
                error = $"모드 '{modId}'를 찾을 수 없습니다.";
                return false;
            }

            if (!ModContentValidator.IsValidIdSyntax(newId, out string syntaxError))
            {
                error = syntaxError;
                return false;
            }

            if (string.Equals(oldId, newId, StringComparison.Ordinal))
            {
                error = "새 ID가 기존 ID와 동일합니다.";
                return false;
            }

            if (_repo.HasDuplicateIdInMod(modId, isCard, newId, excludeId: oldId))
            {
                error = $"동일 모드('{modId}')에 대소문자 구분 없이 중복되는 ID('{newId}')가 이미 존재합니다.";
                return false;
            }

            error = null;
            return true;
        }

        private bool ExecuteMovePlanAtomic(List<(string oldPath, string newPath)> movePlan, RenameResult result)
        {
            IModFileSystem fs = _repo.FileSystem;

            // 1단계: 모든 대상 파일 이동 가능 여부를 선검증 (부분 이동 방지)
            for (int i = 0; i < movePlan.Count; i++)
            {
                var (oldPath, newPath) = movePlan[i];
                if (!fs.ValidateMoveFile(oldPath, newPath, out string validationError))
                {
                    result.ErrorMessage = $"이동 선검증 실패 ({Path.GetFileName(oldPath)} -> {Path.GetFileName(newPath)}): {validationError}";
                    return false;
                }
            }

            // 2단계: 순차 이동 실행 + 실패 시 역순 롤백
            var completed = new List<(string oldPath, string newPath)>();
            try
            {
                for (int i = 0; i < movePlan.Count; i++)
                {
                    var (oldPath, newPath) = movePlan[i];
                    fs.MoveFile(oldPath, newPath);
                    completed.Add((oldPath, newPath));
                    result.MovedFiles.Add(newPath);
                }
                return true;
            }
            catch (Exception ex)
            {
                for (int i = completed.Count - 1; i >= 0; i--)
                {
                    try
                    {
                        fs.MoveFile(completed[i].newPath, completed[i].oldPath);
                    }
                    catch (Exception rollbackEx)
                    {
                        result.Warnings.Add($"롤백 실패 ({completed[i].newPath}): {rollbackEx.Message}");
                    }
                }

                result.MovedFiles.Clear();
                result.ErrorMessage = $"파일 이동 중 오류 발생(롤백 수행): {ex.Message}";
                return false;
            }
        }
    }
}
