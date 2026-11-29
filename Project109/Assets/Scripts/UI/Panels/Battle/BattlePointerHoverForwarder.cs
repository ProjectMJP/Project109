using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// 전투 UI 버튼(예: 턴 종료 버튼)의 포인터 호버 이벤트를 타임라인 프리뷰 및 상위 패널 콜백으로 전달하는 컴포넌트입니다.
/// 프리팹(BattleUIPanel.prefab)에 정적으로 부착하여 사용합니다.
/// </summary>
public sealed class BattlePointerHoverForwarder : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    private UnityEngine.UI.Button _button;
    private System.Action<bool> _onHoverChanged;

    public void Bind(UnityEngine.UI.Button button, System.Action<bool> onHoverChanged)
    {
        _button = button;
        _onHoverChanged = onHoverChanged;
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        if (_button != null && _button.interactable)
        {
            if (BattleTimelinePanel.Instance != null)
            {
                BattleTimelinePanel.Instance.SetEndTurnHoverPreview(true);
            }
            _onHoverChanged?.Invoke(true);
        }
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        if (BattleTimelinePanel.Instance != null)
        {
            BattleTimelinePanel.Instance.SetEndTurnHoverPreview(false);
        }
        _onHoverChanged?.Invoke(false);
    }

    private void OnDisable()
    {
        if (BattleTimelinePanel.Instance != null)
        {
            BattleTimelinePanel.Instance.SetEndTurnHoverPreview(false);
        }
        _onHoverChanged?.Invoke(false);
    }
}
