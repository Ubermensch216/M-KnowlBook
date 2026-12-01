using System.Text.RegularExpressions;

namespace KnowlBook.Core;

/// <summary>One piece typed in the entry screen. <see cref="AttachTo"/> is the index of the excerpt it hangs on (thoughts only).</summary>
public sealed record Piece(string Kind, string Text, string Page, int? AttachTo);

/// <summary>
/// The keyboard-only entry screen's grammar (기획서 3절 ①): the first character says what the piece is, a page number at the end
/// ("p.41", "41쪽") sets the page, and pieces without one inherit the previous page. A thought hangs on the excerpt just above it.
/// </summary>
public static partial class EntryParser
{
    public static readonly (char Mark, string Kind)[] Marks =
        [('>', PieceKind.Excerpt), ('!', PieceKind.Insight), ('?', PieceKind.Question), ('x', PieceKind.Objection), ('~', PieceKind.Association), ('=', PieceKind.Application)];

    [GeneratedRegex(@"\s*(?:\bp\.?\s*(\d{1,4})|(\d{1,4})\s*쪽)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex PageAtEnd();

    public static string KindOf(string line, out string rest)
    {
        rest = line.TrimEnd();
        if (rest.Length >= 1)
        {
            foreach (var (mark, kind) in Marks)
            {
                // "x" only counts as the objection mark when followed by a space, so words starting with x stay excerpts
                if (rest[0] == mark && (mark != 'x' || (rest.Length > 1 && rest[1] == ' ')))
                {
                    rest = rest[1..].Trim();
                    return kind;
                }
            }
        }
        rest = rest.Trim();
        return PieceKind.Excerpt;
    }

    /// <param name="startPage">The page the previous piece ended on.</param>
    public static List<Piece> Parse(IEnumerable<string> lines, string startPage = "")
    {
        var pieces = new List<Piece>();
        string page = startPage;
        int? lastExcerpt = null;
        foreach (var raw in lines)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            string kind = KindOf(raw, out string text);
            var m = PageAtEnd().Match(text);
            if (m.Success)
            {
                page = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
                text = text[..m.Index].TrimEnd();
            }
            if (text.Length == 0) continue;
            if (kind == PieceKind.Excerpt)
            {
                lastExcerpt = pieces.Count;
                pieces.Add(new Piece(kind, text, page, null));
            }
            else pieces.Add(new Piece(kind, text, page, lastExcerpt));
        }
        return pieces;
    }

    /// <summary>Pasted text of several paragraphs: one piece per paragraph (blank lines separate), shown to the user before saving.</summary>
    public static List<Piece> SplitPaste(string text, string startPage = "")
    {
        var paragraphs = Regex.Split(text.Replace("\r\n", "\n"), @"\n\s*\n")
            .Select(p => Regex.Replace(p.Trim(), @"\s*\n\s*", " "))       // a paragraph broken over lines (PDF, OCR) becomes one line
            .Where(p => p.Length > 0);
        return Parse(paragraphs, startPage);
    }

    /// <summary>The page the next piece inherits.</summary>
    public static string LastPage(IReadOnlyList<Piece> pieces, string fallback) => pieces.Count == 0 ? fallback : pieces[^1].Page;
}
