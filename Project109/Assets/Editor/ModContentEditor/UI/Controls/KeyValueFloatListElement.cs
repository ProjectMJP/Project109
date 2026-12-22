using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine.UIElements;

namespace Project109.ModContentEditor.UI.Controls
{
    /// <summary>
    /// baseValues / valueDeltas / valueOverrides / valuePercentBoosts 등
    /// Dictionary&lt;string, float&gt; 데이터를 편집하기 위한 재사용 UI Toolkit 컨트롤입니다.
    /// </summary>
    public sealed class KeyValueFloatListElement : VisualElement
    {
        private readonly string _title;
        private readonly string[] _presetKeys;
        private readonly VisualElement _rowsContainer;
        private readonly TextField _newKeyField;
        private readonly FloatField _newValField;

        private Dictionary<string, float> _targetDict;
        private bool _isReadOnly;

        public event Action OnChanged;

        public KeyValueFloatListElement(string title, string[] presetKeys = null)
        {
            _title = title ?? string.Empty;
            _presetKeys = presetKeys;

            if (!string.IsNullOrEmpty(_title))
            {
                var header = new Label(_title);
                header.AddToClassList("mce-section-header");
                Add(header);
            }

            if (_presetKeys != null && _presetKeys.Length > 0)
            {
                var presetRow = new VisualElement();
                presetRow.AddToClassList("mce-row-wrap");
                var presetLabel = new Label("프리셋: ");
                presetLabel.AddToClassList("mce-muted");
                presetRow.Add(presetLabel);

                for (int i = 0; i < _presetKeys.Length; i++)
                {
                    string key = _presetKeys[i];
                    var chip = new Button(() => AddOrFocusKey(key, 1f)) { text = $"+{key}" };
                    chip.AddToClassList("mce-chip");
                    presetRow.Add(chip);
                }

                Add(presetRow);
            }

            _rowsContainer = new VisualElement();
            Add(_rowsContainer);

            var addRow = new VisualElement();
            addRow.AddToClassList("mce-row");
            _newKeyField = new TextField { label = string.Empty };
            _newKeyField.style.flexGrow = 1;
            _newKeyField.style.marginRight = 4;
            _newValField = new FloatField { value = 0f };
            _newValField.style.width = 72;
            _newValField.style.marginRight = 4;
            var addBtn = new Button(() =>
            {
                string key = (_newKeyField.value ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(key)) return;
                AddOrFocusKey(key, _newValField.value);
                _newKeyField.value = string.Empty;
            })
            { text = "추가" };
            addRow.Add(_newKeyField);
            addRow.Add(_newValField);
            addRow.Add(addBtn);
            Add(addRow);
        }

        public void Bind(Dictionary<string, float> dict, bool isReadOnly)
        {
            _targetDict = dict;
            _isReadOnly = isReadOnly;
            SetEnabled(!isReadOnly);
            RebuildRows();
        }

        private void AddOrFocusKey(string key, float defaultValue)
        {
            if (_isReadOnly || _targetDict == null || string.IsNullOrWhiteSpace(key)) return;
            if (!_targetDict.ContainsKey(key))
            {
                _targetDict[key] = defaultValue;
                RebuildRows();
                OnChanged?.Invoke();
            }
        }

        private void RebuildRows()
        {
            _rowsContainer.Clear();
            if (_targetDict == null || _targetDict.Count == 0)
            {
                var empty = new Label("(항목 없음)");
                empty.AddToClassList("mce-muted");
                empty.style.marginBottom = 4;
                _rowsContainer.Add(empty);
                return;
            }

            List<string> keys = _targetDict.Keys.ToList();
            for (int i = 0; i < keys.Count; i++)
            {
                string originalKey = keys[i];
                float val = _targetDict[originalKey];

                var row = new VisualElement();
                row.AddToClassList("mce-row");

                var keyLabel = new Label(originalKey);
                keyLabel.style.minWidth = 130;
                keyLabel.style.marginRight = 6;

                var valField = new FloatField { value = val };
                valField.style.flexGrow = 1;
                valField.style.marginRight = 4;
                valField.RegisterValueChangedCallback(evt =>
                {
                    if (_isReadOnly || _targetDict == null) return;
                    _targetDict[originalKey] = evt.newValue;
                    OnChanged?.Invoke();
                });

                var removeBtn = new Button(() =>
                {
                    if (_isReadOnly || _targetDict == null) return;
                    _targetDict.Remove(originalKey);
                    RebuildRows();
                    OnChanged?.Invoke();
                })
                { text = "X" };
                removeBtn.AddToClassList("mce-danger-btn");

                row.Add(keyLabel);
                row.Add(valField);
                row.Add(removeBtn);
                _rowsContainer.Add(row);
            }
        }
    }
}
