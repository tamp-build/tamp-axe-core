# Tamp.AxeCore

> Tamp CommandPlan wrappers for standalone web accessibility scanning — `@axe-core/cli` for the scan itself and `axe-sarif-converter` for the JSON → SARIF emission that feeds the Tamp security pipeline.

| Package | Status |
|---|---|
| `Tamp.AxeCore` | 0.3.0 |

## Install

```bash
dotnet add package Tamp.AxeCore
```

Multi-targets net10 / net11. The wrapper is .NET; it shells out to two npm-distributed CLIs (`axe` and `axe-sarif-converter`) that live in your project's `node_modules` (or a global install). See [Binary resolution](#binary-resolution) below for the resolution order the wrapper uses.

## When to use this — and when NOT to

**Use `Tamp.AxeCore`** when you want to scan a **deployed URL** for accessibility violations from your build pipeline — typical for SaaS / public-facing apps where the security target probes a staging / preview environment after deploy.

**Don't use `Tamp.AxeCore`** if you already have Playwright tests. `@axe-core/playwright` is a JS-side library that runs `AxeBuilder({ page }).analyze()` from inside your existing test files — install via `Tamp.Npm` and the findings flow through your test results. No .NET wrapper layer needed (and no separate SARIF conversion step).

## Why two verbs

Unlike ESLint or Trivy, `@axe-core/cli` does **not** emit SARIF natively — it produces axe's own JSON shape. The Tamp security chain consumes SARIF, so a separate conversion step is needed. `Tamp.AxeCore` ships both verbs:

- `AxeCore.Scan(...)` — wraps `@axe-core/cli`, produces raw axe JSON.
- `AxeCore.ConvertToSarif(...)` — wraps `axe-sarif-converter`, converts that JSON to SARIF 2.1.0.

Both `axe` and `axe-sarif-converter` are separate npm packages — install both in your project's devDependencies:

```bash
pnpm add -D @axe-core/cli axe-sarif-converter
# or
npm install -D @axe-core/cli axe-sarif-converter
```

## Quick start — skippable security-pipeline target

```csharp
using Tamp;
using Tamp.AxeCore;

[Parameter] readonly string StagingUrl = "https://staging.example.com";
AbsolutePath WebRoot => RootDirectory / "web";
AbsolutePath SecurityArtifacts => RootDirectory / "artifacts" / "security";

Target SecurityScanAxeCore => _ => _
    .Description("Standalone a11y scan against the deployed staging URL.")
    .Executes(() =>
    {
        if (!AxeCoreBinaryResolver.IsAvailable(WebRoot))
        {
            Log.Info("[security] AxeCore skipped — toolchain not installed at {Dir}", WebRoot);
            return;
        }

        SecurityArtifacts.CreateDirectory();
        var json  = SecurityArtifacts / "axe.json";
        var sarif = SecurityArtifacts / "axe.sarif";

        var scanPlan = AxeCore.Scan(s => s
            .SetWorkingDirectory(WebRoot)
            .AddUrl(StagingUrl)
            .SetOutputFile(json)
            .AddTag("wcag2a").AddTag("wcag2aa").AddTag("wcag21aa").AddTag("best-practice")
            .SetNoSandbox()          // required for Docker/CI containers
            .SetTimeoutSeconds(60)
            .SetLoadDelayMs(2000));

        var scanExit = ProcessRunner.Execute(scanPlan);
        // axe exits 1 on violations when --exit is set; treat 0 and 1 as successful scan.
        if (scanExit > 1) throw new InvalidOperationException($"axe-core failed with exit {scanExit}.");

        var sarifPlan = AxeCore.ConvertToSarif(s => s
            .SetWorkingDirectory(WebRoot)
            .SetInputFile(json)
            .SetOutputFile(sarif));
        ProcessRunner.Run(sarifPlan);   // throws when the conversion fails

        // 0.1.1+ — stamp `properties.tags: ["accessibility"]` on every result so the
        // downstream SARIF consumer can route by category without scanner-name heuristics.
        AxeCoreSarif.AnnotateResults(sarif, "accessibility");

        // sarif is now ready for /ingest/findings (tamp-ingest-v1).
    });
```

## Verb surface (v1)

### `AxeCore.Scan` — `axe <urls...> --dir <directory> --save <file name> [flags]`

| Setting | CLI flag | Required |
|---|---|---|
| `AddUrl(url)` | positional (repeatable) | ≥1 |
| `SetOutputFile(json)` | `--dir <directory>` + `--save <file name>` (no `--dir` for a bare file name) | yes |
| `AddRule(id)` (repeatable) | `--rules <id,id,...>` | no |
| `AddTag(tag)` (repeatable) | `--tags <tag,tag,...>` | no |
| `AddInclude(selector)` (repeatable) | `--include <selector,selector,...>` | no |
| `AddExclude(selector)` (repeatable) | `--exclude <selector,selector,...>` | no |
| `SetBrowser(name)` | `--browser <name>` | no |
| `SetChromePath(path)` | `--chrome-path <path>` | no |
| `SetChromedriverPath(path)` | `--chromedriver-path <path>` | no |
| `AddChromeOption(name)` (repeatable) | `--chrome-options <name,name,...>` | no |
| `SetExit(true)` (default) | `--exit` | — |
| `SetTimeoutSeconds(n)` | `--timeout <n>` | no |
| `SetLoadDelayMs(ms)` | `--load-delay <ms>` | no |
| `SetNoSandbox(true)` | adds `no-sandbox` to `--chrome-options` | no |
| `SetNoReporter(true)` | `--no-reporter` | no |

Common WCAG tags: `wcag2a`, `wcag2aa`, `wcag21aa`, `wcag22aa`, `best-practice`. Combine to scope the rule set.

**Output path.** An absolute path, or one relative to the working directory. `axe` creates the directory.

**Selectors.** `axe` splits its selector lists at every `,` and `;`. A plain list such as `main, #content` is fine; a selector with a comma or semicolon inside brackets or quotes, such as `:is(a, b)`, would arrive in pieces, so building the plan throws and names it.

**Chrome settings and `SetBrowser`.** `axe` accepts Chrome options only for its default browser, headless Chrome, which you get by not calling `SetBrowser`. `SetNoSandbox` or `AddChromeOption` together with `SetBrowser` throws when the plan is built. `axe` ignores `SetChromePath` and `SetChromedriverPath` when a browser is named.

### `AxeCore.ConvertToSarif` — `axe-sarif-converter --input-files <json> --output-file <sarif> --force`

| Setting | CLI flag | Required |
|---|---|---|
| `SetInputFile(json)` | `--input-files <json>` | yes |
| `SetOutputFile(sarif)` | `--output-file <sarif>` | yes |
| `SetForce(true)` (default) | `--force` — overwrite an existing output file | — |

The output SARIF 2.1.0 plugs straight into the [tamp-ingest-v1](https://github.com/tamp-build/tamp-findings#tamp-ingest-v1) `/ingest/findings` contract.

## Source-side category tagging (0.1.1+)

`@axe-core/cli` + `axe-sarif-converter` produce SARIF 2.1.0 but don't stamp a category property on each result. Downstream sinks consuming SARIF from multiple scanners end up doing scanner-name string-matching to route findings into severity / sub-category buckets. `AxeCoreSarif.AnnotateResults` injects `properties.tags` on every result after conversion so consumers can route by tag instead — matches what Trivy emits natively.

```csharp
AxeCoreSarif.AnnotateResults(sarifPath, "accessibility");
// every runs[*].results[*].properties.tags now includes "accessibility"
```

- **Idempotent.** Re-running with the same tag is a no-op; existing tags preserved; case-sensitive dedup per SARIF spec.
- **Preserves other properties** untouched (severity, custom fields, etc.).
- **Defensive against malformed input** — if `properties.tags` exists but isn't a JSON array, the annotator replaces it with a fresh array rather than throwing.
- **No new dependency surface** — uses `System.Text.Json.Nodes.JsonNode` from the BCL.
- Throws `ArgumentNullException` / `FileNotFoundException` / `InvalidDataException` on bad input.

Typical tags: `"accessibility"` (matches the `tamp-ingest-v1` `SubCategory` vocabulary), `"wcag2aa"`, `"axe-core"` (scanner name), or domain-specific labels you want downstream sinks to route by.

## Binary resolution

Neither `axe` nor `axe-sarif-converter` are .NET tools — both ship as npm packages. The wrapper resolves them at `Scan(...)` / `ConvertToSarif(...)` time in priority order:

1. **Project-local** — `{WorkingDirectory}/node_modules/.bin/<binary>` (or `<binary>.cmd` on Windows). Preferred because the project's exact pinned versions run.
2. **Global** — `<binary>` on `PATH`.
3. **Not found** — `ToCommandPlan()` throws `InvalidOperationException` with an actionable message.

Only an installed binary counts, so install the project's packages (`npm ci`, `pnpm install`) before the scan. A lockfile alone does not make the tools available, and the wrapper never lets `npm exec` download them.

### Pre-flighting (skip when not installed)

`AxeCoreBinaryResolver.IsAvailable(workingDirectory)` returns `true` only when **both** `axe` and `axe-sarif-converter` are installed. Use it to skip the security-pipeline target cleanly when the a11y toolchain isn't installed:

```csharp
if (!AxeCoreBinaryResolver.IsAvailable(WebRoot)) return;
```

For finer-grained checks, call `TryResolveAxe(...)` / `TryResolveSarifConverter(...)` directly.

### Overriding resolution explicitly

```csharp
var binary = new AxeCoreBinaryResolution
{
    Executable = "/opt/ci/axe/4.10.0/axe",
    Source = AxeCoreResolutionSource.Explicit,
};

var plan = AxeCore.Scan(s => s
    .SetBinary(binary)
    .AddUrl("https://staging.example.com")
    .SetOutputFile("axe.json"));
```

## Exit-code semantics

`@axe-core/cli` follows the linter convention; mirrors `Tamp.OpenGrep` / `Tamp.Eslint.V9`:

| Exit | Meaning | Treat as |
|---|---|---|
| `0` | Clean run, no findings | success |
| `1` | Violations reported (when `--exit` is set, which is the default) | success (findings are still a successful scan) |
| `2+` | Tool / config / browser error | failure |

A security-pipeline target should only throw on `exit > 1`.

## Browser runtime

`@axe-core/cli` drives headless Chrome through ChromeDriver. It brings a ChromeDriver, not a browser, and the two must have the same major version. To install a matching pair:

```bash
npx browser-driver-manager install chrome
```

- For a Chrome in a non-default place, pass its path with `SetChromePath(path)`.
- When the installed Chrome does not match the bundled ChromeDriver, pass a matching one with `SetChromedriverPath(path)`.
- In Docker and other unprivileged containers, call `SetNoSandbox()`. If Chrome crashes for lack of shared memory, add `AddChromeOption("disable-dev-shm-usage")`.

## Settings authoring — fluent or object-init

Both styles produce identical `CommandPlan`s; fluent is canonical in docs.

## License

MIT — see [LICENSE](LICENSE).
