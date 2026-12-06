using System.Text;
using System.Text.RegularExpressions;

namespace ApplicationPackagerEngine.Tests;

/// <summary>
/// Q-222, delta review 7 (N9, N10). The texts that a user can read in the program, read from the source files as text: every string literal of a C# file
/// (regular, verbatim, interpolated and raw, on one line or on many lines; comments skipped), every attribute value and text node of a XAML file (comments
/// and the names of elements skipped), and every line of a script that is no comment. A test that scans these pieces cannot be passed by a text that spans
/// lines or that is written as a raw string.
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

    /// <summary>Every text of the C# files, the XAML files and (when <paramref name="scripts"/> is true) the scripts of the program.</summary>
    internal static IEnumerable<Piece> All(string root, bool scripts)
    {
        foreach (var file in SourceFiles(root, ".cs", ".xaml", scripts ? ".ps1" : ".cs"))
        {
            var relative = System.IO.Path.GetRelativePath(root, file);
            var source = File.ReadAllText(file);
            if (file.EndsWith(".cs", StringComparison.Ordinal))
                foreach (var piece in InCSharp(relative, source)) yield return piece;
            else if (file.EndsWith(".xaml", StringComparison.Ordinal))
                foreach (var piece in InXaml(relative, source)) yield return piece;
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
        if (quotes >= 3)
        {
            // A raw string: it ends at the first run of the same number of quotes. Holes are part of the text.
            var closing = new string('"', quotes);
            var end = src.IndexOf(closing, quoteAt + quotes, StringComparison.Ordinal);
            if (end < 0) end = src.Length;
            found.Add((start, src[(quoteAt + quotes)..end]));
            i = Math.Min(src.Length, end + quotes);
            return;
        }
        if (quotes == 2)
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
        found.Add((start, text.ToString()));
        i = Math.Min(src.Length, k + 1);
    }

    // ----------------------------------------------------------------------------------------------------------------- XAML and scripts

    private static readonly Regex XamlComment = new(@"<!--.*?-->", RegexOptions.Singleline | RegexOptions.CultureInvariant);
    private static readonly Regex XamlAttribute = new(@"(?<name>[\w:.]+)\s*=\s*(?:""(?<v>[^""]*)""|'(?<v>[^']*)')", RegexOptions.CultureInvariant);
    private static readonly Regex XamlTextNode = new(@">(?<t>[^<>{][^<>]*)<", RegexOptions.CultureInvariant);

    /// <summary>The names that are no text: x:Name, Name, TargetName and the key of a resource.</summary>
    private static readonly HashSet<string> NameAttributes = new(StringComparer.Ordinal) { "x:Name", "Name", "TargetName", "x:Key", "Property", "Binding", "Source", "Path" };

    internal static IEnumerable<Piece> InXaml(string path, string source)
    {
        // A comment is replaced by spaces and its line breaks, so that the line numbers stay.
        var clean = XamlComment.Replace(source, m => Regex.Replace(m.Value, @"[^\r\n]", " "));
        var pieces = new List<Piece>();
        foreach (Match match in XamlAttribute.Matches(clean))
        {
            if (NameAttributes.Contains(match.Groups["name"].Value)) continue;
            var value = match.Groups["v"];
            pieces.Add(new Piece(path, 1 + clean.AsSpan(0, value.Index).Count('\n'), value.Value));
        }
        foreach (Match match in XamlTextNode.Matches(clean))
        {
            var text = match.Groups["t"];
            if (text.Value.Trim().Length > 0) pieces.Add(new Piece(path, 1 + clean.AsSpan(0, text.Index).Count('\n'), text.Value));
        }
        return pieces;
    }

    /// <summary>A script as one text: the comment lines are blank, so that the line numbers stay.</summary>
    internal static Piece InScript(string path, string source) =>
        new(path, 1, string.Join("\n", source.Split('\n').Select(l => l.TrimStart().StartsWith('#') ? "" : l)));
}
