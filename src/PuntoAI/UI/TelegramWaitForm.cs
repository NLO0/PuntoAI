namespace PuntoAI.UI;

/// <summary>Небольшая отменяемая плашка на время ожидания ответа Telegram.</summary>
internal sealed class TelegramWaitForm : Form
{
    private readonly CancellationTokenSource _cancellation;
    private readonly Label _status = new()
    {
        AutoSize = true,
        Text = "Ожидаю ответ Telegram…",
        Location = new Point(16, 16),
    };
    private readonly Button _cancel = new()
    {
        Text = "Отмена (Esc)",
        Width = 130,
        Height = 30,
        Anchor = AnchorStyles.Right | AnchorStyles.Bottom,
    };
    private bool _completed;

    public TelegramWaitForm(CancellationTokenSource cancellation)
    {
        _cancellation = cancellation;

        Text = "PuntoAI — Telegram";
        FormBorderStyle = FormBorderStyle.FixedToolWindow;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(360, 94);
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        TopMost = true;
        KeyPreview = true;

        _cancel.Location = new Point(ClientSize.Width - _cancel.Width - 14, ClientSize.Height - _cancel.Height - 10);
        Controls.Add(_status);
        Controls.Add(_cancel);
        CancelButton = _cancel;

        _cancel.Click += (_, _) => RequestCancel();
        KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Escape) return;
            RequestCancel();
            e.Handled = e.SuppressKeyPress = true;
        };
        FormClosing += (_, _) =>
        {
            // Закрытие крестиком тоже означает отмену ожидания.
            if (!_completed) RequestCancel();
        };
    }

    private void RequestCancel()
    {
        if (_completed || _cancellation.IsCancellationRequested) return;
        _status.Text = "Отменяю ожидание ответа Telegram…";
        _cancel.Enabled = false;
        _cancellation.Cancel();
    }

    public void Complete()
    {
        _completed = true;
        if (!IsDisposed && IsHandleCreated) Close();
    }
}
