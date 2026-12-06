using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ApplicationPackagerEngine.Tests.Compliance;

namespace ApplicationPackagerEngine.Tests;

/// <summary>One control (or one tip text) that breaks the tooltip rule. <see cref="Key"/> identifies it for the allow-list.</summary>
internal sealed record TooltipOffender(string File, int Line, string Kind, string Id, string Reason)
{
    /// <summary>The file, the control type and the identity of the control. It stays the same when lines move.</summary>
    public string Key => $"{File}|{Kind}|{Id}";

    public override string ToString() => $"{File}:{Line} {Kind} '{Id}': {Reason}";
}

/// <summary>
/// The scan behind <see cref="TooltipRuleTests"/>. It reads the XAML files and the C# files of the UI project as text, so it needs no window.
/// The rule is written in the header of <see cref="TooltipRuleTests"/>.
/// </summary>
internal static class TooltipScanner
{
    public const int MinimumWords = 5;
    public const int MaximumWords = 25;

    /// <summary>Controls the user can act on or type into. A tab, a menu entry and a list are included: the user hovers each of them.</summary>
    private static readonly HashSet<string> ControlKinds =
    [
        "Button", "ToggleButton", "RepeatButton", "CheckBox", "RadioButton", "ComboBox", "TextBox", "PasswordBox", "DatePicker", "NumberBox",
        "AutoSuggestBox", "SplitButton", "DropDownButton", "ToggleSwitch", "Hyperlink", "MenuItem", "TreeViewItem", "ListBox", "ListView", "Slider",
        "TabItem", "NavigationViewItem"
    ];

    private static readonly HashSet<string> ColumnKinds =
    [
        "DataGridTextColumn", "DataGridTemplateColumn", "DataGridCheckBoxColumn", "DataGridComboBoxColumn", "DataGridHyperlinkColumn"
    ];

    /// <summary>Controls that code-behind creates.</summary>
    private static readonly string[] CodeKinds = ["Button", "MenuItem", "CheckBox", "ToggleButton", "RadioButton", "ComboBox", "TextBox", "PasswordBox", "Hyperlink"];

    /// <summary>Words the style of the product does not allow in a tip. Each pattern names the allowed word.</summary>
    private static readonly (Regex Pattern, string Use)[] Banned =
    [
        (new Regex(@"(?<!One )\bclick(s|ed|ing)?\b", RegexOptions.IgnoreCase), "select"),
        (new Regex(@"\blog(s|ged|ging)? (in|on|out|off)\b", RegexOptions.IgnoreCase), "sign in"),
        (new Regex(@"\bMECM\b|\bMCM\b|\bMEMCM\b|\bSCCM\b"), "ConfigMgr"),
        (new Regex(@"\be\.g\.|\bi\.e\.|\betc\.", RegexOptions.IgnoreCase), "for example, and so on"),
        (new Regex(@"\b(simply|just|actually|basically|easily|please|obviously)\b", RegexOptions.IgnoreCase), "no filler"),
        (new Regex(@"\bmachines?\b(?! installs?\b)(?! context)", RegexOptions.IgnoreCase), "device or endpoint"),
        (new Regex(@"\bpull(s|ed|ing)?\b(?!-distribution| distribution| DP)",RegexOptions.IgnoreCase), "download, get, read"),
        (new Regex(@"!"), "no exclamation mark")
    ];

    private static readonly string[] SkipFolders = ["obj", "bin"];

    public static string UiRoot() => Path.Combine(CatalogServiceTests.RepositoryRoot(), "src", "ApplicationPackagerUI");

    private static IEnumerable<string> Files(string root, string pattern) =>
        Directory.EnumerateFiles(root, pattern, SearchOption.AllDirectories)
            .Where(f => !Path.GetRelativePath(root, f).Split(Path.DirectorySeparatorChar).Any(p => SkipFolders.Contains(p)));

    private static string Relative(string root, string file) => Path.GetRelativePath(root, file).Replace('\\', '/');

    private static int Line(XObject e) => ((System.Xml.IXmlLineInfo)e).LineNumber;

    // ---------------------------------------------------------------------------------------------------------------- XAML

    private sealed class XamlSet
    {
        public required string Root { get; init; }
        public List<(string File, XDocument Doc)> Documents { get; } = [];
        public Dictionary<string, XElement> KeyedStyles { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, XElement> Keyed { get; } = new(StringComparer.Ordinal);
        public List<(string File, string Target, XElement Style)> ImplicitStyles { get; } = [];
    }

    private static readonly XNamespace XamlNs = "http://schemas.microsoft.com/winfx/2006/xaml";

    private static string Local(string name)
    {
        var i = name.IndexOf(':');
        return i >= 0 ? name[(i + 1)..] : name;
    }

    private static string StyleTarget(XElement style)
    {
        var target = (string?)style.Attribute("TargetType") ?? "";
        if (target.StartsWith("{x:Type", StringComparison.Ordinal)) target = target.Trim('{', '}').Replace("x:Type", "").Trim();
        return Local(target);
    }

    private static XamlSet Load(string uiRoot)
    {
        var set = new XamlSet { Root = uiRoot };
        foreach (var file in Files(uiRoot, "*.xaml"))
        {
            var rel = Relative(uiRoot, file);
            var doc = XDocument.Load(file, LoadOptions.SetLineInfo);
            set.Documents.Add((rel, doc));
            foreach (var e in doc.Descendants())
            {
                var key = (string?)e.Attribute(XamlNs + "Key");
                if (key is not null) set.Keyed[key] = e;
                if (e.Name.LocalName != "Style") continue;
                if (key is not null) set.KeyedStyles[key] = e;
                else if (e.Attribute("TargetType") is not null) set.ImplicitStyles.Add((rel, StyleTarget(e), e));
            }
        }
        return set;
    }

    private static bool IsToolTipSetter(XElement setter) =>
        setter.Name.LocalName == "Setter" && ((string?)setter.Attribute("Property")) is "ToolTip" or "ToolTipService.ToolTip" or "FrameworkElement.ToolTip";

    /// <summary>The tip values a style sets, following BasedOn (a keyed style) and the triggers.</summary>
    private static IEnumerable<(XElement Setter, string? Value)> StyleTips(XamlSet set, XElement style, int depth = 0)
    {
        if (depth > 6) yield break;
        foreach (var setter in style.Descendants().Where(IsToolTipSetter))
            yield return (setter, (string?)setter.Attribute("Value"));
        var basedOn = (string?)style.Attribute("BasedOn");
        if (basedOn is not null && KeyOf(basedOn) is { } key && set.KeyedStyles.TryGetValue(key, out var parent))
            foreach (var t in StyleTips(set, parent, depth + 1)) yield return t;
    }

    private static string? KeyOf(string markup)
    {
        var m = Regex.Match(markup, @"^\{\s*(StaticResource|DynamicResource)\s+(?:ResourceKey=)?([^\s}]+)\s*\}$");
        return m.Success ? m.Groups[2].Value : null;
    }

    /// <summary>The text that a tip element shows. Null when the element holds a binding or a markup extension that this scan cannot read.</summary>
    private static (bool Dynamic, string Text) ElementText(XElement tip)
    {
        var dynamic = false;
        var text = new System.Text.StringBuilder();
        foreach (var node in tip.DescendantNodesAndSelf())
        {
            if (node is XText t) text.Append(t.Value);
            else if (node is XElement e)
            {
                foreach (var a in e.Attributes())
                {
                    if (a.Name.LocalName is not ("Text" or "Content" or "Header")) continue;
                    if (a.Value.StartsWith('{') && !a.Value.StartsWith("{}", StringComparison.Ordinal)) dynamic = true;
                    else text.Append(a.Value);
                }
                if (e.Name.LocalName is "Binding" or "MultiBinding" or "Run" && e.Attribute("Path") is not null) dynamic = true;
            }
        }
        return (dynamic, text.ToString());
    }

    /// <summary>The tip of one control: null when the control has none; otherwise how the tip reads.</summary>
    private sealed record Tip(string? Literal, string? Problem);

    private static Tip? FindTip(XamlSet set, string file, XElement control)
    {
        var tips = new List<Tip>();
        foreach (var a in control.Attributes().Where(a => a.Name.NamespaceName == "" && a.Name.LocalName is "ToolTip" or "ToolTipService.ToolTip"))
            tips.Add(EvaluateValue(set, a.Value));
        foreach (var child in control.Elements())
        {
            var n = child.Name.LocalName;
            if (n.EndsWith(".ToolTip", StringComparison.Ordinal) || n == "ToolTipService.ToolTip")
            {
                var (dynamic, text) = ElementText(child);
                var content = child.Descendants().Any(d => d != child && d.Name.LocalName is not ("ToolTip" or "StackPanel" or "Grid" or "WrapPanel" or "TextBlock.Inlines"));
                tips.Add(dynamic ? new Tip(null, null)
                    : text.Trim().Length > 0 ? new Tip(Normalize(text), null)
                    : content ? new Tip(null, null)
                    : new Tip(null, "the tip element is empty"));
            }
        }
        // A style that sets a tip: the Style attribute, a Style child, or the implicit style of the control type.
        var styles = new List<XElement>();
        if ((string?)control.Attribute("Style") is { } styleRef && KeyOf(styleRef) is { } styleKey && set.KeyedStyles.TryGetValue(styleKey, out var keyed)) styles.Add(keyed);
        foreach (var child in control.Elements().Where(c => c.Name.LocalName.EndsWith(".Style", StringComparison.Ordinal)))
            styles.AddRange(child.Elements().Where(e => e.Name.LocalName == "Style"));
        if (control.Attribute("Style") is null && !styles.Any())
            foreach (var (styleFile, target, style) in set.ImplicitStyles)
                if (target == control.Name.LocalName && (styleFile == file || styleFile.StartsWith("Views/Styles/", StringComparison.Ordinal))) styles.Add(style);
        foreach (var style in styles)
            foreach (var (setter, value) in StyleTips(set, style))
                tips.Add(value is not null ? EvaluateValue(set, value) : EvaluateSetterElement(setter));
        if (tips.Count == 0) return null;
        return tips.FirstOrDefault(t => t.Problem is null) ?? tips[0];
    }

    private static Tip EvaluateSetterElement(XElement setter)
    {
        var value = setter.Elements().FirstOrDefault(e => e.Name.LocalName.EndsWith(".Value", StringComparison.Ordinal));
        if (value is null) return new Tip(null, "the setter has no value");
        var (dynamic, text) = ElementText(value);
        return dynamic || text.Trim().Length > 0 ? new Tip(dynamic ? null : Normalize(text), null) : new Tip(null, null);
    }

    private static string Normalize(string text) => Regex.Replace(text, @"\s+", " ").Trim();

    private static Tip EvaluateValue(XamlSet set, string raw)
    {
        if (raw.StartsWith("{}", StringComparison.Ordinal)) raw = raw[2..];
        else if (raw.StartsWith('{'))
        {
            var name = Regex.Match(raw, @"^\{\s*([\w:]+)").Groups[1].Value;
            switch (Local(name))
            {
                case "StaticResource" or "DynamicResource":
                    var key = KeyOf(raw);
                    if (key is null || !set.Keyed.TryGetValue(key, out var resource)) return new Tip(null, $"the resource key '{key}' is not defined in the UI project");
                    var text = Normalize(resource.Value);
                    return resource.Name.LocalName == "String" && text.Length == 0 ? new Tip(null, $"the resource '{key}' holds no text") : new Tip(text.Length == 0 ? null : text, null);
                case "Static":
                    return EvaluateStatic(set, raw);
                case "Null":
                    return new Tip(null, "the tip is x:Null");
                default:
                    // Binding, MultiBinding, TemplateBinding and others read their text at run time. The run-time case is covered by the tooltip style (see ToolTips.xaml).
                    return new Tip(null, null);
            }
        }
        var literal = Normalize(raw);
        return literal.Length == 0 ? new Tip(null, "the tip text is empty") : new Tip(literal, null);
    }

    private static Tip EvaluateStatic(XamlSet set, string raw)
    {
        var m = Regex.Match(raw, @"^\{\s*(?:x:)?Static\s+(?:Member=)?(?<prefix>[\w]+):(?<type>[\w.]+)\.(?<member>\w+)\s*\}$");
        if (!m.Success) return new Tip(null, null);
        var text = ResolveStatic(set, m.Groups["prefix"].Value, m.Groups["type"].Value, m.Groups["member"].Value);
        return text is null ? new Tip(null, null) : string.IsNullOrWhiteSpace(text) ? new Tip(null, $"the static member {m.Groups["type"].Value}.{m.Groups["member"].Value} is empty") : new Tip(Normalize(text), null);
    }

    private static string? ResolveStatic(XamlSet set, string prefix, string type, string member)
    {
        foreach (var (_, doc) in set.Documents)
        {
            var declared = doc.Root?.Attributes().FirstOrDefault(a => a.IsNamespaceDeclaration && a.Name.LocalName == prefix)?.Value;
            if (declared is null || !declared.StartsWith("clr-namespace:", StringComparison.Ordinal)) continue;
            var ns = declared["clr-namespace:".Length..].Split(';')[0];
            var t = typeof(ApplicationPackagerUI.Services.SidebarRegistry).Assembly.GetType(ns + "." + type);
            var value = t?.GetMember(member, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).Select(mi => mi switch
            {
                FieldInfo f => f.GetValue(null),
                PropertyInfo p => p.GetValue(null),
                _ => null
            }).FirstOrDefault(v => v is not null);
            if (value is string s) return s;
        }
        return null;
    }

    private static string? Attr(XElement e, string name) => (string?)e.Attribute(name);

    private static string IdOf(XElement e)
    {
        foreach (var name in new[] { "Name" })
            if ((string?)e.Attribute(XamlNs + name) is { Length: > 0 } x) return x;
        foreach (var name in new[] { "AutomationProperties.AutomationId", "Content", "Header", "Text", "Name" })
            if (Attr(e, name) is { Length: > 0 } v) return v.Length > 60 ? v[..60] : v;
        var direct = e.Elements().FirstOrDefault(c => c.Name.LocalName is "Button.Content" or "CheckBox.Content" or "MenuItem.Header");
        return direct is null ? "" : Normalize(direct.Value);
    }

    private static string LabelOf(XElement e) => Attr(e, "Content") ?? Attr(e, "Header") ?? Attr(e, "Text") ?? "";

    private static bool Inside(XElement e, params string[] kinds) => e.Ancestors().Any(a => kinds.Contains(a.Name.LocalName));

    public static (List<TooltipOffender> Offenders, int Scanned) ScanXaml(string? uiRoot = null)
    {
        uiRoot ??= UiRoot();
        var set = Load(uiRoot);
        var offenders = new List<TooltipOffender>();
        var scanned = 0;
        foreach (var (file, doc) in set.Documents)
        {
            foreach (var e in doc.Descendants())
            {
                var kind = e.Name.LocalName;
                if (ColumnKinds.Contains(kind) && !Inside(e, "ControlTemplate")) { CheckColumn(set, file, e, offenders); continue; }
                if (!ControlKinds.Contains(kind) || Inside(e, "ControlTemplate")) continue;
                scanned++;
                var tip = FindTip(set, file, e);
                if (tip is null)
                    offenders.Add(new TooltipOffender(file, Line(e), kind, IdOf(e), "no tip"));
                else if (tip.Problem is not null)
                    offenders.Add(new TooltipOffender(file, Line(e), kind, IdOf(e), tip.Problem));
                else if (tip.Literal is not null)
                    foreach (var problem in TextProblems(tip.Literal, LabelOf(e)))
                        offenders.Add(new TooltipOffender(file, Line(e), kind, IdOf(e), problem));
            }
        }
        return (offenders, scanned);
    }

    /// <summary>A column header needs a tip when it is not self-describing: an empty or glyph-only header, or one with an acronym.</summary>
    private static void CheckColumn(XamlSet set, string file, XElement column, List<TooltipOffender> offenders)
    {
        var header = Attr(column, "Header");
        if (header is null) return;
        if (header.StartsWith('{')) return;
        if (!NeedsHeaderTip(header)) return;
        var styles = new List<XElement>();
        if (Attr(column, "HeaderStyle") is { } r && KeyOf(r) is { } key && set.KeyedStyles.TryGetValue(key, out var keyed)) styles.Add(keyed);
        foreach (var child in column.Elements().Where(c => c.Name.LocalName.EndsWith(".HeaderStyle", StringComparison.Ordinal)))
            styles.AddRange(child.Elements().Where(e => e.Name.LocalName == "Style"));
        var tips = styles.SelectMany(s => StyleTips(set, s)).Select(t => t.Value is not null ? EvaluateValue(set, t.Value) : EvaluateSetterElement(t.Setter)).ToList();
        var id = header.Length == 0 ? "(no header)" : header;
        if (tips.Count == 0) offenders.Add(new TooltipOffender(file, Line(column), "ColumnHeader", id, "no tip on a header that is an acronym or a symbol"));
        else if (tips.FirstOrDefault(t => t.Problem is null) is null) offenders.Add(new TooltipOffender(file, Line(column), "ColumnHeader", id, tips[0].Problem!));
        else if (tips.FirstOrDefault(t => t.Literal is not null) is { } literal)
            foreach (var problem in TextProblems(literal.Literal!, header))
                offenders.Add(new TooltipOffender(file, Line(column), "ColumnHeader", id, problem));
    }

    /// <summary>True for an empty header, a header without a letter (a glyph) and a header with an acronym of two letters or more in capitals.</summary>
    internal static bool NeedsHeaderTip(string header)
    {
        var text = header.Trim();
        if (text.Length == 0 || !text.Any(char.IsLetter)) return true;
        return Regex.IsMatch(text, @"(^|[^A-Za-z])[A-Z][A-Z0-9]+($|[^A-Za-z])");
    }

    // -------------------------------------------------------------------------------------------------------------- text rules

    /// <summary>The problems of one literal tip text: length, the label repeated, and words that the style does not allow.</summary>
    internal static IEnumerable<string> TextProblems(string tip, string label)
    {
        var words = tip.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        if (words < MinimumWords) yield return $"the tip has {words} words, the minimum is {MinimumWords}: \"{Clip(tip)}\"";
        else if (words > MaximumWords) yield return $"the tip has {words} words, the maximum is {MaximumWords}: \"{Clip(tip)}\"";
        var cleanLabel = Regex.Replace(label.Replace("_", ""), @"[^\p{L}\p{N}]+", " ").Trim();
        var cleanTip = Regex.Replace(tip, @"[^\p{L}\p{N}]+", " ").Trim();
        if (cleanLabel.Length > 0 && !label.Contains('{') && cleanTip.Equals(cleanLabel, StringComparison.OrdinalIgnoreCase))
            yield return $"the tip only repeats the label \"{Clip(label)}\"";
        foreach (var (pattern, use) in Banned)
            if (pattern.Match(tip) is { Success: true } m)
                yield return $"the tip uses \"{m.Value}\" (write: {use}): \"{Clip(tip)}\"";
    }

    private static string Clip(string text) => text.Length <= 70 ? text : text[..70] + "...";

    // ---------------------------------------------------------------------------------------------------------------- C#

    public static List<TooltipOffender> ScanCode(string? uiRoot = null)
    {
        uiRoot ??= UiRoot();
        var offenders = new List<TooltipOffender>();
        var kinds = string.Join("|", CodeKinds);
        var creation = new Regex(@"new\s+(?:[\w]+\.)*(?<kind>" + kinds + @")\s*(?:\([^()]*\))?\s*(?<brace>\{)?");
        foreach (var file in Files(uiRoot, "*.cs"))
        {
            var rel = Relative(uiRoot, file);
            if (rel.EndsWith(".g.cs", StringComparison.Ordinal) || rel.EndsWith(".g.i.cs", StringComparison.Ordinal)) continue;
            var text = File.ReadAllText(file);
            foreach (Match m in creation.Matches(text))
            {
                var body = m.Groups["brace"].Success ? Block(text, m.Groups["brace"].Index) : "";
                var statementEnd = text.IndexOf(';', m.Groups["brace"].Success ? m.Groups["brace"].Index + body.Length : m.Index + m.Length);
                var statement = statementEnd < 0 ? "" : text[m.Index..statementEnd];
                var line = text.Take(m.Index).Count(c => c == '\n') + 1;
                var variable = Regex.Match(text[Math.Max(0, m.Index - 120)..m.Index], @"(?:var|[\w.<>]+)\s+(?<v>\w+)\s*=\s*$|(?<v>\w+)\s*=\s*$");
                var hasTip = Regex.IsMatch(body, @"ToolTip\s*=") || Regex.IsMatch(statement, @"ToolTip");
                if (!hasTip && variable.Success)
                {
                    var v = Regex.Escape(variable.Groups["v"].Value);
                    var tail = text[(statementEnd < 0 ? m.Index : statementEnd)..];
                    hasTip = Regex.IsMatch(tail, $@"\b{v}\.ToolTip\s*=|SetToolTip\(\s*{v}\b|\b{v}\.SetBinding\(\s*(?:\w+\.)*ToolTipProperty|SetValue\(\s*(?:\w+\.)*ToolTipProperty");
                }
                if (hasTip) continue;
                var id = Regex.Match(body, @"(?:Content|Header|Text)\s*=\s*(?<t>""[^""]*"")").Groups["t"].Value.Trim('"');
                offenders.Add(new TooltipOffender(rel, line, "new " + m.Groups["kind"].Value, id, "a control created in code has no tip"));
            }
            foreach (Match m in Regex.Matches(text, @"\bToolTip\s*=\s*(?<s>\$?""(?:[^""\\]|\\.)*"")"))
            {
                var literal = m.Groups["s"].Value;
                var line = text.Take(m.Index).Count(c => c == '\n') + 1;
                var plain = !literal.StartsWith('$');
                // A binding in a XAML string of the code is runtime text: the view model supplies it.
                var content = literal.TrimStart('$').Trim('"').Replace("\\\"", "\"");
                if (plain && content.TrimStart().StartsWith('{')) continue;
                if (plain && content.Trim().Length == 0)
                    offenders.Add(new TooltipOffender(rel, line, "ToolTip =", "\"\"", "the tip text is empty"));
                else if (plain)
                    foreach (var problem in TextProblems(content, ""))
                        offenders.Add(new TooltipOffender(rel, line, "ToolTip =", Clip(content), problem));
                else
                    foreach (var (pattern, use) in Banned)
                        if (pattern.Match(content) is { Success: true } b)
                            offenders.Add(new TooltipOffender(rel, line, "ToolTip =", Clip(content), $"the tip uses \"{b.Value}\" (write: {use})"));
            }
        }
        return offenders;
    }

    /// <summary>The text of the braces that start at the index, with nesting and string literals.</summary>
    private static string Block(string text, int open)
    {
        var depth = 0;
        for (var i = open; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '"')
            {
                for (i++; i < text.Length && text[i] != '"'; i++) if (text[i] == '\\') i++;
                continue;
            }
            if (c == '{') depth++;
            else if (c == '}' && --depth == 0) return text[open..(i + 1)];
        }
        return text[open..];
    }
}
