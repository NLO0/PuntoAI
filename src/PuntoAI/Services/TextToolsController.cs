using PuntoAI.Core.Layout;
using PuntoAI.Core.Text;
using PuntoAI.Native;
using static PuntoAI.Native.NativeMethods;

namespace PuntoAI.Services;

/// <summary>
/// Горячая клавиша → меню операций над выделенным текстом (регистр, транслит, пробелы, раскладка).
/// Результат вставляется сразу, без окна подтверждения.
/// </summary>
internal sealed class TextToolsController : IDisposable
{
    private const int LayoutOp = -1;

    private readonly Action<string, bool> _notify;
    private readonly ContextMenuStrip _menu = new();
    private readonly Form _anchor = new()
    {
        FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false, StartPosition = FormStartPosition.Manual,
        Size = new Size(1, 1), Opacity = 0.01, TopMost = true,
    };
    private string _text = "";
    private IntPtr _target;
    private int? _chosen;
    private bool _busy;

    public TextToolsController(Action<string, bool> notify)
    {
        _notify = notify;
        _ = _anchor.Handle;

        Add("ПРОПИСНЫЕ", (int)TextOp.Upper);
        Add("строчные", (int)TextOp.Lower);
        Add("Как в предложениях", (int)TextOp.Sentence);
        Add("Каждое Слово С Заглавной", (int)TextOp.Title);
        Add("иНВЕРТИРОВАТЬ регистр", (int)TextOp.Invert);
        _menu.Items.Add(new ToolStripSeparator());
        Add("Транслит: кириллица → латиница", (int)TextOp.TranslitRuToLat);
        Add("Транслит: латиница → кириллица", (int)TextOp.TranslitLatToRu);
        _menu.Items.Add(new ToolStripSeparator());
        Add("Убрать лишние пробелы", (int)TextOp.CollapseSpaces);
        Add("Склеить строки в одну", (int)TextOp.JoinLines);
        Add("Убрать пустые строки", (int)TextOp.RemoveEmptyLines);
        _menu.Items.Add(new ToolStripSeparator());
        Add("Конвертировать раскладку", LayoutOp);

        _menu.Closed += (_, _) => OnMenuClosed();
    }

    private void Add(string label, int op)
    {
        var item = new ToolStripMenuItem(label);
        item.Click += (_, _) => _chosen = op;
        _menu.Items.Add(item);
    }

    public async Task ShowAsync()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            _target = GetForegroundWindow();
            await KeyState.WaitModifiersReleasedAsync();

            // Выделение берём ДО показа меню: пока фокус в исходном приложении, Ctrl+C работает.
            var cap = await ClipboardService.CaptureSelectionAsync(selectLineIfEmpty: false);
            if (string.IsNullOrEmpty(cap.Text))
            {
                _notify("Выделите текст, который нужно преобразовать.", false);
                _busy = false;
                return;
            }

            _text = cap.Text;
            _chosen = null;
            var pos = Cursor.Position;
            _anchor.Location = pos;
            _anchor.Show();
            SetForegroundWindow(_anchor.Handle);   // иначе меню не закроется кликом мимо
            _menu.Show(pos);
        }
        catch (Exception ex)
        {
            Log.Error("text-tools", ex);
            _busy = false;
        }
    }

    private void OnMenuClosed()
    {
        _anchor.Hide();
        if (_chosen == null) { _busy = false; return; }
        _ = ApplyAsync(_chosen.Value);
    }

    private async Task ApplyAsync(int op)
    {
        try
        {
            string result;
            LayoutKind? switchTo = null;
            if (op == LayoutOp)
            {
                bool toRu = LayoutMap.DetectDirection(_text) == ConversionDirection.ToRussian;
                result = LayoutMap.Convert(_text, toRu);
                switchTo = toRu ? LayoutKind.Russian : LayoutKind.English;
            }
            else
            {
                result = TextTools.Apply((TextOp)op, _text);
            }

            if (result == _text) { _notify("Текст не изменился.", false); return; }

            SetForegroundWindow(_target);
            await Task.Delay(150);
            await ClipboardService.PasteAsync(result);
            if (switchTo != null) LayoutHelper.Switch(switchTo.Value);
        }
        catch (Exception ex)
        {
            Log.Error("text-tools-apply", ex);
            _notify("Ошибка: " + ex.Message, true);
        }
        finally
        {
            _busy = false;
        }
    }

    public void Dispose()
    {
        _menu.Dispose();
        _anchor.Dispose();
    }
}
