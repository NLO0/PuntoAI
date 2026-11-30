namespace PuntoAI.Core.Layout;

public sealed record SwitchDecision(bool ShouldSwitch, string Replacement, LayoutKind Target)
{
    public static readonly SwitchDecision None = new(false, "", LayoutKind.Other);
}

/// <summary>
/// Решает, набрано ли слово в «не той» раскладке. Без словарей: сравнивает частоту биграмм
/// слова «как набрано» и «как если бы раскладка была другой».
/// </summary>
public sealed class WordDetector
{
    public const int MinLetters = 3;

    private readonly HashSet<string> _ignored;

    public WordDetector(IEnumerable<string>? ignored = null)
    {
        var words = (ignored ?? Enumerable.Empty<string>())
            .Select(w => w.Trim().ToLowerInvariant())
            .Where(w => w.Length > 0);
        _ignored = new HashSet<string>(words, StringComparer.Ordinal);
    }

    /// <param name="latinKeys">Слово как последовательность символов EN-раскладки (по физическим клавишам).</param>
    /// <param name="current">Раскладка, в которой слово было набрано.</param>
    public SwitchDecision Analyze(string latinKeys, LayoutKind current)
    {
        if (current == LayoutKind.Other) return SwitchDecision.None;

        var (core, tail) = SplitTail(latinKeys);
        if (CountAsciiLetters(core) < MinLetters) return SwitchDecision.None;
        if (_ignored.Contains(core.ToLowerInvariant())) return SwitchDecision.None;

        string ru = LayoutMap.EnToRu(core);
        double e = BigramScore(core, EnBigrams);
        double r = BigramScore(ru, RuBigrams);

        if (current == LayoutKind.English)
        {
            if (r >= 0.6 && e <= 0.5 && r - e >= 0.3)
                return new SwitchDecision(true, ru + tail, LayoutKind.Russian);
        }
        else
        {
            if (e >= 0.6 && r <= 0.5 && e - r >= 0.3)
                return new SwitchDecision(true, core + tail, LayoutKind.English);
        }
        return SwitchDecision.None;
    }

    /// <summary>Отделяет хвостовые «,» и «.» (скорее знаки препинания, чем буквы б/ю), если слово достаточно длинное.</summary>
    public static (string Core, string Tail) SplitTail(string keys)
    {
        int end = keys.Length;
        while (end > 0 && (keys[end - 1] == ',' || keys[end - 1] == '.')) end--;
        if (end == keys.Length || CountAsciiLetters(keys[..end]) < MinLetters) return (keys, "");
        return (keys[..end], keys[end..]);
    }

    private static int CountAsciiLetters(string s)
    {
        int n = 0;
        foreach (var c in s) if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z')) n++;
        return n;
    }

    /// <summary>Доля биграмм (только между соседними буквами), входящих в список частотных.</summary>
    internal static double BigramScore(string word, HashSet<string> common)
    {
        int total = 0, hit = 0;
        for (int i = 0; i + 1 < word.Length; i++)
        {
            if (!char.IsLetter(word[i]) || !char.IsLetter(word[i + 1])) continue;
            total++;
            if (common.Contains(word.Substring(i, 2).ToLowerInvariant())) hit++;
        }
        return total == 0 ? 0 : (double)hit / total;
    }

    private static HashSet<string> Parse(string s) =>
        new(s.Split(' ', StringSplitOptions.RemoveEmptyEntries), StringComparer.Ordinal);

    private static readonly HashSet<string> EnBigrams = Parse(
        "th he in er an re on at en nd ti es or te of ed is it al ar st to nt ng se ha as ou io le ve co me de " +
        "hi ri ro ic ne ea ra ce li ch ll be ma si om ur ca el ta la ns di fo ho pe ec pr no ct us ac ot il tr " +
        "ly nc et ut ss so rs un lo wa ge ie wh ee wi em ad ol rt po we na ul ni ts mo ow pa im mi ai sh ir su " +
        "id os iv ia am fi ci vi pl ig tu ev ld ry mp fe bl ab gh ty op wo sa ay ex ke fr oo av ag if ap gr od " +
        "bo sp rd do uc bu ei ov by rm ep tt ok ew ue ub ob ak ip ud ug ys up ck ik yo ft rl ua qu ff gu ib oc " +
        "aw kn ph dr cr cl sc sk sw tw oi oa ga gi go hu ju ki ko mu my nu oy pi pu ru sy va vo za zo yp ym ye " +
        "ds dd dy ix lt lk lm lp ls lu lv nk nn ny ox oe ps pt rb rc rg rk rn rp rr rv sm sn sl lf lb lc yr yn ys");

    private static readonly HashSet<string> RuBigrams = Parse(
        "ст но то на ен ов ни ра ко ро по ре пр ор ел ал ол ан ер ос ле ва го во ом ат ет ит ть ли ль да ск ог " +
        "те ти от ем ту не се ри ик де об ис ло ме ий ка вы ны та ля ых ым ие ия ед ес ус из ав ад ча зн бо ну мо " +
        "ку па ми ое ын ут лу бр хо ож ак ую ил ин ям ют мн ше ща уж ба вр гр дв дн жи за зд зо ид им ир иц ич кр " +
        "кл кт лю ма мы нц нь оз ой ок оп оч пе пи пл пу рг см сл со сп ср су сы тв тр ты тя уд уг уп хн ца це цы " +
        "чи чт чу юч яв ят ян ив ве ье ью ее ей ею ый ая их ох рт ру рс сн сс сь тс уб ув уж уз ук ул ум ун ур " +
        "уч ци чь шк ши шл шо шь щи эт эк эн юр юс яз як ял яс ыв ыл ыт ыс ып ыб ыг ыд ыз ык ыр ьк ьи ьн ьс ьз " +
        "ьм ьв ам аб аг аз ай ап ас ач аш бе би бл бы ви вл вн вс вя гу гд ге ги гл гн дл до ду ды ек еп еч еш " +
        "жд жа же жн зу зв зы ии ио ию йт ла лы лн лк лс мя нс нт ня оа од оф оц ош ощ пя рл рн ры рь ря са св " +
        "сд си ся тб тл уа уе фо фи фе фр хв хи ху цу шн эр юд юб ют");
}
