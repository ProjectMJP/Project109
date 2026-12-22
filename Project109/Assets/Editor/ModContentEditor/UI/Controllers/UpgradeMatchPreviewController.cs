using System;
using System.Collections.Generic;
using System.Linq;
using Project109.ModContentEditor.Core.Preview;
using UnityEngine;
using UnityEngine.UIElements;

namespace Project109.ModContentEditor.UI.Controllers
{
    /// <summary>
    /// CardUpgrades 공용 풀 + 카드 고유 specialUpgrades 매칭 결과,
    /// 동적 % 전 구간(Always / Partial / Ineffective) 진단 및 배율 슬라이더 시뮬레이션 뷰입니다.
    /// </summary>
    public sealed class UpgradeMatchPreviewController
    {
        private readonly VisualElement _container;
        private readonly Slider _ratioSlider;
        private readonly Label _ratioLabel;
        private readonly Label _summaryLabel;
        private readonly VisualElement _tiersContainer;
        private readonly Foldout _excludedFoldout;

        private CardData _cardData;
        private IReadOnlyList<CardUpgradeOptionData> _sharedPool;

        public UpgradeMatchPreviewController(VisualElement container)
        {
            _container = container ?? throw new ArgumentNullException(nameof(container));
            _container.Clear();

            var simRow = new VisualElement();
            simRow.AddToClassList("mce-row");
            _ratioSlider = new Slider("배율 시뮬레이션", 0f, 0.6f) { value = 0f };
            _ratioSlider.style.flexGrow = 1;
            _ratioLabel = new Label("최소(기본)") { style = { minWidth = 76, marginLeft = 6 } };
            _ratioSlider.RegisterValueChangedCallback(evt =>
            {
                _ratioLabel.text = evt.newValue <= 0.0001f
                    ? "최소(기본)"
                    : $"{Mathf.RoundToInt(evt.newValue * 100f)}%";
                Refresh();
            });
            simRow.Add(_ratioSlider);
            simRow.Add(_ratioLabel);
            _container.Add(simRow);

            _summaryLabel = new Label();
            _summaryLabel.AddToClassList("mce-muted");
            _summaryLabel.style.marginBottom = 4;
            _container.Add(_summaryLabel);

            _tiersContainer = new VisualElement();
            _container.Add(_tiersContainer);

            _excludedFoldout = new Foldout { text = "제외된 공용 옵션 탈락 사유 보기", value = false };
            _container.Add(_excludedFoldout);
        }

        public void Bind(CardData cardData, IReadOnlyList<CardUpgradeOptionData> sharedPool)
        {
            _cardData = cardData;
            _sharedPool = sharedPool;
            Refresh();
        }

        public void Refresh()
        {
            _tiersContainer.Clear();
            _excludedFoldout.Clear();

            if (_cardData == null)
            {
                _summaryLabel.text = string.Empty;
                return;
            }

            float previewRatio = _ratioSlider.value;
            List<UpgradeMatchDiagnosis> diagnoses = CardUpgradePreviewService.EvaluateAll(_cardData, _sharedPool);

            var eligible = diagnoses.Where(d => d.IsEligible).ToList();
            var excluded = diagnoses.Where(d => !d.IsEligible).ToList();

            int commonCount = eligible.Count(d => d.Option.tier == CardUpgradeTier.Common);
            int rareCount = eligible.Count(d => d.Option.tier == CardUpgradeTier.Rare);
            int uniqueCount = eligible.Count(d => d.Option.tier == CardUpgradeTier.Unique);
            int sigCount = eligible.Count(d => d.IsSignature);

            _summaryLabel.text =
                $"출현 가능 — Common: {commonCount}  |  Rare: {rareCount}  |  Unique: {uniqueCount} (고유 ★{sigCount})  |  탈락: {excluded.Count}";

            foreach (CardUpgradeTier tier in new[] { CardUpgradeTier.Common, CardUpgradeTier.Rare, CardUpgradeTier.Unique })
            {
                var tierItems = eligible.Where(d => d.Option.tier == tier).ToList();
                if (tierItems.Count == 0) continue;

                var fold = new Foldout { text = $"{tier} ({tierItems.Count})", value = true };
                for (int i = 0; i < tierItems.Count; i++)
                {
                    UpgradeMatchDiagnosis d = tierItems[i];
                    var row = new VisualElement();
                    row.AddToClassList("mce-subcard");

                    var top = new VisualElement();
                    top.AddToClassList("mce-row");
                    string prefix = d.IsSignature ? "★ " : string.Empty;
                    string title = string.IsNullOrEmpty(d.Option.displayName) ? d.Option.upgradeId : d.Option.displayName;
                    top.Add(new Label($"{prefix}{title} ({d.Option.upgradeId})") { style = { flexGrow = 1, unityFontStyleAndWeight = FontStyle.Bold } });

                    var stateBadge = new Label(d.GetStateBadgeText());
                    stateBadge.AddToClassList("mce-badge");
                    stateBadge.AddToClassList(d.State == UpgradeEligibilityState.PartialRangeEligible ? "mce-badge-warn" : "mce-badge-modonly");
                    top.Add(stateBadge);
                    row.Add(top);

                    float effectiveRatio = previewRatio <= 0.0001f ? 0f : previewRatio;
                    string desc = CardUpgradePreviewFormatter.BuildPreviewDescription(d.Option, _cardData, effectiveRatio);
                    var descLabel = new Label(desc);
                    descLabel.AddToClassList("mce-muted");
                    descLabel.style.whiteSpace = WhiteSpace.Normal;
                    row.Add(descLabel);

                    fold.Add(row);
                }
                _tiersContainer.Add(fold);
            }

            _excludedFoldout.text = $"제외된 공용 옵션 탈락 사유 보기 ({excluded.Count})";
            for (int i = 0; i < excluded.Count; i++)
            {
                UpgradeMatchDiagnosis d = excluded[i];
                var label = new Label($"[{d.Option.tier}] {d.Option.upgradeId} — {d.GetStateBadgeText()}");
                label.AddToClassList("mce-muted");
                label.style.whiteSpace = WhiteSpace.Normal;
                label.style.marginBottom = 2;
                _excludedFoldout.Add(label);
            }
        }
    }
}
