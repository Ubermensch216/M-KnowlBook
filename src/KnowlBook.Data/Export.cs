using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using KnowlBook.Core;

namespace KnowlBook.Data;

/// <summary>
/// The Markdown copy (D2): every user row is written to readable Markdown files, each ending in a data block with the exact rows, so
/// the copy alone can rebuild the database (M2 완료 조건). The database stays the source of truth; the copy guards against lock-in.
/// </summary>
public static partial class MarkdownCopy
{
    private const string Open = "<!-- knowlbook-data", Close = "-->";

    private sealed record Row(string T, string Id, Dictionary<string, object?> F);

    [GeneratedRegex(@"[\\/:*?""<>|\r\n\t]")]
    private static partial Regex BadChars();

    private static string Slug(string title, string id)
    {
        string s = BadChars().Replace(title, " ").Trim();
        if (s.Length > 40) s = s[..40].Trim();
        return (s.Length == 0 ? "무제" : s) + "-" + id[^8..];
    }

    private static List<Row> All(Db db, string table) =>
        db.Rows($"SELECT * FROM {table} ORDER BY id").Select(r => new Row(table, (string)r["id"]!, r.Where(kv => kv.Key != "id").ToDictionary(kv => kv.Key, kv => kv.Value))).ToList();

    private static string Str(Row r, string f) => r.F.GetValueOrDefault(f) as string ?? Convert.ToString(r.F.GetValueOrDefault(f), CultureInfo.InvariantCulture) ?? "";

    public static int Export(Db db, string dir)
    {
        Directory.CreateDirectory(dir);
        foreach (var sub in new[] { "books", "cards", "insights", "chapters", "_data" })
        {
            string d = Path.Combine(dir, sub);
            if (Directory.Exists(d)) foreach (var f in Directory.GetFiles(d, "*.md")) File.Delete(f);
            Directory.CreateDirectory(d);
        }
        var rows = Db.Tables.Keys.ToDictionary(t => t, t => All(db, t));
        var placed = new HashSet<(string, string)>();
        int files = 0;

        void Write(string path, string readable, IEnumerable<Row> data)
        {
            var list = data.ToList();
            foreach (var r in list) placed.Add((r.T, r.Id));
            var json = JsonSerializer.Serialize(list.Select(r => new { t = r.T, id = r.Id, f = r.F }));
            File.WriteAllText(path, readable.TrimEnd() + "\n\n" + Open + "\n" + json + "\n" + Close + "\n", new UTF8Encoding(false));
            files++;
        }

        foreach (var b in rows["books"])
        {
            var ex = rows["excerpts"].Where(e => Str(e, "book_id") == b.Id).ToList();
            var th = rows["thoughts"].Where(t => Str(t, "book_id") == b.Id).ToList();
            var md = new StringBuilder($"# {Str(b, "title")}\n\n저자: {Str(b, "authors")} · 상태: {BookStatus.Label(Str(b, "status"))}\n");
            if (Str(b, "changed_mind").Length > 0) md.Append($"\n> 이 책이 바꾼 내 생각: {Str(b, "changed_mind")}\n");
            foreach (var e in ex.OrderBy(e => Str(e, "created_at"), StringComparer.Ordinal))
            {
                md.Append($"\n- (p.{Str(e, "page")}) {Str(e, "text")}\n");
                foreach (var t in th.Where(t => Str(t, "excerpt_id") == e.Id)) md.Append($"  - {PieceKind.Label(Str(t, "kind"))}: {Str(t, "text")}\n");
            }
            foreach (var t in th.Where(t => Str(t, "excerpt_id").Length == 0)) md.Append($"\n- {PieceKind.Label(Str(t, "kind"))}: {Str(t, "text")}\n");
            Write(Path.Combine(dir, "books", Slug(Str(b, "title"), b.Id) + ".md"), md.ToString(), new[] { b }.Concat(ex).Concat(th));
        }
        foreach (var c in rows["cards"])
        {
            var src = rows["card_sources"].Where(s => Str(s, "card_id") == c.Id);
            var authors = rows["field_author"].Where(a => Str(a, "entity_id") == c.Id);
            var revs = rows["revisions"].Where(r => Str(r, "entity_id") == c.Id);
            var links = rows["links"].Where(l => Str(l, "a_id") == c.Id);
            var recall = rows["recall_items"].Where(r => Str(r, "entity_id") == c.Id);
            var md = new StringBuilder($"# {Str(c, "claim")}\n\n{Str(c, "body")}\n");
            if (Str(c, "principle").Length > 0) md.Append($"\n**원리**: {Str(c, "principle")}\n");
            if (Str(c, "limits").Length > 0) md.Append($"\n**한계 조건**: {Str(c, "limits")}\n");
            if (Str(c, "relation_to_me").Length > 0) md.Append($"\n**나와의 관계**: {Str(c, "relation_to_me")}\n");
            foreach (var l in links) md.Append($"\n- {Relation.Label(Str(l, "relation"))} → {Str(l, "b_id")}: {Str(l, "reason")}");
            Write(Path.Combine(dir, "cards", Slug(Str(c, "claim"), c.Id) + ".md"), md.ToString(), new[] { c }.Concat(src).Concat(authors).Concat(revs).Concat(links).Concat(recall));
        }
        foreach (var i in rows["insights"])
        {
            var src = rows["insight_sources"].Where(s => Str(s, "insight_id") == i.Id);
            var md = $"# {Str(i, "claim")}\n\n{Str(i, "body")}\n\n**재료에 없던 것**: {Str(i, "novelty")}\n";
            Write(Path.Combine(dir, "insights", Slug(Str(i, "claim"), i.Id) + ".md"), md, new[] { i }.Concat(src).Concat(rows["field_author"].Where(a => Str(a, "entity_id") == i.Id)).Concat(rows["revisions"].Where(r => Str(r, "entity_id") == i.Id)));
        }
        foreach (var ch in rows["chapters"])
            Write(Path.Combine(dir, "chapters", Slug(Str(ch, "title"), ch.Id) + ".md"), $"# {Str(ch, "title")}\n\n{Str(ch, "body")}\n",
                new[] { ch }.Concat(rows["chapter_items"].Where(x => Str(x, "chapter_id") == ch.Id)));
        foreach (var (t, list) in rows)
        {
            var rest = list.Where(r => !placed.Contains((r.T, r.Id))).ToList();
            if (rest.Count == 0) continue;
            Write(Path.Combine(dir, "_data", t + ".md"), $"# {t}\n\n{rest.Count}개 행. 앱이 쓰는 기록입니다.", rest);
        }
        return files;
    }

    /// <summary>Rebuilds the user tables from a Markdown copy. Meant for an empty database.</summary>
    public static int Restore(string dir, Db db)
    {
        int n = 0;
        db.Tx(() =>
        {
            foreach (var file in Directory.EnumerateFiles(dir, "*.md", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            {
                string text = File.ReadAllText(file, Encoding.UTF8);
                int start = text.LastIndexOf(Open, StringComparison.Ordinal);
                if (start < 0) continue;
                int end = text.IndexOf(Close, start + Open.Length, StringComparison.Ordinal);
                string json = text[(start + Open.Length)..end].Trim();
                using var doc = JsonDocument.Parse(json);
                foreach (var r in doc.RootElement.EnumerateArray())
                {
                    string t = r.GetProperty("t").GetString()!, id = r.GetProperty("id").GetString()!;
                    var f = new Dictionary<string, object?>();
                    foreach (var p in r.GetProperty("f").EnumerateObject())
                        f[p.Name] = p.Value.ValueKind switch
                        {
                            JsonValueKind.Null => null,
                            JsonValueKind.String => p.Value.GetString(),
                            JsonValueKind.Number => p.Value.TryGetInt64(out long l) ? l : p.Value.GetDouble(),
                            _ => p.Value.GetRawText(),
                        };
                    db.Upsert(t, id, f);
                    n++;
                }
            }
        });
        return n;
    }
}

/// <summary>A chapter of "나의 책" with every citation traced to book and page (M6 완료 조건).</summary>
public sealed record Manuscript(string Title, IReadOnlyList<string> Paragraphs, IReadOnlyList<string> Notes, IReadOnlyList<string> Bibliography);

public static class ChapterExport
{
    public static Manuscript Build(Chapter ch, Store store)
    {
        var cards = store.Cards(true).ToDictionary(c => c.Id);
        var insights = store.Insights().ToDictionary(i => i.Id);
        var books = store.Books().ToDictionary(b => b.Id);
        var notes = new List<string>();
        var usedBooks = new HashSet<string>();
        var noteIndex = new Dictionary<string, int>();

        string Cite(string kind, string id)
        {
            if (noteIndex.TryGetValue(id, out int n)) return $"[{n}]";
            var cardIds = kind == "card" ? [id] : insights.TryGetValue(id, out var ins) ? ins.CardIds : [];
            var parts = new List<string>();
            foreach (var cid in cardIds)
            {
                if (!cards.ContainsKey(cid)) { parts.Add("(삭제된 카드)"); continue; }
                foreach (var s in store.Sources(cid))
                {
                    var book = books.Values.FirstOrDefault(b => b.Title == s.BookTitle);
                    if (book is not null) usedBooks.Add(book.Id);
                    parts.Add($"『{s.BookTitle}』{(s.Page.Length > 0 ? " " + s.Page + "쪽" : "")}");
                }
            }
            string label = kind == "card" ? (cards.TryGetValue(id, out var c) ? c.Claim : "(삭제된 카드)") : (insights.TryGetValue(id, out var i2) ? i2.Claim : "(삭제된 통찰)");
            notes.Add($"{Text.Short(label, 60)} — {(parts.Count == 0 ? "출처 없음" : string.Join(", ", parts.Distinct()))}");
            noteIndex[id] = notes.Count;
            return $"[{notes.Count}]";
        }

        var paragraphs = new List<string>();
        foreach (var p in ch.Body.Replace("\r\n", "\n").Split("\n\n", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var sb = new StringBuilder();
            int last = 0;
            foreach (var (kind, id, index, length) in Citations.Refs(p))
            {
                sb.Append(p, last, index - last).Append(Cite(kind, id));
                last = index + length;
            }
            sb.Append(p, last, p.Length - last);
            paragraphs.Add(sb.ToString());
        }
        var bib = usedBooks.Select(id => books[id]).OrderBy(b => b.Title, StringComparer.Ordinal)
            .Select(b => $"{(b.Authors.Length > 0 ? b.Authors + ". " : "")}『{b.Title}』{(b.Publisher.Length > 0 ? ". " + b.Publisher : "")}.").ToList();
        return new Manuscript(ch.Title, paragraphs, notes, bib);
    }

    public static string Markdown(Manuscript m)
    {
        var sb = new StringBuilder($"# {m.Title}\n\n");
        foreach (var p in m.Paragraphs) sb.Append(p).Append("\n\n");
        if (m.Notes.Count > 0) { sb.Append("## 주\n\n"); for (int i = 0; i < m.Notes.Count; i++) sb.Append($"{i + 1}. {m.Notes[i]}\n"); }
        if (m.Bibliography.Count > 0) { sb.Append("\n## 참고문헌\n\n"); foreach (var b in m.Bibliography) sb.Append("- ").Append(b).Append('\n'); }
        return sb.ToString();
    }

    /// <summary>A minimal WordprocessingML package written by hand (no extra library): title, paragraphs, notes, bibliography.</summary>
    public static void Docx(Manuscript m, string path)
    {
        using var fs = File.Create(path);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create);
        void Entry(string name, string content)
        {
            using var w = new StreamWriter(zip.CreateEntry(name, CompressionLevel.Optimal).Open(), new UTF8Encoding(false));
            w.Write(content);
        }
        Entry("[Content_Types].xml", """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
            <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
            <Default Extension="xml" ContentType="application/xml"/>
            <Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/>
            </Types>
            """);
        Entry("_rels/.rels", """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
            <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/>
            </Relationships>
            """);
        var body = new StringBuilder();
        void Para(string text, int halfPoints = 22, bool bold = false, int after = 160)
        {
            body.Append($"<w:p><w:pPr><w:spacing w:after=\"{after}\"/></w:pPr><w:r><w:rPr><w:rFonts w:ascii=\"Malgun Gothic\" w:eastAsia=\"Malgun Gothic\" w:hAnsi=\"Malgun Gothic\"/>");
            if (bold) body.Append("<w:b/>");
            body.Append($"<w:sz w:val=\"{halfPoints}\"/></w:rPr><w:t xml:space=\"preserve\">{Esc(text)}</w:t></w:r></w:p>");
        }
        Para(m.Title, 36, true, 320);
        foreach (var p in m.Paragraphs)
        {
            if (p.StartsWith("## ", StringComparison.Ordinal)) Para(p[3..], 28, true);
            else Para(p);
        }
        if (m.Notes.Count > 0) { Para("주", 28, true); for (int i = 0; i < m.Notes.Count; i++) Para($"{i + 1}. {m.Notes[i]}", 18, false, 60); }
        if (m.Bibliography.Count > 0) { Para("참고문헌", 28, true); foreach (var b in m.Bibliography) Para(b, 18, false, 60); }
        Entry("word/document.xml", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body>" + body +
            "<w:sectPr><w:pgSz w:w=\"11906\" w:h=\"16838\"/><w:pgMar w:top=\"1440\" w:right=\"1440\" w:bottom=\"1440\" w:left=\"1440\" w:header=\"708\" w:footer=\"708\" w:gutter=\"0\"/></w:sectPr></w:body></w:document>");
    }

    private static string Esc(string s)
    {
        var clean = new string(s.Where(XmlConvert.IsXmlChar).ToArray());
        return clean.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
    }
}
