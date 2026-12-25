using System.Reflection;
using Aiursoft.Canon;
using Aiursoft.Dotlang.AspNetTranslate.Services;
using Aiursoft.Dotlang.Shared;
using Microsoft.Extensions.Logging.Abstractions;

namespace Aiursoft.Dotlang.Tests;

[TestClass]
public class TranslateEntryTests
{
    private string _tempDir = null!;

    [TestInitialize]
    public void Setup()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"dotlang-entry-{Guid.NewGuid():N}");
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

    private static TranslateEntry CreateEntry(Func<string, string, string>? translator = null)
    {
        var engine = new FakeCachedTranslateEngine(translator ?? ((word, lang) => $"[{lang}] {word}"));
        return new TranslateEntry(
            new DataAnnotationKeyExtractor(),
            new CSharpKeyExtractor(),
            new ViewMetadataExtractor(),
            new CanonPool(NullLogger<CanonPool>.Instance),
            new CshtmlLocalizer(),
            engine,
            NullLogger<TranslateEntry>.Instance);
    }

    private Task CreateCsprojAsync() =>
        File.WriteAllTextAsync(Path.Combine(_tempDir, "TestApp.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");

    [TestMethod]
    public async Task MissingCsproj_ThrowsInvalidOperationException()
    {
        var entry = CreateEntry();

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            entry.StartLocalizeContentInCsHtmlAsync(_tempDir, ["zh-CN"], takeAction: false, concurentRequests: 1));
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            entry.StartLocalizeContentInCSharpAsync(_tempDir, ["zh-CN"], takeAction: false, concurrentRequests: 1));
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            entry.StartLocalizeDataAnnotationsAsync(_tempDir, ["zh-CN"], takeAction: false, concurrentRequests: 1));
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            entry.AutoGenerateViewInjectionsAsync(_tempDir, takeAction: false));
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            entry.AutoDedupResxKeysAsync(_tempDir, takeAction: false));
    }

    [TestMethod]
    public async Task StartLocalizeContentInCsHtmlAsync_TranslatesMergesAndSkipsSpecialViews()
    {
        await CreateCsprojAsync();
        var viewsDir = Path.Combine(_tempDir, "Views", "Home");
        Directory.CreateDirectory(viewsDir);

        await File.WriteAllTextAsync(Path.Combine(viewsDir, "_ViewStart.cshtml"), "<h1>@Localizer[\"Ignored Start\"]</h1>");
        await File.WriteAllTextAsync(Path.Combine(viewsDir, "_ViewImports.cshtml"), "<h1>@Localizer[\"Ignored Imports\"]</h1>");
        await File.WriteAllTextAsync(Path.Combine(viewsDir, "Empty.cshtml"), "   \n  ");
        await File.WriteAllTextAsync(Path.Combine(viewsDir, "Index.cshtml"),
            """
            <h1>@Localizer["Welcome"]</h1>
            <p>@Localizer["Hello {0}", "World"]</p>
            """);

        var entry = CreateEntry();
        await entry.StartLocalizeContentInCsHtmlAsync(_tempDir, ["zh-CN"], takeAction: true, concurentRequests: 2);

        var resxPath = Path.Combine(_tempDir, "Resources", "Views", "Home", "Index.zh-CN.resx");
        Assert.IsTrue(File.Exists(resxPath));
        var xml = await File.ReadAllTextAsync(resxPath);
        StringAssert.Contains(xml, "name=\"Welcome\"");
        StringAssert.Contains(xml, "<value>[zh-CN] Welcome</value>");
        StringAssert.Contains(xml, "name=\"Hello {0}\"");
        StringAssert.Contains(xml, "<value>[zh-CN] Hello {0}</value>");

        Assert.IsFalse(File.Exists(Path.Combine(_tempDir, "Resources", "Views", "Home", "_ViewStart.zh-CN.resx")));
        Assert.IsFalse(File.Exists(Path.Combine(_tempDir, "Resources", "Views", "Home", "_ViewImports.zh-CN.resx")));
        Assert.IsFalse(File.Exists(Path.Combine(_tempDir, "Resources", "Views", "Home", "Empty.zh-CN.resx")));

        // Run a second time when all keys already exist (covers existing.Count > 0 && missingKeys.Count == 0).
        await entry.StartLocalizeContentInCsHtmlAsync(_tempDir, ["zh-CN"], takeAction: true, concurentRequests: 1);
        Assert.IsTrue(File.Exists(resxPath));
    }

    [TestMethod]
    public async Task StartLocalizeContentInCSharpAsync_TranslatesSkipsObjBinDesignerAndHandlesCorruptResx()
    {
        await CreateCsprojAsync();
        var controllersDir = Path.Combine(_tempDir, "Controllers");
        var objDir = Path.Combine(_tempDir, "obj");
        var binDir = Path.Combine(_tempDir, "bin");
        Directory.CreateDirectory(controllersDir);
        Directory.CreateDirectory(objDir);
        Directory.CreateDirectory(binDir);

        await File.WriteAllTextAsync(Path.Combine(controllersDir, "HomeController.cs"),
            """
            public class HomeController
            {
                public void Index(IStringLocalizer localizer)
                {
                    _ = localizer["Dashboard"];
                    _ = localizer["Settings"];
                }
            }
            """);
        await File.WriteAllTextAsync(Path.Combine(controllersDir, "Empty.cs"), "   ");
        await File.WriteAllTextAsync(Path.Combine(controllersDir, "Sample.Designer.cs"),
            """
            public class Sample { public void M(IStringLocalizer localizer) { _ = localizer["DesignerKey"]; } }
            """);
        await File.WriteAllTextAsync(Path.Combine(objDir, "Generated.cs"),
            """
            public class Gen { public void M(IStringLocalizer localizer) { _ = localizer["ObjKey"]; } }
            """);
        await File.WriteAllTextAsync(Path.Combine(binDir, "BinFile.cs"),
            """
            public class BinF { public void M(IStringLocalizer localizer) { _ = localizer["BinKey"]; } }
            """);

        // Pre-seed a corrupt resx to exercise XmlException catch path in GetResxContentsAsync.
        var resxPath = Path.Combine(_tempDir, "Resources", "Controllers", "HomeController.zh-CN.resx");
        Directory.CreateDirectory(Path.GetDirectoryName(resxPath)!);
        await File.WriteAllTextAsync(resxPath, "<root><unclosed>");

        var entry = CreateEntry();
        await entry.StartLocalizeContentInCSharpAsync(_tempDir, ["zh-CN"], takeAction: true, concurrentRequests: 2);

        var xml = await File.ReadAllTextAsync(resxPath);
        StringAssert.Contains(xml, "name=\"Dashboard\"");
        StringAssert.Contains(xml, "<value>[zh-CN] Dashboard</value>");
        StringAssert.Contains(xml, "name=\"Settings\"");
        Assert.IsFalse(File.Exists(Path.Combine(_tempDir, "Resources", "Controllers", "Sample.Designer.zh-CN.resx")));
        Assert.IsFalse(File.Exists(Path.Combine(_tempDir, "Resources", "obj", "Generated.zh-CN.resx")));
        Assert.IsFalse(File.Exists(Path.Combine(_tempDir, "Resources", "bin", "BinFile.zh-CN.resx")));

        // Run again with takeAction: true when all keys exist (exercises rewrite branch).
        await entry.StartLocalizeContentInCSharpAsync(_tempDir, ["zh-CN"], takeAction: true, concurrentRequests: 1);

        // Run with takeAction: false (dry run).
        await entry.StartLocalizeContentInCSharpAsync(_tempDir, ["ja-JP"], takeAction: false, concurrentRequests: 1);
        Assert.IsFalse(File.Exists(Path.Combine(_tempDir, "Resources", "Controllers", "HomeController.ja-JP.resx")));
    }

    [TestMethod]
    public async Task StartLocalizeDataAnnotationsAsync_HandlesMissingModelsAndTranslatesModels()
    {
        await CreateCsprojAsync();
        var entry = CreateEntry();

        // No Models directory yet -> should return cleanly.
        await entry.StartLocalizeDataAnnotationsAsync(_tempDir, ["zh-CN"], takeAction: true, concurrentRequests: 1);
        Assert.IsFalse(Directory.Exists(Path.Combine(_tempDir, "Resources")));

        // Now create Models directory with valid, empty, designer, obj, bin files.
        var modelsDir = Path.Combine(_tempDir, "Models");
        var modelsObjDir = Path.Combine(modelsDir, "obj");
        var modelsBinDir = Path.Combine(modelsDir, "bin");
        Directory.CreateDirectory(modelsObjDir);
        Directory.CreateDirectory(modelsBinDir);

        await File.WriteAllTextAsync(Path.Combine(modelsDir, "UserViewModel.cs"),
            """
            using System.ComponentModel.DataAnnotations;
            public class UserViewModel
            {
                [Display(Name = "Email Address")]
                [Required(ErrorMessage = "The {0} is required.")]
                public string Email { get; set; } = string.Empty;
            }
            """);
        await File.WriteAllTextAsync(Path.Combine(modelsDir, "EmptyModel.cs"), "  ");
        await File.WriteAllTextAsync(Path.Combine(modelsDir, "Ignored.Designer.cs"),
            "[Display(Name = \"DesignerLabel\")] public class Ignored {}");
        await File.WriteAllTextAsync(Path.Combine(modelsObjDir, "ObjModel.cs"),
            "[Display(Name = \"ObjLabel\")] public class ObjModel {}");
        await File.WriteAllTextAsync(Path.Combine(modelsBinDir, "BinModel.cs"),
            "[Display(Name = \"BinLabel\")] public class BinModel {}");

        // Dry run first.
        await entry.StartLocalizeDataAnnotationsAsync(_tempDir, ["zh-CN"], takeAction: false, concurrentRequests: 1);
        var resxPath = Path.Combine(_tempDir, "Resources", "Models", "UserViewModel.zh-CN.resx");
        Assert.IsFalse(File.Exists(resxPath));

        // Actual run.
        await entry.StartLocalizeDataAnnotationsAsync(_tempDir, ["zh-CN"], takeAction: true, concurrentRequests: 2);
        Assert.IsTrue(File.Exists(resxPath));
        var xml = await File.ReadAllTextAsync(resxPath);
        StringAssert.Contains(xml, "name=\"Email Address\"");
        StringAssert.Contains(xml, "<value>[zh-CN] Email Address</value>");
        StringAssert.Contains(xml, "name=\"The {0} is required.\"");
        Assert.IsFalse(File.Exists(Path.Combine(_tempDir, "Resources", "Models", "Ignored.Designer.zh-CN.resx")));
        Assert.IsFalse(File.Exists(Path.Combine(_tempDir, "Resources", "Models", "obj", "ObjModel.zh-CN.resx")));
        Assert.IsFalse(File.Exists(Path.Combine(_tempDir, "Resources", "Models", "bin", "BinModel.zh-CN.resx")));

        // Second run when all keys already exist (covers existing.Count > 0 rewrite).
        await entry.StartLocalizeDataAnnotationsAsync(_tempDir, ["zh-CN"], takeAction: true, concurrentRequests: 1);
    }

    [TestMethod]
    public async Task StartWrapWithLocalizerAsync_WrapsCshtmlAndSupportsDryRun()
    {
        var viewsDir = Path.Combine(_tempDir, "Views");
        Directory.CreateDirectory(viewsDir);

        var indexPath = Path.Combine(viewsDir, "Index.cshtml");
        var viewStartPath = Path.Combine(viewsDir, "_ViewStart.cshtml");
        var viewImportsPath = Path.Combine(viewsDir, "_ViewImports.cshtml");
        var emptyPath = Path.Combine(viewsDir, "Empty.cshtml");

        const string original = "<h1>Hello World</h1>";
        await File.WriteAllTextAsync(indexPath, original);
        await File.WriteAllTextAsync(viewStartPath, "<h1>Start</h1>");
        await File.WriteAllTextAsync(viewImportsPath, "<h1>Imports</h1>");
        await File.WriteAllTextAsync(emptyPath, "   ");

        var entry = CreateEntry();

        // Dry run should not modify file.
        await entry.StartWrapWithLocalizerAsync(_tempDir, takeAction: false);
        Assert.AreEqual(original, await File.ReadAllTextAsync(indexPath));

        // Actual run should wrap text in Index.cshtml, skip _ViewStart/_ViewImports/Empty.
        await entry.StartWrapWithLocalizerAsync(_tempDir, takeAction: true);
        var wrapped = await File.ReadAllTextAsync(indexPath);
        StringAssert.Contains(wrapped, "Localizer[\"Hello World\"]");
        Assert.AreEqual("<h1>Start</h1>", await File.ReadAllTextAsync(viewStartPath));
        Assert.AreEqual("<h1>Imports</h1>", await File.ReadAllTextAsync(viewImportsPath));
    }

    [TestMethod]
    public async Task AutoDedupResxKeysAsync_RemovesDuplicatesAndHandlesCleanAndMalformedFiles()
    {
        await CreateCsprojAsync();
        var resourcesDir = Path.Combine(_tempDir, "Resources");
        Directory.CreateDirectory(resourcesDir);

        var dupResx = Path.Combine(resourcesDir, "Dup.zh-CN.resx");
        const string dupXml =
            """
            <?xml version="1.0" encoding="utf-8"?>
            <root>
              <data name="Hello" xml:space="preserve">
                <value>你好</value>
              </data>
              <data name="hello" xml:space="preserve">
                <value>你好2</value>
              </data>
              <data name="" xml:space="preserve">
                <value>EmptyName</value>
              </data>
              <data name="NoValue" xml:space="preserve">
              </data>
            </root>
            """;
        await File.WriteAllTextAsync(dupResx, dupXml);

        var cleanResx = Path.Combine(resourcesDir, "Clean.zh-CN.resx");
        const string cleanXml =
            """
            <?xml version="1.0" encoding="utf-8"?>
            <root>
              <data name="Unique" xml:space="preserve">
                <value>唯一</value>
              </data>
            </root>
            """;
        await File.WriteAllTextAsync(cleanResx, cleanXml);

        var badResx = Path.Combine(resourcesDir, "Bad.zh-CN.resx");
        await File.WriteAllTextAsync(badResx, "<root><broken>");

        var entry = CreateEntry();

        // Dry run should not modify dupResx.
        await entry.AutoDedupResxKeysAsync(_tempDir, takeAction: false);
        Assert.AreEqual(dupXml, await File.ReadAllTextAsync(dupResx));

        // Actual run should deduplicate dupResx and leave cleanResx untouched.
        await entry.AutoDedupResxKeysAsync(_tempDir, takeAction: true);
        var deduped = await File.ReadAllTextAsync(dupResx);
        StringAssert.Contains(deduped, "name=\"Hello\"");
        Assert.IsFalse(deduped.Contains("name=\"hello\"", StringComparison.Ordinal));
        Assert.AreEqual(cleanXml, await File.ReadAllTextAsync(cleanResx));
    }

    [TestMethod]
    public async Task AutoGenerateViewInjectionsAsync_CoversEdgeCases()
    {
        await CreateCsprojAsync();
        var entry = CreateEntry();

        // 1. No Controllers, no Models -> 0 keys found.
        await entry.AutoGenerateViewInjectionsAsync(_tempDir, takeAction: true);

        // 2. Keys only in Models/*ViewModel.cs (skipping obj/bin), missing Services directory.
        var modelsDir = Path.Combine(_tempDir, "Models");
        var modelsObjDir = Path.Combine(modelsDir, "obj");
        var modelsBinDir = Path.Combine(modelsDir, "bin");
        Directory.CreateDirectory(modelsObjDir);
        Directory.CreateDirectory(modelsBinDir);
        await File.WriteAllTextAsync(Path.Combine(modelsDir, "HomeViewModel.cs"),
            "public class HomeViewModel { public string PageTitle = \"Model Title\"; }");
        await File.WriteAllTextAsync(Path.Combine(modelsObjDir, "IgnoredViewModel.cs"),
            "public class IgnoredViewModel { public string PageTitle = \"Obj Title\"; }");
        await File.WriteAllTextAsync(Path.Combine(modelsBinDir, "Ignored2ViewModel.cs"),
            "public class Ignored2ViewModel { public string PageTitle = \"Bin Title\"; }");

        await entry.AutoGenerateViewInjectionsAsync(_tempDir, takeAction: true);

        // 3. Services directory exists, but ViewModelArgsInjector.cs missing.
        var servicesDir = Path.Combine(_tempDir, "Services");
        Directory.CreateDirectory(servicesDir);
        await entry.AutoGenerateViewInjectionsAsync(_tempDir, takeAction: true);

        // 4. ViewModelArgsInjector.cs exists, but without _useless_for_localizer method.
        var injectorPath = Path.Combine(servicesDir, "ViewModelArgsInjector.cs");
        await File.WriteAllTextAsync(injectorPath, "public class ViewModelArgsInjector { }");
        await entry.AutoGenerateViewInjectionsAsync(_tempDir, takeAction: true);

        // 5. Inline closing brace on same line: `private void _useless_for_localizer() { }`.
        await File.WriteAllTextAsync(injectorPath,
            """
            public class ViewModelArgsInjector
            {
                private void _useless_for_localizer() { }
            }
            """);

        // Also add Controllers with Designer/obj/bin to cover controller skip branches.
        var controllersDir = Path.Combine(_tempDir, "Controllers");
        Directory.CreateDirectory(Path.Combine(controllersDir, "obj"));
        Directory.CreateDirectory(Path.Combine(controllersDir, "bin"));
        await File.WriteAllTextAsync(Path.Combine(controllersDir, "Ignored.Designer.cs"), "PageTitle = \"Des\";");
        await File.WriteAllTextAsync(Path.Combine(controllersDir, "obj", "ObjController.cs"), "PageTitle = \"ObjC\";");
        await File.WriteAllTextAsync(Path.Combine(controllersDir, "bin", "BinController.cs"), "PageTitle = \"BinC\";");

        await entry.AutoGenerateViewInjectionsAsync(_tempDir, takeAction: true);
        var updated = await File.ReadAllTextAsync(injectorPath);
        StringAssert.Contains(updated, "_ = localizer[\"Model Title\"];");
        Assert.IsFalse(updated.Contains("Obj Title", StringComparison.Ordinal));
        Assert.IsFalse(updated.Contains("Bin Title", StringComparison.Ordinal));
        Assert.IsFalse(updated.Contains("ObjC", StringComparison.Ordinal));
    }

    [TestMethod]
    public async Task CancellationToken_StopsAllEntryPointsEarly()
    {
        await CreateCsprojAsync();
        var viewsDir = Path.Combine(_tempDir, "Views");
        var modelsDir = Path.Combine(_tempDir, "Models");
        var controllersDir = Path.Combine(_tempDir, "Controllers");
        Directory.CreateDirectory(viewsDir);
        Directory.CreateDirectory(modelsDir);
        Directory.CreateDirectory(controllersDir);
        await File.WriteAllTextAsync(Path.Combine(viewsDir, "Index.cshtml"), "<h1>@Localizer[\"Hi\"]</h1>");
        await File.WriteAllTextAsync(Path.Combine(controllersDir, "Home.cs"), "_ = localizer[\"Hi\"];");
        await File.WriteAllTextAsync(Path.Combine(modelsDir, "M.cs"), "[Display(Name = \"Hi\")]");

        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        var entry = CreateEntry();
        await entry.StartLocalizeContentInCsHtmlAsync(_tempDir, ["zh-CN"], takeAction: true, concurentRequests: 1, cts.Token);
        await entry.StartLocalizeContentInCSharpAsync(_tempDir, ["zh-CN"], takeAction: true, concurrentRequests: 1, cts.Token);
        await entry.StartLocalizeDataAnnotationsAsync(_tempDir, ["zh-CN"], takeAction: true, concurrentRequests: 1, cts.Token);
        await entry.StartWrapWithLocalizerAsync(_tempDir, takeAction: true, cts.Token);
        await entry.AutoGenerateViewInjectionsAsync(_tempDir, takeAction: true, cts.Token);
        await entry.AutoDedupResxKeysAsync(_tempDir, takeAction: true, cts.Token);

        Assert.IsFalse(Directory.Exists(Path.Combine(_tempDir, "Resources")));
    }

    [TestMethod]
    public void GenerateXml_EmptyEntries_ReturnsEmptyString()
    {
        var method = typeof(TranslateEntry).GetMethod("GenerateXml", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.IsNotNull(method);
        var result = (string)method.Invoke(null, [new Dictionary<string, string>()])!;
        Assert.AreEqual(string.Empty, result);
    }

    private sealed class FakeCachedTranslateEngine(Func<string, string, string> translator)
        : CachedTranslateEngine(null!, null!, null!)
    {
        public override Task<string> TranslateWordInParagraphAsync(
            string sourceContent,
            string word,
            string language,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(translator(word, language));
    }
}
