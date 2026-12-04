using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace RaycastPersonal.Services;

/// <summary>
/// Pure text post-processing for dictation (no UI / Whisper dependencies, so it can be unit-tested in isolation):
/// cleans Whisper segment text (tags, credit lines, bidi marks), applies spoken commands ("new line", "פסיק"),
/// joins segments with correct spacing and punctuation for English and Hebrew, and adapts the text to what is
/// already before the caret (leading space, sentence capitalization).
/// </summary>
public static class DictationTextFormatter
{
    // ---------------------------------------------------------------------------------------------
    // Segment cleanup
    // ---------------------------------------------------------------------------------------------

    // Invisible format characters: LRM / RLM / ALM, bidi embeddings and isolates, BOM, zero-width space.
    private static readonly Regex BidiMarks = new(@"\p{Cf}", RegexOptions.Compiled);
    private static readonly Regex BracketTags = new(@"\[[^\]]{0,60}\]|\*[^*]{0,60}\*|[♪♫]+|<\|[^|]*\|>", RegexOptions.Compiled);
    private static readonly Regex ShortParenTags = new(@"\(\s*[^()\d]{1,40}?\s*\)", RegexOptions.Compiled);
    private static readonly Regex CreditLines = new(
        @"(subtitles|captions|transcription|transcribed|translated|subtitled)\s+by(?:[^.\n]|\.(?=\S))*\.?|amara\.org[^.\n]*\.?|" +
        @"(כתוביות|תרגום|תורגם|תמלול)\s*(על ידי|ע""י|ע״י|:)[^.\n]*\.?",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex AnySpace = new(@"\s+", RegexOptions.Compiled);

    /// <summary>Phrases Whisper invents on (near-)silence. Only dropped when the audio behind them is near-silent.</summary>
    private static readonly HashSet<string> SilencePhrases = new(StringComparer.OrdinalIgnoreCase)
    {
        "thank you", "thanks", "thank you very much", "thank you so much", "thanks for watching",
        "thank you for watching", "thank you so much for watching", "thanks for listening", "please subscribe",
        "subscribe", "you", "bye", "bye bye", "subtitles", "the end",
        "תודה", "תודה רבה", "תודה רבה לכם", "תודה שצפיתם", "תודה רבה שצפיתם", "תודה על הצפייה", "תודה שהאזנתם",
        "כתוביות", "כתוביות בעברית", "תרגום", "ביי", "להתראות", "הירשמו לערוץ",
    };

    /// <summary>Removes Whisper's non-speech tags, subtitle credits and invisible bidi marks. Returns "" for junk.</summary>
    public static string CleanSegment(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var t = BidiMarks.Replace(text, "");
        t = BracketTags.Replace(t, " ");
        t = ShortParenTags.Replace(t, m => m.Value.Trim('(', ')', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries).Length <= 3 ? " " : m.Value);
        t = CreditLines.Replace(t, " ");
        t = Normalize(t);
        if (t.Trim('.', ',', '-', '!', '?', ' ', '…', '\n').Length == 0) return "";
        return t;
    }

    /// <summary>True when <paramref name="text"/> is one of Whisper's typical silence hallucinations.</summary>
    public static bool IsSilencePhrase(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var norm = AnySpace.Replace(BidiMarks.Replace(text, ""), " ").Trim().Trim('.', '!', '?', ',', '…', ' ', '-', '"', '״').Trim();
        if (norm.Length == 0) return false;
        if (SilencePhrases.Contains(norm)) return true;
        return CreditLines.IsMatch(norm) && CreditLines.Replace(norm, "").Trim(' ', '.', ',').Length == 0;
    }

    // ---------------------------------------------------------------------------------------------
    // Voice commands
    // ---------------------------------------------------------------------------------------------

    private static readonly (Regex Pattern, string Insert)[] Commands =
    {
        (new Regex(@"(?:^|\s)(?:new paragraph|פסקה חדשה)$", RegexOptions.IgnoreCase | RegexOptions.Compiled), "\n\n"),
        (new Regex(@"(?:^|\s)(?:new ?line|next line|שורה חדשה|ירידת שורה)$", RegexOptions.IgnoreCase | RegexOptions.Compiled), "\n"),
        (new Regex(@"(?:^|\s)(?:period|full stop|נקודה)$", RegexOptions.IgnoreCase | RegexOptions.Compiled), "."),
        (new Regex(@"(?:^|\s)(?:comma|פסיק)$", RegexOptions.IgnoreCase | RegexOptions.Compiled), ","),
        (new Regex(@"(?:^|\s)(?:question mark|סימן שאלה)$", RegexOptions.IgnoreCase | RegexOptions.Compiled), "?"),
        (new Regex(@"(?:^|\s)(?:exclamation (?:mark|point)|סימן קריאה)$", RegexOptions.IgnoreCase | RegexOptions.Compiled), "!"),
    };

    private static readonly char[] TrailingPunct = { ' ', '.', ',', '!', '?', '…', ';', ':', '\n' };

    /// <summary>
    /// Replaces spoken commands that stand alone at the END of a phrase ("…and that's it, new line" → "…and that's it\n").
    /// Several in a row work ("comma new line"). Commands in the middle of a phrase stay words.
    /// </summary>
    public static string ApplyVoiceCommands(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return text ?? "";
        var suffix = new StringBuilder();
        var body = text;
        for (var guard = 0; guard < 6; guard++)
        {
            var trimmed = body.TrimEnd(TrailingPunct);
            string? insert = null;
            foreach (var (pattern, ins) in Commands)
            {
                var m = pattern.Match(trimmed);
                if (!m.Success) continue;
                insert = ins;
                body = trimmed[..m.Index];
                break;
            }
            if (insert == null) break;
            suffix.Insert(0, insert);
        }
        if (suffix.Length == 0) return text;

        var s = suffix.ToString();
        body = body.TrimEnd();
        // "hello, period" → "hello." (the spoken mark replaces Whisper's own trailing mark)
        if (s[0] is '.' or ',' or '?' or '!') body = body.TrimEnd(',', ';', ':', '.', '!', '?', ' ');
        return body + s;
    }

    // ---------------------------------------------------------------------------------------------
    // Spacing / punctuation
    // ---------------------------------------------------------------------------------------------

    private static readonly Regex Ellipsis = new(@"…|\.(?: ?\.){2,}", RegexOptions.Compiled);
    private static readonly Regex HSpaces = new(@"[^\S\n]+", RegexOptions.Compiled);           // whitespace except newline
    private static readonly Regex SpaceAroundNewline = new(@" *\n *", RegexOptions.Compiled);
    private static readonly Regex ManyNewlines = new(@"\n{3,}", RegexOptions.Compiled);
    private static readonly Regex LeadingJunk = new(@"^(?:[-–—]+ +|[,;:]+ *)+", RegexOptions.Compiled | RegexOptions.Multiline);
    private static readonly Regex SpaceBeforePunct = new(@" +(?=[,.!?;:״׳)\]])", RegexOptions.Compiled);
    private static readonly Regex SpaceAfterOpen = new(@"(?<=[(\[“«]) +", RegexOptions.Compiled);
    private static readonly Regex SpaceBeforeClose = new(@" +(?=[”»])", RegexOptions.Compiled);
    // Punctuation directly followed by a word gets one space. Numbers (1,000 / 3.5 / 10:30) and U.S.A stay intact.
    private static readonly Regex AfterComma = new(@"(?<!\d)([,;])(?=[\p{L}\d])|(?<=\d)([,;])(?=\p{L})", RegexOptions.Compiled);
    private static readonly Regex AfterBang = new(@"([!?])(?=[\p{L}\d(“])", RegexOptions.Compiled);
    private static readonly Regex AfterPeriod = new(@"(?<=\p{L}\p{L}|\d)\.(?=[\p{Lu}א-ת])", RegexOptions.Compiled);
    private static readonly Regex AfterEllipsis = new(@"\.\.\.(?=[\p{L}\d])", RegexOptions.Compiled);
    private static readonly Regex AfterColon = new(@":(?=\p{L})", RegexOptions.Compiled);
    private static readonly Regex Maqaf = new(@" *־ *", RegexOptions.Compiled);
    private static readonly Regex HalfSpacedHyphen = new(@"(?<=\p{L}) -(?=\p{L})|(?<=\p{L})- (?=\p{L})", RegexOptions.Compiled);

    /// <summary>
    /// Normalizes spacing and punctuation: single spaces; none before , . ! ? ; : ״ ׳ and closing brackets; one after
    /// sentence punctuation; none just inside brackets / quotes; tight maqaf and hyphens; "..." for ellipses; no
    /// leading dash / comma; no bidi marks. Never inserts a space inside a word, so Hebrew prefix letters stay attached.
    /// </summary>
    public static string Normalize(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var t = BidiMarks.Replace(text, "");
        t = t.Replace("\r\n", "\n").Replace('\r', '\n');
        t = HSpaces.Replace(t, " ");
        t = Ellipsis.Replace(t, "...");
        t = SpaceAroundNewline.Replace(t, "\n");
        t = ManyNewlines.Replace(t, "\n\n");
        t = LeadingJunk.Replace(t, "");
        t = SpaceBeforePunct.Replace(t, "");
        t = AfterEllipsis.Replace(t, "... ");
        t = AfterComma.Replace(t, "$1$2 ");
        t = AfterBang.Replace(t, "$1 ");
        t = AfterPeriod.Replace(t, ". ");
        t = AfterColon.Replace(t, ": ");
        t = SpaceAfterOpen.Replace(t, "");
        t = SpaceBeforeClose.Replace(t, "");
        t = TightenStraightQuotes(t);
        t = Maqaf.Replace(t, "־");
        t = HalfSpacedHyphen.Replace(t, "-");
        t = HSpaces.Replace(t, " ");
        t = SpaceAroundNewline.Replace(t, "\n");
        return t.Trim(' ');
    }

    /// <summary>
    /// Pairs straight double quotes and removes spaces just inside each pair. A quote between two Hebrew letters is
    /// gershayim (צה"ל), not a quote, and is left alone.
    /// </summary>
    private static string TightenStraightQuotes(string t)
    {
        if (t.IndexOf('"') < 0) return t;
        var sb = new StringBuilder(t);
        var open = true;
        for (var i = 0; i < sb.Length; i++)
        {
            if (sb[i] != '"') continue;
            var prevHeb = i > 0 && IsHebrewLetter(sb[i - 1]);
            var nextHeb = i + 1 < sb.Length && IsHebrewLetter(sb[i + 1]);
            if (prevHeb && nextHeb) continue; // gershayim
            if (open)
            {
                while (i + 1 < sb.Length && sb[i + 1] == ' ') sb.Remove(i + 1, 1);
            }
            else
            {
                while (i > 0 && sb[i - 1] == ' ') { sb.Remove(i - 1, 1); i--; }
            }
            open = !open;
        }
        return sb.ToString();
    }

    /// <summary>Joins segments / committed pieces with exactly one space (none around newlines or before punctuation).</summary>
    public static string Join(IEnumerable<string?> pieces)
    {
        var sb = new StringBuilder();
        foreach (var raw in pieces)
        {
            var p = raw?.Trim(' ') ?? "";
            if (p.Length == 0) continue;
            if (sb.Length > 0 && sb[^1] != '\n' && p[0] != '\n') sb.Append(' ');
            sb.Append(p);
        }
        return Normalize(sb.ToString());
    }

    // ---------------------------------------------------------------------------------------------
    // Joining with the text box
    // ---------------------------------------------------------------------------------------------

    private static readonly char[] NoSpaceAfter = { '(', '[', '“', '«', '"', '\'', '־', '-', '/' };
    private static readonly char[] NoSpaceBefore = { ',', '.', '!', '?', ';', ':', ')', ']', '\n', '״', '׳', '”' };

    /// <summary>
    /// Adapts <paramref name="text"/> to what is before the caret: one leading space when it continues a word; none at
    /// the start of a field, after a newline / space / opening bracket, or before punctuation. An English first letter
    /// is capitalized when a new sentence starts. <paramref name="before"/> = a few characters before the caret
    /// ("" = start of the field, null = unknown: then the text is only trimmed).
    /// </summary>
    public static string PrepareForInsert(string? text, string? before)
    {
        if (string.IsNullOrEmpty(text)) return "";
        if (text[0] != '\n') text = text.TrimStart(' ');
        if (text.Length == 0 || before == null) return text;

        var needsSpace = before.Length > 0
                         && !char.IsWhiteSpace(before[^1])
                         && Array.IndexOf(NoSpaceAfter, before[^1]) < 0
                         && Array.IndexOf(NoSpaceBefore, text[0]) < 0;

        // New sentence: start of the field, or after a line break or . ! ? (ignoring trailing spaces).
        var trimmed = before.TrimEnd(' ', '\t');
        var newSentence = trimmed.Length == 0 || trimmed[^1] is '.' or '!' or '?' or '\n' or '\r';
        if (newSentence && text[0] is >= 'a' and <= 'z')
            text = char.ToUpper(text[0], CultureInfo.InvariantCulture) + text[1..];

        return needsSpace ? " " + text : text;
    }

    public static bool IsHebrewLetter(char c) => c >= 'א' && c <= 'ת';

    public static bool ContainsHebrew(string? s)
    {
        if (s == null) return false;
        foreach (var c in s) if (c >= 0x0590 && c <= 0x05FF) return true;
        return false;
    }
}
