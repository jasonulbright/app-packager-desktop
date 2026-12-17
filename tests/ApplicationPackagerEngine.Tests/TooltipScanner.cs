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
        "TabItem", "NavigationViewItem", "Expander", "CardExpander", "ListBoxItem"
    ];

    /// <summary>
    /// Kinds that the scan does not require a tip on, each with the reason. The test checks that every kind has a reason.
    /// </summary>
    internal static readonly Dictionary<string, string> ExemptKinds = new()
    {
        ["ComboBoxItem"] = "an option of a list; the tip of its ComboBox says what the choice sets, and the option text is the value",
        ["DataGridRow"] = "a row holds data; the cells and the buttons in it carry the tips",
        ["ProgressBar"] = "a busy or progress indicator; the text beside it states the step",
        ["ProgressRing"] = "a busy indicator; the text beside it states the step",
        ["SymbolIcon"] = "a decorative glyph; the text or the control next to it names the meaning",
        ["Ico"] = "a decorative glyph; the text or the control next to it names the meaning"
    };

    /// <summary>
    /// Templates whose parts are chrome of one control (its own template). A control inside any other template stands alone,
    /// for example the Menu button inside the template of the navigation view, and needs a tip.
    /// </summary>
    private static readonly HashSet<string> ChromeTemplateTargets =
    [
        "Button", "ToggleButton", "RepeatButton", "CheckBox", "RadioButton", "ComboBox", "ComboBoxItem", "TextBox", "PasswordBox", "DatePicker",
        "NumberBox", "AutoSuggestBox", "SplitButton", "DropDownButton", "ToggleSwitch", "Hyperlink", "MenuItem", "TreeViewItem", "ListBox", "ListView",
        "Slider", "TabItem", "TabControl", "NavigationViewItem", "Expander", "CardExpander", "ListBoxItem", "ScrollBar", "ScrollViewer", "Calendar",
        "CalendarItem", "CalendarDayButton", "CalendarButton", "DataGrid", "DataGridCell", "DataGridRow", "DataGridColumnHeader", "DataGridRowHeader",
        "GroupBox", "ProgressBar", "ToolTip", "ContextMenu", "Menu", "Thumb", "Track", "ScrollContentPresenter", "Popup", "ItemsControl", "ContentControl",
        "Label", "TextBlock", "Border", "ui:TextBox", "ui:Button", "ui:NumberBox", "ui:ToggleSwitch", "ui:CardExpander", "ui:SplitButton"
    ];

    private static readonly HashSet<string> ColumnKinds =
    [
        "DataGridTextColumn", "DataGridTemplateColumn", "DataGridCheckBoxColumn", "DataGridComboBoxColumn", "DataGridHyperlinkColumn"
    ];

    /// <summary>Controls that code-behind creates.</summary>
    private static readonly string[] CodeKinds =
    [
        "ListBoxItem", "ToggleButton", "RepeatButton", "RadioButton", "PasswordBox", "AutoSuggestBox", "SplitButton", "DropDownButton", "ToggleSwitch",
        "CardExpander", "NavigationViewItem", "TreeViewItem", "DatePicker", "NumberBox", "Hyperlink", "MenuItem", "CheckBox", "ComboBox", "TextBox",
        "ListBox", "ListView", "Expander", "TabItem", "Slider", "Button"
    ];

    /// <summary>Words the style of the product does not allow in a tip. Each pattern names the allowed word.</summary>
    private static readonly (Regex Pattern, string Use)[] Banned =
    [
        (new Regex(@"(?<!One |right-|double-)\bclick(s|ed|ing)?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), "select (right-click and double-click stay: LX-022)"),
        (new Regex(@"(?<!SQL Server |SQL |Windows )\b(?:login|log-in|logon)s?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), "sign in (LX-023; a SQL Server login or a Windows login is a noun of SQL Server)"),
        (new Regex(@"\b(?:un)?checked\b|\buncheck(?:s|ing)?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), "selected, select, clear (a check box is selected or cleared; Learn: ctrl-check-boxes)"),
        (new Regex(@"\blog(s|ged|ging)? (in|on|out|off)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), "sign in"),
        (new Regex(@"\bMECM\b|\bMCM\b|\bMEMCM\b|\bSCCM\b"), "ConfigMgr"),
        (new Regex(@"\be\.g\.|\bi\.e\.|\betc\.", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), "for example, and so on"),
        (new Regex(@"\b(simply|just|actually|basically|easily|please|obviously)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), "no filler"),
        (new Regex(@"(?<!per[- ])\bmachines?\b(?! installs?\b)(?! context)(?! scope)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), "device or endpoint"),
        (new Regex(@"\b(un)?tick(s|ed|ing)?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), "select"),
        (new Regex(@"\bpull(s|ed|ing)?\b(?!-distribution| distribution| DP)",RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), "download, get, read"),
        (new Regex(@"\b(?:ConfigMgr|Configuration Manager) Console\b"), "Configuration Manager console (lowercase console)"),
        (new Regex(@"\bConfigMgr\s+console\b", RegexOptions.CultureInvariant), "Configuration Manager console (LX-014: this is the Learn name of the console; ConfigMgr console is not one)"),
        (new Regex(@"!"), "no exclamation mark")
    ];

    /// <summary>
    /// Verbs in the base form. A tip speaks in the third person (Opens, Shows, Lists), so a tip that starts with one of these is an instruction.
    /// A tip states what the control does or what the value means; it does not give the reader an order. The list leaves out Select, Choose,
    /// Enter and Type: on an input control these name the action of the reader, and the third person is not a safe rewrite for them.
    /// A fragment that starts with "Select to" is still refused.
    /// </summary>
    private static readonly HashSet<string> ImperativeVerbs = new(StringComparer.OrdinalIgnoreCase)
    {
        "show", "open", "write", "convert", "add", "use", "set", "pick", "clear", "copy", "save", "run",
        "start", "stop", "close", "create", "edit", "remove", "delete", "leave", "check", "turn", "change", "list", "apply", "read",
        "keep", "skip", "include", "exclude", "make", "press", "drag", "tick", "mark", "hold", "wait", "see", "find", "search", "filter", "sort",
        "load", "refresh", "reset", "restore", "undo", "repeat", "try", "review", "plan", "promote", "replace", "merge", "rename", "download",
        "upload", "install", "uninstall", "sign", "test", "validate", "preview", "scan", "query", "compare", "import", "export", "expand",
        "collapse", "enable", "disable", "allow", "accept", "confirm", "cancel", "view", "display", "browse", "move", "reorder", "specify",
        "provide", "paste", "cut", "insert", "submit", "send", "stage", "publish", "deploy", "distribute", "redistribute", "update", "retry",
        "hit", "tap", "touch", "hover", "navigate", "toggle", "scroll", "ensure", "note", "avoid", "do", "don't", "be", "let", "unlock", "rerun", "reload",
        "right-click", "go", "look", "continue", "switch", "ask", "raise", "fill", "hide", "connect", "build", "get", "store", "block", "refuse", "offer", "track", "analyze", "untick", "uncheck", "unselect", "deselect",
        "request", "suggest", "reply", "supply", "embed", "report", "share", "notify", "inform", "recommend", "propose", "prompt", "bring", "give", "take", "put", "need", "require", "ignore", "resolve", "register"
    };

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
        /// <summary>Keyed styles by file: two files can use the same key for different styles (GridBase).</summary>
        public Dictionary<(string File, string Key), XElement> FileStyles { get; } = [];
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
                if (key is not null) { set.KeyedStyles[key] = e; set.FileStyles[(rel, key)] = e; }
                else if (e.Attribute("TargetType") is not null) set.ImplicitStyles.Add((rel, StyleTarget(e), e));
            }
        }
        return set;
    }

    private static bool IsToolTipSetter(XElement setter) =>
        setter.Name.LocalName == "Setter" && ((string?)setter.Attribute("Property")) is "ToolTip" or "ToolTipService.ToolTip" or "FrameworkElement.ToolTip";

    /// <summary>
    /// The tip values a style sets for the control in every state: the direct setters of the style, following BasedOn (a keyed style).
    /// A setter inside a trigger is not counted, because it applies only while the trigger holds.
    /// </summary>
    private static IEnumerable<(XElement Setter, string? Value)> StyleTips(XamlSet set, string file, XElement style, int depth = 0)
    {
        if (depth > 6) yield break;
        foreach (var setter in style.Elements().Where(IsToolTipSetter))
            yield return (setter, (string?)setter.Attribute("Value"));
        var basedOn = (string?)style.Attribute("BasedOn");
        if (basedOn is not null && KeyOf(basedOn) is { } key && LookupStyle(set, file, key) is { } parent)
            foreach (var t in StyleTips(set, file, parent, depth + 1)) yield return t;
    }

    private static string? KeyOf(string markup)
    {
        var m = Regex.Match(markup, @"^\{\s*(StaticResource|DynamicResource)\s+(?:ResourceKey=)?([^\s}]+)\s*\}$");
        return m.Success ? m.Groups[2].Value : null;
    }

    /// <summary>
    /// The text that a tip element shows. Dynamic is true when the element holds a binding that this scan cannot read.
    /// A StringFormat of such a binding is read as text, with {0} replaced by a word.
    /// </summary>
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
                    if (a.Value.StartsWith('{') && !a.Value.StartsWith("{}", StringComparison.Ordinal))
                    {
                        dynamic = true;
                        if (FormatOf(a.Value) is { } format) text.Append(format);
                    }
                    else text.Append(a.Value);
                }
                if (e.Name.LocalName is "Binding" or "MultiBinding" or "Run" && e.Attribute("Path") is not null) dynamic = true;
            }
        }
        return (dynamic, text.ToString());
    }

    /// <summary>The StringFormat text of a binding, with {0} replaced by a word, or null when the binding has no StringFormat.</summary>
    private static string? FormatOf(string binding)
    {
        var m = Regex.Match(binding, @"StringFormat=(?:\{\}(?<text>(?:[^{}]|\{\d\})*)|(?<text>(?:[^,{}]|\{\d\})*))");
        return m.Success ? Regex.Replace(m.Groups["text"].Value, @"\{\d\}", "Name") : null;
    }

    /// <summary>True when a tip element shows something: a text, a binding or a control that is not only a container or an empty text.</summary>
    private static bool ElementHasContent(XElement tip) =>
        tip.Descendants().Any(d =>
        {
            var n = d.Name.LocalName;
            if (n is "ToolTip" or "StackPanel" or "Grid" or "WrapPanel" or "DockPanel" or "Border" or "TextBlock.Inlines" or "Span") return false;
            if (n is "TextBlock" or "Label" or "ContentControl" or "ContentPresenter" or "Run")
            {
                foreach (var a in d.Attributes())
                    if (a.Name.LocalName is "Text" or "Content" && (a.Value.StartsWith('{') || a.Value.Trim().Length > 0)) return true;
                return d.Nodes().Any(x => x is XText { Value: var v } && v.Trim().Length > 0) || d.Elements().Any(c => c.Name.LocalName is not "TextBlock.Inlines");
            }
            return true;
        });

    /// <summary>The tip of one control: null when the control has none; otherwise how the tip reads.</summary>
    private sealed record Tip(string? Literal, string? Problem, bool Bound = false);

    /// <summary>
    /// Finds the tip of a control. A local value (an attribute or an element) wins over every style at run time, so a local value that is empty
    /// is a fault even when a style also sets a tip.
    /// </summary>
    private static Tip? FindTip(XamlSet set, string file, XElement control)
    {
        var local = new List<Tip>();
        foreach (var a in control.Attributes().Where(a => a.Name.NamespaceName == "" && a.Name.LocalName is "ToolTip" or "ToolTipService.ToolTip"))
            local.Add(EvaluateValue(set, a.Value));
        foreach (var child in control.Elements())
        {
            var n = child.Name.LocalName;
            if (!n.EndsWith(".ToolTip", StringComparison.Ordinal) && n != "ToolTipService.ToolTip") continue;
            var (dynamic, text) = ElementText(child);
            local.Add(dynamic ? new Tip(null, ElementBindingProblem, true)
                : text.Trim().Length > 0 ? new Tip(Normalize(text), null)
                : ElementHasContent(child) ? new Tip(null, null)
                : new Tip(null, "the tip element is empty"));
        }
        // The local value wins: a tip that is empty, x:Null or missing a resource on the control is not rescued by a style.
        if (local.Count > 0) return local.FirstOrDefault(t => t.Problem is not null) ?? local[0];

        // A style that sets a tip: the Style attribute, a Style child, or the implicit style that applies to the control here.
        var styles = new List<XElement>();
        if ((string?)control.Attribute("Style") is { } styleRef && KeyOf(styleRef) is { } styleKey && LookupStyle(set, file, styleKey) is { } keyed) styles.Add(keyed);
        foreach (var child in control.Elements().Where(c => c.Name.LocalName.EndsWith(".Style", StringComparison.Ordinal)))
            styles.AddRange(child.Elements().Where(e => e.Name.LocalName == "Style"));
        if (control.Attribute("Style") is null && !styles.Any())
            foreach (var (styleFile, target, style) in set.ImplicitStyles)
                if (target == control.Name.LocalName && ImplicitStyleApplies(styleFile, style, control, file)) styles.Add(style);
        var tips = new List<Tip>();
        foreach (var style in styles)
            foreach (var (setter, value) in StyleTips(set, file, style))
                tips.Add(value is not null ? EvaluateValue(set, value) : EvaluateSetterElement(setter));
        if (tips.Count == 0) return null;
        return tips.FirstOrDefault(t => t.Problem is null) ?? tips[0];
    }

    /// <summary>
    /// An implicit style applies to a control when it sits in the resources of the app (App.xaml and Views/Styles) or in the resources of
    /// an element that holds the control. A style in another part of the same file does not apply.
    /// </summary>
    private static bool ImplicitStyleApplies(string styleFile, XElement style, XElement control, string controlFile)
    {
        if (styleFile == "App.xaml" || styleFile.StartsWith("Views/Styles/", StringComparison.Ordinal)) return true;
        if (styleFile != controlFile) return false;
        var owner = style.Parent;
        while (owner is not null && (owner.Name.LocalName == "ResourceDictionary" || owner.Name.LocalName.EndsWith(".Resources", StringComparison.Ordinal))) owner = owner.Parent;
        return owner is not null && (owner == control || control.Ancestors().Contains(owner));
    }

    /// <summary>An element tip with a binding is refused: the style trigger reads the content once and does not read it again when the bound text changes, so the tip can stay hidden. Bind the tip itself with TipText.</summary>
    internal const string ElementBindingProblem = "the tip is an element that holds a binding; bind the tip itself: ToolTip=\"{Binding X, Converter={StaticResource TipText}, ConverterParameter='default', FallbackValue='default'}\"";

    private static Tip EvaluateSetterElement(XElement setter)
    {
        var value = setter.Elements().FirstOrDefault(e => e.Name.LocalName.EndsWith(".Value", StringComparison.Ordinal));
        if (value is null) return new Tip(null, "the setter has no value");
        var (dynamic, text) = ElementText(value);
        if (dynamic) return new Tip(null, ElementBindingProblem, true);
        return text.Trim().Length > 0 ? new Tip(Normalize(text), null) : ElementHasContent(value) ? new Tip(null, null) : new Tip(null, "the tip element is empty");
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
                case "Binding" or "MultiBinding":
                    // Run-time text. WPF shows no tip for null and the style hides an empty one, so the binding needs a default text:
                    // Converter={StaticResource TipText} with ConverterParameter. The default is read as the literal tip.
                    var parameter = Regex.Match(raw, @"ConverterParameter=(?:'(?<q>(?:[^']|\\')*)'|(?<p>[^,}]+))");
                    var usesConverter = Regex.IsMatch(raw, @"Converter=\{\s*StaticResource\s+TipText\s*\}");
                    if (!usesConverter || !parameter.Success)
                        return new Tip(null, "a tip bound to run-time text needs a default: add Converter={StaticResource TipText} and ConverterParameter='the default tip'", true);
                    var text2 = (parameter.Groups["q"].Success ? parameter.Groups["q"].Value : parameter.Groups["p"].Value).Trim();
                    var halves = Normalize(text2).Split('|', 2);
                    var emptyProblem = halves.Length > 1 ? TextProblems(halves[1], "").FirstOrDefault() : null;
                    // A format needs a text for the empty value, or the converter writes "this value" into the tip.
                    if (halves[0].Contains("{0}") && halves.Length == 1)
                        emptyProblem ??= "the tip has a {0} format and no text for an empty value: add \"|text when empty\" to the ConverterParameter";
                    // A binding path that cannot resolve (SelectedProfile is null) skips the converter. FallbackValue carries the default text then.
                    var expected = halves.Length > 1 ? halves[1] : halves[0];
                    var fallback = Regex.Match(raw, @"FallbackValue=(?:'(?<q>(?:[^']|\\')*)'|(?<p>[^,}]+))");
                    var fallbackText = fallback.Success ? Normalize(fallback.Groups["q"].Success ? fallback.Groups["q"].Value : fallback.Groups["p"].Value) : null;
                    if (raw.TrimStart('{').TrimStart().StartsWith("Binding", StringComparison.Ordinal) && fallbackText != expected)
                        emptyProblem ??= "the tip binding has no FallbackValue equal to its default text; a path that cannot resolve shows no tip: add FallbackValue='" + Clip(expected) + "'";
                    return new Tip(Regex.Replace(halves[0], @"\{0\}", "Name"), emptyProblem, true);
                default:
                    // TemplateBinding and other extensions read their text at run time.
                    return new Tip(null, null, true);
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

    /// <summary>
    /// True when the element is a part of the template of one control (chrome). A control inside the template of a container, such as the
    /// Menu button in the template of the navigation view, stands alone and is scanned.
    /// </summary>
    private static bool InChromeTemplate(XElement e)
    {
        var template = e.Ancestors().FirstOrDefault(a => a.Name.LocalName == "ControlTemplate");
        if (template is null) return false;
        var target = Local((string?)template.Attribute("TargetType") ?? "");
        if (target.Length == 0)
        {
            var style = template.Ancestors().FirstOrDefault(a => a.Name.LocalName == "Style");
            target = style is null ? "" : StyleTarget(style);
        }
        return target.Length == 0 || ChromeTemplateTargets.Contains(target);
    }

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
                if (ColumnKinds.Contains(kind) && !InChromeTemplate(e)) { CheckHeaderBase(set, file, e, offenders); CheckColumn(set, file, e, offenders); continue; }
                if (InChromeTemplate(e) && HasOwnTip(e))
                {
                    // A tip inside the template of a control (a part of its chrome): the kind rules do not apply, the text rules do.
                    var chrome = FindTip(set, file, e);
                    if (chrome?.Literal is not null)
                        foreach (var problem in TextProblems(chrome.Literal, LabelOf(e)))
                            offenders.Add(new TooltipOffender(file, Line(e), kind, IdOf(e), problem));
                    continue;
                }
                if (!ControlKinds.Contains(kind) && !InChromeTemplate(e) && HasOwnTip(e))
                {
                    // A tip on a splitter, a text, a border or any other element: not required, but when it is there it follows the same text rules.
                    var own = FindTip(set, file, e);
                    // A tip that binds data (a path, a status) is a value, not wording: only a literal text is read here.
                    if (own?.Literal is not null)
                        foreach (var problem in TextProblems(own.Literal, LabelOf(e)).Concat(InputWordProblems(kind, own.Literal)).Concat(ValueControlProblems(kind, own.Literal)))
                            offenders.Add(new TooltipOffender(file, Line(e), kind, IdOf(e), problem));
                    continue;
                }
                if (!ControlKinds.Contains(kind) || InChromeTemplate(e)) continue;
                scanned++;
                var tip = FindTip(set, file, e);
                if (tip is null)
                    offenders.Add(new TooltipOffender(file, Line(e), kind, IdOf(e), "no tip"));
                else if (tip.Problem is not null)
                    offenders.Add(new TooltipOffender(file, Line(e), kind, IdOf(e), tip.Problem));
                else if (tip.Literal is not null)
                    foreach (var problem in TextProblems(tip.Literal, LabelOf(e)).Concat(InputWordProblems(kind, tip.Literal)).Concat(ValueControlProblems(kind, tip.Literal)))
                        offenders.Add(new TooltipOffender(file, Line(e), kind, IdOf(e), problem));
            }
        }
        return (offenders, scanned);
    }

    /// <summary>True when the element sets a tip itself: the ToolTip attribute, a ToolTip property element or ToolTipService.ToolTip. Style setters are not elements of this kind.</summary>
    private static bool HasOwnTip(XElement e)
    {
        var name = e.Name.LocalName;
        if (name is "Setter" or "Style" or "ToolTip" or "Trigger" or "DataTrigger" or "EventSetter") return false;
        return e.Attribute("ToolTip") is not null || e.Attribute("ToolTipService.ToolTip") is not null
            || e.Elements().Any(c => c.Name.LocalName.EndsWith(".ToolTip", StringComparison.Ordinal) || c.Name.LocalName == name + ".ToolTip");
    }

    /// <summary>The keys of the styles that a style is based on, in order, following BasedOn.</summary>
    private static List<string> BasedOnChain(XamlSet set, string file, XElement style)
    {
        var keys = new List<string>();
        for (var current = style; current is not null && keys.Count < 8;)
        {
            var key = (string?)current.Attribute("BasedOn") is { } b ? KeyOf(b) : null;
            if (key is null) break;
            keys.Add(key);
            current = LookupStyle(set, file, key);
        }
        return keys;
    }

    /// <summary>The style with the key: the one of the same file first, then the one of the app.</summary>
    private static XElement? LookupStyle(XamlSet set, string file, string key) =>
        set.FileStyles.GetValueOrDefault((file, key)) ?? set.KeyedStyles.GetValueOrDefault(key);

    /// <summary>The key of the column header style that a grid uses: its attribute, or the setter of its style or of the styles that it is based on.</summary>
    private static string? GridHeaderKey(XamlSet set, string file, XElement grid)
    {
        if (Attr(grid, "ColumnHeaderStyle") is { } direct && KeyOf(direct) is { } key) return key;
        if (Attr(grid, "Style") is not { } styleRef || KeyOf(styleRef) is not { } styleKey) return null;
        for (var depth = 0; depth < 8 && LookupStyle(set, file, styleKey) is { } style; depth++)
        {
            var setter = style.Elements().FirstOrDefault(e => e.Name.LocalName == "Setter" && Attr(e, "Property") == "ColumnHeaderStyle");
            if (setter is not null && Attr(setter, "Value") is { } value && KeyOf(value) is { } found) return found;
            if (Attr(style, "BasedOn") is not { } b || KeyOf(b) is not { } parent) return null;
            styleKey = parent;
        }
        return null;
    }

    /// <summary>
    /// A column HeaderStyle replaces the header style of the grid. It must be based on that style, or the header loses its height, its font and
    /// its template (on a Mk.Grid grid the style is Mk.GridHeader).
    /// </summary>
    private static void CheckHeaderBase(XamlSet set, string file, XElement column, List<TooltipOffender> offenders)
    {
        var styles = column.Elements().Where(c => c.Name.LocalName.EndsWith(".HeaderStyle", StringComparison.Ordinal))
            .SelectMany(c => c.Elements().Where(e => e.Name.LocalName == "Style")).ToList();
        if (styles.Count == 0) return;
        var grid = column.Ancestors().FirstOrDefault(a => a.Name.LocalName == "DataGrid");
        var required = grid is null ? null : GridHeaderKey(set, file, grid);
        var id = Attr(column, "Header") is { Length: > 0 } h ? h : "(no header)";
        foreach (var style in styles)
        {
            var chain = BasedOnChain(set, file, style);
            if (chain.Count == 0) offenders.Add(new TooltipOffender(file, Line(column), "ColumnHeaderStyle", id, "the header style has no BasedOn, so it replaces the header style of the grid"));
            else if (required is not null && !chain.Contains(required))
                offenders.Add(new TooltipOffender(file, Line(column), "ColumnHeaderStyle", id, $"the header style is not based on {required}, the header style of its grid"));
        }
    }

    /// <summary>A column header needs a tip when it is not self-describing: an empty or glyph-only header, or one with an acronym.</summary>
    private static void CheckColumn(XamlSet set, string file, XElement column, List<TooltipOffender> offenders)
    {
        var header = Attr(column, "Header");
        if (header is null) return;
        if (header.StartsWith('{')) return;
        var needed = NeedsHeaderTip(header);
        var styles = new List<XElement>();
        if (Attr(column, "HeaderStyle") is { } r && KeyOf(r) is { } key && LookupStyle(set, file, key) is { } keyed) styles.Add(keyed);
        foreach (var child in column.Elements().Where(c => c.Name.LocalName.EndsWith(".HeaderStyle", StringComparison.Ordinal)))
            styles.AddRange(child.Elements().Where(e => e.Name.LocalName == "Style"));
        var tips = styles.SelectMany(s => StyleTips(set, file, s)).Select(t => t.Value is not null ? EvaluateValue(set, t.Value) : EvaluateSetterElement(t.Setter)).ToList();
        var id = header.Length == 0 ? "(no header)" : header;
        if (tips.Count == 0) { if (needed) offenders.Add(new TooltipOffender(file, Line(column), "ColumnHeader", id, "no tip on a header that is an acronym or a symbol")); }
        else if (tips.FirstOrDefault(t => t.Problem is null) is null) offenders.Add(new TooltipOffender(file, Line(column), "ColumnHeader", id, tips[0].Problem!));
        else if (tips.FirstOrDefault(t => t.Literal is not null) is { } literal)
            foreach (var problem in TextProblems(literal.Literal!, header).Concat(InputWordProblems("ColumnHeader", literal.Literal!)).Concat(ValueControlProblems("ColumnHeader", literal.Literal!)))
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
    internal static IEnumerable<string> TextProblems(string tip, string label, bool checkLength = true)
    {
        var words = tip.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        if (!checkLength && words > MaximumWords) yield return $"the tip text has {words} words, the maximum is {MaximumWords}: \"{Clip(tip)}\"";
        if (checkLength && words < MinimumWords) yield return $"the tip has {words} words, the minimum is {MinimumWords}: \"{Clip(tip)}\"";
        else if (checkLength && words > MaximumWords) yield return $"the tip has {words} words, the maximum is {MaximumWords}: \"{Clip(tip)}\"";
        if (Regex.IsMatch(tip.TrimStart(), @"^(?:Select|Choose|Enter)\s+to\b|^Double-select\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            yield return $"the tip is a fragment or an instruction (\"Select to ...\", \"Double-select\"): state what the control does: \"{Clip(tip)}\"";
        foreach (var problem in WordFormProblems(tip)) yield return problem;
        var cleanLabel = Regex.Replace(label.Replace("_", ""), @"[^\p{L}\p{N}]+", " ").Trim();
        var cleanTip = Regex.Replace(tip, @"[^\p{L}\p{N}]+", " ").Trim();
        if (cleanLabel.Length > 0 && !label.Contains('{') && cleanTip.Equals(cleanLabel, StringComparison.OrdinalIgnoreCase))
            yield return $"the tip only repeats the label \"{Clip(label)}\"";
        foreach (var (pattern, use) in Banned)
            if (pattern.Match(tip) is { Success: true } m)
                yield return $"the tip uses \"{m.Value}\" (write: {use}): \"{Clip(tip)}\"";
    }

    /// <summary>
    /// First words that are function words (article, preposition, conjunction, quantifier), so a determiner after them is normal ("The name of ...", "For the ...").
    /// Any other first word that does not end in s is a noun, a name, a number or an adjective only when no verb list holds it and no determiner follows it.
    /// </summary>
    internal static readonly HashSet<string> FunctionWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "The", "A", "An", "One", "No", "To", "For", "At", "With", "When", "Where", "What", "Off", "On", "In", "If", "After", "Before", "Until",
        "By", "From", "Of", "Each", "Every", "All", "Any", "Your", "Its", "This", "That", "These", "Those", "You", "Only", "Both"
    };

    /// <summary>
    /// Nouns and adjectives that start a tip about a value and are not an instruction. A first word that does not end in s has no third-person form, so it is refused unless it is a function
    /// word, an input word, an acronym, a name with a capital inside (ConfigMgr, HttpRegex), a participle or an adverb (-ed, -est, -ly), a gerund of six letters or more, or a word in this list.
    /// A new noun start needs a new entry here: the test file says so, and an unknown word never passes as a noun.
    /// </summary>
    internal static readonly HashSet<string> AllowedNouns = new(StringComparer.OrdinalIgnoreCase)
    {
        "Computer", "Ctrl", "Current", "Percentage", "Date", "Default", "Deployment", "Detection", "Distribution", "Exact", "Folder", "Host", "ID", "Machine", "Maximum", "Minimum", "Name", "Native",
        "Off", "Optional", "Position", "Publisher", "Registry", "Resource", "Result", "Silent", "Site", "Size", "Supersedence", "System", "Unique", "Version",
        "Time", "Port", "Number", "Tenant", "Server", "Label", "Days", "Icon", "Taken", "Latest", "Local", "Count", "Path", "Value", "Status", "Level", "Source", "Text", "Title", "Type", "Mode"
    };

    private static bool IsAcceptedNounStart(string first) =>
        FunctionWords.Contains(first) || AllowedNouns.Contains(first)
        || (first.Length >= 2 && first.All(c => !char.IsLower(c)))
        || first.Skip(1).Any(c => char.IsUpper(c) || char.IsDigit(c))
        || ParticipleOrAdverb.Contains(first);

    /// <summary>
    /// Participles, adverbs and a gerund that start a tip about a value ("Locally saved ...", "Used when ..."). A word that only ends in ed, est, ly or ing is no proof of a noun:
    /// Request, Suggest, Reply, Supply, Embed and Report all end that way and are verbs. Each word is listed on purpose.
    /// </summary>
    internal static readonly HashSet<string> ParticipleOrAdverb = new(StringComparer.OrdinalIgnoreCase)
    {
        "Used", "Saved", "Installed", "Selected", "Required", "Optional", "Enabled", "Disabled", "Existing", "Pending", "Running", "Remaining", "Locally", "Automatically",
        "Estimated", "Shipped", "Sealed", "Versioned", "Generated", "Shortened", "Declined", "Comma-separated", "Cleared", "Saving", "Newest", "Latest", "Highest", "Lowest", "Smallest", "Largest", "Earliest", "Oldest", "Newly", "Only", "Currently", "Previously", "Manually", "Silently"
    };

    /// <summary>The action words of an input control. A control that takes input may start with one of them; no other control may (InputWordProblems).</summary>
    internal static readonly HashSet<string> InputWords = new(StringComparer.OrdinalIgnoreCase) { "Select", "Enter", "Choose", "Type" };

    /// <summary>The kinds that take input. Select, Enter, Choose and Type name the action of the reader there.</summary>
    internal static readonly HashSet<string> InputKinds = new(StringComparer.Ordinal) { "TextBox", "ComboBox", "DatePicker", "NumberBox", "ListBox", "PasswordBox" };

    /// <summary>Words after a first word that show the first word is a verb in the base form ("Reveal the column", "Hide it", "Reload them").</summary>
    private static readonly HashSet<string> Determiners = new(StringComparer.OrdinalIgnoreCase)
    {
        "the", "a", "an", "this", "these", "those", "its", "it", "them", "each", "every", "all", "any", "your", "their", "both", "nothing"
    };

    /// <summary>Verbs that end in "ss" or "us" and give an order when a tip starts with one of them ("Bypass the prompt", "Pass /qn to the MSI"). A noun that ends in ss (Progress of, Access token, Address of) is no order.</summary>
    private static readonly HashSet<string> SsVerbs = new(StringComparer.OrdinalIgnoreCase) { "bypass", "dismiss", "focus", "process", "access", "compress", "address", "pass", "discuss", "press", "assess", "suppress", "express", "miss", "possess", "impress" };

    /// <summary>A second word after which the ss word is a noun ("Access token", "Access level", "Process of").</summary>
    private static readonly HashSet<string> SsNounFollowers = new(StringComparer.OrdinalIgnoreCase) { "of", "token", "tokens", "level", "rights", "control", "point", "denied", "key", "list", "mode", "time", "id", "name", "type" };

    private static bool IsSFormImperative(string word, string? second = null) =>
        SsVerbs.Contains(word) && !(second is not null && SsNounFollowers.Contains(second));

    /// <summary>Third-person verbs that describe what a value or a list IS or HOLDS. A text box, a list or a column may start with one of these (or with a noun).</summary>
    private static readonly HashSet<string> DescriptiveVerbs = new(StringComparer.OrdinalIgnoreCase) { "shows", "holds", "lists", "sets", "names", "gives", "counts", "marks" };

    /// <summary>True when the word is a known verb in the third person: the stem (Queries to query, Pastes to paste, Installs to install) is in BaseVerbs.</summary>
    private static bool IsVerbForm(string word)
    {
        var w = word.ToLowerInvariant();
        if (!w.EndsWith('s')) return false;
        var stems = new List<string> { w[..^1] };
        if (w.EndsWith("es", StringComparison.Ordinal)) stems.Add(w[..^2]);
        if (w.EndsWith("ies", StringComparison.Ordinal)) stems.Add(w[..^3] + "y");
        return stems.Any(BaseVerbs.Contains);
    }

    /// <summary>Nouns that name a property of an object. A verb in s followed by one of them and "of" ("Installs the date of ...") is a noun phrase with a false verb.</summary>
    private static readonly HashSet<string> PropertyNouns = new(StringComparer.OrdinalIgnoreCase)
    {
        "id", "ids", "name", "names", "date", "time", "path", "location", "command", "version", "size", "count", "number", "value", "text", "type", "state",
        "status", "label", "key", "code", "url", "title", "description", "result", "results", "list", "flag", "mode", "level", "order", "length", "age"
    };

    /// <summary>Verbs in s that are also a plural noun (an install, a query, an update). "Installs the date of ..." reads as a noun phrase: the tip never says what the control does. Opens, Copies, Closes and Reads have no such noun, so "Copies the name of the entry" is a sentence.</summary>
    private static readonly HashSet<string> NounVerbs = new(StringComparer.OrdinalIgnoreCase)
    {
        "installs", "uninstalls", "queries", "updates", "views", "displays", "exports", "imports", "checks", "scans", "plans", "reviews", "tests", "searches",
        "filters", "sorts", "requests", "runs", "starts", "stops", "edits", "links", "marks", "changes", "uses", "sets", "lists", "returns", "looks", "finds"
    };

    /// <summary>Base verbs that are also common nouns ("the name and query", "the ring and run folders"): "and query" does not join two verbs.</summary>
    private static readonly HashSet<string> NounLikeBaseVerbs = new(StringComparer.OrdinalIgnoreCase)
    {
        "query", "filter", "view", "display", "search", "sort", "test", "plan", "set", "check", "review", "scan", "import", "export", "update", "list", "mark",
        "change", "edit", "run", "start", "stop", "use", "request", "install", "link", "return", "look", "find", "name", "copy", "load", "reset", "sign",
        "report", "share", "reply", "supply", "prompt", "suggest", "need", "register"
    };

    /// <summary>
    /// Words that make the "and" verb an infinitive or an instruction: "to see and edit", "You can validate and preview". "then" is no marker: a base verb after it is a bare
    /// imperative ("Saves the list, then reload and sort it"), and only a modal in front of it ("can then validate and preview", ModalsAfterMarker) makes it an infinitive.
    /// </summary>
    private static readonly HashSet<string> InfinitiveMarkers = new(StringComparer.OrdinalIgnoreCase) { "to", "can", "may", "will", "must", "should", "you", "or", "if", "when", "until", "so", "that", "which" };

    /// <summary>The modal words after "you", "then" or "that" ("you can validate and preview", "that will save and close").</summary>
    private static readonly HashSet<string> ModalsAfterMarker = new(StringComparer.OrdinalIgnoreCase) { "can", "may", "will", "must", "should", "then", "also", "always", "never" };

    /// <summary>Words after which "of" is a quantity ("Removes all of the rows"), so the first word is a real verb.</summary>
    private static readonly HashSet<string> Quantities = new(StringComparer.OrdinalIgnoreCase) { "all", "one", "each", "none", "some", "any", "both", "most", "many", "half", "part", "either", "neither", "every" };

    /// <summary>
    /// The word form of a tip. The tip speaks in the third person. Rule 6 of the header of TooltipRuleTests:
    /// (a) the first word ends in s (Shows, Opens, Removes) and not in ss (Pass, Bypass, Dismiss, Access) and is not Focus; or it is a function word
    ///     (The, For, When ...); or it is a noun, a name, a number or an adjective. A first word that is not a function word and does not end in s is
    ///     refused when it is in the verb lists (ImperativeVerbs, BaseVerbs) or when a determiner follows it ("Reveal the column", "Hide it"). The
    ///     action words Select, Enter, Choose and Type are not refused here; InputWordProblems allows them on an input control only;
    /// (b) a verb in s (not Shows, Holds, Lists, Sets, Names, Gives, Counts, Marks) with "of" as the second or third word ("Queries ID of the saved query"),
    ///     or with "the" or "a", a property noun and "of" ("Installs the date of the application") is a noun phrase with a false verb; "all of", "one of"
    ///     and "each of" are quantities and pass: describe the value with Shows, Holds, Lists, Sets or Names;
    /// (c) in every sentence, "and" does not join a base verb with what follows it ("Saves the list and reload it", "Closes it and write nothing"), unless
    ///     "to", "of" or "for" follows the verb ("the name and filter of the rule").
    /// The kind of the control adds ValueControlProblems and InputWordProblems.
    /// </summary>
    internal static IEnumerable<string> WordFormProblems(string tip)
    {
        var text = tip.TrimStart();
        var words = Regex.Matches(text, @"[\p{L}\p{N}][\p{L}\p{N}\-]*").Select(m => m.Value).ToList();
        var first = Regex.Match(text, @"^[\p{L}][\p{L}\-]*").Value;
        if (first.Length == 0 || words.Count < 2) yield break;
        var plural = first.EndsWith("s", StringComparison.OrdinalIgnoreCase);
        if (IsSFormImperative(first, words[1]))
            yield return $"the tip starts with \"{first}\", an instruction that ends in s: write the third person (Passes, Bypasses, Dismisses, Focuses): \"{Clip(tip)}\"";
        else if (!plural && ImperativeVerbs.Contains(first))
            yield return $"the tip starts with the instruction \"{first}\": write the third person, \"{first}s ...\": \"{Clip(tip)}\"";
        else if (!plural && !InputWords.Contains(first))
        {
            // A word with a colon after it (HttpRegex: a regular expression) and a gerund (Saving the settings ...) are no instruction. A determiner after the first word only flags: it never makes a word pass.
            var determinerFollows = Regex.IsMatch(text, @"^[\p{L}\p{N}\-]+\s+(?:" + string.Join("|", Determiners) + @")\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (BaseVerbs.Contains(first) || !IsAcceptedNounStart(first) || (determinerFollows && !FunctionWords.Contains(first) && !first.EndsWith("ing", StringComparison.OrdinalIgnoreCase)))
                yield return $"the tip starts with \"{first}\", which has no third-person form and is no noun of the list: write what the control does in the third person (Opens, Shows, Hides ...), or start with a noun: \"{Clip(tip)}\"";
        }
        if (plural && IsVerbForm(first) && !DescriptiveVerbs.Contains(first))
        {
            var quantity = Quantities.Contains(words[1]);
            var direct = words[1].Equals("of", StringComparison.OrdinalIgnoreCase) || (words.Count > 2 && words[2].Equals("of", StringComparison.OrdinalIgnoreCase) && !quantity && !Determiners.Contains(words[1]));
            var withDeterminer = words.Count > 3 && NounVerbs.Contains(first) && (words[1].Equals("the", StringComparison.OrdinalIgnoreCase) || words[1].Equals("a", StringComparison.OrdinalIgnoreCase))
                && PropertyNouns.Contains(words[2]) && words[3].Equals("of", StringComparison.OrdinalIgnoreCase);
            if (direct || withDeterminer)
                yield return $"the tip starts with \"{first}\" and then a property and \"of\": the first word is a noun here, not a verb. Describe the value with Shows, Holds, Lists, Sets or Names: \"{Clip(tip)}\"";
        }
        foreach (var sentence in Regex.Split(text, @"(?<=[.!?])\s+"))
        {
            // Only a sentence that opens with a third-person verb (Saves, Closes, Opens) can join a base verb to it by mistake. A sentence that opens with Select or another instruction, or with a noun, has its own grammar.
            var opener = Regex.Match(sentence, @"^[\p{L}][\p{L}\-]*").Value;
            if (!(opener.EndsWith('s') && opener.Any(char.IsLower) && !SsVerbs.Contains(opener) && !InputWords.Contains(opener))) continue;
            // "then" followed by a base verb is a bare instruction ("Saves the list, then reload it", "Saves the list, then quickly reload it"): up to two adverbs stand between. Only a modal in front ("so that you can then reload it") excuses it.
            foreach (Match later in Regex.Matches(sentence, @"(?<before>\b[A-Za-z]+)?\s*\bthen\s+(?:(?:[a-z]+ly|also|again|now|first|always|never|not)\s+){0,2}(?<v>[a-z]+)\b"))
                if (BaseVerbs.Contains(later.Groups["v"].Value) && !NounLikeBaseVerbs.Contains(later.Groups["v"].Value)
                    && !ModalsAfterMarker.Contains(later.Groups["before"].Value) && !InfinitiveMarkers.Contains(later.Groups["before"].Value))
                    yield return $"the tip joins a base verb to a third-person verb with \"then {later.Groups["v"].Value}\": write \"{later.Groups["v"].Value}s\": \"{Clip(tip)}\"";
            var mixed = Regex.Match(sentence, @"\band\s+(?<v>[a-z]+)\b(?:\s+(?<next>[A-Za-z]+))?");
            while (mixed.Success)
            {
                var next = mixed.Groups["next"].Value;
                // Only the clause of "and" counts (after the last comma, semicolon or colon), and only a marker that a base verb follows excuses it: "to filter the list and sort it" has two infinitives,
                // "to disk and reload it" has a noun after "to", and "or path and reload it" has a noun after "or".
                var before = sentence[..mixed.Index];
                var clause = before[(before.LastIndexOfAny([',', ';', ':']) + 1)..];
                var infinitive = Regex.Matches(clause, @"\b(?<m>[A-Za-z]+)(?=\s+(?<n>[A-Za-z]+)\b)").Any(p => InfinitiveMarkers.Contains(p.Groups["m"].Value) && BaseVerbs.Contains(p.Groups["n"].Value))
                    || Regex.Matches(clause, @"\b(?<m>[A-Za-z]+)(?=\s+(?<n>[A-Za-z]+)\s+(?<v>[A-Za-z]+)\b)").Any(p => InfinitiveMarkers.Contains(p.Groups["m"].Value) && ModalsAfterMarker.Contains(p.Groups["n"].Value) && BaseVerbs.Contains(p.Groups["v"].Value));
                // A capitalized word in front of "and" in the middle of the sentence is the name of an entry ("the menu with Save and open in Workbench"), not a verb.
                var lastWord = Regex.Match(before, @"([A-Za-z]+)\s*$").Groups[1].Value;
                var isName = lastWord.Length > 0 && char.IsUpper(lastWord[0]) && Regex.Matches(before, @"[A-Za-z]+").Count > 1 && !lastWord.Equals(opener, StringComparison.Ordinal);
                if (!infinitive && !isName && BaseVerbs.Contains(mixed.Groups["v"].Value) && !NounLikeBaseVerbs.Contains(mixed.Groups["v"].Value) && !(next is "to" or "of" or "for"))
                    yield return $"the tip joins a base verb to a third-person verb with \"and {mixed.Groups["v"].Value}\": write \"{mixed.Groups["v"].Value}s\": \"{Clip(tip)}\"";
                mixed = mixed.NextMatch();
            }
        }
    }

    /// <summary>
    /// Select, Enter, Choose and Type name the action of the reader. Only a control that takes input (InputKinds) may start with one of them. A button, a menu item,
    /// a header, a text and a string in code states what the control does instead ("Opens the folder picker ...", "Shows ..."). The kind is null for a string in code.
    /// </summary>
    internal static IEnumerable<string> InputWordProblems(string? kind, string tip)
    {
        var first = Regex.Match(tip.TrimStart(), @"^[\p{L}][\p{L}\-]*").Value;
        if (InputWords.Contains(first) && (kind is null || !InputKinds.Contains(kind)))
            yield return $"the tip of {(kind is null ? "a string in code" : "a " + kind)} starts with \"{first}\", which only a control that takes input may use (TextBox, ComboBox, DatePicker, NumberBox, ListBox, PasswordBox): write what the control does: \"{Clip(tip)}\"";
    }

    private static readonly HashSet<string> ValueKinds = new(StringComparer.Ordinal) { "TextBox", "PasswordBox", "NumberBox", "ListBox", "ListView", "ColumnHeader", "ComboBox" };

    /// <summary>Verbs that may start the tip of a text box, a list or a column: they say what the control shows or holds, or what the text in it does to a list.</summary>
    private static readonly HashSet<string> ValueVerbs = new(StringComparer.OrdinalIgnoreCase) { "shows", "holds", "lists", "sets", "names", "gives", "counts", "filters", "searches", "narrows", "limits", "chooses", "selects", "picks", "sorts", "switches" };

    /// <summary>
    /// A text box, a list and a column hold or show a value. Its tip starts with a descriptive verb (Shows, Holds, Lists, Sets, Names, Gives, Counts, Filters,
    /// Searches, Narrows, Limits) or with a noun, or with Select or Enter. A verb such as "Edits", "Pastes" or "Installs" names what a button does, and on a
    /// value control it is a false verb.
    /// </summary>
    internal static IEnumerable<string> ValueControlProblems(string kind, string tip)
    {
        if (!ValueKinds.Contains(kind)) yield break;
        var first = Regex.Match(tip.TrimStart(), @"^[\p{L}][\p{L}\-]*").Value;
        if (kind == "ComboBox" && (first.Equals("Shows", StringComparison.OrdinalIgnoreCase) || first.Equals("Holds", StringComparison.OrdinalIgnoreCase)))
            yield return $"the tip of a ComboBox starts with \"{first}\": a list that the user selects from sets or chooses a value, so write Sets, Chooses or Lists: \"{Clip(tip)}\"";
        if (IsVerbForm(first) && !ValueVerbs.Contains(first))
            yield return $"the tip of a {(kind == "ColumnHeader" ? "column header" : kind)} starts with \"{first}\", the action word of a button: start with Shows, Holds, Lists, Sets or Names, or with a noun: \"{Clip(tip)}\"";
    }

    private static readonly HashSet<string> BaseVerbs = new(ImperativeVerbs.Where(v => v is not ("select" or "enter" or "choose" or "type")).Concat(["write", "reload", "go", "ask", "raise", "fill", "hide", "connect", "build", "get", "store", "block", "continue", "refuse", "offer", "track", "switch", "analyze", "look"]), StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The types whose methods return tip text: Tip = Type.Method(...) or (a, _baseTip, b) = Type.Method(...) in a view model. A left-hand name that ends in Tip, ToolTip, Hint or Reason counts.
    /// A name that no XAML binding reads counts too (a private field that a computed property copies, such as _publishAllBaseTip), so a rename of the member cannot drop the type from the scan.
    /// </summary>
    internal static Dictionary<string, HashSet<string>> TipSourceTypes(IEnumerable<string> viewModelTexts, Func<string, HashSet<string>?> kindsOf)
    {
        var types = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var text in viewModelTexts)
            foreach (Match m in Regex.Matches(text, @"^(?<lhs>[^\n;=]*[^\n;=!<>])=\s*(?<t>[A-Z]\w*)\.\w+\(", RegexOptions.Multiline | RegexOptions.CultureInvariant))
                foreach (Match w in Regex.Matches(m.Groups["lhs"].Value, @"\w+"))
                    if (Regex.IsMatch(w.Value, @"(?:Tip|ToolTip|Tooltip|Hint|Reason)$", RegexOptions.CultureInvariant))
                    {
                        if (!types.TryGetValue(m.Groups["t"].Value, out var set)) types[m.Groups["t"].Value] = set = [];
                        set.UnionWith(kindsOf(w.Value) ?? []);
                    }
        return types;
    }

    /// <summary>
    /// A member of the UI project that returns tip text: its name has Tip, ToolTip or Tooltip as a word of the name, at the end or before a capital word
    /// (ExportCheckResultsTip, ExportCheckResultsTipFor, StatusFilterToolTip, _baseTip). A helper that takes parameters is covered too.
    /// </summary>
    internal static bool IsTipMemberName(string name) =>
        Regex.IsMatch(name.TrimStart('_'), @"(?:[Tt]ip|[Tt]ool[Tt]ip)(?:Text)?(?:[A-Z]\w*)?$", RegexOptions.CultureInvariant);

    // A C# raw string literal ("""...""") holds XAML for a template: the XAML scan covers the tips of that markup, so the code scan skips it.
    internal static string BlankRawStrings(string text) =>
        Regex.Replace(text, "\"\"\"[\\s\\S]*?\"\"\"", m => Regex.Replace(m.Value, @"[^\r\n]", " "), RegexOptions.CultureInvariant);

    private static string Clip(string text) => text.Length <= 70 ? text : text[..70] + "...";

    // ---------------------------------------------------------------------------------------------------------------- C#

    public static List<TooltipOffender> ScanCode(string? uiRoot = null)
    {
        uiRoot ??= UiRoot();
        var offenders = new List<TooltipOffender>();
        var kinds = string.Join("|", CodeKinds);
        var creation = new Regex(@"new\s+(?:[\w]+\.)*(?<kind>" + kinds + @")\b\s*(?:\([^()]*\))?\s*(?<brace>\{)?");
        // The engine holds tips too (the state of the publish buttons), so it is scanned with the UI project.
        var engineRoot = Path.GetFullPath(Path.Combine(uiRoot, "..", "ApplicationPackagerEngine"));
        var files = Files(uiRoot, "*.cs").Where(f => !f.EndsWith(".g.cs", StringComparison.Ordinal) && !f.EndsWith(".g.i.cs", StringComparison.Ordinal))
            .Select(f => (Rel: Relative(uiRoot, f), Text: BlankRawStrings(File.ReadAllText(f))))
            .Concat(Directory.Exists(engineRoot)
                ? Files(engineRoot, "*.cs").Select(f => (Rel: "../ApplicationPackagerEngine/" + Relative(engineRoot, f), Text: BlankRawStrings(File.ReadAllText(f))))
                : [])
            .ToList();
        // Methods with a string parameter that holds a tip: the literals that callers pass in that place are tips.
        var carriers = new Dictionary<string, int>(StringComparer.Ordinal);
        var definition = new Regex(@"(?:private|public|internal|protected)\s+(?:static\s+)?[\w<>?\.\[\]]+\s+(?<name>\w+)\s*\((?<params>[^()]*)\)");
        foreach (var (_, text) in files)
            foreach (Match d in definition.Matches(text))
            {
                var parameters = SplitArguments(d.Groups["params"].Value);
                var index = parameters.FindIndex(p => Regex.IsMatch(p, @"\bstring\??\s+(?:tip|toolTip|tooltip|hint)\b"));
                if (index >= 0) carriers[d.Groups["name"].Value] = index;
            }
        // The properties with wording that a tip in a XAML file binds to (a reason or a hint): their literals are tips too. A bound value that only repeats data, such as a status or a path, is no wording.
        // A binding with a default text and no {0} format reads wording from the member. A binding with a {0} format reads a value, and that is no wording.
        var boundNames = Files(uiRoot, "*.xaml").SelectMany(f => Regex.Matches(File.ReadAllText(f), @"ToolTip(?:Service\.ToolTip)?=""(?<b>\{Binding\s+(?:Path=)?(?<n>\w+)[^""]*)""")
                .Where(m => m.Groups["b"].Value.Contains("TipText") && !m.Groups["b"].Value.Contains("{0}")).Select(m => m.Groups["n"].Value))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        // Names that the code of the UI hands to a control as its tip, for example label.ToolTip = param.Tooltip: the engine member of that name holds tips.
        var codeBound = files.Where(f => !f.Rel.StartsWith("../", StringComparison.Ordinal))
            .SelectMany(f => Regex.Matches(f.Text, @"\.ToolTip\s*=\s*(?:\w+\.)+(?<n>\w+)\s*;").Select(m => m.Groups["n"].Value))
            .Concat(boundNames).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // The control kinds of each bound member: PackagesViewModel.StatusFilterToolTip is the live tip of a ComboBox, so the kind rules apply to its text.
        var boundKinds = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in Files(uiRoot, "*.xaml"))
            foreach (Match m in Regex.Matches(File.ReadAllText(f), @"<(?<k>[\w:.]+)\b[^<>]*?\bToolTip=""\{Binding\s+(?:Path=)?(?<n>\w+)(?<rest>[^""]*)""", RegexOptions.Singleline | RegexOptions.CultureInvariant))
            {
                if (!m.Groups["rest"].Value.Contains("TipText") || m.Groups["rest"].Value.Contains("{0}")) continue;
                var kind = m.Groups["k"].Value.Split(':', '.')[^1];
                if (!boundKinds.TryGetValue(m.Groups["n"].Value, out var set)) boundKinds[m.Groups["n"].Value] = set = [];
                set.Add(kind);
            }
        HashSet<string>? KindsOf(string name) => boundKinds.GetValueOrDefault(name.TrimStart('_'));
        // The types whose methods return the text of a bound tip: Tip = Type.Method(...) or (a, Tip, b) = Type.Method(...) in the view models. Only a left-hand name that is a bound member
        // and ends in Tip, ToolTip, Hint or Reason counts, so a generic bound name (Name, Label) does not pull an unrelated engine type into the scan.
        var sourceTypes = TipSourceTypes(files.Where(f => !f.Rel.StartsWith("../", StringComparison.Ordinal)).Select(f => f.Text), KindsOf);
        foreach (var (rel, text) in files)
        {
            var tupleKinds = sourceTypes.Where(t => rel.StartsWith("../", StringComparison.Ordinal) && Regex.IsMatch(text, $@"\b(?:static\s+class|class|record|struct)\s+{t.Key}\b")).SelectMany(t => t.Value).ToHashSet(StringComparer.Ordinal);
            if (rel.StartsWith("../", StringComparison.Ordinal) && sourceTypes.Keys.Any(t => Regex.IsMatch(text, $@"\b(?:static\s+class|class|record|struct)\s+{t}\b")))
                foreach (Match r in Regex.Matches(text, @"\breturn\s*\("))
                {
                    var open = r.Index + r.Length;
                    var close = ExpressionEnd(text, open, stopAtComma: false);
                    foreach (var argument in SplitArguments(text[open..close]))
                    {
                        var offset = text.IndexOf(argument, open, StringComparison.Ordinal);
                        if (offset >= 0) CheckExpression(rel, text, offset, offset + argument.Length, offenders, member: true, kinds: tupleKinds);
                    }
                }
            foreach (Match m in creation.Matches(text))
            {
                var body = m.Groups["brace"].Success ? Block(text, m.Groups["brace"].Index) : "";
                var statementEnd = text.IndexOf(';', m.Groups["brace"].Success ? m.Groups["brace"].Index + body.Length : m.Index + m.Length);
                var statement = statementEnd < 0 ? "" : text[m.Index..statementEnd];
                var line = LineOf(text, m.Index);
                var variable = Regex.Match(text[Math.Max(0, m.Index - 120)..m.Index], @"(?:var|[\w.<>]+)\s+(?<v>\w+)\s*=\s*$|(?<v>\w+)\s*=\s*$");
                var hasTip = Regex.IsMatch(body, @"ToolTip\s*=") || Regex.IsMatch(statement, @"ToolTip");
                if (!hasTip && variable.Success && statementEnd >= 0)
                    hasTip = AssignedOnEveryPath(text, statementEnd, Regex.Escape(variable.Groups["v"].Value));
                if (hasTip) continue;
                var id = Regex.Match(body, @"(?:Content|Header|Text)\s*=\s*(?<t>""[^""]*"")").Groups["t"].Value.Trim('"');
                offenders.Add(new TooltipOffender(rel, line, "new " + m.Groups["kind"].Value, id, "a control created in code has no tip on every path"));
            }
            // Every literal that is a tip: a ToolTip assignment (also inside ?: and ??), a tip argument and a tip member.
            foreach (Match m in Regex.Matches(text, @"\b(?<n>\w*(?:ToolTip|Tooltip))\s*=(?![=>])\s*"))
            {
                // In the engine only a member that a tip binding of the UI reads is a tip. Other ToolTip fields hold status text for cells and rows.
                if (rel.StartsWith("../", StringComparison.Ordinal) && !codeBound.Contains(m.Groups["n"].Value.TrimStart('_'))) continue;
                var start = m.Index + m.Length;
                CheckExpression(rel, text, start, ExpressionEnd(text, start), offenders, member: m.Groups["n"].Value != "ToolTip" || boundNames.Contains("ToolTip"), kinds: KindsOf(m.Groups["n"].Value));
            }
            foreach (var (name, index) in carriers)
                foreach (Match call in Regex.Matches(text, $@"(?<!\w){name}\s*\("))
                {
                    if (definition.Matches(text).Any(d => d.Groups["name"].Index == call.Index)) continue;
                    var open = call.Index + call.Length;
                    var close = ExpressionEnd(text, open);
                    if (close >= text.Length || text[close] != ')') continue;
                    var args = SplitArguments(text[open..close]);
                    if (index < args.Count)
                    {
                        var argument = Regex.Replace(args[index], @"^\s*(?:tip|toolTip|tooltip|hint)\s*:\s*", "");
                        var offset = text.IndexOf(argument, open, StringComparison.Ordinal);
                        if (offset >= 0) CheckExpression(rel, text, offset, offset + argument.Length, offenders);
                    }
                }
            foreach (Match member in Regex.Matches(text, @"\bstring\??\s+(?<name>\w+)\s*(?:\([^()]*\))?\s*(?<form>=>|=|\{)"))
            {
                var memberName = member.Groups["name"].Value.TrimStart('_');
                if (rel.StartsWith("../", StringComparison.Ordinal) ? !boundNames.Contains(memberName)
                    : !IsTipMemberName(memberName) && !boundNames.Contains(memberName)) continue;
                var start = member.Index + member.Length;
                if (member.Groups["form"].Value == "{") start = member.Groups["form"].Index;
                var end = member.Groups["form"].Value == "{" ? start + Block(text, start).Length : ExpressionEnd(text, start, stopAtComma: false);
                CheckExpression(rel, text, start, end, offenders, member: true, kinds: KindsOf(memberName));
            }
        }
        // XAML in a C# raw string (a template that code parses) is scanned by neither the XAML scan nor the code scan above, which blanks raw strings.
        foreach (var file in Files(uiRoot, "*.cs"))
            ScanRawStringXaml(Relative(uiRoot, file), File.ReadAllText(file), offenders);
        return offenders
            .GroupBy(o => (o.File, o.Line, o.Kind, o.Id, o.Reason)).Select(g => g.First()).ToList();
    }

    /// <summary>The text rules and the kind rules for each literal ToolTip attribute in the XAML of a C# raw string. A binding or a hole is skipped.</summary>
    internal static void ScanRawStringXaml(string rel, string text, List<TooltipOffender> offenders)
    {
        foreach (Match raw in Regex.Matches(text, "\"\"\"([\\s\\S]*?)\"\"\"", RegexOptions.CultureInvariant))
        {
            var body = raw.Groups[1].Value;
            if (!body.Contains("ToolTip", StringComparison.Ordinal)) continue;
            foreach (Match tip in Regex.Matches(body, @"<(?<k>[\w:.]+)\b[^<>]*?\bToolTip=""(?<t>[^""]*)""", RegexOptions.CultureInvariant))
            {
                var value = Regex.Replace(System.Net.WebUtility.HtmlDecode(tip.Groups["t"].Value), @"\{\{[^{}]*\}\}", "x", RegexOptions.CultureInvariant);
                if (value.TrimStart().StartsWith('{') || value.Trim().Length == 0) continue;
                var kind = tip.Groups["k"].Value.Split(':', '.')[^1];
                var line = LineOf(text, raw.Groups[1].Index + tip.Index);
                foreach (var problem in TextProblems(value, "").Concat(KindProblems([kind], value)))
                    offenders.Add(new TooltipOffender(rel, line, "ToolTip =", Clip(value), problem));
            }
        }
    }

    private static int LineOf(string text, int index)
    {
        var line = 1;
        for (var i = 0; i < index && i < text.Length; i++) if (text[i] == '\n') line++;
        return line;
    }

    /// <summary>The index after a string, a character or a comment that starts at the index.</summary>
    private static int SkipLiteral(string text, int i)
    {
        var c = text[i];
        if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
        {
            while (i < text.Length && text[i] != '\n') i++;
            return i;
        }
        if (c == '\'')
        {
            for (i++; i < text.Length && text[i] != '\''; i++) if (text[i] == '\\') i++;
            return Math.Min(i + 1, text.Length);
        }
        if (c != '"') return i + 1;
        if (i + 2 < text.Length && text[i + 1] == '"' && text[i + 2] == '"')
        {
            var close = text.IndexOf("\"\"\"", i + 3, StringComparison.Ordinal);
            return close < 0 ? text.Length : close + 3;
        }
        var verbatim = i > 0 && (text[i - 1] == '@' || (i > 1 && text[i - 1] == '$' && text[i - 2] == '@') || (i > 1 && text[i - 1] == '@' && text[i - 2] == '$'));
        for (i++; i < text.Length; i++)
        {
            if (verbatim) { if (text[i] == '"') { if (i + 1 < text.Length && text[i + 1] == '"') { i++; continue; } return i + 1; } }
            else if (text[i] == '\\') i++;
            else if (text[i] == '"') return i + 1;
        }
        return text.Length;
    }

    /// <summary>The index where the expression that starts at the index ends: at a semicolon, at a comma (optional) or at an unmatched closing bracket.</summary>
    private static int ExpressionEnd(string text, int start, bool stopAtComma = true)
    {
        var depth = 0;
        for (var i = start; i < text.Length;)
        {
            var c = text[i];
            if (c is '"' or '\'' || (c == '/' && i + 1 < text.Length && text[i + 1] == '/')) { i = SkipLiteral(text, i); continue; }
            if (c is '(' or '{' or '[') depth++;
            else if (c is ')' or '}' or ']') { if (--depth < 0) return i; }
            else if (depth == 0 && (c == ';' || (stopAtComma && c == ','))) return i;
            i++;
        }
        return text.Length;
    }

    /// <summary>Splits the text of an argument list at the commas that are not nested.</summary>
    private static List<string> SplitArguments(string text)
    {
        var list = new List<string>();
        var depth = 0;
        var from = 0;
        for (var i = 0; i < text.Length;)
        {
            var c = text[i];
            if (c is '"' or '\'') { i = SkipLiteral(text, i); continue; }
            if (c is '(' or '{' or '[') depth++;
            else if (c is ')' or '}' or ']') depth--;
            else if (c == ',' && depth == 0) { list.Add(text[from..i]); from = i + 1; }
            i++;
        }
        if (text[from..].Trim().Length > 0) list.Add(text[from..]);
        return list;
    }

    /// <summary>True when the variable gets a tip on every path after its creation: an assignment at the level of the creation, not inside an if or a loop.</summary>
    private static bool AssignedOnEveryPath(string text, int start, string variable)
    {
        var top = new System.Text.StringBuilder();
        var depth = 0;
        for (var i = start; i < text.Length;)
        {
            var c = text[i];
            if (c is '"' or '\'' || (c == '/' && i + 1 < text.Length && text[i + 1] == '/'))
            {
                var end = SkipLiteral(text, i);
                top.Append(' ', end - i);
                i = end;
                continue;
            }
            if (c == '{') depth++;
            else if (c == '}' && --depth < 0) break;
            top.Append(depth == 0 || c == '\n' ? c : ' ');
            i++;
        }
        var region = top.ToString();
        var assignment = new Regex($@"\b{variable}\.ToolTip\s*=(?![=>])|SetToolTip\(\s*{variable}\b|\b{variable}\.SetBinding\(\s*(?:\w+\.)*ToolTipProperty|SetValue\(\s*(?:\w+\.)*ToolTipProperty");
        foreach (Match a in assignment.Matches(region))
        {
            var lineStart = region.LastIndexOf('\n', a.Index) + 1;
            var before = region[lineStart..a.Index];
            // An if without braces, a condition or a conditional expression on the same line means the tip is not set on every path.
            if (!Regex.IsMatch(before, @"\bif\s*\(|\belse\b|\?|&&|\|\||\bfor(each)?\s*\(|\bwhile\s*\(")) return true;
        }
        return false;
    }

    /// <summary>Checks the literals that stand in the result position of a tip expression: after = ? : ?? => or return, or at the start.</summary>
    private static void CheckExpression(string file, string text, int start, int end, List<TooltipOffender> offenders, bool member = false, IEnumerable<string>? kinds = null)
    {
        if (end <= start) return;
        var expression = text[start..end];
        // A text that is joined with other text (a + b) is a part of a tip, so the length rule does not apply to it.
        var joined = expression.Contains(" + ", StringComparison.Ordinal);
        var line = LineOf(text, start);
        // An interpolated string can hold a string literal inside a hole ({(a ? "is" : "are")}): the hole belongs to the string.
        var literal = new Regex(@"(?:^|\?\?|\?|:(?!:)|=>|\breturn\b)\s*(?<s>\$@?""(?:[^""\\{]|\\.|\{\{|\{(?:[^{}""]|""(?:[^""\\]|\\.)*"")*\})*""|@?""(?:[^""\\]|\\.)*"")");
        if (joined)
            // A text that is joined from parts: no part may be longer than the maximum, and the first part is read like any other literal below.
            foreach (Match part in Regex.Matches(expression, @"(?<![$@])""(?:[^""\\]|\\.)*"""))
                if (part.Value.Trim('"').Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length > MaximumWords)
                    offenders.Add(new TooltipOffender(file, line, "ToolTip =", Clip(part.Value.Trim('"')), $"a part of the tip text has more than {MaximumWords} words, the maximum"));
        foreach (Match m in literal.Matches(expression))
        {
            var raw = m.Groups["s"].Value;
            var plain = !raw.StartsWith('$');
            var content = raw.TrimStart('$', '@').Trim('"').Replace("\\\"", "\"");
            // A text that is one hole is a value. A text that starts with a hole ({Label}. ...) is a sentence: the hole counts as a name, so the rules read the rest.
            if (plain ? content.TrimStart().StartsWith('{') : HoleOnly.IsMatch(content)) continue;
            if (plain && content.Trim().Length == 0)
            {
                // A member that returns "" for "no special tip" is covered by the default of the binding (Converter TipText).
                if (!member) offenders.Add(new TooltipOffender(file, line, "ToolTip =", "\"\"", "the tip text is empty"));
            }
            else if (plain)
                foreach (var problem in TextProblems(content, "", checkLength: !joined).Concat(KindProblems(kinds, content)))
                    offenders.Add(new TooltipOffender(file, line, "ToolTip =", Clip(content), problem));
            else
                foreach (var problem in TextProblems(FlattenHoles(content), "", checkLength: false).Concat(KindProblems(kinds, FlattenHoles(content))))
                    offenders.Add(new TooltipOffender(file, line, "ToolTip =", Clip(content), problem));
        }
    }

    private static readonly Regex HoleOnly = new(@"^\s*\{(?:[^{}""]|""[^""]*"")*\}\s*$", RegexOptions.CultureInvariant);

    /// <summary>The text of an interpolated string with each hole replaced: a hole at the start is a name (Name), any other hole is x.</summary>
    internal static string FlattenHoles(string content)
    {
        var flat = Regex.Replace(content, @"\{(?:[^{}""]|""[^""]*"")*\}", "#HOLE#", RegexOptions.CultureInvariant);
        flat = flat.StartsWith("#HOLE#", StringComparison.Ordinal) ? "Name" + flat[6..] : flat;
        return flat.Replace("#HOLE#", "x");
    }

    /// <summary>The kind rules of the controls that a bound member feeds. A member that no XAML control binds is a string in code (kind null).</summary>
    internal static IEnumerable<string> KindProblems(IEnumerable<string>? kinds, string tip)
    {
        var list = kinds?.ToList() ?? [];
        if (list.Count == 0) return InputWordProblems(null, tip);
        return list.SelectMany(k => InputWordProblems(k, tip).Concat(ValueControlProblems(k, tip))).Distinct();
    }

    /// <summary>The validation phrases that keep the verb "Check": a check of a value, not a choice of a box. A name, a header or a tip that starts with "Check" and then one of these words is a validation.</summary>
    internal static readonly string[] CheckValidationWords = ["for", "latest"];

    /// <summary>
    /// The things that "Check the" or "Checks the" can validate ("Checks the site on every start"). The list is closed: "Check the row", "Check the box" and "Check the application" name a check box
    /// and are not in it, so the article alone ("the") no longer makes a phrase a validation.
    /// </summary>
    internal static readonly string[] CheckValidationObjects = ["site", "share", "connection", "certificate", "version", "catalog", "query", "syntax", "definition", "profile", "settings", "server"];

    /// <summary>"Check", "Checks", "Mark" or "Marks" at the start, unless a validation word or "the" with a validation object follows ("Check for updates", "Checks the site").</summary>
    internal static readonly Regex CheckBoxVerb = new(@"^(?:Checks?|Marks?)\b(?!\s+(?i:" + string.Join("|", CheckValidationWords) + @")\b)(?!\s+the\s+(?:" + string.Join("|", CheckValidationObjects) + @")s?\b)", RegexOptions.CultureInvariant);

    /// <summary>The nouns that name a check box or the row that it stands in.</summary>
    internal const string CheckBoxNoun = @"(?:app|application|row|(?:check ?)?box|item|object|package)(?:s|es)?";

    /// <summary>
    /// The words that can stand between a noun of a check box and the participle "checked" ("the box is then checked", "a row that stays always checked"), or between the verb "check" and the noun
    /// ("check all of the rows", "check only the boxes", "check at least one row", "check one or more apps"). The word "that" is not one of them: "Check that the application ..." is a validation.
    /// </summary>
    private const string StateFiller = @"(?:that|which|is|are|was|were|has|have|had|been|being|be|stays?|remains?|gets?|got|becomes?|then|now|later|first|always|only|also|still|already|automatically|just|not|no longer) ";

    private const string VerbFiller = @"(?:and|or|then|only|also|first|just|all of|both|at least|up to|one or more|one|two|three|several|some|more|every|each|the|this|these|those|an?|any|your|all|\d+) ";

    /// <summary>
    /// The forms in which a text names the state or the use of a check box with the verb "check" or "tick". The word "checked" alone stays: a status ("Not checked", "2 of 2 checked", "Source NVD, checked 2026-12-07")
    /// and a confirmation ("I checked the list") are no check box. A name that the system or the product creates stays too (Microsoft Configuration Manager Console, Systems by Last Logged On User).
    /// A participle or an adverb between the noun and "checked" does not hide the form, and neither does a word between the verb and the noun.
    /// </summary>
    internal static readonly Regex CheckBoxForms = new(
        @"\b(?:are|is|be|was|were|stay|stays|remain|remains|get|gets|got|become|becomes) (?:\w+ ){0,2}(?:un)?checked in\b"
        + @"|\b" + CheckBoxNoun + @" (?:" + StateFiller + @")*(?:un)?checked\b(?! again)(?! (?:on|against|with|by|for|at|in the|since)\b)"
        + @"|\b(?:leave|leaves|left|keep|keeps|kept) (?:it|them|this|that|the \w+|all|every \w+) (?:(?:also|still|always|simply|just) )?(?:un)?checked\b"
        + @"|\b(?:un)?checked " + CheckBoxNoun + @"\b(?! again)"
        + @"|\b(?:un)?ticked\b|\b(?:un)?tick (?:the|each|every|a|all|it|them|this|that|one|any)\b|\buncheck(?:s|ed|ing)?\b"
        + @"|\bchecks? (?:or|and) (?:clear|clears|unselect)\b|\b(?:clear|clears|unselect) (?:or|and) check\b"
        + @"|\bchecks? that (?:check ?)?box(?:es)?\b"
        + @"|\bchecks? (?:" + VerbFiller + @")+(?:\w+ )?(?:check ?)?(?:box(?:es)?)\b"
        + @"|(?:^|[.!?:;] |\bthen )check (?:" + VerbFiller + @")+(?:\w+ )?(?:app|application|row|item|object|package)(?:s|es)?\b(?! (?:in|on|with|against|for) (?:the )?(?:site|configmgr|intune|console|server)\b)"
        + @"|\bcheck (?:it|them) to\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// The rule for a check box: a check box is selected and cleared, so its column header, its accessible name, its content and its tip use "Select" (LX-022, Learn: select the
    /// check box), never the verb "Check" or "Mark" ("Check all", "Check row", "Checks this application."). A validation ("Check for updates", "Check latest", "Checks the site") keeps "Check"
    /// (<see cref="CheckValidationWords"/>, <see cref="CheckValidationObjects"/>). The texts are read from the attributes Content, AutomationProperties.Name, ToolTip and ToolTipService.ToolTip, from the property elements
    /// (CheckBox.Content, CheckBox.ToolTip, ToolTipService.ToolTip, the header of a column) and from the text of the element. Returns "file:line: text" for each break. Reads a whole XAML document.
    /// </summary>
    internal static IEnumerable<string> CheckBoxColumnProblems(string file, XDocument document)
    {
        static string? Attr(XElement e, string name) => e.Attributes().FirstOrDefault(a => a.Name.LocalName == name)?.Value;
        // The literal texts that a property element holds (a string, a TextBlock with Text, a Run).
        static IEnumerable<string> ElementTexts(XElement owner, string property) =>
            owner.Elements().Where(c => c.Name.LocalName == property || c.Name.LocalName == owner.Name.LocalName + "." + property)
                .SelectMany(c => c.DescendantsAndSelf().SelectMany(d => d.Attributes().Where(a => a.Name.LocalName is "Text" or "Content").Select(a => a.Value)
                    .Concat(d.Nodes().OfType<XText>().Select(t => t.Value))))
                .Select(t => t.Trim()).Where(t => t.Length > 0 && !t.StartsWith('{'));
        foreach (var box in document.Descendants().Where(e => e.Name.LocalName is "CheckBox"))
        {
            var names = new List<(string Where, string Text)>();
            if (Attr(box, "AutomationProperties.Name") is { } name) names.Add(("the accessible name", name));
            if (Attr(box, "Content") is { } content) names.Add(("the content", content));
            names.AddRange(ElementTexts(box, "Content").Select(t => ("the content", t)));
            names.AddRange(box.Nodes().OfType<XText>().Select(t => ("the text", t.Value)));
            foreach (var (where, text) in names)
                if (CheckBoxVerb.IsMatch(text.Trim()) || CheckBoxForms.IsMatch(text))
                    yield return $"{file}:{Line(box)}: {where} of a check box is '{text.Trim()}'; use 'Select ...'";
            var tips = new List<string>();
            if (Attr(box, "ToolTip") is { } tip) tips.Add(tip);
            if (Attr(box, "ToolTipService.ToolTip") is { } service) tips.Add(service);
            tips.AddRange(ElementTexts(box, "ToolTip"));
            tips.AddRange(box.Elements().Where(c => c.Name.LocalName == "ToolTipService.ToolTip").SelectMany(c => c.DescendantsAndSelf().SelectMany(d => d.Attributes().Where(a => a.Name.LocalName == "Text").Select(a => a.Value).Concat(d.Nodes().OfType<XText>().Select(t => t.Value)))));
            foreach (var tip2 in tips.Select(t => t.Trim()).Where(t => t.Length > 0))
            {
                if (CheckBoxVerb.IsMatch(tip2))
                    yield return $"{file}:{Line(box)}: the tip of a check box starts with '{tip2.Split(' ')[0]}': use 'Selects ...'";
                else if (CheckBoxForms.IsMatch(tip2))
                    yield return $"{file}:{Line(box)}: the tip of a check box names the box with the verb check or tick ('{tip2}'): use 'selected' and 'clear'";
            }
        }
        foreach (var column in document.Descendants().Where(e => e.Name.LocalName is "DataGridTemplateColumn" or "DataGridCheckBoxColumn"))
        {
            var holdsCheckBox = column.Name.LocalName == "DataGridCheckBoxColumn" || column.Descendants().Any(e => e.Name.LocalName == "CheckBox");
            if (!holdsCheckBox) continue;
            var headers = new List<string>();
            if (Attr(column, "Header") is { } header) headers.Add(header);
            headers.AddRange(ElementTexts(column, "Header"));
            foreach (var header2 in headers)
                if (CheckBoxVerb.IsMatch(header2.Trim()) || CheckBoxForms.IsMatch(header2))
                    yield return $"{file}:{Line(column)}: the header of a check box column is '{header2.Trim()}'; use 'Select'";
        }
    }

    /// <summary>The check box column problems of every XAML file of the UI project.</summary>
    internal static IEnumerable<string> CheckBoxColumnProblems(string uiRoot) =>
        Files(uiRoot, "*.xaml").SelectMany(f => CheckBoxColumnProblems(Relative(uiRoot, f), XDocument.Load(f, LoadOptions.SetLineInfo)));

    /// <summary>
    /// The same rule for check boxes that the code builds: the texts of a <c>new CheckBox { ... }</c> or <c>new DataGridCheckBoxColumn { ... }</c> (Content, Header, ToolTip, Text, also a
    /// TextBlock inside) and the name that <c>AutomationProperties.SetName(variable, "...")</c> gives to the variable that holds the new check box. Reads the C# text of one file.
    /// </summary>
    internal static IEnumerable<string> CheckBoxCodeProblems(string file, string source)
    {
        var text = BlankRawStrings(source);
        foreach (Match made in Regex.Matches(text, @"new\s+(?:[\w.]+\.)?(?<kind>CheckBox|DataGridCheckBoxColumn)\b\s*(?:\(\s*\))?\s*(?<open>\{)?", RegexOptions.CultureInvariant))
        {
            var kind = made.Groups["kind"].Value;
            var line = text.AsSpan(0, made.Index).Count('\n') + 1;
            var literals = new List<string>();
            if (made.Groups["open"].Success)
                literals.AddRange(Regex.Matches(Block(text, made.Groups["open"].Index), @"\b(?:Content|Header|ToolTip|Text)\s*=\s*(?:\$?""(?<t>(?:[^""\\]|\\.)*)""|new\s+(?:[\w.]+\.)?TextBlock\s*\{[^{}]*?\bText\s*=\s*""(?<t>(?:[^""\\]|\\.)*)"")", RegexOptions.CultureInvariant)
                    .Select(m => m.Groups["t"].Value));
            // A variable that holds the new control: var box = new CheckBox ...; the later assignments and the accessible name.
            var variable = Regex.Match(text[Math.Max(0, made.Index - 80)..made.Index], @"(?<v>\w+)\s*=\s*$", RegexOptions.CultureInvariant);
            if (variable.Success)
            {
                var v = Regex.Escape(variable.Groups["v"].Value);
                literals.AddRange(Regex.Matches(text, $@"\b{v}\.(?:Content|Header|ToolTip)\s*=\s*""(?<t>(?:[^""\\]|\\.)*)""", RegexOptions.CultureInvariant).Select(m => m.Groups["t"].Value));
                literals.AddRange(Regex.Matches(text, $@"AutomationProperties\.SetName\(\s*{v}\s*,\s*""(?<t>(?:[^""\\]|\\.)*)""", RegexOptions.CultureInvariant).Select(m => m.Groups["t"].Value));
            }
            foreach (var literal in literals.Select(t => t.Trim()).Where(t => t.Length > 0).Distinct())
                if (CheckBoxVerb.IsMatch(literal) || CheckBoxForms.IsMatch(literal))
                    yield return $"{file}:{line}: a {kind} built in code has the text '{literal}'; use 'Select ...'";
        }
    }

    /// <summary>The check boxes built in code, in every C# file of the UI project.</summary>
    internal static IEnumerable<string> CheckBoxCodeProblems(string uiRoot, bool code) =>
        Files(uiRoot, "*.cs").Where(f => !f.EndsWith(".g.cs", StringComparison.Ordinal) && !f.EndsWith(".g.i.cs", StringComparison.Ordinal))
            .SelectMany(f => CheckBoxCodeProblems(Relative(uiRoot, f), File.ReadAllText(f)));

    /// <summary>The text of the braces that start at the index, with nesting and string literals.</summary>
    private static string Block(string text, int open)
    {
        var depth = 0;
        for (var i = open; i < text.Length;)
        {
            var c = text[i];
            if (c is '"' or '\'') { i = SkipLiteral(text, i); continue; }
            if (c == '{') depth++;
            else if (c == '}' && --depth == 0) return text[open..(i + 1)];
            i++;
        }
        return text[open..];
    }
}
