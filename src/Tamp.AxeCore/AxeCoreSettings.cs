namespace Tamp.AxeCore;

/// <summary>
/// Shared base for axe-core-family CommandPlan settings. Owns working directory,
/// environment variables, and binary resolution (parameterized by binary name in
/// subclasses).
/// </summary>
public abstract class AxeCoreSettingsBase
{
    /// <summary>Working directory for the spawned process AND root for project-local binary resolution.</summary>
    public string? WorkingDirectory { get; set; }

    /// <summary>Per-invocation environment variables.</summary>
    public Dictionary<string, string> EnvironmentVariables { get; } = new();

    /// <summary>
    /// Explicit binary resolution. When null, <see cref="ToCommandPlan"/> auto-resolves
    /// via <see cref="AxeCoreBinaryResolver.TryResolve"/> against <see cref="WorkingDirectory"/>.
    /// Set this to bypass auto-resolution (e.g. CI agent with a non-standard install path).
    /// </summary>
    public AxeCoreBinaryResolution? Binary { get; set; }

    /// <summary>The npm binary name this verb wraps (subclass-supplied).</summary>
    protected abstract string BinaryName { get; }

    /// <summary>Per-verb argument shaping (called AFTER prefix args, BEFORE any common cleanup).</summary>
    protected abstract IEnumerable<string> BuildVerbArguments();

    /// <summary>Per-verb validation.</summary>
    protected virtual void Validate() { }

    /// <summary>Build the <see cref="CommandPlan"/> for this verb.</summary>
    public CommandPlan ToCommandPlan()
    {
        Validate();

        var resolution = Binary
            ?? AxeCoreBinaryResolver.TryResolve(BinaryName, WorkingDirectory ?? Directory.GetCurrentDirectory())
            ?? throw new InvalidOperationException(
                $"The '{BinaryName}' binary was not found in node_modules/.bin under the working directory or on PATH. " +
                $"Install via `npm i -D @axe-core/cli axe-sarif-converter` (or pnpm equivalent), or pre-flight with " +
                $"AxeCoreBinaryResolver.IsAvailable(workingDirectory) and skip the scan target when false.");

        var args = new List<string>(resolution.PrefixArguments);
        args.AddRange(BuildVerbArguments());

        return new CommandPlan
        {
            Executable = resolution.Executable,
            Arguments = args,
            Environment = new Dictionary<string, string>(EnvironmentVariables),
            WorkingDirectory = WorkingDirectory,
        };
    }
}

/// <summary>Fluent setters shared by every axe-core-family verb.</summary>
public static class AxeCoreSettingsBaseExtensions
{
    public static T SetWorkingDirectory<T>(this T s, string? cwd) where T : AxeCoreSettingsBase { s.WorkingDirectory = cwd; return s; }
    public static T SetEnvironmentVariable<T>(this T s, string name, string value) where T : AxeCoreSettingsBase { s.EnvironmentVariables[name] = value; return s; }
    public static T SetBinary<T>(this T s, AxeCoreBinaryResolution binary) where T : AxeCoreSettingsBase { s.Binary = binary; return s; }
}

/// <summary>
/// Settings for the <c>axe</c> CLI scan verb. Drives <c>@axe-core/cli</c> against one or more
/// URLs, saving raw axe results JSON to disk.
/// </summary>
/// <remarks>
/// v1 exposes the flags adopters reach for in CI: targets (URLs), output path, WCAG / rule
/// scoping, browser selection, exit-on-violation, timeout, load delay, sandbox toggle.
/// Niche flags (<c>--show-errors</c>, <c>--timer</c>, <c>--axe-source</c>) can land as
/// <c>SetXxx</c> additions when adopters ask.
/// </remarks>
public sealed class AxeCoreScanSettings : AxeCoreSettingsBase
{
    /// <summary>URLs to scan. Required (at least one).</summary>
    public List<string> Urls { get; } = new();

    /// <summary>
    /// Output file for raw axe JSON. Required — scan results streamed to stdout aren't useful for
    /// downstream SARIF conversion. Absolute, or relative to <see cref="AxeCoreSettingsBase.WorkingDirectory"/>.
    /// </summary>
    /// <remarks>
    /// Emitted as <c>--dir &lt;directory&gt; --save &lt;file name&gt;</c>: <c>axe</c> appends the
    /// <c>--save</c> value to its output directory, so a path given to <c>--save</c> alone ends up
    /// under the working directory even when it is absolute. <c>axe</c> creates the directory. For a
    /// bare file name <c>--dir</c> is left out and the file goes to the working directory.
    /// </remarks>
    public string? OutputFile { get; set; }

    /// <summary>Restrict to specific rule IDs (<c>--rules</c>). Joined with commas.</summary>
    public List<string> Rules { get; } = new();

    /// <summary>Restrict to specific WCAG / categorization tags (<c>--tags</c>). Joined with commas. Common: <c>wcag2a</c>, <c>wcag2aa</c>, <c>wcag21aa</c>, <c>wcag22aa</c>, <c>best-practice</c>.</summary>
    public List<string> Tags { get; } = new();

    /// <summary>CSS selectors to include — only these subtrees are scanned (<c>--include</c>). Joined with commas.</summary>
    /// <remarks>
    /// <c>axe</c> splits the list at every <c>,</c> and <c>;</c>, without regard for CSS syntax. A plain
    /// selector list (<c>main, #content</c>) survives that. A comma or semicolon inside brackets or
    /// quotes, or an escaped one (<c>:is(a, b)</c>, <c>[title="a,b"]</c>), does not, and is rejected
    /// when the plan is built.
    /// </remarks>
    public List<string> Includes { get; } = new();

    /// <summary>CSS selectors to exclude — these subtrees are skipped (<c>--exclude</c>). Joined with commas.</summary>
    /// <remarks>The restriction on commas and semicolons described at <see cref="Includes"/> applies.</remarks>
    public List<string> Excludes { get; } = new();

    /// <summary>
    /// Browser (<c>--browser</c>), for example <c>chrome</c> or <c>firefox</c>. Leave it unset for
    /// headless Chrome, which is the default and the only choice that accepts
    /// <see cref="ChromeOptions"/>, <see cref="NoSandbox"/>, <see cref="ChromePath"/> and
    /// <see cref="ChromedriverPath"/>.
    /// </summary>
    public string? Browser { get; set; }

    /// <summary>
    /// Path to the Chrome or Chromium executable (<c>--chrome-path</c>). Useful in CI containers with
    /// a non-default install. <c>axe</c> ignores it when <see cref="Browser"/> is set.
    /// </summary>
    public string? ChromePath { get; set; }

    /// <summary>
    /// Absolute path to the ChromeDriver executable (<c>--chromedriver-path</c>). Needed when the
    /// ChromeDriver that <c>@axe-core/cli</c> brings does not match the installed Chrome's major version.
    /// <c>axe</c> ignores it when <see cref="Browser"/> is set.
    /// </summary>
    public string? ChromedriverPath { get; set; }

    /// <summary>Old name of <see cref="ChromePath"/>; reads and writes the same value.</summary>
    [Obsolete("Use ChromePath. @axe-core/cli names this option --chrome-path; it has no --chromium-binary.")]
    public string? ChromiumBinary { get => ChromePath; set => ChromePath = value; }

    /// <summary>
    /// Command-line switches for headless Chrome (<c>--chrome-options</c>), for example
    /// <c>disable-dev-shm-usage</c>. Joined with commas; leading dashes are removed, because
    /// <c>axe</c> takes the names without them. A switch whose value contains a comma or semicolon cannot be
    /// passed. Cannot be combined with <see cref="Browser"/>.
    /// </summary>
    public List<string> ChromeOptions { get; } = new();

    /// <summary>Exit with non-zero when violations are found (<c>--exit</c>). Default true (CI-friendly).</summary>
    public bool Exit { get; set; } = true;

    /// <summary>Per-page timeout in seconds (<c>--timeout</c>).</summary>
    public int? TimeoutSeconds { get; set; }

    /// <summary>Milliseconds to wait after page load before scanning (<c>--load-delay</c>) — for SPAs whose hydration takes time.</summary>
    public int? LoadDelayMs { get; set; }

    /// <summary>
    /// Disable the Chrome sandbox (adds <c>no-sandbox</c> to <c>--chrome-options</c>). Required when
    /// running inside Docker / non-privileged containers. Cannot be combined with <see cref="Browser"/>.
    /// </summary>
    public bool NoSandbox { get; set; }

    /// <summary>Suppress the textual reporter (<c>--no-reporter</c>) — keeps stdout clean when only the JSON output matters.</summary>
    public bool NoReporter { get; set; }

    protected override string BinaryName => "axe";

    protected override void Validate()
    {
        if (Urls.Count == 0)
            throw new InvalidOperationException("At least one URL is required (set via AddUrl).");
        if (string.IsNullOrEmpty(OutputFile))
            throw new InvalidOperationException("OutputFile is required (set via SetOutputFile) — raw axe JSON must be saved to disk for downstream SARIF conversion.");
        if (SplitOutputFile(OutputFile, OperatingSystem.IsWindows()).FileName.Length == 0)
            throw new InvalidOperationException($"OutputFile '{OutputFile}' names a directory; it must end in a file name.");

        foreach (var selector in Includes) RequirePassableSelector(selector, nameof(Includes));
        foreach (var selector in Excludes) RequirePassableSelector(selector, nameof(Excludes));

        var chromeOptions = EffectiveChromeOptions();
        foreach (var option in chromeOptions)
        {
            if (option.Length == 0)
                throw new InvalidOperationException("ChromeOptions contains an empty switch name.");
            if (option.IndexOfAny(ListSeparators) >= 0)
                throw new InvalidOperationException(
                    $"Chrome option '{option}' contains ',' or ';'. axe splits --chrome-options at both, so this value cannot be passed. " +
                    "Add several switches with one AddChromeOption call each.");
        }
        if (chromeOptions.Count > 0 && !string.IsNullOrEmpty(Browser))
            throw new InvalidOperationException(
                $"NoSandbox and ChromeOptions cannot be combined with Browser ('{Browser}'): axe accepts --chrome-options only for its default browser, headless Chrome. " +
                "Leave Browser unset to scan with headless Chrome.");
    }

    private static readonly char[] ListSeparators = [',', ';'];

    /// <summary>The <c>--chrome-options</c> names: <c>no-sandbox</c> first when asked for, no leading dashes, no duplicates.</summary>
    private List<string> EffectiveChromeOptions()
    {
        var options = new List<string>();
        if (NoSandbox) options.Add("no-sandbox");
        options.AddRange(ChromeOptions.Select(o => o.Trim().TrimStart('-')));
        return options.Distinct(StringComparer.Ordinal).ToList();
    }

    private static void RequirePassableSelector(string selector, string setting)
    {
        if (HasNestedListSeparator(selector))
            throw new InvalidOperationException(
                $"The selector '{selector}' in {setting} has a ',' or ';' inside brackets or quotes, or an escaped one. " +
                "axe splits its selector lists at every ',' and ';', so this selector would reach it in pieces. Rewrite it without them, for example as several selectors.");
    }

    /// <summary>
    /// True when splitting <paramref name="selector"/> at every comma and semicolon, as axe does,
    /// would cut through a bracket, a quoted string or an escape.
    /// </summary>
    internal static bool HasNestedListSeparator(string selector)
    {
        var depth = 0;
        var quote = '\0';
        var escaped = false;
        foreach (var c in selector)
        {
            var isSeparator = c is ',' or ';';
            if (isSeparator && (escaped || quote != '\0' || depth > 0)) return true;

            if (escaped) escaped = false;
            else if (c == '\\') escaped = true;
            else if (quote != '\0') quote = c == quote ? '\0' : quote;
            else if (c is '"' or '\'') quote = c;
            else if (c is '(' or '[') depth++;
            else if (c is ')' or ']') depth--;
        }
        return false;
    }

    /// <summary>
    /// Split an output path into the values for <c>--dir</c> and <c>--save</c>. The directory keeps the
    /// caller's separators and is null for a bare file name.
    /// </summary>
    internal static (string? Directory, string FileName) SplitOutputFile(string path, bool windows)
    {
        var cut = windows ? path.LastIndexOfAny(['/', '\\']) : path.LastIndexOf('/');
        if (cut < 0) return (null, path);

        // A root keeps its separator: "/" and "C:\" are directories, "" and "C:" are not.
        var isRoot = cut == 0 || (windows && cut == 2 && path[1] == ':');
        return (path[..(isRoot ? cut + 1 : cut)], path[(cut + 1)..]);
    }

    protected override IEnumerable<string> BuildVerbArguments()
    {
        foreach (var url in Urls) yield return url;
        var (outputDirectory, outputFileName) = SplitOutputFile(OutputFile!, OperatingSystem.IsWindows());
        if (outputDirectory is not null) { yield return "--dir"; yield return outputDirectory; }
        yield return "--save"; yield return outputFileName;
        if (Rules.Count > 0) { yield return "--rules"; yield return string.Join(",", Rules); }
        if (Tags.Count > 0) { yield return "--tags"; yield return string.Join(",", Tags); }
        // One flag each: axe keeps only the last occurrence of a repeated --include or --exclude.
        if (Includes.Count > 0) { yield return "--include"; yield return string.Join(",", Includes); }
        if (Excludes.Count > 0) { yield return "--exclude"; yield return string.Join(",", Excludes); }
        if (!string.IsNullOrEmpty(Browser)) { yield return "--browser"; yield return Browser!; }
        if (!string.IsNullOrEmpty(ChromePath)) { yield return "--chrome-path"; yield return ChromePath!; }
        if (!string.IsNullOrEmpty(ChromedriverPath)) { yield return "--chromedriver-path"; yield return ChromedriverPath!; }
        var chromeOptions = EffectiveChromeOptions();
        if (chromeOptions.Count > 0) { yield return "--chrome-options"; yield return string.Join(",", chromeOptions); }
        if (Exit) yield return "--exit";
        if (TimeoutSeconds is int t) { yield return "--timeout"; yield return t.ToString(System.Globalization.CultureInfo.InvariantCulture); }
        if (LoadDelayMs is int d) { yield return "--load-delay"; yield return d.ToString(System.Globalization.CultureInfo.InvariantCulture); }
        if (NoReporter) yield return "--no-reporter";
    }
}

/// <summary>Fluent setters for <see cref="AxeCoreScanSettings"/>.</summary>
public static class AxeCoreScanSettingsExtensions
{
    public static AxeCoreScanSettings AddUrl(this AxeCoreScanSettings s, string url) { s.Urls.Add(url); return s; }
    public static AxeCoreScanSettings SetOutputFile(this AxeCoreScanSettings s, string path) { s.OutputFile = path; return s; }
    public static AxeCoreScanSettings AddRule(this AxeCoreScanSettings s, string ruleId) { s.Rules.Add(ruleId); return s; }
    public static AxeCoreScanSettings AddTag(this AxeCoreScanSettings s, string tag) { s.Tags.Add(tag); return s; }
    public static AxeCoreScanSettings AddInclude(this AxeCoreScanSettings s, string selector) { s.Includes.Add(selector); return s; }
    public static AxeCoreScanSettings AddExclude(this AxeCoreScanSettings s, string selector) { s.Excludes.Add(selector); return s; }
    public static AxeCoreScanSettings SetBrowser(this AxeCoreScanSettings s, string? browser) { s.Browser = browser; return s; }
    public static AxeCoreScanSettings SetChromePath(this AxeCoreScanSettings s, string? path) { s.ChromePath = path; return s; }
    public static AxeCoreScanSettings SetChromedriverPath(this AxeCoreScanSettings s, string? path) { s.ChromedriverPath = path; return s; }
    [Obsolete("Use SetChromePath. @axe-core/cli names this option --chrome-path; it has no --chromium-binary.")]
    public static AxeCoreScanSettings SetChromiumBinary(this AxeCoreScanSettings s, string? path) => s.SetChromePath(path);
    public static AxeCoreScanSettings AddChromeOption(this AxeCoreScanSettings s, string name) { s.ChromeOptions.Add(name); return s; }
    public static AxeCoreScanSettings SetExit(this AxeCoreScanSettings s, bool v = true) { s.Exit = v; return s; }
    public static AxeCoreScanSettings SetTimeoutSeconds(this AxeCoreScanSettings s, int? secs) { s.TimeoutSeconds = secs; return s; }
    public static AxeCoreScanSettings SetLoadDelayMs(this AxeCoreScanSettings s, int? ms) { s.LoadDelayMs = ms; return s; }
    public static AxeCoreScanSettings SetNoSandbox(this AxeCoreScanSettings s, bool v = true) { s.NoSandbox = v; return s; }
    public static AxeCoreScanSettings SetNoReporter(this AxeCoreScanSettings s, bool v = true) { s.NoReporter = v; return s; }
}

/// <summary>
/// Settings for the <c>axe-sarif-converter</c> CLI verb. Converts raw axe JSON to SARIF 2.1.0
/// for the Tamp security pipeline (<c>/ingest/findings</c> in the tamp-ingest-v1 spec).
/// </summary>
public sealed class AxeCoreSarifConvertSettings : AxeCoreSettingsBase
{
    /// <summary>Input axe JSON file (<c>--input-files</c>). Required.</summary>
    public string? InputFile { get; set; }

    /// <summary>Output SARIF file (<c>--output-file</c>). Required.</summary>
    public string? OutputFile { get; set; }

    /// <summary>
    /// Overwrite an existing output file (<c>--force</c>). Default true, so that a second run in the
    /// same workspace works; when false the converter exits 1 if the file is already there.
    /// </summary>
    public bool Force { get; set; } = true;

    protected override string BinaryName => "axe-sarif-converter";

    protected override void Validate()
    {
        if (string.IsNullOrEmpty(InputFile))
            throw new InvalidOperationException("InputFile is required (set via SetInputFile) — the axe JSON to convert.");
        if (string.IsNullOrEmpty(OutputFile))
            throw new InvalidOperationException("OutputFile is required (set via SetOutputFile) — the SARIF destination path.");
    }

    protected override IEnumerable<string> BuildVerbArguments()
    {
        yield return "--input-files"; yield return InputFile!;
        yield return "--output-file"; yield return OutputFile!;
        if (Force) yield return "--force";
    }
}

/// <summary>Fluent setters for <see cref="AxeCoreSarifConvertSettings"/>.</summary>
public static class AxeCoreSarifConvertSettingsExtensions
{
    public static AxeCoreSarifConvertSettings SetInputFile(this AxeCoreSarifConvertSettings s, string path) { s.InputFile = path; return s; }
    public static AxeCoreSarifConvertSettings SetOutputFile(this AxeCoreSarifConvertSettings s, string path) { s.OutputFile = path; return s; }
    public static AxeCoreSarifConvertSettings SetForce(this AxeCoreSarifConvertSettings s, bool v = true) { s.Force = v; return s; }
}
