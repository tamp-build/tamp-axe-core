using System.Linq;
using Bogus;
using Tamp;
using Tamp.AxeCore;
using Xunit;

namespace Tamp.AxeCore.Tests;

// Serialize with AxeCoreBinaryResolverTests — both mutate process-wide PATH.
[Collection("AxeCorePathSensitive")]
public sealed class AxeCoreTests
{
    private static AxeCoreBinaryResolution FakeAxeBinary() => new()
    {
        Executable = OperatingSystem.IsWindows() ? "C:\\fake\\axe.cmd" : "/fake/axe",
        Source = AxeCoreResolutionSource.Explicit,
    };

    private static AxeCoreBinaryResolution FakeConverterBinary() => new()
    {
        Executable = OperatingSystem.IsWindows() ? "C:\\fake\\axe-sarif-converter.cmd" : "/fake/axe-sarif-converter",
        Source = AxeCoreResolutionSource.Explicit,
    };

    private static int IndexOf(IReadOnlyList<string> args, string token)
    {
        for (var i = 0; i < args.Count; i++) if (args[i] == token) return i;
        return -1;
    }

    // ============== Scan verb ==============

    [Fact]
    public void Scan_Single_Url_Then_Save_Flag()
    {
        var plan = AxeCore.Scan(s => s
            .SetBinary(FakeAxeBinary())
            .AddUrl("https://example.com/admin")
            .SetOutputFile("axe.json"));

        Assert.Equal("https://example.com/admin", plan.Arguments[0]);
        var idx = IndexOf(plan.Arguments, "--save");
        Assert.Equal("axe.json", plan.Arguments[idx + 1]);
    }

    [Fact]
    public void Scan_Multiple_Urls_All_Lead()
    {
        var plan = AxeCore.Scan(s => s
            .SetBinary(FakeAxeBinary())
            .AddUrl("https://a.example.com")
            .AddUrl("https://b.example.com")
            .AddUrl("https://c.example.com")
            .SetOutputFile("axe.json"));

        Assert.Equal(new[] { "https://a.example.com", "https://b.example.com", "https://c.example.com" },
            plan.Arguments.Take(3).ToArray());
    }

    [Fact]
    public void Scan_Without_Url_Throws()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => AxeCore.Scan(s => s
            .SetBinary(FakeAxeBinary())
            .SetOutputFile("out.json")));
        Assert.Contains("URL", ex.Message);
    }

    [Fact]
    public void Scan_Without_OutputFile_Throws()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => AxeCore.Scan(s => s
            .SetBinary(FakeAxeBinary())
            .AddUrl("https://example.com")));
        Assert.Contains("OutputFile", ex.Message);
    }

    // ---- Output file (#21): axe appends --save to its output directory, so the directory goes in --dir ----

    [Fact]
    public void OutputFile_Absolute_Is_Split_Into_Dir_And_Save()
    {
        var plan = AxeCore.Scan(s => s
            .SetBinary(FakeAxeBinary()).AddUrl("https://x")
            .SetOutputFile("/work/artifacts/security/axe.json"));
        Assert.Equal(new[] { "https://x", "--dir", "/work/artifacts/security", "--save", "axe.json", "--exit" }, plan.Arguments);
    }

    [Fact]
    public void OutputFile_Relative_With_Directory_Is_Split_Into_Dir_And_Save()
    {
        var plan = AxeCore.Scan(s => s
            .SetBinary(FakeAxeBinary()).AddUrl("https://x")
            .SetWorkingDirectory("/work/web").SetOutputFile("artifacts/security/axe.json"));
        Assert.Equal(new[] { "https://x", "--dir", "artifacts/security", "--save", "axe.json", "--exit" }, plan.Arguments);
    }

    [Fact]
    public void OutputFile_Bare_Name_Has_No_Dir()
    {
        var plan = AxeCore.Scan(s => s
            .SetBinary(FakeAxeBinary()).AddUrl("https://x").SetOutputFile("axe.json"));
        Assert.Equal(new[] { "https://x", "--save", "axe.json", "--exit" }, plan.Arguments);
    }

    [Theory]
    [InlineData(true, @"C:\work\artifacts\axe.json", @"C:\work\artifacts", "axe.json")]
    [InlineData(true, @"C:\work/artifacts\sub/axe.json", @"C:\work/artifacts\sub", "axe.json")]
    [InlineData(true, @"C:\axe.json", @"C:\", "axe.json")]
    [InlineData(true, @"out\axe.json", "out", "axe.json")]
    [InlineData(true, "axe.json", null, "axe.json")]
    [InlineData(false, "/work/artifacts/axe.json", "/work/artifacts", "axe.json")]
    [InlineData(false, "/axe.json", "/", "axe.json")]
    [InlineData(false, @"/work/odd\name.json", "/work", @"odd\name.json")]
    public void SplitOutputFile_Follows_The_Platform(bool windows, string path, string? directory, string fileName)
    {
        Assert.Equal((directory, fileName), AxeCoreScanSettings.SplitOutputFile(path, windows));
    }

    [Fact]
    public void OutputFile_That_Names_A_Directory_Throws()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => AxeCore.Scan(s => s
            .SetBinary(FakeAxeBinary()).AddUrl("https://x").SetOutputFile("artifacts/")));
        Assert.Contains("artifacts/", ex.Message);
    }

    // ---- Rules + Tags (comma-joined) ----

    [Fact]
    public void Rules_Joined_With_Commas()
    {
        var plan = AxeCore.Scan(s => s
            .SetBinary(FakeAxeBinary()).AddUrl("https://x").SetOutputFile("out.json")
            .AddRule("color-contrast")
            .AddRule("region")
            .AddRule("landmark-one-main"));

        var idx = IndexOf(plan.Arguments, "--rules");
        Assert.Equal("color-contrast,region,landmark-one-main", plan.Arguments[idx + 1]);
        Assert.Single(plan.Arguments, a => a == "--rules");
    }

    [Fact]
    public void Tags_Joined_With_Commas_WCAG_Categories()
    {
        var plan = AxeCore.Scan(s => s
            .SetBinary(FakeAxeBinary()).AddUrl("https://x").SetOutputFile("out.json")
            .AddTag("wcag2a")
            .AddTag("wcag2aa")
            .AddTag("wcag21aa")
            .AddTag("best-practice"));

        var idx = IndexOf(plan.Arguments, "--tags");
        Assert.Equal("wcag2a,wcag2aa,wcag21aa,best-practice", plan.Arguments[idx + 1]);
    }

    [Fact]
    public void No_Rules_No_Tags_Omits_Both_Flags()
    {
        var plan = AxeCore.Scan(s => s
            .SetBinary(FakeAxeBinary()).AddUrl("https://x").SetOutputFile("out.json"));
        Assert.DoesNotContain("--rules", plan.Arguments);
        Assert.DoesNotContain("--tags", plan.Arguments);
    }

    // ---- Includes / Excludes ----

    // #22: axe keeps only the last occurrence of a repeated --include / --exclude.
    [Fact]
    public void Includes_Are_Joined_Into_One_Flag()
    {
        var plan = AxeCore.Scan(s => s
            .SetBinary(FakeAxeBinary()).AddUrl("https://x").SetOutputFile("out.json")
            .AddInclude("main")
            .AddInclude("#content"));

        Assert.Single(plan.Arguments, a => a == "--include");
        Assert.Equal("main,#content", plan.Arguments[IndexOf(plan.Arguments, "--include") + 1]);
    }

    [Fact]
    public void Excludes_Are_Joined_Into_One_Flag()
    {
        var plan = AxeCore.Scan(s => s
            .SetBinary(FakeAxeBinary()).AddUrl("https://x").SetOutputFile("out.json")
            .AddExclude(".third-party-widget")
            .AddExclude("[data-test='skip-axe']"));

        Assert.Single(plan.Arguments, a => a == "--exclude");
        Assert.Equal(".third-party-widget,[data-test='skip-axe']", plan.Arguments[IndexOf(plan.Arguments, "--exclude") + 1]);
    }

    [Theory]
    [InlineData(":is(a, b)")]
    [InlineData("[title='a,b']")]
    [InlineData("[title=\"a;b\"]")]
    [InlineData("[title='it\\'s, x']")]
    [InlineData(".w-1\\,5")]
    [InlineData("main, :not(.a, .b)")]
    public void Selector_That_axe_Would_Cut_Apart_Throws(string selector)
    {
        var include = Assert.Throws<InvalidOperationException>(() => AxeCore.Scan(s => s
            .SetBinary(FakeAxeBinary()).AddUrl("https://x").SetOutputFile("out.json").AddInclude(selector)));
        var exclude = Assert.Throws<InvalidOperationException>(() => AxeCore.Scan(s => s
            .SetBinary(FakeAxeBinary()).AddUrl("https://x").SetOutputFile("out.json").AddExclude(selector)));
        Assert.Contains(selector, include.Message);
        Assert.Contains(selector, exclude.Message);
    }

    // axe's split of a plain selector list gives the meaning CSS gives it, so these keep working.
    [Theory]
    [InlineData("main, #content")]
    [InlineData("#a;#b")]
    [InlineData(":not(.a), [title='x']")]
    [InlineData("main > p:nth-child(2)")]
    public void Plain_Selector_List_Passes_Through(string selector)
    {
        var plan = AxeCore.Scan(s => s
            .SetBinary(FakeAxeBinary()).AddUrl("https://x").SetOutputFile("out.json").AddInclude(selector));
        Assert.Equal(selector, plan.Arguments[IndexOf(plan.Arguments, "--include") + 1]);
    }

    // ---- Browser, Chrome path, ChromeDriver path ----

    [Theory]
    [InlineData("chrome")]
    [InlineData("firefox")]
    public void Browser_Emits_Flag(string browser)
    {
        var plan = AxeCore.Scan(s => s
            .SetBinary(FakeAxeBinary()).AddUrl("https://x").SetOutputFile("out.json")
            .SetBrowser(browser));
        var idx = IndexOf(plan.Arguments, "--browser");
        Assert.Equal(browser, plan.Arguments[idx + 1]);
    }

    [Fact]
    public void ChromePath_And_ChromedriverPath_Emit_Their_Flags()
    {
        var plan = AxeCore.Scan(s => s
            .SetBinary(FakeAxeBinary()).AddUrl("https://x").SetOutputFile("out.json")
            .SetChromePath("/opt/google/chrome/chrome")
            .SetChromedriverPath("/opt/chromedriver"));
        Assert.Equal(
            new[] { "https://x", "--save", "out.json", "--chrome-path", "/opt/google/chrome/chrome", "--chromedriver-path", "/opt/chromedriver", "--exit" },
            plan.Arguments);
    }

#pragma warning disable CS0618 // The old name must keep working.
    [Fact]
    public void ChromiumBinary_Old_Name_Emits_Chrome_Path()
    {
        var fluent = AxeCore.Scan(s => s
            .SetBinary(FakeAxeBinary()).AddUrl("https://x").SetOutputFile("out.json")
            .SetChromiumBinary("/opt/google/chrome/chrome"));

        var settings = new AxeCoreScanSettings { Binary = FakeAxeBinary(), OutputFile = "out.json", ChromiumBinary = "/opt/google/chrome/chrome" };
        settings.Urls.Add("https://x");

        Assert.Equal("/opt/google/chrome/chrome", fluent.Arguments[IndexOf(fluent.Arguments, "--chrome-path") + 1]);
        Assert.DoesNotContain("--chromium-binary", fluent.Arguments);
        Assert.Equal(fluent.Arguments, AxeCore.Scan(settings).Arguments);
        Assert.Equal("/opt/google/chrome/chrome", settings.ChromiumBinary);
    }
#pragma warning restore CS0618

    // ---- Behavioral flags ----

    [Fact]
    public void Exit_Default_True_Emits_Flag()
    {
        var plan = AxeCore.Scan(s => s
            .SetBinary(FakeAxeBinary()).AddUrl("https://x").SetOutputFile("out.json"));
        Assert.Contains("--exit", plan.Arguments);
    }

    [Fact]
    public void Exit_False_Omits_Flag()
    {
        var plan = AxeCore.Scan(s => s
            .SetBinary(FakeAxeBinary()).AddUrl("https://x").SetOutputFile("out.json")
            .SetExit(false));
        Assert.DoesNotContain("--exit", plan.Arguments);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(60)]
    [InlineData(300)]
    public void TimeoutSeconds_Emits_Value(int secs)
    {
        var plan = AxeCore.Scan(s => s
            .SetBinary(FakeAxeBinary()).AddUrl("https://x").SetOutputFile("out.json")
            .SetTimeoutSeconds(secs));
        var idx = IndexOf(plan.Arguments, "--timeout");
        Assert.Equal(secs.ToString(System.Globalization.CultureInfo.InvariantCulture), plan.Arguments[idx + 1]);
    }

    [Fact]
    public void LoadDelayMs_Emits_Value()
    {
        var plan = AxeCore.Scan(s => s
            .SetBinary(FakeAxeBinary()).AddUrl("https://x").SetOutputFile("out.json")
            .SetLoadDelayMs(2500));
        var idx = IndexOf(plan.Arguments, "--load-delay");
        Assert.Equal("2500", plan.Arguments[idx + 1]);
    }

    // #19: axe has no --no-sandbox; Chrome switches go through --chrome-options, without dashes.
    [Fact]
    public void NoSandbox_Goes_Through_Chrome_Options()
    {
        var plan = AxeCore.Scan(s => s
            .SetBinary(FakeAxeBinary()).AddUrl("https://x").SetOutputFile("out.json")
            .SetNoSandbox());
        Assert.Equal(new[] { "https://x", "--save", "out.json", "--chrome-options", "no-sandbox", "--exit" }, plan.Arguments);
    }

    [Fact]
    public void ChromeOptions_Join_With_NoSandbox_Without_Dashes_Or_Duplicates()
    {
        var plan = AxeCore.Scan(s => s
            .SetBinary(FakeAxeBinary()).AddUrl("https://x").SetOutputFile("out.json")
            .AddChromeOption("--disable-dev-shm-usage")
            .AddChromeOption("no-sandbox")
            .SetNoSandbox());
        Assert.Single(plan.Arguments, a => a == "--chrome-options");
        Assert.Equal("no-sandbox,disable-dev-shm-usage", plan.Arguments[IndexOf(plan.Arguments, "--chrome-options") + 1]);
    }

    [Theory]
    [InlineData("window-size=1280,1024")]
    [InlineData("a;b")]
    [InlineData("--")]
    public void ChromeOption_That_Cannot_Be_Passed_Throws(string option)
    {
        Assert.Throws<InvalidOperationException>(() => AxeCore.Scan(s => s
            .SetBinary(FakeAxeBinary()).AddUrl("https://x").SetOutputFile("out.json")
            .AddChromeOption(option)));
    }

    [Fact]
    public void ChromeOptions_With_Explicit_Browser_Throw()
    {
        var sandbox = Assert.Throws<InvalidOperationException>(() => AxeCore.Scan(s => s
            .SetBinary(FakeAxeBinary()).AddUrl("https://x").SetOutputFile("out.json")
            .SetBrowser("chrome").SetNoSandbox()));
        Assert.Throws<InvalidOperationException>(() => AxeCore.Scan(s => s
            .SetBinary(FakeAxeBinary()).AddUrl("https://x").SetOutputFile("out.json")
            .SetBrowser("firefox").AddChromeOption("disable-gpu")));
        Assert.Contains("Leave Browser unset", sandbox.Message);
    }

    [Fact]
    public void NoReporter_Emits_Flag()
    {
        var plan = AxeCore.Scan(s => s
            .SetBinary(FakeAxeBinary()).AddUrl("https://x").SetOutputFile("out.json")
            .SetNoReporter());
        Assert.Contains("--no-reporter", plan.Arguments);
    }

    // ---- Binary resolution (Scan) ----

    [Fact]
    public void Scan_Binary_Executable_Flows_To_CommandPlan_Executable()
    {
        var plan = AxeCore.Scan(s => s
            .SetBinary(FakeAxeBinary()).AddUrl("https://x").SetOutputFile("out.json"));
        Assert.Equal(FakeAxeBinary().Executable, plan.Executable);
    }

    [Fact]
    public void Scan_Binary_PrefixArguments_Lead_The_Arg_List()
    {
        var binary = new AxeCoreBinaryResolution
        {
            Executable = "/usr/local/bin/pnpm",
            PrefixArguments = new[] { "exec", "axe" },
            Source = AxeCoreResolutionSource.Pnpm,
        };

        var plan = AxeCore.Scan(s => s
            .SetBinary(binary)
            .AddUrl("https://x").SetOutputFile("out.json"));

        Assert.Equal("/usr/local/bin/pnpm", plan.Executable);
        Assert.Equal(new[] { "exec", "axe", "https://x" }, plan.Arguments.Take(3).ToArray());
    }

    [Fact]
    public void Scan_No_Binary_And_No_Auto_Resolve_Throws_With_Actionable_Message()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "tamp-axe-tests-" + Guid.NewGuid().ToString("N")[..8]);
        var emptyPath = Path.Combine(Path.GetTempPath(), "tamp-axe-emptypath-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        Directory.CreateDirectory(emptyPath);
        var originalPath = Environment.GetEnvironmentVariable("PATH");
        try
        {
            Environment.SetEnvironmentVariable("PATH", emptyPath);

            var ex = Assert.Throws<InvalidOperationException>(() =>
                AxeCore.Scan(s => s.AddUrl("https://x").SetOutputFile("out.json").SetWorkingDirectory(tempDir)));

            Assert.Contains("axe", ex.Message);
            Assert.Contains("IsAvailable", ex.Message);
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", originalPath);
            try { Directory.Delete(tempDir, recursive: true); } catch { }
            try { Directory.Delete(emptyPath, recursive: true); } catch { }
        }
    }

    // ---- Cross-cutting (Scan) ----

    [Fact]
    public void WorkingDirectory_Propagates()
    {
        var plan = AxeCore.Scan(s => s
            .SetBinary(FakeAxeBinary()).AddUrl("https://x").SetOutputFile("out.json")
            .SetWorkingDirectory("/tmp/web"));
        Assert.Equal("/tmp/web", plan.WorkingDirectory);
    }

    [Fact]
    public void Environment_Variables_Propagate()
    {
        var plan = AxeCore.Scan(s => s
            .SetBinary(FakeAxeBinary()).AddUrl("https://x").SetOutputFile("out.json")
            .SetEnvironmentVariable("PUPPETEER_SKIP_DOWNLOAD", "true"));
        Assert.Equal("true", plan.Environment["PUPPETEER_SKIP_DOWNLOAD"]);
    }

    // ---- Object-init parity (Scan) ----

    [Fact]
    public void Scan_ObjectInit_Identical_To_Fluent()
    {
        var bin = FakeAxeBinary();
        var fluent = AxeCore.Scan(s => s
            .SetBinary(bin)
            .AddUrl("https://staging.example.com")
            .SetOutputFile("artifacts/axe.json")
            .AddTag("wcag2a").AddTag("wcag2aa")
            .AddExclude(".third-party")
            .SetChromePath("/opt/chrome")
            .SetExit()
            .SetTimeoutSeconds(60)
            .SetNoSandbox());

        var settings = new AxeCoreScanSettings
        {
            Binary = bin,
            OutputFile = "artifacts/axe.json",
            ChromePath = "/opt/chrome",
            Exit = true,
            TimeoutSeconds = 60,
            NoSandbox = true,
        };
        settings.Urls.Add("https://staging.example.com");
        settings.Tags.Add("wcag2a");
        settings.Tags.Add("wcag2aa");
        settings.Excludes.Add(".third-party");
        var objInit = AxeCore.Scan(settings);

        Assert.Equal(fluent.Arguments, objInit.Arguments);
        Assert.Equal(fluent.Executable, objInit.Executable);
    }

    // ---- Realistic CI invocation ----

    [Fact]
    public void Realistic_Security_Pipeline_Scan_Shape()
    {
        var bin = new AxeCoreBinaryResolution
        {
            Executable = "/work/web/node_modules/.bin/axe",
            Source = AxeCoreResolutionSource.ProjectLocal,
        };

        var plan = AxeCore.Scan(s => s
            .SetBinary(bin)
            .SetWorkingDirectory("/work/web")
            .AddUrl("https://staging.example.com/")
            .AddUrl("https://staging.example.com/admin")
            .SetOutputFile("/work/artifacts/security/axe.json")
            .AddTag("wcag2a").AddTag("wcag2aa").AddTag("wcag21aa").AddTag("best-practice")
            .AddExclude(".third-party-widget")
            .SetExit()
            .SetTimeoutSeconds(60)
            .SetLoadDelayMs(2000)
            .SetNoSandbox()
            .SetNoReporter());

        Assert.Equal("/work/web/node_modules/.bin/axe", plan.Executable);
        Assert.Equal("/work/web", plan.WorkingDirectory);

        Assert.Equal(
            new[]
            {
                "https://staging.example.com/", "https://staging.example.com/admin",
                "--dir", "/work/artifacts/security", "--save", "axe.json",
                "--tags", "wcag2a,wcag2aa,wcag21aa,best-practice",
                "--exclude", ".third-party-widget",
                "--chrome-options", "no-sandbox",
                "--exit",
                "--timeout", "60",
                "--load-delay", "2000",
                "--no-reporter",
            },
            plan.Arguments);
    }

    // ============== ConvertToSarif verb ==============

    // #18: the converter has no positional arguments; both paths are required options.
    [Fact]
    public void ConvertToSarif_Names_Both_Files_And_Overwrites()
    {
        var plan = AxeCore.ConvertToSarif(s => s
            .SetBinary(FakeConverterBinary())
            .SetInputFile("axe.json")
            .SetOutputFile("axe.sarif"));

        Assert.Equal(new[] { "--input-files", "axe.json", "--output-file", "axe.sarif", "--force" }, plan.Arguments);
    }

    [Fact]
    public void ConvertToSarif_Force_False_Omits_Flag()
    {
        var plan = AxeCore.ConvertToSarif(s => s
            .SetBinary(FakeConverterBinary())
            .SetInputFile("axe.json")
            .SetOutputFile("axe.sarif")
            .SetForce(false));

        Assert.Equal(new[] { "--input-files", "axe.json", "--output-file", "axe.sarif" }, plan.Arguments);
    }

    [Fact]
    public void ConvertToSarif_Without_Input_Throws()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => AxeCore.ConvertToSarif(s => s
            .SetBinary(FakeConverterBinary())
            .SetOutputFile("axe.sarif")));
        Assert.Contains("InputFile", ex.Message);
    }

    [Fact]
    public void ConvertToSarif_Without_Output_Throws()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => AxeCore.ConvertToSarif(s => s
            .SetBinary(FakeConverterBinary())
            .SetInputFile("axe.json")));
        Assert.Contains("OutputFile", ex.Message);
    }

    [Fact]
    public void ConvertToSarif_Binary_PrefixArguments_Lead_The_Arg_List()
    {
        var binary = new AxeCoreBinaryResolution
        {
            Executable = "/usr/local/bin/npm",
            PrefixArguments = new[] { "exec", "--no", "--package=axe-sarif-converter", "--", "axe-sarif-converter" },
            Source = AxeCoreResolutionSource.Npm,
        };

        var plan = AxeCore.ConvertToSarif(s => s
            .SetBinary(binary)
            .SetInputFile("axe.json")
            .SetOutputFile("axe.sarif"));

        Assert.Equal("/usr/local/bin/npm", plan.Executable);
        Assert.Equal(
            new[] { "exec", "--no", "--package=axe-sarif-converter", "--", "axe-sarif-converter", "--input-files", "axe.json" },
            plan.Arguments.Take(7).ToArray());
    }

    [Fact]
    public void ConvertToSarif_Working_Directory_And_Env_Propagate()
    {
        var plan = AxeCore.ConvertToSarif(s => s
            .SetBinary(FakeConverterBinary())
            .SetInputFile("axe.json")
            .SetOutputFile("axe.sarif")
            .SetWorkingDirectory("/work/web")
            .SetEnvironmentVariable("NODE_ENV", "production"));
        Assert.Equal("/work/web", plan.WorkingDirectory);
        Assert.Equal("production", plan.Environment["NODE_ENV"]);
    }

    [Fact]
    public void ConvertToSarif_ObjectInit_Identical_To_Fluent()
    {
        var bin = FakeConverterBinary();
        var fluent = AxeCore.ConvertToSarif(s => s
            .SetBinary(bin)
            .SetInputFile("axe.json")
            .SetOutputFile("axe.sarif"));
        var objInit = AxeCore.ConvertToSarif(new AxeCoreSarifConvertSettings
        {
            Binary = bin,
            InputFile = "axe.json",
            OutputFile = "axe.sarif",
        });
        Assert.Equal(fluent.Arguments, objInit.Arguments);
        Assert.Equal(fluent.Executable, objInit.Executable);
    }

    // ---- Boundary fuzz ----

    [Theory]
    [InlineData("https://example.com/path with spaces")]
    [InlineData("https://example.com/Δ-π")]
    [InlineData("https://example.com/sub'quote")]
    public void Url_Roundtrips_Verbatim(string url)
    {
        var plan = AxeCore.Scan(s => s
            .SetBinary(FakeAxeBinary()).AddUrl(url).SetOutputFile("out.json"));
        Assert.Equal(url, plan.Arguments[0]);
    }

    [Fact]
    public void Bulk_Rules_And_Tags_All_Emit_Joined()
    {
        var faker = new Faker();
        var rules = Enumerable.Range(0, 15)
            .Select(_ => faker.Hacker.Noun() + "-rule")
            .Distinct()
            .ToList();
        var tags = new[] { "wcag2a", "wcag2aa", "wcag21aa", "wcag22aa", "best-practice" };

        var plan = AxeCore.Scan(s =>
        {
            s.SetBinary(FakeAxeBinary()).AddUrl("https://x").SetOutputFile("out.json");
            foreach (var r in rules) s.AddRule(r);
            foreach (var t in tags) s.AddTag(t);
        });

        var rulesIdx = IndexOf(plan.Arguments, "--rules");
        var tagsIdx = IndexOf(plan.Arguments, "--tags");
        Assert.Equal(string.Join(",", rules), plan.Arguments[rulesIdx + 1]);
        Assert.Equal(string.Join(",", tags), plan.Arguments[tagsIdx + 1]);
    }
}
