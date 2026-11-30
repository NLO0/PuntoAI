using System.Text;
using PuntoAI.Core.Input;
using PuntoAI.Core.Layout;
using PuntoAI.Core.Settings;
using PuntoAI.Native;
using PuntoAI.Services;
using static PuntoAI.Native.NativeMethods;

namespace PuntoAI.Input;

/// <summary>
/// Следит за набором: ведёт буфер текущего слова, автоматически исправляет раскладку по пробелу,
/// обрабатывает горячие клавиши (ручная смена раскладки, вызов AI-коррекции).
/// Работает целиком в UI-потоке (колбэк хука приходит туда же).
/// </summary>
internal sealed class InputProcessor : IDisposable
{
    private readonly KeyboardHook _hook = new();
    private readonly Control _ui = new();

    // Слово как последовательность символов EN-раскладки (по физическим клавишам).
    private readonly StringBuilder _word = new();
    private string _last = "";      // последнее законченное слово
    private string _delims = "";    // пробелы после него

    // Фактический текст текущей строки — только для режима автопроверки предложений.
    private readonly StringBuilder _line = new();
    private string _lastChecked = "";
    private System.Windows.Forms.Timer? _idle;

    private long _keys;
    private AppSettings _s = new();
    private WordDetector _detector = new();
    private HotkeyGesture _hkAi, _hkLast, _hkSel, _hkToggle, _hkYandex, _hkGoogle;
    private bool _rctrlArmed;

    public event Action? AiCorrectionRequested;
    public event Action<string>? AutoCheckRequested;
    public event Action? ToggleAutoRequested;
    public event Action<SearchEngine>? SearchRequested;

    public InputProcessor()
    {
        _ = _ui.Handle; // принудительно создаём дескриптор, чтобы работал BeginInvoke
        _hook.KeyDown = OnKeyDown;
        _hook.MouseClick = () => { _rctrlArmed = false; ResetAll(); };
        _hook.KeyUp = OnKeyUp;
    }

    public void Start() => _hook.Install();

    public void ApplySettings(AppSettings s)
    {
        _s = s;
        _detector = new WordDetector(s.IgnoredWords);
        HotkeyGesture.TryParse(s.HotkeyAiCorrection, out _hkAi);
        HotkeyGesture.TryParse(s.HotkeyConvertLastWord, out _hkLast);
        HotkeyGesture.TryParse(s.HotkeyConvertSelection, out _hkSel);
        HotkeyGesture.TryParse(s.HotkeyToggleAuto, out _hkToggle);
        HotkeyGesture.TryParse(s.HotkeySearchYandex, out _hkYandex);
        HotkeyGesture.TryParse(s.HotkeySearchGoogle, out _hkGoogle);
        if (!s.AutoCheckSentences)
        {
            _idle?.Stop();
            _line.Clear();
        }
    }

    private void Post(Action a) => _ui.BeginInvoke(a);

    private bool TryHotkey(HotkeyGesture g, KeyEvent k, Action action)
    {
        if (!g.Matches(k.Vk, k.Ctrl, k.Alt, k.Shift, k.Win)) return false;
        bool alt = g.Alt;
        // Alt, отпущенный без другой клавиши, активирует меню приложения — гасим это «пустой» клавишей.
        Post(() => { if (alt) TextInjector.Key(VK_MASK); action(); });
        return true;
    }

    private void OnKeyUp(KeyEvent k)
    {
        // Одиночное нажатие правого Ctrl (без других клавиш и кликов между нажатием и отпусканием).
        if (k.Vk != 0xA3 || !_rctrlArmed) return;
        _rctrlArmed = false;
        if (_s.SwitchLayoutByRightCtrl) Post(ToggleLayout);
    }

    private static void ToggleLayout() =>
        LayoutHelper.Switch(LayoutHelper.GetCurrent() == LayoutKind.Russian ? LayoutKind.English : LayoutKind.Russian);

    private static bool IsModifier(int vk) =>
        vk is 0x10 or 0x11 or 0x12 or (>= 0xA0 and <= 0xA5) or 0x5B or 0x5C or 0x14 or 0x90;

    private static bool IsResetKey(int vk) =>
        vk is 0x09 or 0x0D or 0x1B or (>= 0x21 and <= 0x28) or 0x2D or 0x2E or (>= 0x70 and <= 0x87);

    // ---------------------------------------------------------------- обработка клавиш

    private bool OnKeyDown(KeyEvent k)
    {
        if (k.Vk == 0xA3) // правый Ctrl: запоминаем, что он нажат «в одиночку»
        {
            if (!ForegroundInfo.IsOwnWindow()) _rctrlArmed = true;
            return false;
        }
        _rctrlArmed = false;

        if (IsModifier(k.Vk)) return false;
        if (ForegroundInfo.IsOwnWindow()) return false; // свои окна (настройки, диалог) не трогаем
        _keys++;

        if (TryHotkey(_hkAi, k, () => AiCorrectionRequested?.Invoke())) return true;
        if (TryHotkey(_hkSel, k, ConvertSelectionAsync)) return true;
        if (TryHotkey(_hkLast, k, ConvertLastWordAsync)) return true;
        if (TryHotkey(_hkToggle, k, () => ToggleAutoRequested?.Invoke())) return true;
        if (TryHotkey(_hkYandex, k, () => SearchRequested?.Invoke(SearchEngine.Yandex))) return true;
        if (TryHotkey(_hkGoogle, k, () => SearchRequested?.Invoke(SearchEngine.Google))) return true;

        // Любые Ctrl/Alt/Win-сочетания меняют текст непредсказуемо — сбрасываем буферы.
        if (k.Ctrl || k.Alt || k.Win) { ResetAll(); return false; }

        TrackLine(k);

        if (k.Vk == VK_BACK) { OnBackspace(); return false; }
        if (k.Vk == VK_SPACE) { OnSpace(); return false; }
        if (IsResetKey(k.Vk)) { ResetWord(); return false; }

        if (KeyChars.IsWordKey(k.Vk) && KeyChars.TryGetLatin(k.Vk, k.Shift, k.Caps, out var ch))
        {
            if (_delims.Length > 0) { _last = ""; _delims = ""; } // началось новое слово
            _word.Append(ch);
        }
        else
        {
            ResetWord(); // цифры, дефис, скобки и т.п. — граница, слово не конвертируем
        }
        return false;
    }

    private void OnBackspace()
    {
        if (_word.Length > 0) { _word.Length--; return; }
        if (_delims.Length > 0)
        {
            _delims = _delims[..^1];
            if (_delims.Length == 0) { _word.Append(_last); _last = ""; } // стёрли пробел — снова правим слово
            return;
        }
        ResetWord();
    }

    private void OnSpace()
    {
        if (_word.Length == 0)
        {
            if (_last.Length > 0) _delims += " ";
            return;
        }

        string word = _word.ToString();
        long stamp = _keys;
        _last = word;
        _delims = " ";
        _word.Clear();

        if (!_s.EnableLayoutSwitcher || !_s.AutoSwitchOnSpace || IsExcludedProcess()) return;

        if (!WordDictionary.IsReady) return; // словари ещё грузятся — не задерживаем нажатие клавиши

        var layout = LayoutHelper.GetCurrent();
        var decision = _detector.Analyze(word, layout);
        if (decision.ShouldSwitch) Post(() => ApplyAutoSwitchAsync(word, decision, stamp));
    }

    private async void ApplyAutoSwitchAsync(string word, SwitchDecision d, long stamp)
    {
        try
        {
            if (_keys != stamp || KeyState.AnyModifierDown()) return;
            await RetypeAsync(word.Length + 1, d.CoreKeys, d.TailKeys, " ", d.Target, d.Replacement + " ", stamp);
        }
        catch (Exception ex) { Log.Error("auto-switch", ex); }
    }

    /// <summary>
    /// Стирает набранное и вводит то же самое в другой раскладке: сначала переключает раскладку, затем заново
    /// «нажимает» те же физические клавиши. Если раскладка не переключилась — вводит готовый текст как Unicode.
    /// </summary>
    private async Task RetypeAsync(int deleteCount, string coreKeys, string tailKeys, string delims,
                                   LayoutKind target, string fallbackText, long? stamp)
    {
        LayoutHelper.Switch(target);
        bool switched = false;
        for (int i = 0; i < 40 && !switched; i++)   // до ~200 мс ждём, пока приложение примет новую раскладку
        {
            await Task.Delay(5);
            switched = LayoutHelper.GetCurrent() == target;
        }

        // Пользователь успел нажать что-то ещё — ничего не стираем (раскладка уже переключена).
        if (stamp != null && _keys != stamp) return;

        TextInjector.Backspace(deleteCount);

        var keys = new List<(int Vk, bool Shift)>();
        bool caps = (GetKeyState(VK_CAPITAL) & 1) != 0;
        bool mappable = switched;
        foreach (var c in coreKeys)
        {
            if (!KeyChars.TryGetKey(c, caps, out var vk, out var sh)) { mappable = false; break; }
            keys.Add((vk, sh));
        }
        if (mappable)
        {
            foreach (var c in tailKeys)
            {
                if (!KeyChars.TryGetPunctuationKey(c, target == LayoutKind.Russian, out var vk, out var sh)
                    && !KeyChars.TryGetKey(c, caps, out vk, out sh)) { mappable = false; break; }
                keys.Add((vk, sh));
            }
            foreach (var _ in delims) keys.Add((VK_SPACE, false));
        }

        if (mappable)
        {
            await Task.Delay(10);
            TextInjector.TypeKeys(keys);
        }
        else
        {
            Log.Info("retype: fallback to Unicode input");
            TextInjector.TypeText(fallbackText);
        }
    }

    private bool IsExcludedProcess()
    {
        if (_s.ExcludedProcesses.Length == 0) return false;
        var name = ForegroundInfo.ProcessName();
        if (name == null) return false;
        return _s.ExcludedProcesses.Any(p =>
            string.Equals(p.Trim().Replace(".exe", "", StringComparison.OrdinalIgnoreCase), name, StringComparison.OrdinalIgnoreCase));
    }

    private void ResetWord() { _word.Clear(); _last = ""; _delims = ""; }

    private void ResetLine() { _line.Clear(); _idle?.Stop(); }

    private void ResetAll() { ResetWord(); ResetLine(); }

    // ---------------------------------------------------------------- ручная конвертация

    private async void ConvertLastWordAsync()
    {
        try
        {
            string keys, delims;
            if (_word.Length > 0) { keys = _word.ToString(); delims = ""; }
            else if (_last.Length > 0) { keys = _last; delims = _delims; }
            else { ConvertSelectionAsync(); return; }

            var layout = LayoutHelper.GetCurrent();
            if (layout == LayoutKind.Other) return;
            bool toRu = layout != LayoutKind.Russian;

            await KeyState.WaitModifiersReleasedAsync();
            var (core, tail) = WordDetector.SplitTail(keys);
            var target = toRu ? LayoutKind.Russian : LayoutKind.English;
            string fallback = (toRu ? LayoutMap.EnToRu(core) : core) + tail + delims;
            await RetypeAsync(keys.Length + delims.Length, core, tail, delims, target, fallback, stamp: null);
        }
        catch (Exception ex) { Log.Error("convert-last-word", ex); }
    }

    private async void ConvertSelectionAsync()
    {
        try
        {
            await KeyState.WaitModifiersReleasedAsync();
            var cap = await ClipboardService.CaptureSelectionAsync(selectLineIfEmpty: false);
            if (string.IsNullOrEmpty(cap.Text)) return;

            bool toRu = LayoutMap.DetectDirection(cap.Text) == ConversionDirection.ToRussian;
            await ClipboardService.PasteAsync(LayoutMap.Convert(cap.Text, toRu));
            LayoutHelper.Switch(toRu ? LayoutKind.Russian : LayoutKind.English);
        }
        catch (Exception ex) { Log.Error("convert-selection", ex); }
    }

    // ---------------------------------------------------------------- автопроверка предложений

    private void TrackLine(KeyEvent k)
    {
        if (!_s.AutoCheckSentences) return;

        if (k.Vk == VK_BACK) { if (_line.Length > 0) _line.Length--; }
        else if (IsResetKey(k.Vk)) { ResetLine(); return; }
        else
        {
            var c = KeyToChar(k);
            if (c == null) return;
            _line.Append(c.Value);
        }
        ScheduleIdleCheck();
    }

    private static char? KeyToChar(KeyEvent k)
    {
        var state = new byte[256];
        if (k.Shift) state[0x10] = 0x80;
        if (k.Caps) state[0x14] = 0x01;
        var sb = new StringBuilder(8);
        // флаг 0x4: не менять состояние клавиатуры (не «съедать» мёртвые клавиши)
        int n = ToUnicodeEx((uint)k.Vk, k.Scan, state, sb, sb.Capacity, 0x4, LayoutHelper.GetCurrentHkl());
        return n == 1 && !char.IsControl(sb[0]) ? sb[0] : null;
    }

    private void ScheduleIdleCheck()
    {
        _idle?.Stop();
        var text = _line.ToString().TrimEnd();
        if (text.Length < 8 || (text[^1] != '.' && text[^1] != '!' && text[^1] != '?')) return;

        _idle ??= new System.Windows.Forms.Timer();
        _idle.Interval = Math.Max(500, _s.AutoCheckIdleMs);
        _idle.Tick -= OnIdle;
        _idle.Tick += OnIdle;
        _idle.Start();
    }

    private void OnIdle(object? sender, EventArgs e)
    {
        _idle?.Stop();
        if (IsExcludedProcess()) return;
        var text = _line.ToString();
        if (text.Trim().Length < 8 || text == _lastChecked) return;
        _lastChecked = text;
        AutoCheckRequested?.Invoke(text);
    }

    public void Dispose()
    {
        _hook.Dispose();
        _idle?.Dispose();
        _ui.Dispose();
    }
}
