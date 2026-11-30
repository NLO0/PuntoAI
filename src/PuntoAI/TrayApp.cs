using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using PuntoAI.Core.Settings;
using PuntoAI.Input;
using PuntoAI.Services;
using PuntoAI.UI;

namespace PuntoAI;

internal sealed class TrayApp : ApplicationContext
{
    private readonly NotifyIcon _tray;
    private readonly InputProcessor _input = new();
    private readonly CorrectionController _controller;
    private readonly ToolStripMenuItem _autoItem;
    private AppSettings _settings;
    private bool _settingsOpen;

    public TrayApp()
    {
        _settings = SettingsStore.Load(out bool existed);
        _controller = new CorrectionController(() => _settings, Notify, OpenSettings);

        _autoItem = new ToolStripMenuItem("Автопереключение раскладки") { CheckOnClick = true, Checked = _settings.EnableLayoutSwitcher };
        _autoItem.CheckedChanged += (_, _) =>
        {
            _settings.EnableLayoutSwitcher = _autoItem.Checked;
            SettingsStore.Save(_settings);
            _input.ApplySettings(_settings);
        };

        var menu = new ContextMenuStrip();
        menu.Items.Add("Проверить текст (AI)", null, (_, _) => _ = _controller.RunAsync());
        menu.Items.Add(_autoItem);
        menu.Items.Add("Настройки…", null, (_, _) => OpenSettings());
        menu.Items.Add("Папка настроек и логов", null, (_, _) => Process.Start("explorer.exe", SettingsStore.Dir));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Выход", null, (_, _) => ExitThread());

        _tray = new NotifyIcon { Icon = MakeIcon(), Text = "PuntoAI", ContextMenuStrip = menu, Visible = true };
        _tray.DoubleClick += (_, _) => OpenSettings();

        _input.AiCorrectionRequested += () => _ = _controller.RunAsync();
        _input.AutoCheckRequested += text => _ = _controller.AutoCheckAsync(text);
        _input.ApplySettings(_settings);

        try
        {
            _input.Start();
        }
        catch (Exception ex)
        {
            Log.Error("hook-install", ex);
            Notify("Не удалось установить перехват клавиатуры.", true);
        }

        if (!existed)
        {
            Notify($"PuntoAI запущен. AI-коррекция: {_settings.HotkeyAiCorrection}. Укажите API-ключ в настройках.", false);
            OpenSettings();
        }
    }

    private void Notify(string text, bool isError) =>
        _tray.ShowBalloonTip(3500, "PuntoAI", text, isError ? ToolTipIcon.Error : ToolTipIcon.Info);

    private void OpenSettings()
    {
        if (_settingsOpen) return;
        _settingsOpen = true;
        try
        {
            using var form = new SettingsForm(_settings);
            if (form.ShowDialog() != DialogResult.OK) return;

            _settings = form.Result;
            SettingsStore.Save(_settings);
            _input.ApplySettings(_settings);
            _autoItem.Checked = _settings.EnableLayoutSwitcher;
            try { Autostart.Set(_settings.StartWithWindows); } catch (Exception ex) { Log.Error("autostart", ex); }
        }
        finally
        {
            _settingsOpen = false;
        }
    }

    private static Icon MakeIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.Transparent);
            using var bg = new SolidBrush(Color.FromArgb(0x2D, 0x7D, 0xD2));
            g.FillEllipse(bg, 1, 1, 30, 30);
            using var font = new Font("Segoe UI", 20f, FontStyle.Bold, GraphicsUnit.Pixel);
            using var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString("P", font, Brushes.White, new RectangleF(0, 1, 32, 32), fmt);
        }
        return Icon.FromHandle(bmp.GetHicon());
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _input.Dispose();
            _tray.Visible = false;
            _tray.Dispose();
        }
        base.Dispose(disposing);
    }
}
