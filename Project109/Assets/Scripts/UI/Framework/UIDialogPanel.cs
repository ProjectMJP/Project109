using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class UIDialogPanel : UIPanelBase
{
    [Header("Dialog UI Components")]
    [SerializeField] private TextMeshProUGUI titleText;
    [SerializeField] private TextMeshProUGUI messageText;
    [SerializeField] private Button confirmButton;
    [SerializeField] private Button cancelButton;
    [SerializeField] private TextMeshProUGUI confirmButtonText;
    [SerializeField] private TextMeshProUGUI cancelButtonText;

    private Action _onConfirm;
    private Action _onCancel;
    private bool _listenersBound;

    private void Awake()
    {
        BindButtonListeners();
    }

    protected override void OnEnable()
    {
        // 다이얼로그는 월드 터치를 차단해야 함
        blockWorldInput = true;
        BindButtonListeners();
        base.OnEnable();
    }

    private void BindButtonListeners()
    {
        if (_listenersBound) return;
        _listenersBound = true;

        if (confirmButton != null)
        {
            confirmButton.onClick.RemoveAllListeners();
            confirmButton.onClick.AddListener(OnConfirmClicked);
        }
        if (cancelButton != null)
        {
            cancelButton.onClick.RemoveAllListeners();
            cancelButton.onClick.AddListener(OnCancelClicked);
        }
    }

    public void Setup(string title, string message, Action onConfirm, Action onCancel)
    {
        Setup(title, message, onConfirm, onCancel, "확인", "취소");
    }

    public void Setup(string title, string message, Action onConfirm, Action onCancel, string confirmLabel, string cancelLabel)
    {
        BindButtonListeners();

        if (titleText != null) titleText.text = title;
        if (messageText != null) messageText.text = message;
        if (confirmButtonText != null && !string.IsNullOrEmpty(confirmLabel)) confirmButtonText.text = confirmLabel;
        if (cancelButtonText != null && !string.IsNullOrEmpty(cancelLabel)) cancelButtonText.text = cancelLabel;

        _onConfirm = onConfirm;
        _onCancel = onCancel;
    }

    public override bool DestroyOnClose => true;

    public override void OnCancelInput()
    {
        OnCancelClicked();
    }

    private void OnConfirmClicked()
    {
        Action callback = _onConfirm;
        _onConfirm = null;
        _onCancel = null;
        Close();
        callback?.Invoke();
    }

    private void OnCancelClicked()
    {
        Action callback = _onCancel;
        _onConfirm = null;
        _onCancel = null;
        Close();
        callback?.Invoke();
    }
}
