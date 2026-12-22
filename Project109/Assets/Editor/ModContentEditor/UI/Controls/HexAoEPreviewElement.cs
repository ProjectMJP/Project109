using System;
using System.Collections.Generic;
using CardTypes;
using Project109.ModContentEditor.Core.Preview;
using UnityEngine;
using UnityEngine.UIElements;

namespace Project109.ModContentEditor.UI.Controls
{
    /// <summary>
    /// Unity 6 UI Toolkit Painter2D 기반 Pointy-Top Odd-R 육각 타일맵 미리보기 컨트롤입니다.
    /// - 9x9 기본 / 11x11 전환
    /// - 시전자(파랑 + 6방향 화살표), 사거리(골드 테두리), LoS 사선(하늘색 점선), 타깃(주황), AoE(붉은 채움)
    /// - 6방향 회전(지정형 타깃 좌표 동반 회전), 타일 클릭 타깃 이동, Pattern Axial 오프셋 클릭 편집
    /// </summary>
    public sealed class HexAoEPreviewElement : VisualElement
    {
        private static readonly string[] FacingLabels = { "E(0°)", "NE(60°)", "NW(120°)", "W(180°)", "SW(240°)", "SE(300°)" };

        private readonly HexCanvasElement _canvas;
        private readonly Label _statusLabel;
        private readonly Label _invalidWarningLabel;
        private readonly Toggle _grid11Toggle;
        private readonly Toggle _patternEditToggle;
        private readonly DropdownField _upgradeOverlayDropdown;

        private CardData _cardData;
        private LookDirection _facing = LookDirection.East;
        private Vector2Int _gridSize = new Vector2Int(9, 9);
        private Vector2Int _casterCoord = new Vector2Int(4, 4);
        private Vector2Int _targetCoord = new Vector2Int(5, 4);
        private int _patternAreaIndex;
        private List<CardUpgradeOptionData> _overlayOptions = new List<CardUpgradeOptionData>();
        private HexAoEPreviewResult _lastResult;

        public event Action OnPatternEdited;

        public HexAoEPreviewElement()
        {
            var topControls = new VisualElement();
            topControls.AddToClassList("mce-row-wrap");

            var rotCcwBtn = new Button(() => RotateFacing(1)) { text = "↺ 60°" };
            var rotCwBtn = new Button(() => RotateFacing(-1)) { text = "↻ 60°" };
            var resetBtn = new Button(ResetPose) { text = "위치 초기화" };
            _grid11Toggle = new Toggle("11×11 격자") { value = false };
            _grid11Toggle.style.marginLeft = 8;
            _grid11Toggle.RegisterValueChangedCallback(evt =>
            {
                SetGridDimension(evt.newValue ? 11 : 9);
            });

            _patternEditToggle = new Toggle("Pattern 클릭 편집") { value = false };
            _patternEditToggle.style.marginLeft = 8;

            _upgradeOverlayDropdown = new DropdownField("강화 오버레이", new List<string> { "(기본 카드)" }, 0);
            _upgradeOverlayDropdown.style.minWidth = 180;
            _upgradeOverlayDropdown.style.marginLeft = 8;
            _upgradeOverlayDropdown.RegisterValueChangedCallback(_ => RecalculateAndRepaint());

            topControls.Add(rotCcwBtn);
            topControls.Add(rotCwBtn);
            topControls.Add(resetBtn);
            topControls.Add(_grid11Toggle);
            topControls.Add(_patternEditToggle);
            topControls.Add(_upgradeOverlayDropdown);
            Add(topControls);

            _statusLabel = new Label();
            _statusLabel.AddToClassList("mce-muted");
            Add(_statusLabel);

            _invalidWarningLabel = new Label();
            _invalidWarningLabel.AddToClassList("mce-badge-error");
            _invalidWarningLabel.style.display = DisplayStyle.None;
            _invalidWarningLabel.style.marginTop = 2;
            Add(_invalidWarningLabel);

            _canvas = new HexCanvasElement();
            _canvas.AddToClassList("mce-hex-canvas");
            _canvas.OnHexClicked += HandleHexClicked;
            Add(_canvas);

            var legend = new Label("범례: 파랑=시전자  |  골드 테두리=사거리  |  하늘 점선=LoS 경로  |  주황=타깃  |  붉은 채움=AoE 적중");
            legend.AddToClassList("mce-muted");
            legend.style.marginTop = 4;
            Add(legend);
        }

        public void Bind(CardData cardData, int preferredPatternAreaIndex = 0)
        {
            _cardData = cardData;
            _patternAreaIndex = preferredPatternAreaIndex;

            bool needsLargeGrid = cardData != null && cardData.targetMaxDistance >= 5;
            if (needsLargeGrid && !_grid11Toggle.value)
            {
                _grid11Toggle.SetValueWithoutNotify(true);
                _gridSize = new Vector2Int(11, 11);
                _casterCoord = new Vector2Int(5, 5);
                _targetCoord = new Vector2Int(6, 5);
            }

            RebuildUpgradeOverlayChoices();
            EnsureDefaultTargetForCard();
            RecalculateAndRepaint();
        }

        public void RefreshPreview()
        {
            RebuildUpgradeOverlayChoices();
            RecalculateAndRepaint();
        }

        private void SetGridDimension(int size)
        {
            int center = size / 2;
            Vector2Int relOffset = _targetCoord - _casterCoord;
            _gridSize = new Vector2Int(size, size);
            _casterCoord = new Vector2Int(center, center);
            _targetCoord = new Vector2Int(
                Mathf.Clamp(center + relOffset.x, 0, size - 1),
                Mathf.Clamp(center + relOffset.y, 0, size - 1));
            RecalculateAndRepaint();
        }

        private void ResetPose()
        {
            int center = _gridSize.x / 2;
            _casterCoord = new Vector2Int(center, center);
            _facing = LookDirection.East;
            EnsureDefaultTargetForCard(forceReset: true);
            RecalculateAndRepaint();
        }

        private void RotateFacing(int steps60CCW)
        {
            _facing = HexMath.RotateDirection(_facing, steps60CCW);
            if (_targetCoord != _casterCoord)
            {
                _targetCoord = HexAoEPreviewCalculator.RotateTargetAroundCaster(_casterCoord, _targetCoord, steps60CCW, _gridSize);
            }
            RecalculateAndRepaint();
        }

        private void EnsureDefaultTargetForCard(bool forceReset = false)
        {
            if (_cardData == null) return;

            if (_cardData.parsedTargetType == TargetType.Self ||
                _cardData.parsedTargetType == TargetType.AreaSelf ||
                _cardData.parsedTargetType == TargetType.Directional)
            {
                if (forceReset || _targetCoord != _casterCoord)
                {
                    _targetCoord = _casterCoord;
                }
                return;
            }

            if (forceReset || _targetCoord == _casterCoord)
            {
                int dist = Mathf.Clamp(Mathf.Max(1, _cardData.targetMinDistance), 1, Mathf.Max(1, _gridSize.x / 2 - 1));
                _targetCoord = HexMath.Step(_casterCoord, _facing, dist);
                _targetCoord.x = Mathf.Clamp(_targetCoord.x, 0, _gridSize.x - 1);
                _targetCoord.y = Mathf.Clamp(_targetCoord.y, 0, _gridSize.y - 1);
            }
        }

        private void RebuildUpgradeOverlayChoices()
        {
            _overlayOptions.Clear();
            var choices = new List<string> { "(기본 카드)" };

            if (_cardData != null && _cardData.specialUpgrades != null)
            {
                for (int i = 0; i < _cardData.specialUpgrades.Count; i++)
                {
                    CardUpgradeOptionData opt = _cardData.specialUpgrades[i];
                    if (opt == null) continue;
                    bool changesSpace = opt.areaDistanceDelta != 0 || opt.maxDistanceDelta != 0 ||
                                        opt.minDistanceDelta != 0 ||
                                        (opt.overrideEffectAreaList != null && opt.overrideEffectAreaList.Count > 0);
                    if (!changesSpace) continue;

                    _overlayOptions.Add(opt);
                    string label = string.IsNullOrEmpty(opt.displayName) ? opt.upgradeId : $"{opt.displayName} ({opt.upgradeId})";
                    choices.Add(label);
                }
            }

            int prevIndex = Mathf.Clamp(_upgradeOverlayDropdown.index, 0, choices.Count - 1);
            _upgradeOverlayDropdown.choices = choices;
            _upgradeOverlayDropdown.SetValueWithoutNotify(choices[prevIndex]);
        }

        private void HandleHexClicked(Vector2Int clickedCoord)
        {
            if (_cardData == null) return;

            if (_patternEditToggle.value)
            {
                EffectArea patternArea = FindOrCreatePatternArea();
                if (patternArea != null)
                {
                    Vector2Int anchor = _cardData.parsedTargetType == TargetType.AreaGround ? _targetCoord : _casterCoord;
                    LookDirection effFacing = EffectAreaShapeGenerator.GetDirectionFromCoords(_casterCoord, _targetCoord, _facing);
                    HexAoEPreviewCalculator.TogglePatternOffset(patternArea, anchor, clickedCoord, effFacing);
                    OnPatternEdited?.Invoke();
                    RecalculateAndRepaint();
                    return;
                }
            }

            _targetCoord = clickedCoord;
            if (_targetCoord != _casterCoord)
            {
                _facing = HexMath.DirectionFromCoords(_casterCoord, _targetCoord, _facing);
            }
            RecalculateAndRepaint();
        }

        private EffectArea FindOrCreatePatternArea()
        {
            if (_cardData == null) return null;
            if (_cardData.additionalEffectAreaList == null)
            {
                _cardData.additionalEffectAreaList = new List<EffectArea>();
            }

            if (_patternAreaIndex >= 0 && _patternAreaIndex < _cardData.additionalEffectAreaList.Count)
            {
                EffectArea indexed = _cardData.additionalEffectAreaList[_patternAreaIndex];
                if (indexed != null && string.Equals(indexed.areaType, "Pattern", StringComparison.Ordinal))
                {
                    return indexed;
                }
            }

            for (int i = 0; i < _cardData.additionalEffectAreaList.Count; i++)
            {
                EffectArea area = _cardData.additionalEffectAreaList[i];
                if (area != null && string.Equals(area.areaType, "Pattern", StringComparison.Ordinal))
                {
                    _patternAreaIndex = i;
                    return area;
                }
            }

            var created = new EffectArea
            {
                areaType = "Pattern",
                pattern = new List<string>()
            };
            _cardData.additionalEffectAreaList.Add(created);
            _patternAreaIndex = _cardData.additionalEffectAreaList.Count - 1;
            return created;
        }

        private void RecalculateAndRepaint()
        {
            if (_cardData == null)
            {
                _lastResult = null;
                _canvas.SetResult(null);
                _statusLabel.text = string.Empty;
                _invalidWarningLabel.style.display = DisplayStyle.None;
                return;
            }

            IReadOnlyList<EffectArea> areaOverride = null;
            int? minOverride = null;
            int? maxOverride = null;

            int overlayIdx = _upgradeOverlayDropdown.index - 1;
            if (overlayIdx >= 0 && overlayIdx < _overlayOptions.Count)
            {
                CardUpgradeOptionData opt = _overlayOptions[overlayIdx];
                areaOverride = opt.BuildEffectiveEffectAreas(_cardData.additionalEffectAreaList);
                minOverride = Mathf.Max(0, _cardData.targetMinDistance + opt.minDistanceDelta);
                maxOverride = Mathf.Max(minOverride.Value, _cardData.targetMaxDistance + opt.maxDistanceDelta);
            }

            _lastResult = HexAoEPreviewCalculator.Calculate(
                _cardData,
                _gridSize,
                _casterCoord,
                _targetCoord,
                _facing,
                areaOverride,
                minOverride,
                maxOverride);

            _statusLabel.text =
                $"시선: {FacingLabels[(int)_lastResult.EffectiveFacing]}  |  시전자: ({_casterCoord.x},{_casterCoord.y})  |  타깃: ({_targetCoord.x},{_targetCoord.y})  |  AoE: {_lastResult.AoETiles.Count}칸  |  LoS: {_lastResult.LoSTiles.Count}칸";

            if (_lastResult.InvalidPatternEntries.Count > 0)
            {
                _invalidWarningLabel.text = $"유효하지 않은 도형/패턴 항목: {string.Join(", ", _lastResult.InvalidPatternEntries)}";
                _invalidWarningLabel.style.display = DisplayStyle.Flex;
            }
            else
            {
                _invalidWarningLabel.style.display = DisplayStyle.None;
            }

            _canvas.SetResult(_lastResult);
        }

        private sealed class HexCanvasElement : VisualElement
        {
            private HexAoEPreviewResult _result;
            private float _cellSize = 28f;
            private Vector2 _originOffset;

            public event Action<Vector2Int> OnHexClicked;

            public HexCanvasElement()
            {
                generateVisualContent += OnGenerateVisualContent;
                RegisterCallback<PointerDownEvent>(HandlePointerDown);
            }

            public void SetResult(HexAoEPreviewResult result)
            {
                _result = result;
                MarkDirtyRepaint();
            }

            private void HandlePointerDown(PointerDownEvent evt)
            {
                if (_result == null || evt.button != 0) return;

                Vector2 local = evt.localPosition;
                float outerR = HexMath.OuterRadius(_cellSize);
                float bestDistSq = outerR * outerR * 0.98f;
                bool found = false;
                Vector2Int bestCoord = Vector2Int.zero;

                for (int x = 0; x < _result.GridSize.x; x++)
                {
                    for (int y = 0; y < _result.GridSize.y; y++)
                    {
                        Vector2 c = GetHexCenter(x, y, _result.GridSize.y);
                        float dSq = (local - c).sqrMagnitude;
                        if (dSq < bestDistSq)
                        {
                            bestDistSq = dSq;
                            bestCoord = new Vector2Int(x, y);
                            found = true;
                        }
                    }
                }

                if (found)
                {
                    OnHexClicked?.Invoke(bestCoord);
                    evt.StopPropagation();
                }
            }

            private Vector2 GetHexCenter(int col, int row, int gridRows)
            {
                float oddShift = (row & 1) != 0 ? 0.5f : 0f;
                float rowSpacing = HexMath.RowSpacing(_cellSize);
                float x = _originOffset.x + (col + oddShift) * _cellSize;
                // UI Toolkit Y축은 아래쪽이 +이므로 row=0이 하단이 되도록 반전
                float y = _originOffset.y + (gridRows - 1 - row) * rowSpacing;
                return new Vector2(x, y);
            }

            private void OnGenerateVisualContent(MeshGenerationContext mgc)
            {
                if (_result == null) return;

                Rect rect = contentRect;
                if (rect.width <= 10f || rect.height <= 10f) return;

                int cols = Mathf.Max(1, _result.GridSize.x);
                int rows = Mathf.Max(1, _result.GridSize.y);

                float pad = 16f;
                float usableW = Mathf.Max(20f, rect.width - pad * 2f);
                float usableH = Mathf.Max(20f, rect.height - pad * 2f);

                float cellW = usableW / (cols + 0.5f);
                float cellH = usableH / ((rows - 1) * HexMath.HalfSqrt3 + 2f * HexMath.InvSqrt3);
                _cellSize = Mathf.Max(14f, Mathf.Min(cellW, cellH));

                float totalW = (cols - 0.5f) * _cellSize;
                float totalH = (rows - 1) * HexMath.RowSpacing(_cellSize);
                _originOffset = new Vector2(
                    (rect.width - totalW) * 0.5f,
                    (rect.height - totalH) * 0.5f);

                float outerR = HexMath.OuterRadius(_cellSize) - 1f;
                Painter2D painter = mgc.painter2D;
                painter.lineJoin = LineJoin.Round;
                painter.lineCap = LineCap.Round;

                for (int row = 0; row < rows; row++)
                {
                    for (int col = 0; col < cols; col++)
                    {
                        var coord = new Vector2Int(col, row);
                        Vector2 center = GetHexCenter(col, row, rows);

                        bool isCaster = coord == _result.CasterCoord;
                        bool isTarget = coord == _result.TargetCoord;
                        bool isAoE = _result.AoETiles.Contains(coord);
                        bool isLoS = _result.LoSTiles.Contains(coord);
                        bool isRange = _result.RangeTiles.Contains(coord);

                        // 기본 채움
                        Color fill = new Color(0.11f, 0.14f, 0.20f, 1f);
                        if (isAoE)
                        {
                            fill = new Color(0.84f, 0.24f, 0.22f, 0.55f);
                        }
                        if (isTarget && !isCaster)
                        {
                            fill = isAoE
                                ? new Color(0.95f, 0.45f, 0.18f, 0.78f)
                                : new Color(0.95f, 0.55f, 0.18f, 0.65f);
                        }
                        if (isCaster)
                        {
                            fill = new Color(0.20f, 0.48f, 0.88f, 0.85f);
                        }

                        TraceHexPath(painter, center, outerR);
                        painter.fillColor = fill;
                        painter.Fill();

                        // 테두리 (LoS / 사거리 / 기본)
                        if (isLoS)
                        {
                            painter.strokeColor = new Color(0.45f, 0.82f, 1.00f, 0.90f);
                            painter.lineWidth = 1.8f;
                        }
                        else if (isRange)
                        {
                            painter.strokeColor = new Color(0.90f, 0.72f, 0.36f, 0.90f);
                            painter.lineWidth = 1.6f;
                        }
                        else
                        {
                            painter.strokeColor = new Color(0.24f, 0.29f, 0.39f, 0.85f);
                            painter.lineWidth = 1.0f;
                        }
                        painter.Stroke();
                    }
                }

                // LoS 점선 경로 오버레이
                if (_result.LoSTiles.Count > 0)
                {
                    Vector2 start = GetHexCenter(_result.CasterCoord.x, _result.CasterCoord.y, rows);
                    Vector2 end = GetHexCenter(_result.TargetCoord.x, _result.TargetCoord.y, rows);
                    DrawDashedLine(painter, start, end, new Color(0.48f, 0.86f, 1.0f, 0.92f), 2.0f, 5f, 4f);
                }

                // 시전자 시선 화살표
                Vector2 casterCenter = GetHexCenter(_result.CasterCoord.x, _result.CasterCoord.y, rows);
                Vector3 worldDir = HexMath.DirectionToWorldVector(_result.EffectiveFacing);
                Vector2 screenDir = new Vector2(worldDir.x, -worldDir.z).normalized;
                Vector2 tip = casterCenter + screenDir * (outerR * 0.78f);
                Vector2 perp = new Vector2(-screenDir.y, screenDir.x);

                painter.BeginPath();
                painter.MoveTo(casterCenter - screenDir * (outerR * 0.15f));
                painter.LineTo(tip);
                painter.MoveTo(tip);
                painter.LineTo(tip - screenDir * (outerR * 0.32f) + perp * (outerR * 0.22f));
                painter.MoveTo(tip);
                painter.LineTo(tip - screenDir * (outerR * 0.32f) - perp * (outerR * 0.22f));
                painter.strokeColor = new Color(1f, 0.97f, 0.85f, 1f);
                painter.lineWidth = 2.2f;
                painter.Stroke();
            }

            private static void TraceHexPath(Painter2D painter, Vector2 center, float radius)
            {
                painter.BeginPath();
                for (int k = 0; k < 6; k++)
                {
                    float rad = -(30f + 60f * k) * Mathf.Deg2Rad;
                    Vector2 pt = new Vector2(
                        center.x + radius * Mathf.Cos(rad),
                        center.y + radius * Mathf.Sin(rad));
                    if (k == 0) painter.MoveTo(pt);
                    else painter.LineTo(pt);
                }
                painter.ClosePath();
            }

            private static void DrawDashedLine(
                Painter2D painter,
                Vector2 from,
                Vector2 to,
                Color color,
                float width,
                float dashLen,
                float gapLen)
            {
                float totalLen = Vector2.Distance(from, to);
                if (totalLen <= 0.1f) return;

                Vector2 dir = (to - from) / totalLen;
                float cursor = 0f;

                painter.BeginPath();
                while (cursor < totalLen)
                {
                    float segEnd = Mathf.Min(totalLen, cursor + dashLen);
                    painter.MoveTo(from + dir * cursor);
                    painter.LineTo(from + dir * segEnd);
                    cursor = segEnd + gapLen;
                }
                painter.strokeColor = color;
                painter.lineWidth = width;
                painter.Stroke();
            }
        }
    }
}
