using System;
using Project109.ModContentEditor.Core.Workspace;
using UnityEngine.UIElements;

namespace Project109.ModContentEditor.UI.Controllers
{
    /// <summary>
    /// YAML/NarrativeFlags/*.yaml 저장형 서사 플래그 메타데이터를 편집하는 인스펙터 패널 컨트롤러입니다.
    /// </summary>
    public sealed class NarrativeFlagEditorPaneController
    {
        private readonly ModWorkspaceRepository _repo;
        private readonly VisualElement _root;
        private ModRecord<NarrativeFlagData> _record;

        public VisualElement Root => _root;

        public event Action OnDataModified;
        public event Action OnRequestCreateOverride;
        public event Action OnRequestRevertOverride;

        public NarrativeFlagEditorPaneController(ModWorkspaceRepository repo)
        {
            _repo = repo ?? throw new ArgumentNullException(nameof(repo));
            _root = new VisualElement();
        }

        public void Bind(ModRecord<NarrativeFlagData> record)
        {
            _record = record;
            Rebuild();
        }

        public void FocusField(string fieldKey)
        {
            // 단일 스크롤 인스펙터이므로 별도 포커스 이동 불필요
        }

        private void Rebuild()
        {
            _root.Clear();
            if (_record == null || _record.Data == null)
            {
                var empty = new Label("편집할 서사 플래그를 선택하세요.");
                empty.AddToClassList("mce-empty-state");
                _root.Add(empty);
                return;
            }

            NarrativeFlagData flag = _record.Data;
            bool isReadOnly = _record.IsReadOnlyFromLowerLayer;

            // 헤더 & 오버라이드 배지
            var headerSection = new VisualElement();
            headerSection.AddToClassList("mce-section");

            var titleRow = new VisualElement();
            titleRow.AddToClassList("mce-row-wrap");

            var idLabel = new Label(flag.flagId ?? string.Empty);
            idLabel.AddToClassList("mce-toolbar-title");
            titleRow.Add(idLabel);

            var badge = new Label(_record.OverrideMetadata.GetBadgeText());
            badge.AddToClassList("mce-badge");
            badge.AddToClassList(GetSourceBadgeClass(_record.OverrideMetadata.State));
            titleRow.Add(badge);

            if (isReadOnly)
            {
                var overrideBtn = new Button(() => OnRequestCreateOverride?.Invoke()) { text = "이 모드에서 오버라이드 생성" };
                overrideBtn.AddToClassList("mce-primary-btn");
                overrideBtn.style.marginLeft = 8;
                titleRow.Add(overrideBtn);
            }
            else if (_record.OverrideMetadata.State == ModOverrideState.Override)
            {
                var revertBtn = new Button(() => OnRequestRevertOverride?.Invoke()) { text = "오버라이드 원복" };
                revertBtn.AddToClassList("mce-danger-btn");
                revertBtn.style.marginLeft = 8;
                titleRow.Add(revertBtn);
            }

            headerSection.Add(titleRow);
            var hint = new Label("저장형 플래그는 SaveData.narrativeFlags에 세이브 슬롯별로 영구 보존됩니다. (패배·런 포기 시 유지)");
            hint.AddToClassList("mce-muted");
            headerSection.Add(hint);
            _root.Add(headerSection);

            // 기본 속성 섹션
            var propsSection = new VisualElement();
            propsSection.AddToClassList("mce-section");
            var propsHeader = new Label("플래그 정의");
            propsHeader.AddToClassList("mce-section-header");
            propsSection.Add(propsHeader);

            var flagIdField = new TextField("flagId") { value = flag.flagId ?? string.Empty };
            flagIdField.SetEnabled(false);
            flagIdField.AddToClassList("mce-readonly-id");
            propsSection.Add(flagIdField);

            var displayNameField = new TextField("표시명 (displayName)") { value = flag.displayName ?? string.Empty };
            displayNameField.SetEnabled(!isReadOnly);
            displayNameField.RegisterValueChangedCallback(evt =>
            {
                flag.displayName = evt.newValue ?? string.Empty;
                OnDataModified?.Invoke();
            });
            propsSection.Add(displayNameField);

            var categoryField = new TextField("카테고리 (category)") { value = flag.category ?? string.Empty };
            categoryField.SetEnabled(!isReadOnly);
            categoryField.RegisterValueChangedCallback(evt =>
            {
                flag.category = evt.newValue ?? string.Empty;
                OnDataModified?.Invoke();
            });
            propsSection.Add(categoryField);

            var valueTypeField = new EnumField("값 타입 (valueType)", flag.valueType);
            valueTypeField.SetEnabled(!isReadOnly);
            valueTypeField.RegisterValueChangedCallback(evt =>
            {
                if (evt.newValue is NarrativeFlagValueType vt)
                {
                    flag.valueType = vt;
                    OnDataModified?.Invoke();
                    Rebuild();
                }
            });
            propsSection.Add(valueTypeField);

            if (flag.valueType == NarrativeFlagValueType.Int)
            {
                var defaultIntField = new IntegerField("기본값 (defaultIntValue)") { value = flag.defaultIntValue };
                defaultIntField.SetEnabled(!isReadOnly);
                defaultIntField.RegisterValueChangedCallback(evt =>
                {
                    flag.defaultIntValue = evt.newValue;
                    OnDataModified?.Invoke();
                });
                propsSection.Add(defaultIntField);
            }
            else
            {
                var defaultBoolField = new Toggle("기본값 (defaultBoolValue)") { value = flag.defaultBoolValue };
                defaultBoolField.SetEnabled(!isReadOnly);
                defaultBoolField.RegisterValueChangedCallback(evt =>
                {
                    flag.defaultBoolValue = evt.newValue;
                    OnDataModified?.Invoke();
                });
                propsSection.Add(defaultBoolField);
            }

            var descField = new TextField("설명 (description)")
            {
                value = flag.description ?? string.Empty,
                multiline = true
            };
            descField.AddToClassList("mce-dg-multiline-field");
            descField.SetEnabled(!isReadOnly);
            descField.RegisterValueChangedCallback(evt =>
            {
                flag.description = evt.newValue ?? string.Empty;
                OnDataModified?.Invoke();
            });
            propsSection.Add(descField);

            _root.Add(propsSection);
        }

        private static string GetSourceBadgeClass(ModOverrideState state)
        {
            switch (state)
            {
                case ModOverrideState.Override: return "mce-badge-override";
                case ModOverrideState.ModOnly: return "mce-badge-modonly";
                case ModOverrideState.Shadowed: return "mce-badge-shadowed";
                default: return "mce-badge-core";
            }
        }
    }
}
