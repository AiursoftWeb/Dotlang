using Aiursoft.Dotlang.AspNetTranslate.Services;
using Aiursoft.Dotlang.Shared;
using Microsoft.Extensions.Logging.Abstractions;
using System.Reflection;

namespace Aiursoft.Dotlang.Tests
{
    [TestClass]
    public class ResxRegressionTests
    {
        [TestMethod]
        public void GenerateXml_EscapesLiteralFormatPlaceholdersInValuesOnly()
        {
            var entries = new Dictionary<string, string>
            {
                ["/api/{id}"] = "/api/{name}",
                ["Use {documentTitle} and {documentContentLength}"] = "使用 {documentTitle} 和 {documentContentLength}",
                ["Use {documentTitle} and {documentContentLength} (healed)"] = "使用 {{documentTitle}} 和 {{documentContentLength}}",
                ["Supports {userContext} and {currentDateTime}"] = "支持 {{userContext}} 和 {{currentDateTime}}",
                ["User {0} visited /api/{id}"] = "用户 {0} 访问了 /api/{name}",
                ["Composite format"] = "Value: {0}, price: {1:N2}",
                ["Escaped literal"] = "Path: {{path}}",
                ["Use {{path}}"] = "使用 {{path}}",
                ["Mixed composite {0}"] = "Path: {{path}} for {0}"
            };

            var method = typeof(TranslateEntry).GetMethod("GenerateXml", BindingFlags.NonPublic | BindingFlags.Static);
            if (method == null) Assert.Fail("Method GenerateXml not found");

            var xml = (string)method.Invoke(null, new object[] { entries })!;

            StringAssert.Contains(xml, "name=\"/api/{id}\"");
            StringAssert.Contains(xml, "<value>/api/{name}</value>");
            StringAssert.Contains(xml, "<value>使用 {documentTitle} 和 {documentContentLength}</value>");
            StringAssert.Contains(xml, "name=\"Use {documentTitle} and {documentContentLength} (healed)\" xml:space=\"preserve\">\n    <value>使用 {documentTitle} 和 {documentContentLength}</value>");
            StringAssert.Contains(xml, "<value>支持 {userContext} 和 {currentDateTime}</value>");
            StringAssert.Contains(xml, "<value>用户 {0} 访问了 /api/{{name}}</value>");
            StringAssert.Contains(xml, "<value>Value: {0}, price: {1:N2}</value>");
            StringAssert.Contains(xml, "<value>Path: {{path}}</value>");
            StringAssert.Contains(xml, "<value>使用 {{path}}</value>");
            StringAssert.Contains(xml, "<value>Path: {{path}} for {0}</value>");
        }

        [TestMethod]
        public async Task AutoDedupResxKeysAsync_SelfHealsCorruptedDoubleBraceLiteralPlaceholders()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
            var resourcesDir = Path.Combine(tempDir, "Resources");
            Directory.CreateDirectory(resourcesDir);

            try
            {
                await File.WriteAllTextAsync(Path.Combine(tempDir, "Dummy.csproj"), "<Project />");

                var poisonedResx = Path.Combine(resourcesDir, "SettingsMap.en-GB.resx");
                var poisonedContent = """
                    <?xml version="1.0" encoding="utf-8"?>
                    <root>
                      <data name="Supports {userContext} and {currentDateTime}" xml:space="preserve">
                        <value>Supports {{userContext}} and {{currentDateTime}}</value>
                      </data>
                      <data name="Escaped literal" xml:space="preserve">
                        <value>Path: {{path}}</value>
                      </data>
                    </root>
                    """;
                await File.WriteAllTextAsync(poisonedResx, poisonedContent);

                var cleanResx = Path.Combine(resourcesDir, "Clean.en-GB.resx");
                var cleanContent = """
                    <?xml version="1.0" encoding="utf-8"?>
                    <root>
                      <data name="Escaped literal" xml:space="preserve">
                        <value>Path: {{path}}</value>
                      </data>
                    </root>
                    """;
                await File.WriteAllTextAsync(cleanResx, cleanContent);

                var entry = new TranslateEntry(
                    new DataAnnotationKeyExtractor(),
                    new CSharpKeyExtractor(),
                    new ViewMetadataExtractor(),
                    null!,
                    new CshtmlLocalizer(),
                    new CachedTranslateEngine(null!, null!, null!),
                    new NullLogger<TranslateEntry>()
                );

                await entry.AutoDedupResxKeysAsync(tempDir, takeAction: true);

                var healed = await File.ReadAllTextAsync(poisonedResx);
                StringAssert.Contains(healed, "<value>Supports {userContext} and {currentDateTime}</value>");
                StringAssert.Contains(healed, "<value>Path: {{path}}</value>");

                var untouched = await File.ReadAllTextAsync(cleanResx);
                Assert.AreEqual(cleanContent, untouched);
            }
            finally
            {
                Directory.Delete(tempDir, true);
            }
        }

        [TestMethod]
        public async Task TestNoResxGeneratedForNoKeys()
        {
            // Arrange
            var tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
            Directory.CreateDirectory(tempDir);

            var resourcesDir = Path.Combine(tempDir, "Resources");

            var dummyCsPath = Path.Combine(tempDir, "NoKeys.cs");
            await File.WriteAllTextAsync(dummyCsPath, "public class NoKeys { public void Method() { Console.WriteLine(\"Hello\"); } }");

            var entry = new TranslateEntry(
                new DataAnnotationKeyExtractor(),
                new CSharpKeyExtractor(),
                new ViewMetadataExtractor(),
                null!,
                new CshtmlLocalizer(),
                new CachedTranslateEngine(null!, null!, null!),
                new NullLogger<TranslateEntry>()
            );

            // Act
            var method = typeof(TranslateEntry).GetMethod("LocalizeContentInCSharp", BindingFlags.NonPublic | BindingFlags.Instance);
            if (method == null) Assert.Fail("Method LocalizeContentInCSharp not found");

            await (Task)method.Invoke(entry, new object[] { tempDir, dummyCsPath, "zh-CN", true, 1, CancellationToken.None })!;

            // Assert
            var expectedResxPath = Path.Combine(resourcesDir, "NoKeys.zh-CN.resx");

            // Neither file nor empty Resources directory should be created
            Assert.IsFalse(File.Exists(expectedResxPath), $"File {expectedResxPath} should not have been created.");
            Assert.IsFalse(Directory.Exists(resourcesDir), $"Directory {resourcesDir} should not have been created.");

            Directory.Delete(tempDir, true);
        }

        [TestMethod]
        public async Task TestDryRunDoesNotCreateResourcesDirectory()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
            var viewsDir = Path.Combine(tempDir, "Views", "Home");
            Directory.CreateDirectory(viewsDir);
            await File.WriteAllTextAsync(Path.Combine(tempDir, "Dummy.csproj"), "<Project />");
            await File.WriteAllTextAsync(Path.Combine(viewsDir, "Index.cshtml"), "<h1>@Localizer[\"Hello {0}\", \"World\"]</h1>");

            var entry = new TranslateEntry(
                new DataAnnotationKeyExtractor(),
                new CSharpKeyExtractor(),
                new ViewMetadataExtractor(),
                null!,
                new CshtmlLocalizer(),
                new CachedTranslateEngine(null!, null!, null!),
                new NullLogger<TranslateEntry>()
            );

            await entry.StartLocalizeContentInCsHtmlAsync(tempDir, ["hr-HR"], takeAction: false, concurentRequests: 1);

            Assert.IsFalse(Directory.Exists(Path.Combine(tempDir, "Resources")));
            Directory.Delete(tempDir, true);
        }
    }
}
