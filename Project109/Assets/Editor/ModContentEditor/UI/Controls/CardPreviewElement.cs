using Project109.ModContentEditor.Core.Preview;
using UnityEngine;
using UnityEngine.UIElements;

namespace Project109.ModContentEditor.UI.Controls
{
    /// <summary>
    /// 모드 에디터 기본 속성(fold-basic) 우측 컬럼에 배치되는 UI Toolkit 기반 경량 모의 카드 프리뷰 요소입니다.
    /// 편집 값이 바뀔 때마다 Apply()를 호출해 즉시 갱신합니다.
    /// </summary>
    public sealed class CardPreviewElement : VisualElement
    {
        private readonly VisualElement _frame;
        private readonly VisualElement _costBadge;
        private readonly Label _costText;
        private readonly Label _titleLabel;
        private readonly Label _typeBadge;
        private readonly VisualElement _iconFrame;
        private readonly Image _iconImage;
        private readonly Label _iconPlaceholder;
        private readonly VisualElement _metaRow;
        private readonly Label _rarityBadge;
        private readonly Label _weaponLabel;
        private readonly Label _rangeLabel;
        private readonly Label _descriptionLabel;
        private readonly VisualElement _tagsRow;

        public CardPreviewElement()
        {
            name = "card-preview-element";
            AddToClassList("mce-card-preview-root");

            _frame = new VisualElement { name = "preview-card-frame" };
            _frame.AddToClassList("mce-card-preview");

            // 상단 바: 코스트 / 카드명 / 타입
            var headerRow = new VisualElement();
            headerRow.AddToClassList("mce-card-preview-header");

            _costBadge = new VisualElement { name = "preview-cost-badge" };
            _costBadge.AddToClassList("mce-card-preview-cost");
            _costText = new Label("0") { name = "preview-cost-text" };
            _costText.AddToClassList("mce-card-preview-cost-text");
            _costBadge.Add(_costText);
            headerRow.Add(_costBadge);

            _titleLabel = new Label("(카드 없음)") { name = "preview-title-label" };
            _titleLabel.AddToClassList("mce-card-preview-title");
            headerRow.Add(_titleLabel);

            _typeBadge = new Label("공격") { name = "preview-type-badge" };
            _typeBadge.AddToClassList("mce-card-preview-type");
            headerRow.Add(_typeBadge);

            _frame.Add(headerRow);

            // 일러스트 프레임
            _iconFrame = new VisualElement { name = "preview-icon-frame" };
            _iconFrame.AddToClassList("mce-card-preview-art");

            _iconImage = new Image { name = "preview-icon-image" };
            _iconImage.scaleMode = ScaleMode.ScaleToFit;
            _iconImage.AddToClassList("mce-card-preview-art-img");
            _iconFrame.Add(_iconImage);

            _iconPlaceholder = new Label("아이콘 없음") { name = "preview-icon-placeholder" };
            _iconPlaceholder.AddToClassList("mce-card-preview-art-placeholder");
            _iconFrame.Add(_iconPlaceholder);

            _frame.Add(_iconFrame);

            // 플레이어 카드 전용 메타 바 (희귀도 · 무기군) — 적 카드 탭에서는 숨김
            _metaRow = new VisualElement { name = "preview-meta-row" };
            _metaRow.AddToClassList("mce-card-preview-meta");

            _rarityBadge = new Label { name = "preview-rarity-badge" };
            _rarityBadge.AddToClassList("mce-card-preview-rarity");
            _metaRow.Add(_rarityBadge);

            _weaponLabel = new Label { name = "preview-weapon-label" };
            _weaponLabel.AddToClassList("mce-card-preview-weapon");
            _metaRow.Add(_weaponLabel);

            _frame.Add(_metaRow);

            // 사거리 요약
            _rangeLabel = new Label { name = "preview-range-label" };
            _rangeLabel.AddToClassList("mce-card-preview-range");
            _frame.Add(_rangeLabel);

            // 본문 설명
            var descBox = new VisualElement();
            descBox.AddToClassList("mce-card-preview-desc-box");
            _descriptionLabel = new Label { name = "preview-description-label" };
            _descriptionLabel.AddToClassList("mce-card-preview-desc");
            descBox.Add(_descriptionLabel);
            _frame.Add(descBox);

            // 태그 배지 행
            _tagsRow = new VisualElement { name = "preview-tags-row" };
            _tagsRow.AddToClassList("mce-card-preview-tags");
            _frame.Add(_tagsRow);

            Add(_frame);
        }

        /// <summary>
        /// 뷰모델과 로드된 아이콘 텍스처로 모의 카드 프리뷰를 즉시 갱신합니다.
        /// </summary>
        public void Apply(CardPreviewViewModel vm, Texture2D iconTexture)
        {
            if (vm == null)
            {
                _titleLabel.text = "(카드 없음)";
                _costText.text = "0";
                _typeBadge.text = string.Empty;
                _metaRow.style.display = DisplayStyle.None;
                _rangeLabel.style.display = DisplayStyle.None;
                _descriptionLabel.text = string.Empty;
                _tagsRow.Clear();
                _tagsRow.style.display = DisplayStyle.None;
                _iconImage.image = null;
                _iconImage.style.display = DisplayStyle.None;
                _iconPlaceholder.text = "아이콘 없음";
                _iconPlaceholder.style.display = DisplayStyle.Flex;
                return;
            }

            Color accentColor = ParseHexColor(vm.AccentColorHex, new Color(0.56f, 0.61f, 0.70f, 1f));
            _frame.style.borderTopColor = accentColor;
            _frame.style.borderBottomColor = accentColor;
            _frame.style.borderLeftColor = accentColor;
            _frame.style.borderRightColor = accentColor;
            _typeBadge.style.backgroundColor = new Color(accentColor.r, accentColor.g, accentColor.b, 0.25f);
            _typeBadge.style.color = new Color(
                Mathf.Min(1f, accentColor.r + 0.22f),
                Mathf.Min(1f, accentColor.g + 0.22f),
                Mathf.Min(1f, accentColor.b + 0.22f),
                1f);

            _costText.text = vm.CostText;
            _titleLabel.text = vm.Title;
            _typeBadge.text = vm.CardTypeLabel;

            if (iconTexture != null)
            {
                _iconImage.image = iconTexture;
                _iconImage.style.display = DisplayStyle.Flex;
                _iconPlaceholder.style.display = vm.IsFallbackIcon ? DisplayStyle.Flex : DisplayStyle.None;
                if (vm.IsFallbackIcon)
                {
                    _iconPlaceholder.text = "Default.png 폴백";
                }
            }
            else
            {
                _iconImage.image = null;
                _iconImage.style.display = DisplayStyle.None;
                _iconPlaceholder.text = vm.IsFallbackIcon ? "아이콘 없음" : "이미지 로드 실패";
                _iconPlaceholder.style.display = DisplayStyle.Flex;
            }

            // 플레이어 카드 전용 메타 정보(희귀도 · 무기군) — 적 카드 탭에서는 숨김
            if (vm.ShowPlayerOnlyMetadata)
            {
                _metaRow.style.display = DisplayStyle.Flex;
                Color rarityColor = ParseHexColor(vm.RarityColorHex, new Color(0.66f, 0.70f, 0.78f, 1f));
                _rarityBadge.text = vm.RarityLabel;
                _rarityBadge.style.color = rarityColor;
                _rarityBadge.style.borderTopColor = rarityColor;
                _rarityBadge.style.borderBottomColor = rarityColor;
                _rarityBadge.style.borderLeftColor = rarityColor;
                _rarityBadge.style.borderRightColor = rarityColor;
                _weaponLabel.text = vm.WeaponClassSummary;
            }
            else
            {
                _metaRow.style.display = DisplayStyle.None;
            }

            if (!string.IsNullOrEmpty(vm.RangeSummary))
            {
                _rangeLabel.text = vm.RangeSummary;
                _rangeLabel.style.display = DisplayStyle.Flex;
            }
            else
            {
                _rangeLabel.text = string.Empty;
                _rangeLabel.style.display = DisplayStyle.None;
            }

            _descriptionLabel.text = string.IsNullOrEmpty(vm.DescriptionPreview)
                ? "(설명 없음)"
                : vm.DescriptionPreview;

            _tagsRow.Clear();
            if (vm.Tags != null && vm.Tags.Count > 0)
            {
                _tagsRow.style.display = DisplayStyle.Flex;
                for (int i = 0; i < vm.Tags.Count; i++)
                {
                    string tag = vm.Tags[i];
                    string label = CardPreviewBuilder.GetCardTagLabel(tag);
                    var chip = new Label(label);
                    chip.tooltip = tag;
                    chip.AddToClassList("mce-card-preview-tag-chip");
                    _tagsRow.Add(chip);
                }
            }
            else
            {
                _tagsRow.style.display = DisplayStyle.None;
            }
        }

        private static Color ParseHexColor(string hex, Color fallback)
        {
            if (!string.IsNullOrEmpty(hex) && ColorUtility.TryParseHtmlString(hex, out Color parsed))
            {
                return parsed;
            }
            return fallback;
        }
    }
}
