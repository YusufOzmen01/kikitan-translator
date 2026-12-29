using System.Globalization;
using System.Text;

namespace KikitanTranslator.Utility;

/// <summary>
/// Prepares right-to-left text (Arabic, Persian, Urdu...) for the VRChat chatbox, which draws every character
/// left to right and doesn't join Arabic letters. Letters are replaced with their joined forms and each line is
/// put in display order, following the Unicode Bidirectional Algorithm (https://unicode.org/reports/tr9/).
/// </summary>
public static class RtlText
{
    // VRChat cuts messages at 144 characters. In display order that would remove the beginning of a line, so the
    // text is cut before reordering. 9 characters are left for the spaces added to the lines (VRChat shows up to 9).
    private const int MaxMessageLength = 144 - 9;

    // If VRChat wraps a line that is in display order, the end of the sentence lands on the first line.
    // Lines are kept short enough that VRChat doesn't need to wrap them.
    private const int DefaultLineLength = 30;

    private enum BidiType { L, R, AL, EN, AN, ES, ET, CS, WS, ON }

    // Characters at the same index mirror each other. The first BracketCount ones are also paired by rule N0.
    private const string Openers = "([{（［｛「『【〈《〔<«‹";
    private const string Closers = ")]}）］｝」』】〉》〕>»›";
    private const int BracketCount = 12;

    // Letter -> its isolated form and how many forms it has. The forms are always consecutive:
    // isolated, final, initial, medial. Letters with two forms don't connect to the letter after them.
    private static readonly Dictionary<char, (char Isolated, int Count)> Forms = new()
    {
        ['\u0621'] = ('\uFE80', 1), ['\u0622'] = ('\uFE81', 2), ['\u0623'] = ('\uFE83', 2), ['\u0624'] = ('\uFE85', 2),
        ['\u0625'] = ('\uFE87', 2), ['\u0626'] = ('\uFE89', 4), ['\u0627'] = ('\uFE8D', 2), ['\u0628'] = ('\uFE8F', 4),
        ['\u0629'] = ('\uFE93', 2), ['\u062A'] = ('\uFE95', 4), ['\u062B'] = ('\uFE99', 4), ['\u062C'] = ('\uFE9D', 4),
        ['\u062D'] = ('\uFEA1', 4), ['\u062E'] = ('\uFEA5', 4), ['\u062F'] = ('\uFEA9', 2), ['\u0630'] = ('\uFEAB', 2),
        ['\u0631'] = ('\uFEAD', 2), ['\u0632'] = ('\uFEAF', 2), ['\u0633'] = ('\uFEB1', 4), ['\u0634'] = ('\uFEB5', 4),
        ['\u0635'] = ('\uFEB9', 4), ['\u0636'] = ('\uFEBD', 4), ['\u0637'] = ('\uFEC1', 4), ['\u0638'] = ('\uFEC5', 4),
        ['\u0639'] = ('\uFEC9', 4), ['\u063A'] = ('\uFECD', 4), ['\u0641'] = ('\uFED1', 4), ['\u0642'] = ('\uFED5', 4),
        ['\u0643'] = ('\uFED9', 4), ['\u0644'] = ('\uFEDD', 4), ['\u0645'] = ('\uFEE1', 4), ['\u0646'] = ('\uFEE5', 4),
        ['\u0647'] = ('\uFEE9', 4), ['\u0648'] = ('\uFEED', 2), ['\u0649'] = ('\uFEEF', 2), ['\u064A'] = ('\uFEF1', 4),

        // Persian and Urdu
        ['\u0671'] = ('\uFB50', 2), ['\u0679'] = ('\uFB66', 4), ['\u067E'] = ('\uFB56', 4), ['\u0686'] = ('\uFB7A', 4),
        ['\u0688'] = ('\uFB88', 2), ['\u0691'] = ('\uFB8C', 2), ['\u0698'] = ('\uFB8A', 2), ['\u06A9'] = ('\uFB8E', 4),
        ['\u06AF'] = ('\uFB92', 4), ['\u06BA'] = ('\uFB9E', 2), ['\u06BE'] = ('\uFBAA', 4), ['\u06C0'] = ('\uFBA4', 2),
        ['\u06C1'] = ('\uFBA6', 4), ['\u06CC'] = ('\uFBFC', 4), ['\u06D2'] = ('\uFBAE', 2), ['\u06D3'] = ('\uFBB0', 2),

        // These two have no joined forms in Unicode, so the closest looking letters are used
        ['\u06C2'] = ('\uFBA4', 2), ['\u06C3'] = ('\uFE93', 2)
    };

    // Alef variants that merge into a single character with a preceding lam
    private static readonly Dictionary<char, char> LamAlef = new()
    {
        ['\u0622'] = '\uFEF5', ['\u0623'] = '\uFEF7', ['\u0625'] = '\uFEF9', ['\u0627'] = '\uFEFB'
    };

    /// <summary>
    /// Returns the text in display order, or the same text if it has no right-to-left characters.
    /// </summary>
    public static string ToDisplayOrder(string text, int maxLineLength = DefaultLineLength)
    {
        if (!ContainsRtl(text)) return text;

        var shaped = JoinLetters(text.Replace("\r\n", "\n"));
        if (shaped.Length > MaxMessageLength)
            shaped = shaped[..StringInfo.ParseCombiningCharacters(shaped).Last(i => i <= MaxMessageLength)];

        return string.Join("\n", shaped.Split('\n').SelectMany(p => ContainsRtl(p) ? ReorderParagraph(p, maxLineLength) : [p]));
    }

    public static bool ContainsRtl(string text) => text.Any(IsRtl);

    private static bool IsRtl(char c) => c is >= '\u0590' and <= '\u08FF' or >= '\uFB1D' and <= '\uFDFF' or >= '\uFE70' and <= '\uFEFC';

    private static string JoinLetters(string text)
    {
        // Vowel marks are optional in everyday writing and need font support to be placed correctly.
        // Direction marks have no use once the text is in display order.
        var letters = text.Where(c => !(IsRtl(c) && char.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
                                      && c is not ('\u200E' or '\u200F' or (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069'))).ToArray();
        var result = new StringBuilder(letters.Length);
        var previousConnects = false;

        for (var i = 0; i < letters.Length; i++)
        {
            var c = letters[i];
            if (!Forms.TryGetValue(c, out var form))
            {
                previousConnects = c is '\u0640' or '\u200D'; // Tatweel and zero width joiner
                var isJoinerInWord = c == '\u200D' && ((i > 0 && IsRtl(letters[i - 1])) || (i + 1 < letters.Length && IsRtl(letters[i + 1])));
                if (c != '\u200C' && !isJoinerInWord) result.Append(c);
                continue;
            }

            var next = i + 1 < letters.Length ? letters[i + 1] : '\0';
            if (c == '\u0644' && LamAlef.TryGetValue(next, out var ligature))
            {
                result.Append((char)(ligature + (previousConnects ? 1 : 0)));
                previousConnects = false;
                i++;
                continue;
            }

            var toPrevious = previousConnects && form.Count >= 2;
            var toNext = form.Count == 4 && (next is '\u0640' or '\u200D' || (Forms.TryGetValue(next, out var nextForm) && nextForm.Count >= 2));

            result.Append((char)(form.Isolated + (toPrevious ? 1 : 0) + (toNext ? 2 : 0)));
            previousConnects = form.Count == 4;
        }

        return result.ToString();
    }

    private static IEnumerable<string> ReorderParagraph(string paragraph, int maxLineLength)
    {
        // Whole text elements are moved around, so emoji and accented letters stay intact
        var elements = new List<string>();
        for (var e = StringInfo.GetTextElementEnumerator(paragraph); e.MoveNext();) elements.Add(e.GetTextElement());

        var types = elements.Select(GetBidiType).ToArray();
        var isRtl = types.FirstOrDefault(t => t is BidiType.L or BidiType.R or BidiType.AL) is BidiType.R or BidiType.AL;
        var levels = ResolveLevels(elements, types, isRtl);

        var start = 0;
        while (true)
        {
            var end = FindLineEnd(elements, start, maxLineLength);
            yield return ReorderLine(elements, levels, start, end, isRtl ? 1 : 0);

            start = end;
            while (start < elements.Count && elements[start] == " ") start++;
            if (start >= elements.Count) yield break;
        }
    }

    private static int FindLineEnd(List<string> elements, int start, int maxLineLength)
    {
        if (elements.Count - start <= maxLineLength) return elements.Count;

        var end = elements.FindLastIndex(start + maxLineLength, maxLineLength, e => e == " ");
        if (end < 0) end = elements.FindIndex(start + maxLineLength, e => e == " "); // A single long word

        return end < 0 ? elements.Count : end;
    }

    private static string ReorderLine(List<string> elements, int[] levels, int start, int end, int baseLevel)
    {
        var lineLevels = levels[start..end];
        for (var i = lineLevels.Length - 1; i >= 0 && elements[start + i] == " "; i--) lineLevels[i] = baseLevel; // Rule L1

        var order = Enumerable.Range(0, lineLevels.Length).ToArray();
        for (var level = lineLevels.DefaultIfEmpty(0).Max(); level > 0; level--) // Rule L2
        {
            for (var i = 0; i < order.Length; i++)
            {
                var runStart = i;
                while (i < order.Length && lineLevels[order[i]] >= level) i++;
                if (i > runStart) Array.Reverse(order, runStart, i - runStart);
            }
        }

        var line = string.Concat(order.Select(i => lineLevels[i] % 2 == 1 ? Mirror(elements[start + i]) : elements[start + i])); // Rule L4

        // VRChat gives no height to a line that starts with an Arabic letter and draws it over the line next to it.
        // Starting with a space prevents that.
        return ContainsRtl(line) ? " " + line : line;
    }

    private static string Mirror(string element)
    {
        if (element.Length != 1) return element;

        var index = Openers.IndexOf(element[0]);
        if (index >= 0) return Closers[index].ToString();

        index = Closers.IndexOf(element[0]);
        return index >= 0 ? Openers[index].ToString() : element;
    }

    private static int[] ResolveLevels(List<string> elements, BidiType[] types, bool isRtl)
    {
        var baseType = isRtl ? BidiType.R : BidiType.L;
        types = (BidiType[])types.Clone();

        // Rules W2 and W3: numbers after Arabic letters are Arabic numbers
        var lastStrong = baseType;
        for (var i = 0; i < types.Length; i++)
        {
            if (types[i] is BidiType.L or BidiType.R or BidiType.AL) lastStrong = types[i];
            if (types[i] == BidiType.EN && lastStrong == BidiType.AL) types[i] = BidiType.AN;
            if (types[i] == BidiType.AL) types[i] = BidiType.R;
        }

        // Rule W4: a separator between two numbers belongs to them
        for (var i = 1; i < types.Length - 1; i++)
        {
            var number = types[i - 1];
            if (number != types[i + 1]) continue;
            if (number is BidiType.EN or BidiType.AN && types[i] == BidiType.CS) types[i] = number;
            if (number == BidiType.EN && types[i] == BidiType.ES) types[i] = number;
        }

        // Rules W5 and W6: signs like % and $ belong to the number next to them, the rest are neutral
        for (var i = 0; i < types.Length; i++)
        {
            var runStart = i;
            while (i < types.Length && types[i] == BidiType.ET) i++;
            if (i > runStart)
            {
                var nextToNumber = (runStart > 0 && types[runStart - 1] == BidiType.EN) || (i < types.Length && types[i] == BidiType.EN);
                Array.Fill(types, nextToNumber ? BidiType.EN : BidiType.ON, runStart, i - runStart);
            }

            if (i < types.Length && types[i] is BidiType.ES or BidiType.CS) types[i] = BidiType.ON;
        }

        // Rule W7: numbers after Latin letters are part of the Latin text
        lastStrong = baseType;
        for (var i = 0; i < types.Length; i++)
        {
            if (types[i] is BidiType.L or BidiType.R) lastStrong = types[i];
            if (types[i] == BidiType.EN && lastStrong == BidiType.L) types[i] = BidiType.L;
        }

        ResolveBrackets(elements, types, baseType);

        // Rules N1 and N2: neutral characters follow the text around them if both sides agree
        for (var i = 0; i < types.Length; i++)
        {
            var runStart = i;
            while (i < types.Length && types[i] is BidiType.WS or BidiType.ON) i++;
            if (i == runStart) continue;

            var before = runStart > 0 ? Direction(types[runStart - 1]) : baseType;
            var after = i < types.Length ? Direction(types[i]) : baseType;
            Array.Fill(types, before == after ? before : baseType, runStart, i - runStart);
        }

        // Rules I1 and I2
        return types.Select(t => t == BidiType.R ? 1 : t == BidiType.L && !isRtl ? 0 : 2).ToArray();
    }

    // Rule N0: both brackets of a pair get the same direction
    private static void ResolveBrackets(List<string> elements, BidiType[] types, BidiType baseType)
    {
        var open = new List<(int Position, int Bracket)>();
        var pairs = new List<(int Start, int End)>();

        for (var i = 0; i < types.Length; i++)
        {
            if (types[i] != BidiType.ON || elements[i].Length != 1) continue;

            var bracket = Openers.IndexOf(elements[i][0], 0, BracketCount);
            if (bracket >= 0) open.Add((i, bracket));

            bracket = Closers.IndexOf(elements[i][0], 0, BracketCount);
            var match = bracket >= 0 ? open.FindLastIndex(o => o.Bracket == bracket) : -1;
            if (match < 0) continue;

            pairs.Add((open[match].Position, i));
            open.RemoveRange(match, open.Count - match);
        }

        foreach (var (start, end) in pairs.OrderBy(p => p.Start))
        {
            var inside = types[(start + 1)..end].Select(Direction).Where(t => t != BidiType.ON).ToArray();
            if (inside.Length == 0) continue;

            var direction = baseType;
            if (!inside.Contains(baseType))
            {
                var before = types[..start].Select(Direction).LastOrDefault(t => t != BidiType.ON, baseType);
                if (before != baseType) direction = before;
            }

            types[start] = types[end] = direction;
        }
    }

    private static BidiType Direction(BidiType type) => type switch
    {
        BidiType.L => BidiType.L,
        BidiType.R or BidiType.EN or BidiType.AN => BidiType.R,
        _ => BidiType.ON
    };

    private static BidiType GetBidiType(string element)
    {
        var c = element[0];
        var category = CharUnicodeInfo.GetUnicodeCategory(element, 0);

        switch (c)
        {
            case >= '0' and <= '9' or >= '\u06F0' and <= '\u06F9' or >= '\uFF10' and <= '\uFF19':
                return BidiType.EN;
            case >= '\u0660' and <= '\u0669' or '\u066B' or '\u066C':
                return BidiType.AN;
            case '+' or '-' or '\u2212':
                return BidiType.ES;
            case '#' or '%' or '\u066A' or '\u00B0' or '\u00B1' or '\u2030':
                return BidiType.ET;
            case ',' or '.' or '/' or ':' or '\u00A0' or '\u060C':
                return BidiType.CS;
        }

        if (category == UnicodeCategory.CurrencySymbol) return BidiType.ET;
        if (char.IsWhiteSpace(c)) return BidiType.WS;
        if (IsRtl(c)) return c is >= '\u0600' and <= '\u07BF' or >= '\u0860' and <= '\u08FF' or >= '\uFB50' ? BidiType.AL : BidiType.R;

        return category <= UnicodeCategory.OtherLetter || category is UnicodeCategory.DecimalDigitNumber or UnicodeCategory.LetterNumber
            or UnicodeCategory.SpacingCombiningMark ? BidiType.L : BidiType.ON;
    }
}
