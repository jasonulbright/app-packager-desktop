using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// Q-222, delta review 7 (N9, N10). The texts that a user can read in the program, read from the source files as text: every string literal of a C# file
/// (regular, verbatim, interpolated and raw, on one line or on many lines; comments skipped), every attribute value and text node of a XAML file (comments
/// and the names of elements skipped), every text of a script (comments of all forms skipped), the text fields of a definition or of any other JSON file of
/// the program, and the CMPivot queries. A test that scans these pieces cannot be passed by a text that spans lines or that is written as a raw string.
/// </summary>
internal static class ProgramTexts
{
    /// <summary>One text of a source file. <see cref="Line"/> is the line where the text starts.</summary>
    internal sealed record Piece(string Path, int Line, string Text)
    {
        /// <summary>The matches of <paramref name="pattern"/> in the text, each as "path:line: snippet".</summary>
        public IEnumerable<string> Find(Regex pattern)
        {
            foreach (Match match in pattern.Matches(Text))
            {
                var line = Line + Text.AsSpan(0, match.Index).Count('\n');
                var from = Math.Max(0, match.Index - 40);
                var snippet = Text.Substring(from, Math.Min(Text.Length - from, 110)).Replace('\r', ' ').Replace('\n', ' ').Trim();
                yield return $"{Path}:{line}: {snippet}";
            }
        }
    }

    internal static IEnumerable<string> SourceFiles(string root, params string[] extensions)
    {
        var separator = System.IO.Path.DirectorySeparatorChar;
        return Directory.EnumerateFiles(System.IO.Path.Combine(root, "src"), "*.*", SearchOption.AllDirectories)
            .Where(f => extensions.Any(e => f.EndsWith(e, StringComparison.Ordinal))
                        && !f.Contains(separator + "obj" + separator, StringComparison.Ordinal) && !f.Contains(separator + "bin" + separator, StringComparison.Ordinal));
    }

    /// <summary>
    /// Every text of the C# files, the XAML files, the JSON files (definitions, catalog entries and templates) and the CMPivot queries, and (when
    /// <paramref name="scripts"/> is true) the scripts of the program.
    /// </summary>
    internal static IEnumerable<Piece> All(string root, bool scripts)
    {
        foreach (var file in SourceFiles(root, ".cs", ".xaml", ".json", ".cmpivot", scripts ? ".ps1" : ".cs"))
        {
            var relative = System.IO.Path.GetRelativePath(root, file);
            var source = File.ReadAllText(file);
            if (file.EndsWith(".cs", StringComparison.Ordinal))
                foreach (var piece in InCSharp(relative, source)) yield return piece;
            else if (file.EndsWith(".xaml", StringComparison.Ordinal))
                foreach (var piece in InXaml(relative, source)) yield return piece;
            else if (file.EndsWith(".json", StringComparison.Ordinal))
                foreach (var piece in InJson(relative, source)) yield return piece;
            else if (file.EndsWith(".cmpivot", StringComparison.Ordinal))
                yield return new Piece(relative, 1, source);
            else
                yield return InScript(relative, source);
        }
    }

    // ----------------------------------------------------------------------------------------------------------------- C#

    internal static IEnumerable<Piece> InCSharp(string path, string source)
    {
        var lineStarts = new List<int> { 0 };
        for (var k = 0; k < source.Length; k++) if (source[k] == '\n') lineStarts.Add(k + 1);
        var found = new List<(int At, string Text)>();
        var i = 0;
        Scan(source, ref i, found, inHole: false);
        foreach (var (at, text) in found)
        {
            var index = lineStarts.BinarySearch(at);
            var line = (index >= 0 ? index : ~index - 1) + 1;
            yield return new Piece(path, line, text);
        }
    }

    private static void Scan(string src, ref int i, List<(int, string)> found, bool inHole)
    {
        var depth = 0;
        while (i < src.Length)
        {
            var c = src[i];
            if (inHole)
            {
                if (c == '{') depth++;
                else if (c == '}')
                {
                    if (depth == 0) return;
                    depth--;
                }
            }
            if (c == '/' && i + 1 < src.Length && src[i + 1] == '/')
            {
                while (i < src.Length && src[i] != '\n') i++;
                continue;
            }
            if (c == '/' && i + 1 < src.Length && src[i + 1] == '*')
            {
                var end = src.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = end < 0 ? src.Length : end + 2;
                continue;
            }
            if (c == '\'')
            {
                // A char literal ('"', '\''); an apostrophe in other text never reaches here, because strings are read whole.
                i++;
                while (i < src.Length && src[i] != '\'') i += src[i] == '\\' ? 2 : 1;
                i++;
                continue;
            }
            if (c is '"' or '$' or '@')
            {
                var j = i;
                bool interpolated = false, verbatim = false;
                var dollars = 0;
                while (j < src.Length && src[j] is '$' or '@')
                {
                    if (src[j] == '$') { interpolated = true; dollars++; } else verbatim = true;
                    j++;
                }
                if (j < src.Length && src[j] == '"') { ReadString(src, ref i, j, interpolated, verbatim, dollars, found); continue; }
                i = Math.Max(j, i + 1);
                continue;
            }
            i++;
        }
    }

    private static void ReadString(string src, ref int i, int quoteAt, bool interpolated, bool verbatim, int dollars, List<(int, string)> found)
    {
        var start = i;
        var quotes = 0;
        while (quoteAt + quotes < src.Length && src[quoteAt + quotes] == '"') quotes++;
        var text = new StringBuilder();
        if (quotes >= 3 && !verbatim)
        {
            // A raw string (a verbatim string has no raw form: @""" starts a verbatim string whose first character is a quote): it ends at the first run of the same number of quotes. Holes are part of the text.
            var closing = new string('"', quotes);
            var end = src.IndexOf(closing, quoteAt + quotes, StringComparison.Ordinal);
            if (end < 0) end = src.Length;
            found.Add((start, src[(quoteAt + quotes)..end]));
            i = Math.Min(src.Length, end + quotes);
            return;
        }
        if (quotes == 2 && !verbatim)
        {
            // An empty string: "".
            i = quoteAt + 2;
            return;
        }
        var k = quoteAt + 1;
        while (k < src.Length)
        {
            var c = src[k];
            if (verbatim)
            {
                if (c == '"')
                {
                    if (k + 1 < src.Length && src[k + 1] == '"') { text.Append('"'); k += 2; continue; }
                    break;
                }
            }
            else
            {
                if (c == '\\' && k + 1 < src.Length) { text.Append(src[k + 1] switch { 'n' or 'r' or 't' => ' ', var other => other }); k += 2; continue; }
                if (c == '"') break;
            }
            if (interpolated && c == '{')
            {
                if (k + 1 < src.Length && src[k + 1] == '{') { text.Append('{'); k += 2; continue; }
                k++;
                Scan(src, ref k, found, inHole: true);
                k++;
                text.Append(' ');
                continue;
            }
            if (interpolated && c == '}' && k + 1 < src.Length && src[k + 1] == '}') { text.Append('}'); k += 2; continue; }
            text.Append(c);
            k++;
        }
        _ = dollars;
        if (text.Length > 0) found.Add((start, text.ToString()));
        i = Math.Min(src.Length, k + 1);
    }

    // ----------------------------------------------------------------------------------------------------------------- XAML and scripts

    /// <summary>The names that are no text: x:Name, Name, TargetName and the key of a resource.</summary>
    private static readonly HashSet<string> NameAttributes = new(StringComparer.Ordinal) { "x:Name", "Name", "TargetName", "x:Key", "Property", "Binding", "Source", "Path" };

    /// <summary>
    /// The attribute values and the text nodes of a XAML file, read as XML: a ">" inside an attribute value is no start of a text node, and a comment is no text.
    /// </summary>
    internal static IEnumerable<Piece> InXaml(string path, string source)
    {
        var document = XDocument.Parse(source, LoadOptions.SetLineInfo | LoadOptions.PreserveWhitespace);
        var pieces = new List<Piece>();
        foreach (var element in document.Descendants())
        {
            foreach (var attribute in element.Attributes())
            {
                if (attribute.IsNamespaceDeclaration) continue;
                var name = attribute.Name.Namespace == XNamespace.None ? attribute.Name.LocalName
                    : attribute.Name.Namespace == XNamespace.Xml ? "xml:" + attribute.Name.LocalName
                    : (element.GetPrefixOfNamespace(attribute.Name.Namespace) ?? "") + ":" + attribute.Name.LocalName;
                if (NameAttributes.Contains(name)) continue;
                pieces.Add(new Piece(path, ((IXmlLineInfo)attribute).LineNumber, attribute.Value));
            }
            foreach (var node in element.Nodes().OfType<XText>())
            {
                var text = node.Value;
                if (text.Trim().Length > 0 && !text.TrimStart().StartsWith('{')) pieces.Add(new Piece(path, ((IXmlLineInfo)node).LineNumber, text));
            }
        }
        return pieces;
    }

    /// <summary>The keys of a JSON file that hold a text of the program: the labels, tips, notes, vendors and applications that a page, the editor or a dialog shows.</summary>
    private static readonly HashSet<string> JsonTextKeys = new(StringComparer.Ordinal)
    {
        "Label", "Tooltip", "Description", "StageNotes", "DisplayName", "Note", "Notes", "HelpText", "Placeholder", "Category", "Message", "Prompt", "Title",
        "Application", "Vendor"
    };

    /// <summary>
    /// The key "Name" is a text only in the templates (the name of a collection or of a window that the user sees). In a catalog entry and in a definition it names a
    /// parameter or a registry value, which is a technical key and no text.
    /// </summary>
    private static bool IsTextKey(string path, string key) =>
        JsonTextKeys.Contains(key) || (key == "Name" && path.Replace('\\', '/').Contains("/Templates/", StringComparison.OrdinalIgnoreCase));

    /// <summary>The text fields of a JSON file: the string values of the text keys, at any depth, each with the line of its own value.</summary>
    internal static IEnumerable<Piece> InJson(string path, string source)
    {
        var bytes = Encoding.UTF8.GetBytes(source);
        var reader = new Utf8JsonReader(bytes, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        var pieces = new List<Piece>();
        var keys = new Stack<string?>();
        string? key = null;
        var line = 1;
        var counted = 0;
        while (reader.Read())
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.PropertyName:
                    key = reader.GetString();
                    break;
                case JsonTokenType.StartObject:
                    keys.Push(key);
                    key = null;
                    break;
                case JsonTokenType.StartArray:
                    keys.Push(key);
                    break;
                case JsonTokenType.EndObject:
                case JsonTokenType.EndArray:
                    key = keys.Pop();
                    break;
                case JsonTokenType.String when key is not null && IsTextKey(path, key):
                    var start = (int)reader.TokenStartIndex;
                    line += bytes.AsSpan(counted, start - counted).Count((byte)'\n');
                    counted = start;
                    pieces.Add(new Piece(path, line, reader.GetString() ?? ""));
                    break;
            }
        }
        return pieces;
    }

    /// <summary>
    /// A script as one text. A block comment (&lt;# ... #&gt;) and a comment after an unquoted # are blank; a # inside a quoted string or a here-string is text.
    /// The line breaks stay, so that the line numbers stay.
    /// </summary>
    internal static Piece InScript(string path, string source)
    {
        var text = new StringBuilder(source.Length);
        var quote = '\0';
        var block = false;
        string? here = null;
        var i = 0;
        while (i < source.Length)
        {
            var c = source[i];
            var next = i + 1 < source.Length ? source[i + 1] : '\0';
            if (block)
            {
                if (c == '#' && next == '>') { block = false; i += 2; continue; }
                if (c is '\r' or '\n') text.Append(c);
                i++;
                continue;
            }
            if (here is not null)
            {
                text.Append(c);
                i++;
                // The closing quote and @ of a here-string stand at the start of a line.
                if (c == '\n' && string.CompareOrdinal(source, i, here, 0, 2) == 0) { text.Append(here); i += 2; here = null; }
                continue;
            }
            if (quote != '\0')
            {
                if (c == '`' && quote == '"' && next != '\0') { text.Append(c).Append(next); i += 2; continue; }
                if (c == quote) quote = '\0';
                text.Append(c);
                i++;
                continue;
            }
            if (c == '<' && next == '#') { block = true; i += 2; continue; }
            if (c == '#' && (i == 0 || char.IsWhiteSpace(source[i - 1]) || ";({|,".Contains(source[i - 1])))
            {
                while (i < source.Length && source[i] != '\n' && source[i] != '\r') i++;
                continue;
            }
            if (c == '@' && next is '"' or '\'')
            {
                var lineEnd = source.IndexOfAny(['\r', '\n'], i);
                if (string.IsNullOrWhiteSpace(source.Substring(i + 2, (lineEnd < 0 ? source.Length : lineEnd) - i - 2)))
                {
                    here = next == '"' ? "\"@" : "'@";
                    text.Append(c).Append(next);
                    i += 2;
                    continue;
                }
            }
            if (c is '"' or '\'') quote = c;
            text.Append(c);
            i++;
        }
        return new Piece(path, 1, text.ToString());
    }
}
