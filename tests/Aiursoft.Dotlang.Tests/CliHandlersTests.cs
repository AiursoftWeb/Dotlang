using Aiursoft.CommandFramework;
using Aiursoft.CommandFramework.Models;
using Aiursoft.Dotlang.AspNetTranslate;
using Aiursoft.Dotlang.AspNetTranslate.Services;
using Aiursoft.Dotlang.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace Aiursoft.Dotlang.Tests;

[TestClass]
public class CliHandlersTests
{
    private string _tempDir = null!;

    [TestInitialize]
    public void Setup()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"dotlang-cli-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, true);
        }
    }

    private static NestedCommandApp CreateApp() =>
        new NestedCommandApp()
            .WithGlobalOptions(CommonOptionsProvider.DryRunOption)
            .WithGlobalOptions(CommonOptionsProvider.VerboseOption)
            .WithFeature(new GenerateResxForViewsHandler())
            .WithFeature(new GenerateResxForCsharpHandler())
            .WithFeature(new GenerateResxForDataAnnotationsHandler())
            .WithFeature(new WrapCodeHandler())
            .WithFeature(new AutoGenerateViewInjectionsForAiursoftTemplateHandler())
            .WithFeature(new AutoDedupResxKeysHandler())
            .WithFeature(new FolderTranslateHandler());

    [TestMethod]
    public void ProgramEntryPoint_HelpReturnsZero()
    {
        var dotlangAssembly = AppDomain.CurrentDomain.GetAssemblies()
            .FirstOrDefault(a => a.GetName().Name == "dotlang")
            ?? System.Reflection.Assembly.Load("dotlang");
        var entryPoint = dotlangAssembly.EntryPoint;
        Assert.IsNotNull(entryPoint);

        var exitCode = (int)entryPoint.Invoke(null, [new[] { "--help" }])!;
        Assert.AreEqual(0, exitCode);
    }

    [TestMethod]
    public void StartUp_RegistersAllServices()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.Configure<TranslateOptions>(o =>
        {
            o.OllamaInstance = "http://localhost";
            o.OllamaModel = "test";
            o.OllamaToken = "token";
        });
        new StartUp().ConfigureServices(services);

        using var sp = services.BuildServiceProvider();
        Assert.IsNotNull(sp.GetRequiredService<DataAnnotationKeyExtractor>());
        Assert.IsNotNull(sp.GetRequiredService<FolderFilesTranslateEngine>());
        Assert.IsNotNull(sp.GetRequiredService<TranslateEntry>());
        Assert.IsNotNull(sp.GetRequiredService<CshtmlLocalizer>());
        Assert.IsNotNull(sp.GetRequiredService<CSharpKeyExtractor>());
        Assert.IsNotNull(sp.GetRequiredService<ViewMetadataExtractor>());
        Assert.IsNotNull(sp.GetRequiredService<DocumentAnalyser>());
        Assert.IsNotNull(sp.GetRequiredService<MarkdownShredder>());
        Assert.IsNotNull(sp.GetRequiredService<OllamaBasedTranslatorEngine>());
        Assert.IsNotNull(sp.GetRequiredService<CachedTranslateEngine>());
    }

    [TestMethod]
    public async Task GenerateResxForViewsHandler_EndToEndWithFakeOllama()
    {
        await File.WriteAllTextAsync(Path.Combine(_tempDir, "App.csproj"), "<Project />");
        var viewsDir = Path.Combine(_tempDir, "Views", "Home");
        Directory.CreateDirectory(viewsDir);
        await File.WriteAllTextAsync(Path.Combine(viewsDir, "Index.cshtml"), "<h1>@Localizer[\"Welcome Home\"]</h1>");

        await using var server = new FakeOllamaServer(_ => "```\n欢迎回家\n```");
        var app = CreateApp();

        var result = await app.TestRunAsync(
        [
            "generate-resx-view",
            "--path", _tempDir,
            "--languages", "zh-CN",
            "--instance", server.Url,
            "--model", "test-model",
            "--token", "test-token",
            "--concurrent-requests", "1"
        ]);

        Assert.AreEqual(0, result.ProgramReturn);
        Assert.AreEqual(1, server.RequestCount);

        var resxPath = Path.Combine(_tempDir, "Resources", "Views", "Home", "Index.zh-CN.resx");
        Assert.IsTrue(File.Exists(resxPath));
        StringAssert.Contains(await File.ReadAllTextAsync(resxPath), "<value>欢迎回家</value>");
    }

    [TestMethod]
    public async Task GenerateResxForCsharpHandler_EndToEndWithFakeOllama()
    {
        await File.WriteAllTextAsync(Path.Combine(_tempDir, "App.csproj"), "<Project />");
        var controllersDir = Path.Combine(_tempDir, "Controllers");
        Directory.CreateDirectory(controllersDir);
        await File.WriteAllTextAsync(Path.Combine(controllersDir, "HomeController.cs"),
            "public class HomeController { public void Index(IStringLocalizer localizer) { _ = localizer[\"Hello CSharp\"]; } }");

        await using var server = new FakeOllamaServer(_ => "```\n你好 CSharp\n```");
        var app = CreateApp();

        var result = await app.TestRunAsync(
        [
            "generate-resx-csharp",
            "--path", _tempDir,
            "--languages", "zh-CN",
            "--instance", server.Url,
            "--model", "test-model",
            "--token", "test-token",
            "--concurrent-requests", "1"
        ]);

        Assert.AreEqual(0, result.ProgramReturn);
        Assert.AreEqual(1, server.RequestCount);

        var resxPath = Path.Combine(_tempDir, "Resources", "Controllers", "HomeController.zh-CN.resx");
        Assert.IsTrue(File.Exists(resxPath));
        StringAssert.Contains(await File.ReadAllTextAsync(resxPath), "<value>你好 CSharp</value>");
    }

    [TestMethod]
    public async Task GenerateResxForDataAnnotationsHandler_EndToEndWithFakeOllama()
    {
        await File.WriteAllTextAsync(Path.Combine(_tempDir, "App.csproj"), "<Project />");
        var modelsDir = Path.Combine(_tempDir, "Models");
        Directory.CreateDirectory(modelsDir);
        await File.WriteAllTextAsync(Path.Combine(modelsDir, "LoginViewModel.cs"),
            "[Display(Name = \"User Name\")] public class LoginViewModel {}");

        await using var server = new FakeOllamaServer(_ => "```\n用户名\n```");
        var app = CreateApp();

        var result = await app.TestRunAsync(
        [
            "generate-resx-annotations",
            "--path", _tempDir,
            "--languages", "zh-CN",
            "--instance", server.Url,
            "--model", "test-model",
            "--token", "test-token",
            "--concurrent-requests", "1"
        ]);

        Assert.AreEqual(0, result.ProgramReturn);
        Assert.AreEqual(1, server.RequestCount);

        var resxPath = Path.Combine(_tempDir, "Resources", "Models", "LoginViewModel.zh-CN.resx");
        Assert.IsTrue(File.Exists(resxPath));
        StringAssert.Contains(await File.ReadAllTextAsync(resxPath), "<value>用户名</value>");
    }

    [TestMethod]
    public async Task WrapCodeHandler_EndToEnd()
    {
        var viewsDir = Path.Combine(_tempDir, "Views");
        Directory.CreateDirectory(viewsDir);
        var viewPath = Path.Combine(viewsDir, "About.cshtml");
        await File.WriteAllTextAsync(viewPath, "<p>About Us</p>");

        var app = CreateApp();
        var result = await app.TestRunAsync(["wrap-cshtml", "--path", _tempDir]);

        Assert.AreEqual(0, result.ProgramReturn);
        StringAssert.Contains(await File.ReadAllTextAsync(viewPath), "Localizer[\"About Us\"]");
    }

    [TestMethod]
    public async Task AutoGenerateViewInjectionsHandler_EndToEnd()
    {
        await File.WriteAllTextAsync(Path.Combine(_tempDir, "App.csproj"), "<Project />");
        var controllersDir = Path.Combine(_tempDir, "Controllers");
        var servicesDir = Path.Combine(_tempDir, "Services");
        Directory.CreateDirectory(controllersDir);
        Directory.CreateDirectory(servicesDir);

        await File.WriteAllTextAsync(Path.Combine(controllersDir, "HomeController.cs"),
            "public class HomeController { public string PageTitle = \"Nav Home\"; }");
        var injectorPath = Path.Combine(servicesDir, "ViewModelArgsInjector.cs");
        await File.WriteAllTextAsync(injectorPath,
            """
            public class ViewModelArgsInjector
            {
                private void _useless_for_localizer()
                {
                }
            }
            """);

        var app = CreateApp();
        var result = await app.TestRunAsync(
        [
            "auto-generate-view-injections-for-aiursoft-template",
            "--path", _tempDir
        ]);

        Assert.AreEqual(0, result.ProgramReturn);
        StringAssert.Contains(await File.ReadAllTextAsync(injectorPath), "_ = localizer[\"Nav Home\"];");
    }

    [TestMethod]
    public async Task AutoDedupResxKeysHandler_EndToEnd()
    {
        await File.WriteAllTextAsync(Path.Combine(_tempDir, "App.csproj"), "<Project />");
        var resxPath = Path.Combine(_tempDir, "Sample.zh-CN.resx");
        await File.WriteAllTextAsync(resxPath,
            """
            <?xml version="1.0" encoding="utf-8"?>
            <root>
              <data name="Title" xml:space="preserve">
                <value>标题</value>
              </data>
              <data name="title" xml:space="preserve">
                <value>标题2</value>
              </data>
            </root>
            """);

        var app = CreateApp();
        var result = await app.TestRunAsync(["auto-dedup-resx-keys", "--path", _tempDir]);

        Assert.AreEqual(0, result.ProgramReturn);
        var updated = await File.ReadAllTextAsync(resxPath);
        StringAssert.Contains(updated, "name=\"Title\"");
        Assert.IsFalse(updated.Contains("name=\"title\"", StringComparison.Ordinal));
    }

    [TestMethod]
    public async Task FolderTranslateHandler_EndToEndWithFakeOllama()
    {
        var sourceDir = Path.Combine(_tempDir, "src");
        var destDir = Path.Combine(_tempDir, "dst");
        var subDir = Path.Combine(sourceDir, "sub");
        Directory.CreateDirectory(subDir);
        Directory.CreateDirectory(destDir);

        await File.WriteAllTextAsync(Path.Combine(subDir, "doc.md"), "# Hello World");

        await using var server = new FakeOllamaServer(_ => "```\n# 你好世界\n```");
        var app = CreateApp();

        var result = await app.TestRunAsync(
        [
            "folder-translate",
            "--source", sourceDir,
            "--destination", destDir,
            "--language", "zh-CN",
            "--recursive",
            "--extensions", "md",
            "--instance", server.Url,
            "--model", "test-model",
            "--token", "test-token",
            "--skip-existing-files"
        ]);

        Assert.AreEqual(0, result.ProgramReturn);
        Assert.AreEqual(1, server.RequestCount);

        var outFile = Path.Combine(destDir, "sub", "doc.md");
        Assert.IsTrue(File.Exists(outFile));
        Assert.AreEqual("# 你好世界", (await File.ReadAllTextAsync(outFile)).Trim());
    }
}
