using System;
using System.Collections.Generic;
using Project109.ModContentEditor.Core.Validation;
using Project109.ModContentEditor.Core.Workspace;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.UIElements;

namespace Project109.ModContentEditor.UI.Controls
{
    /// <summary>
    /// 카드/유닛 ID를 안전하게 변경하기 위한 별도 모달 EditorWindow입니다.
    /// 변경 전 전체 Lua/YAML 참조처를 스캔해 경고하고, 짝 에셋 동반 이동을 지원합니다.
    /// </summary>
    public sealed class RenameIdModalWindow : EditorWindow
    {
        private ModWorkspaceRepository _repo;
        private bool _isCard;
        private string _modId;
        private string _oldId;
        private Action<RenameResult> _onCompleted;
        private List<ReferenceHit> _hits = new List<ReferenceHit>();

        private TextField _newIdField;
        private Toggle _renameLuaToggle;
        private Toggle _renameIconToggle;
        private Label _errorLabel;

        public static void OpenForCard(ModWorkspaceRepository repo, ModRecord<CardData> record, Action<RenameResult> onCompleted)
        {
            if (repo == null || record == null) return;
            OpenInternal(repo, isCard: true, record.ModId, record.Id, onCompleted);
        }

        public static void OpenForUnit(ModWorkspaceRepository repo, ModRecord<NPCUnitData> record, Action<RenameResult> onCompleted)
        {
            if (repo == null || record == null) return;
            OpenInternal(repo, isCard: false, record.ModId, record.Id, onCompleted);
        }

        private static void OpenInternal(
            ModWorkspaceRepository repo,
            bool isCard,
            string modId,
            string oldId,
            Action<RenameResult> onCompleted)
        {
            var win = CreateInstance<RenameIdModalWindow>();
            win.titleContent = new GUIContent($"ID 변경: {oldId}");
            win.minSize = new Vector2(540, 420);
            win._repo = repo;
            win._isCard = isCard;
            win._modId = modId;
            win._oldId = oldId;
            win._onCompleted = onCompleted;

            var scanner = new ModReferenceScanner(repo);
            win._hits = isCard ? scanner.ScanCardReferences(oldId) : scanner.ScanUnitReferences(oldId);
            win.BuildUI();
            win.ShowUtility();
        }

        private void BuildUI()
        {
            VisualElement root = rootVisualElement;
            root.Clear();
            root.style.paddingLeft = 12;
            root.style.paddingRight = 12;
            root.style.paddingTop = 10;
            root.style.paddingBottom = 10;

            root.Add(new Label($"현재 ID: {_oldId} ({_modId})"));

            _newIdField = new TextField("새 ID") { value = _oldId };
            _newIdField.style.marginTop = 6;
            root.Add(_newIdField);

            bool luaExists;
            if (_isCard) _repo.ResolveCardLuaPath(_modId, _oldId, out luaExists);
            else _repo.ResolveUnitLuaPath(_modId, _oldId, out luaExists);

            _renameLuaToggle = new Toggle("짝 Lua 스크립트 동반 변경") { value = luaExists };
            _renameLuaToggle.SetEnabled(luaExists);
            root.Add(_renameLuaToggle);

            if (_isCard)
            {
                ModLayerInfo layer = _repo.GetLayer(_modId);
                bool iconExists = layer != null && _repo.FileSystem.FileExists(
                    System.IO.Path.Combine(layer.RootPath, "Icons", "Cards", _oldId + ".png"));
                _renameIconToggle = new Toggle("짝 카드 아이콘(.png) 동반 변경") { value = iconExists };
                _renameIconToggle.SetEnabled(iconExists);
                root.Add(_renameIconToggle);
            }

            _errorLabel = new Label();
            _errorLabel.style.color = new Color(1f, 0.48f, 0.52f);
            _errorLabel.style.marginTop = 4;
            _errorLabel.style.whiteSpace = WhiteSpace.Normal;
            root.Add(_errorLabel);

            var refHeader = new Label($"외부 참조 스캔 결과 ({_hits.Count}건) — 자동 치환 없이 경고 목록만 표시합니다:");
            refHeader.style.marginTop = 10;
            refHeader.style.unityFontStyleAndWeight = FontStyle.Bold;
            root.Add(refHeader);

            var scroll = new ScrollView();
            scroll.style.flexGrow = 1;
            scroll.style.marginTop = 4;
            scroll.style.backgroundColor = new Color(0.08f, 0.10f, 0.14f);
            scroll.style.paddingLeft = 6;
            scroll.style.paddingRight = 6;
            scroll.style.paddingTop = 4;
            scroll.style.paddingBottom = 4;

            if (_hits.Count == 0)
            {
                scroll.Add(new Label("탐지된 외부 참조가 없습니다."));
            }
            else
            {
                for (int i = 0; i < _hits.Count; i++)
                {
                    ReferenceHit hit = _hits[i];
                    var row = new VisualElement();
                    row.style.flexDirection = FlexDirection.Row;
                    row.style.alignItems = Align.Center;
                    row.style.marginBottom = 3;

                    var info = new Label($"[{hit.ModId}] {hit.RelativePath}:{hit.LineNumber}  {hit.LineSnippet}");
                    info.style.flexGrow = 1;
                    info.style.whiteSpace = WhiteSpace.Normal;
                    var openBtn = new Button(() =>
                    {
                        InternalEditorUtility.OpenFileAtLineExternal(hit.FilePath, hit.LineNumber);
                    })
                    { text = "열기" };
                    var copyBtn = new Button(() =>
                    {
                        EditorGUIUtility.systemCopyBuffer = hit.FilePath;
                    })
                    { text = "복사" };

                    row.Add(info);
                    row.Add(openBtn);
                    row.Add(copyBtn);
                    scroll.Add(row);
                }
            }
            root.Add(scroll);

            var btnRow = new VisualElement();
            btnRow.style.flexDirection = FlexDirection.Row;
            btnRow.style.justifyContent = Justify.FlexEnd;
            btnRow.style.marginTop = 10;

            var cancelBtn = new Button(Close) { text = "취소" };
            var applyBtn = new Button(ExecuteRename) { text = "ID 변경 실행" };
            applyBtn.style.marginLeft = 6;
            btnRow.Add(cancelBtn);
            btnRow.Add(applyBtn);
            root.Add(btnRow);
        }

        private void ExecuteRename()
        {
            string newId = (_newIdField.value ?? string.Empty).Trim();
            var service = new ModIdRenameService(_repo);
            var req = new RenameRequest
            {
                IsCard = _isCard,
                ModId = _modId,
                OldId = _oldId,
                NewId = newId,
                RenameCompanionLua = _renameLuaToggle.value,
                RenameCompanionIcon = _isCard && _renameIconToggle != null && _renameIconToggle.value
            };

            RenameResult result;
            if (_isCard)
            {
                ModRecord<CardData> rec = _repo.GetAllCardRecordsInMod(_modId).Find(r => r.Id == _oldId);
                result = service.RenameCard(rec, req);
            }
            else
            {
                ModRecord<NPCUnitData> rec = _repo.GetAllUnitRecordsInMod(_modId).Find(r => r.Id == _oldId);
                result = service.RenameUnit(rec, req);
            }

            if (!result.Success)
            {
                _errorLabel.text = result.ErrorMessage;
                return;
            }

            _onCompleted?.Invoke(result);
            Close();
        }
    }
}
