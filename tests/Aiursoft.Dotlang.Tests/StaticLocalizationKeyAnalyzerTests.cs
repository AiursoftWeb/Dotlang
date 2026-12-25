using System.Collections.Immutable;
using Aiursoft.Dotlang.Analyzers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aiursoft.Dotlang.Tests;

[TestClass]
public class StaticLocalizationKeyAnalyzerTests
{
    private const string LocalizationStubs = """
        namespace Microsoft.Extensions.Localization
        {
            public interface IStringLocalizer
            {
                string this[string name] { get; }
                string this[string name, params object[] arguments] { get; }
            }

            public interface IStringLocalizer<out T> : IStringLocalizer { }
        }

        namespace Microsoft.AspNetCore.Mvc.Localization
        {
            public interface IHtmlLocalizer
            {
                string this[string name] { get; }
                string this[string name, params object[] arguments] { get; }
            }

            public interface IHtmlLocalizer<out T> : IHtmlLocalizer { }

            public interface IViewLocalizer : IHtmlLocalizer { }
        }
        """;

    private static async Task<ImmutableArray<Diagnostic>> AnalyzeAsync(string source, string filePath = "Test.cs")
    {
        var parseOptions = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        var trees = new[]
        {
            CSharpSyntaxTree.ParseText(LocalizationStubs, parseOptions, path: "Stubs.cs"),
            CSharpSyntaxTree.ParseText(source, parseOptions, path: filePath)
        };

        var references = AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => !a.IsDynamic && !string.IsNullOrEmpty(a.Location))
            .Select(a => MetadataReference.CreateFromFile(a.Location))
            .Cast<MetadataReference>()
            .ToArray();

        var compilation = CSharpCompilation.Create(
            "AnalyzerTestAssembly",
            trees,
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var analyzers = ImmutableArray.Create<DiagnosticAnalyzer>(new StaticLocalizationKeyAnalyzer());
        var withAnalyzers = compilation.WithAnalyzers(analyzers);
        var diagnostics = await withAnalyzers.GetAnalyzerDiagnosticsAsync();
        return diagnostics.Where(d => d.Id == StaticLocalizationKeyAnalyzer.DiagnosticId).ToImmutableArray();
    }

    [TestMethod]
    public async Task AllowsDirectStringLiteralsAndFormatArguments()
    {
        const string source = """
            using System.Collections.Generic;
            using Microsoft.AspNetCore.Mvc.Localization;
            using Microsoft.Extensions.Localization;

            public class Sample
            {
                public void Run(
                    IStringLocalizer localizer,
                    IStringLocalizer<Sample> genericLocalizer,
                    IViewLocalizer viewLocalizer,
                    Dictionary<string, string> dict,
                    int count,
                    string dynamicKey)
                {
                    _ = localizer["Hello"];
                    _ = localizer["Total {0} items", count];
                    _ = genericLocalizer[@"Verbatim text"];
                    _ = viewLocalizer["Welcome"];
                    _ = dict[dynamicKey];
                }
            }
            """;

        var diagnostics = await AnalyzeAsync(source);
        Assert.AreEqual(0, diagnostics.Length);
    }

    [TestMethod]
    public async Task FlagsDynamicLocalizationKeys()
    {
        const string source = """
            using Microsoft.AspNetCore.Mvc.Localization;
            using Microsoft.Extensions.Localization;

            public enum Status { Active }

            public class Sample
            {
                private const string ConstKey = "Const title";

                public void Run(
                    IStringLocalizer localizer,
                    IViewLocalizer Localizer,
                    bool flag,
                    int count,
                    string message,
                    Status status)
                {
                    _ = Localizer[flag ? "Hide" : "Show"];
                    _ = localizer[$"Total {count} items"];
                    _ = localizer["Error: " + message];
                    _ = localizer[message];
                    _ = localizer[status.ToString()];
                    _ = localizer[ConstKey];
                }
            }
            """;

        var diagnostics = await AnalyzeAsync(source);
        Assert.AreEqual(6, diagnostics.Length);
        Assert.IsTrue(diagnostics.All(d => d.Severity == DiagnosticSeverity.Error));
    }

    [TestMethod]
    public async Task ReportsRazorGeneratedViewDiagnosticsAtCshtmlLine()
    {
        const string source = """
            using Microsoft.AspNetCore.Mvc.Localization;

            public class Views_Home_Index
            {
                public IViewLocalizer Localizer { get; set; } = null!;

                public void Execute()
                {
            #line 12 "Views/Home/Index.cshtml"
                    _ = Localizer[GetType().Name];
            #line default
                }
            }
            """;

        var diagnostics = await AnalyzeAsync(source, filePath: "obj/Debug/net10.0/Views_Home_Index.g.cs");
        Assert.AreEqual(1, diagnostics.Length);
        var mapped = diagnostics[0].Location.GetMappedLineSpan();
        Assert.AreEqual("Views/Home/Index.cshtml", mapped.Path);
        Assert.AreEqual(11, mapped.StartLinePosition.Line); // 0-based line 11 == 1-based line 12
    }

    [TestMethod]
    public async Task IgnoresNonRazorGeneratedFiles()
    {
        const string source = """
            using Microsoft.Extensions.Localization;

            public class AutoGeneratedHelper
            {
                public void Run(IStringLocalizer localizer, string key)
                {
                    _ = localizer[key];
                }
            }
            """;

        var diagnostics = await AnalyzeAsync(source, filePath: "obj/Debug/net10.0/Helper.g.cs");
        Assert.AreEqual(0, diagnostics.Length);
    }

    [TestMethod]
    public async Task IgnoresDedicatedMetadataLocalizers()
    {
        const string source = """
            using Microsoft.Extensions.Localization;

            public class AppPermissions { }
            public class SettingsMap { }

            public class Sample
            {
                private readonly IStringLocalizer<AppPermissions> _permissionLocalizer = null!;

                public void Run(
                    IStringLocalizer<AppPermissions> PermissionLocalizer,
                    IStringLocalizer<SettingsMap> settingsLocalizer,
                    string name,
                    string description)
                {
                    _ = PermissionLocalizer[name];
                    _ = _permissionLocalizer[description];
                    _ = settingsLocalizer[name];
                }
            }
            """;

        var diagnostics = await AnalyzeAsync(source);
        Assert.AreEqual(0, diagnostics.Length);
    }

    [TestMethod]
    public async Task RespectsPragmaWarningDisable()
    {
        const string source = """
            using Microsoft.Extensions.Localization;

            public class Sample
            {
                public void Run(IStringLocalizer localizer, string key)
                {
            #pragma warning disable DL0001
                    _ = localizer[key];
            #pragma warning restore DL0001
                }
            }
            """;

        var diagnostics = await AnalyzeAsync(source);
        Assert.AreEqual(0, diagnostics.Length);
    }

    [TestMethod]
    public async Task CoversFieldLocalParenthesizedAndMethodReceiverEdgeCases()
    {
        const string source = """
            using Microsoft.AspNetCore.Mvc.Localization;
            using Microsoft.Extensions.Localization;

            public interface ICustomLocalizer : IStringLocalizer { }

            public class Sample
            {
                private readonly IHtmlLocalizer<Sample> _localizer = null!;

                private IStringLocalizer GetLocalizer() => null!;

                public void Run(ICustomLocalizer localizer, string key)
                {
                    IStringLocalizer Localizer = localizer;
                    _ = _localizer[key];
                    _ = Localizer[key];
                    _ = localizer[("Parenthesized Literal")];
                    _ = GetLocalizer()[key];
                }
            }
            """;

        var diagnostics = await AnalyzeAsync(source);
        Assert.AreEqual(2, diagnostics.Length);
    }

    [TestMethod]
    public async Task HandlesRazorGeneratedDotGeneratedCsAndEmptyPath()
    {
        const string razorSource = """
            using Microsoft.AspNetCore.Mvc.Localization;

            public class Components_Nav
            {
                public IViewLocalizer Localizer { get; set; } = null!;

                public void Build(string key)
                {
            #line 5 "Components/Nav.razor"
                    _ = Localizer[key];
            #line default
                }
            }
            """;

        var razorDiags = await AnalyzeAsync(razorSource, filePath: "obj/Components_Nav.generated.cs");
        Assert.AreEqual(1, razorDiags.Length);

        var emptyPathDiags = await AnalyzeAsync(razorSource, filePath: string.Empty);
        Assert.AreEqual(1, emptyPathDiags.Length);
    }
}
