using System;
using System.Collections.Generic;
using System.Linq;
using GameItem.Types;
using Project109.ModContentEditor.UI.Controls;
using UnityEngine.UIElements;

namespace Project109.ModContentEditor.UI.Controllers
{
    /// <summary>
    /// CardData.specialUpgrades 중첩 리스트 편집 컨트롤러입니다.
    /// (tier = Unique / IsCardSignature = true 고정, CardUpgradePreviewFormatter 실시간 미리보기)
    /// </summary>
    public sealed class SpecialUpgradesSectionController
    {
        private static readonly string[] CommonStatKeys =
        {
            "damage", "shield", "bleed", "vulnerable", "weak", "slow", "thorns", "frenzy", "heal", "knockback", "duration", "hits"
        };

        private readonly VisualElement _container;
        private CardData _cardData;
        private bool _isReadOnly;

        public event Action OnChanged;

        public SpecialUpgradesSectionController(VisualElement container)
        {
            _container = container ?? throw new ArgumentNullException(nameof(container));
        }

        public void Bind(CardData cardData, bool isReadOnly)
        {
            _cardData = cardData;
            _isReadOnly = isReadOnly;
            Rebuild();
        }

        public void Rebuild()
        {
            _container.Clear();
            if (_cardData == null) return;

            var toolbar = new VisualElement();
            toolbar.AddToClassList("mce-row");
            var info = new Label($"등록된 고유 강화: {(_cardData.specialUpgrades != null ? _cardData.specialUpgrades.Count : 0)}개 (Unique · IsCardSignature 고정)");
            info.AddToClassList("mce-muted");
            info.style.flexGrow = 1;
            toolbar.Add(info);

            var addBtn = new Button(() =>
            {
                if (_isReadOnly) return;
                if (_cardData.specialUpgrades == null) _cardData.specialUpgrades = new List<CardUpgradeOptionData>();
                int idx = _cardData.specialUpgrades.Count + 1;
                _cardData.specialUpgrades.Add(new CardUpgradeOptionData
                {
                    upgradeId = $"spec_{_cardData.cardName}_{idx}",
                    displayName = $"고유 강화 {idx}",
                    description = string.Empty,
                    tier = CardUpgradeTier.Unique,
                    IsCardSignature = true,
                    weight = 1f
                });
                Rebuild();
                OnChanged?.Invoke();
            })
            { text = "+ 고유 강화 추가" };
            addBtn.SetEnabled(!_isReadOnly);
            toolbar.Add(addBtn);
            _container.Add(toolbar);

            if (_cardData.specialUpgrades == null || _cardData.specialUpgrades.Count == 0)
            {
                return;
            }

            for (int i = 0; i < _cardData.specialUpgrades.Count; i++)
            {
                int index = i;
                CardUpgradeOptionData opt = _cardData.specialUpgrades[i];
                if (opt == null) continue;
                opt.tier = CardUpgradeTier.Unique;
                opt.IsCardSignature = true;

                _container.Add(BuildSingleUpgradeCard(opt, index));
            }
        }

        private VisualElement BuildSingleUpgradeCard(CardUpgradeOptionData opt, int index)
        {
            var box = new VisualElement();
            box.AddToClassList("mce-subcard");

            var fold = new Foldout
            {
                text = $"[{index}] {(string.IsNullOrEmpty(opt.displayName) ? opt.upgradeId : opt.displayName)} ({opt.upgradeId})",
                value = false
            };

            var previewLabel = new Label();
            previewLabel.AddToClassList("mce-range-preview-body");
            void UpdatePreview()
            {
                fold.text = $"[{index}] {(string.IsNullOrEmpty(opt.displayName) ? opt.upgradeId : opt.displayName)} ({opt.upgradeId})";
                previewLabel.text = "미리보기: " + CardUpgradePreviewFormatter.BuildPreviewDescription(opt, _cardData, 0f);
            }

            var headerRow = new VisualElement();
            headerRow.AddToClassList("mce-row");
            var sigBadge = new Label("★ Unique / Signature");
            sigBadge.AddToClassList("mce-badge");
            sigBadge.AddToClassList("mce-badge-override");
            var spacer = new VisualElement { style = { flexGrow = 1 } };
            var removeBtn = new Button(() =>
            {
                if (_isReadOnly) return;
                _cardData.specialUpgrades.RemoveAt(index);
                Rebuild();
                OnChanged?.Invoke();
            })
            { text = "삭제" };
            removeBtn.AddToClassList("mce-danger-btn");
            removeBtn.SetEnabled(!_isReadOnly);
            headerRow.Add(sigBadge);
            headerRow.Add(spacer);
            headerRow.Add(removeBtn);
            fold.Add(headerRow);

            var idField = new TextField("upgradeId") { value = opt.upgradeId ?? string.Empty };
            idField.SetEnabled(!_isReadOnly);
            idField.RegisterValueChangedCallback(evt => { opt.upgradeId = evt.newValue; UpdatePreview(); OnChanged?.Invoke(); });
            fold.Add(idField);

            var nameField = new TextField("displayName") { value = opt.displayName ?? string.Empty };
            nameField.SetEnabled(!_isReadOnly);
            nameField.RegisterValueChangedCallback(evt => { opt.displayName = evt.newValue; UpdatePreview(); OnChanged?.Invoke(); });
            fold.Add(nameField);

            var descField = new TextField("description") { value = opt.description ?? string.Empty, multiline = true };
            descField.style.minHeight = 40;
            descField.SetEnabled(!_isReadOnly);
            descField.RegisterValueChangedCallback(evt => { opt.description = evt.newValue; UpdatePreview(); OnChanged?.Invoke(); });
            fold.Add(descField);

            var weightField = new FloatField("weight") { value = opt.weight };
            weightField.SetEnabled(!_isReadOnly);
            weightField.RegisterValueChangedCallback(evt => { opt.weight = evt.newValue; OnChanged?.Invoke(); });
            fold.Add(weightField);

            // 코스트 & 동적 %
            var costFold = new Foldout { text = "코스트 & 동적 % 설정", value = false };
            AddIntField(costFold, "costDelta", opt.costDelta, v => { opt.costDelta = v; UpdatePreview(); });
            AddFloatField(costFold, "costDiscountPercentMin", opt.costDiscountPercentMin, v => { opt.costDiscountPercentMin = v; UpdatePreview(); });
            AddFloatField(costFold, "costDiscountPercentMax", opt.costDiscountPercentMax, v => { opt.costDiscountPercentMax = v; UpdatePreview(); });
            AddFloatField(costFold, "costDiscountPercentStep", opt.costDiscountPercentStep, v => { opt.costDiscountPercentStep = v; UpdatePreview(); });
            AddIntField(costFold, "costDiscountSnapUnit", opt.costDiscountSnapUnit, v => { opt.costDiscountSnapUnit = v; UpdatePreview(); });
            AddFloatField(costFold, "dynamicPercentMin", opt.dynamicPercentMin, v => { opt.dynamicPercentMin = v; UpdatePreview(); });
            AddFloatField(costFold, "dynamicPercentMax", opt.dynamicPercentMax, v => { opt.dynamicPercentMax = v; UpdatePreview(); });
            AddFloatField(costFold, "dynamicPercentStep", opt.dynamicPercentStep, v => { opt.dynamicPercentStep = v; UpdatePreview(); });
            AddCsvStringListField(costFold, "percentTargetKeys", opt.percentTargetKeys ?? (opt.percentTargetKeys = new List<string>()), UpdatePreview);
            fold.Add(costFold);

            // 고정 수치 / 오버라이드
            var deltas = new KeyValueFloatListElement("valueDeltas", CommonStatKeys);
            deltas.Bind(opt.valueDeltas ?? (opt.valueDeltas = new Dictionary<string, float>()), _isReadOnly);
            deltas.OnChanged += () => { UpdatePreview(); OnChanged?.Invoke(); };
            fold.Add(deltas);

            var overrides = new KeyValueFloatListElement("valueOverrides", CommonStatKeys);
            overrides.Bind(opt.valueOverrides ?? (opt.valueOverrides = new Dictionary<string, float>()), _isReadOnly);
            overrides.OnChanged += () => { UpdatePreview(); OnChanged?.Invoke(); };
            fold.Add(overrides);

            var boosts = new KeyValueFloatListElement("valuePercentBoosts", CommonStatKeys);
            boosts.Bind(opt.valuePercentBoosts ?? (opt.valuePercentBoosts = new Dictionary<string, float>()), _isReadOnly);
            boosts.OnChanged += () => { UpdatePreview(); OnChanged?.Invoke(); };
            fold.Add(boosts);

            // 공간 / 타깃 / 시전 보너스 / 태그
            var spaceFold = new Foldout { text = "공간 · 타깃 · 시전 보너스 · 태그", value = false };
            AddIntField(spaceFold, "minDistanceDelta", opt.minDistanceDelta, v => { opt.minDistanceDelta = v; UpdatePreview(); });
            AddIntField(spaceFold, "maxDistanceDelta", opt.maxDistanceDelta, v => { opt.maxDistanceDelta = v; UpdatePreview(); });
            AddIntField(spaceFold, "targetCountDelta", opt.targetCountDelta, v => { opt.targetCountDelta = v; UpdatePreview(); });
            AddIntField(spaceFold, "areaDistanceDelta", opt.areaDistanceDelta, v => { opt.areaDistanceDelta = v; UpdatePreview(); });
            AddIntField(spaceFold, "extraDraw", opt.extraDraw, v => { opt.extraDraw = v; UpdatePreview(); });
            AddIntField(spaceFold, "extraShield", opt.extraShield, v => { opt.extraShield = v; UpdatePreview(); });
            AddIntField(spaceFold, "extraStamina", opt.extraStamina, v => { opt.extraStamina = v; UpdatePreview(); });
            AddCsvStringListField(spaceFold, "addTags", opt.addTags ?? (opt.addTags = new List<string>()), UpdatePreview);
            AddCsvStringListField(spaceFold, "removeTags", opt.removeTags ?? (opt.removeTags = new List<string>()), UpdatePreview);
            AddOverrideEffectAreaEditor(spaceFold, opt, UpdatePreview);
            fold.Add(spaceFold);

            // 실시간 미리보기 박스
            var previewBox = new VisualElement();
            previewBox.AddToClassList("mce-range-preview-box");
            previewBox.Add(previewLabel);
            fold.Add(previewBox);

            UpdatePreview();
            box.Add(fold);
            return box;
        }

        private void AddIntField(VisualElement parent, string label, int value, Action<int> setter)
        {
            var f = new IntegerField(label) { value = value };
            f.SetEnabled(!_isReadOnly);
            f.RegisterValueChangedCallback(evt => { setter(evt.newValue); OnChanged?.Invoke(); });
            parent.Add(f);
        }

        private void AddFloatField(VisualElement parent, string label, float value, Action<float> setter)
        {
            var f = new FloatField(label) { value = value };
            f.SetEnabled(!_isReadOnly);
            f.RegisterValueChangedCallback(evt => { setter(evt.newValue); OnChanged?.Invoke(); });
            parent.Add(f);
        }

        private void AddCsvStringListField(VisualElement parent, string label, List<string> list, Action onUpdated)
        {
            var f = new TextField($"{label} (쉼표 구분)") { value = string.Join(", ", list) };
            f.SetEnabled(!_isReadOnly);
            f.RegisterValueChangedCallback(evt =>
            {
                list.Clear();
                string[] parts = (evt.newValue ?? string.Empty).Split(',');
                for (int i = 0; i < parts.Length; i++)
                {
                    string t = parts[i].Trim();
                    if (!string.IsNullOrEmpty(t)) list.Add(t);
                }
                onUpdated?.Invoke();
                OnChanged?.Invoke();
            });
            parent.Add(f);
        }

        private void AddOverrideEffectAreaEditor(VisualElement parent, CardUpgradeOptionData opt, Action onUpdated)
        {
            var section = new VisualElement();
            section.style.marginTop = 4;

            var row = new VisualElement();
            row.AddToClassList("mce-row");
            row.Add(new Label($"overrideEffectAreaList ({(opt.overrideEffectAreaList != null ? opt.overrideEffectAreaList.Count : 0)})") { style = { flexGrow = 1 } });

            var addBtn = new Button(() =>
            {
                if (_isReadOnly) return;
                if (opt.overrideEffectAreaList == null) opt.overrideEffectAreaList = new List<EffectArea>();
                opt.overrideEffectAreaList.Add(new EffectArea { areaType = "HexFill", distance = 1 });
                Rebuild();
                OnChanged?.Invoke();
            })
            { text = "+ 범위 추가" };
            addBtn.SetEnabled(!_isReadOnly);
            row.Add(addBtn);
            section.Add(row);

            if (opt.overrideEffectAreaList != null)
            {
                var areaChoices = new List<string> { "Single", "HexFill", "HexRing", "HexCone", "DirectionalLine", "HexCross", "HexTri", "Pattern", "WholeMap" };
                for (int i = 0; i < opt.overrideEffectAreaList.Count; i++)
                {
                    int idx = i;
                    EffectArea area = opt.overrideEffectAreaList[i];
                    if (area == null) continue;

                    var aRow = new VisualElement();
                    aRow.AddToClassList("mce-row");

                    string curType = areaChoices.Contains(area.areaType) ? area.areaType : areaChoices[0];
                    var typeDrop = new DropdownField(areaChoices, curType) { style = { width = 130, marginRight = 4 } };
                    typeDrop.SetEnabled(!_isReadOnly);
                    typeDrop.RegisterValueChangedCallback(evt => { area.areaType = evt.newValue; onUpdated?.Invoke(); OnChanged?.Invoke(); });

                    var distField = new IntegerField("dist") { value = area.distance, style = { width = 76, marginRight = 4 } };
                    distField.SetEnabled(!_isReadOnly);
                    distField.RegisterValueChangedCallback(evt => { area.distance = evt.newValue; onUpdated?.Invoke(); OnChanged?.Invoke(); });

                    var widthField = new IntegerField("w") { value = area.width, style = { width = 64, marginRight = 4 } };
                    widthField.SetEnabled(!_isReadOnly);
                    widthField.RegisterValueChangedCallback(evt => { area.width = evt.newValue; onUpdated?.Invoke(); OnChanged?.Invoke(); });

                    var delBtn = new Button(() =>
                    {
                        if (_isReadOnly) return;
                        opt.overrideEffectAreaList.RemoveAt(idx);
                        Rebuild();
                        OnChanged?.Invoke();
                    })
                    { text = "X" };
                    delBtn.AddToClassList("mce-danger-btn");
                    delBtn.SetEnabled(!_isReadOnly);

                    aRow.Add(typeDrop);
                    aRow.Add(distField);
                    aRow.Add(widthField);
                    aRow.Add(delBtn);
                    section.Add(aRow);
                }
            }

            parent.Add(section);
        }
    }
}
