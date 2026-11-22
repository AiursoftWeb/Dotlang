using Aiursoft.Dotlang.AspNetTranslate.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace Aiursoft.Dotlang.Tests;

[TestClass]
public class ViewInjectionTests
{
    [TestMethod]
    [DataRow("\n")]
    [DataRow("\r\n")]
    public async Task AddsMissingKeyAfterKeysWithPlaceholdersAndEscapes(string newLine)
    {
        var project = Directory.CreateTempSubdirectory();
        try
        {
            await File.WriteAllTextAsync(Path.Combine(project.FullName, "Test.csproj"), "<Project />");
            var controllers = project.CreateSubdirectory("Controllers");
            var services = project.CreateSubdirectory("Services");
            await File.WriteAllTextAsync(Path.Combine(controllers.FullName, "TestController.cs"),
                """
                PageTitle = "My {0} requests";
                PageTitle = "A \"quoted\" {1} key";
                PageTitle = "Add SSH key";
                """);
            var path = Path.Combine(services.FullName, "ViewModelArgsInjector.cs");
            const string source =
                """
                public class ViewModelArgsInjector
                {
                    private void _useless_for_localizer()
                    {
                        // A } in a comment is not the end of the method.
                        _ = localizer["My {0} requests"];
                        _ = localizer["A \"quoted\" {1} key"];
                        /* { Another comment. } */
                    }

                    public void OtherMethod() { }
                }
                """;
            await File.WriteAllTextAsync(path, source.ReplaceLineEndings(newLine));
            var entry = new TranslateEntry(
                new DataAnnotationKeyExtractor(), new CSharpKeyExtractor(), new ViewMetadataExtractor(),
                null!, new CshtmlLocalizer(), null!, NullLogger<TranslateEntry>.Instance);

            await entry.AutoGenerateViewInjectionsAsync(project.FullName, takeAction: false);
            Assert.AreEqual(source.ReplaceLineEndings(newLine), await File.ReadAllTextAsync(path));

            var expected = source.Replace(
                "        /* { Another comment. } */",
                "        /* { Another comment. } */\n        _ = localizer[\"Add SSH key\"];",
                StringComparison.Ordinal).ReplaceLineEndings(newLine);
            await entry.AutoGenerateViewInjectionsAsync(project.FullName, takeAction: true);
            Assert.AreEqual(expected, await File.ReadAllTextAsync(path));

            await entry.AutoGenerateViewInjectionsAsync(project.FullName, takeAction: true);
            Assert.AreEqual(expected, await File.ReadAllTextAsync(path));
        }
        finally
        {
            project.Delete(recursive: true);
        }
    }
}
