namespace PuntoAI.Core.Layout;

public enum LayoutKind { Other = 0, English = 1, Russian = 2 }

public enum ConversionDirection { ToRussian, ToEnglish }

/// <summary>Позиционное соответствие клавиш раскладок EN (US) и RU (ЙЦУКЕН, Windows).</summary>
public static class LayoutMap
{
    private const string En = "`qwertyuiop[]asdfghjkl;'zxcvbnm,./~@#$^&QWERTYUIOP{}ASDFGHJKL:\"ZXCVBNM<>?";
    private const string Ru = "ёйцукенгшщзхъфывапролджэячсмитьбю.Ё\"№;:?ЙЦУКЕНГШЩЗХЪФЫВАПРОЛДЖЭЯЧСМИТЬБЮ,";

    private static readonly Dictionary<char, char> ToRu = Build(En, Ru);
    private static readonly Dictionary<char, char> ToEn = Build(Ru, En);

    public static string EnToRu(string text) => Map(text, ToRu);

    public static string RuToEn(string text) => Map(text, ToEn);

    public static string Convert(string text, bool toRussian) => toRussian ? EnToRu(text) : RuToEn(text);

    /// <summary>Определяет, в какую сторону конвертировать произвольный текст.</summary>
    public static ConversionDirection DetectDirection(string text)
    {
        int cyr = 0, lat = 0;
        foreach (var c in text)
        {
            if (c >= '\u0400' && c <= '\u04FF') cyr++;
            else if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z')) lat++;
        }
        return cyr > lat ? ConversionDirection.ToEnglish : ConversionDirection.ToRussian;
    }

    private static string Map(string text, Dictionary<char, char> map)
    {
        var chars = text.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
            if (map.TryGetValue(chars[i], out var m)) chars[i] = m;
        return new string(chars);
    }

    private static Dictionary<char, char> Build(string from, string to)
    {
        if (from.Length != to.Length)
            throw new InvalidOperationException("Таблицы раскладок должны быть одной длины.");
        var d = new Dictionary<char, char>(from.Length);
        for (int i = 0; i < from.Length; i++) d[from[i]] = to[i];
        return d;
    }
}

/// <summary>Какой символ (в EN-раскладке) даёт физическая клавиша. Не зависит от текущей раскладки.</summary>
public static class KeyChars
{
    /// <summary>Клавиши, которые могут быть буквами в одной из раскладок (A-Z и ё х ъ ж э б ю).</summary>
    public static bool IsWordKey(int vk) =>
        (vk >= 0x41 && vk <= 0x5A) || vk is 0xC0 or 0xDB or 0xDD or 0xBA or 0xDE or 0xBC or 0xBE;

    public static bool TryGetLatin(int vk, bool shift, bool capsLock, out char c)
    {
        c = '\0';
        if (vk >= 0x41 && vk <= 0x5A)
        {
            c = (char)((shift ^ capsLock) ? vk : vk + 32);
            return true;
        }
        string? pair = vk switch
        {
            0xC0 => "`~",
            0xDB => "[{",
            0xDD => "]}",
            0xBA => ";:",
            0xDE => "'\"",
            0xBC => ",<",
            0xBE => ".>",
            _ => null
        };
        if (pair == null) return false;
        c = shift ? pair[1] : pair[0];
        return true;
    }
}
