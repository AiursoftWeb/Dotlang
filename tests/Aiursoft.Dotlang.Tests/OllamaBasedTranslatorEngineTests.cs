using Aiursoft.Dotlang.Shared;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Aiursoft.Canon;
using Aiursoft.GptClient.Services;
using System.Text;
using System.Runtime.CompilerServices;
using Aiursoft.GptClient.Abstractions;

namespace Aiursoft.Dotlang.Tests;

[TestClass]
public class OllamaBasedTranslatorEngineTests
{
    private OllamaBasedTranslatorEngine _engine = null!;

    [TestInitialize]
    public void Setup()
    {
        var options = Options.Create(new TranslateOptions
        {
            OllamaInstance = "http://localhost",
            OllamaModel = "test",
            OllamaToken = "test"
        });
        var retryEngine = new RetryEngine(NullLogger<RetryEngine>.Instance);
        var logger = NullLogger<OllamaBasedTranslatorEngine>.Instance;
        
        using var httpClient = new HttpClient();
        var chatClient = new ChatClient(httpClient, NullLogger<ChatClient>.Instance);
        var shredder = new MarkdownShredder();

        _engine = new OllamaBasedTranslatorEngine(
            options,
            retryEngine,
            logger,
            chatClient,
            shredder);
    }

    [TestMethod]
    [DataRow("``` พร้อมใช้งานทันที", "พร้อมใช้งานทันที")]
    [DataRow("```markdown\nพร้อมใช้งานทันที\n```", "พร้อมใช้งานทันที")]
    [DataRow("พร้อมใช้งานทันที", "พร้อมใช้งานทันที")]
    [DataRow("```พร้อมใช้งานทันที```", "พร้อมใช้งานทันที")]
    [DataRow("Here is the translation: ```พร้อมใช้งานทันที```", "พร้อมใช้งานทันที")]
    [DataRow("```th-TH\nพร้อมใช้งานทันที", "พร้อมใช้งานทันที")]
    [DataRow("```\nพร้อมใช้งานทันที\n```", "พร้อมใช้งานทันที")]
    [DataRow("   ```   พร้อมใช้งานทันที   ```   ", "พร้อมใช้งานทันที")]
    public void TestExtractTranslation(string raw, string expected)
    {
        var result = _engine.ExtractTranslation(raw);
        Assert.AreEqual(expected, result);
    }

    [TestMethod]
    public void TestExtractTranslationEmpty()
    {
        try
        {
            _engine.ExtractTranslation("``` ```");
            Assert.Fail("Should have thrown exception");
        }
        catch (InvalidOperationException)
        {
            // Expected
        }
    }

    [TestMethod]
    public void TestExtractTranslationWhitespace()
    {
        try
        {
            _engine.ExtractTranslation("   ");
            Assert.Fail("Should have thrown exception");
        }
        catch (InvalidOperationException)
        {
            // Expected
        }
    }

    [TestMethod]
    public async Task TestTranslateStreamAsync()
    {
        var options = Options.Create(new TranslateOptions
        {
            OllamaInstance = "http://localhost",
            OllamaModel = "test",
            OllamaToken = "test"
        });
        var retryEngine = new RetryEngine(NullLogger<RetryEngine>.Instance);
        var logger = NullLogger<OllamaBasedTranslatorEngine>.Instance;
        
        using var httpClient = new HttpClient();
        var chatClient = new StreamingChatClient(httpClient);
        
        var shredder = new MarkdownShredder();
        var engine = new OllamaBasedTranslatorEngine(
            options,
            retryEngine,
            logger,
            chatClient,
            shredder);

        var result = new StringBuilder();
        await foreach (var part in engine.TranslateStreamAsync("Hello world", "en-US"))
        {
            result.Append(part);
        }

        // Should strip "Here is the translation:", "```markdown", and "```"
        // Also leading/trailing whitespace around the content.
        Assert.AreEqual("Hello world", result.ToString().Trim());
    }

    [TestMethod]
    public void TestExtractContextWindowMatchesEscapedQuotesInLargeCshtml()
    {
        var sb = new StringBuilder();
        for (var i = 0; i < 1200; i++)
        {
            sb.AppendLine($"<div class=\"filler-{i}\">Filler paragraph content number {i} for large Razor view testing.</div>");
        }

        sb.AppendLine("""<p>@Localizer["\"Fire-and-forget\" support for long-running tasks (like emails or AI)."]</p>""");

        for (var i = 1200; i < 2400; i++)
        {
            sb.AppendLine($"<div class=\"filler-{i}\">Filler paragraph content number {i} for large Razor view testing.</div>");
        }

        var hugeCshtml = sb.ToString();
        Assert.IsGreaterThan(100_000, hugeCshtml.Length);

        const string unescapedKey = """
            "Fire-and-forget" support for long-running tasks (like emails or AI).
            """;
        var context = OllamaBasedTranslatorEngine.ExtractContextWindow(hugeCshtml, unescapedKey);

        Assert.IsLessThanOrEqualTo(8000, context.Length);
        Assert.Contains("Fire-and-forget", context);
        Assert.Contains("filler-1199", context);
        Assert.Contains("filler-1200", context);
        Assert.DoesNotContain("filler-0\"", context);
    }

    [TestMethod]
    public void TestExtractContextWindowCapsUnmatchedLargeContent()
    {
        var hugeSource = new string('x', 120_000);
        var context = OllamaBasedTranslatorEngine.ExtractContextWindow(hugeSource, "Missing key");

        Assert.AreEqual(8000, context.Length);
    }

    [TestMethod]
    public void TestExtractContextWindowCapsOversizedMatchedWindow()
    {
        var prefix = new string('a', 10_000);
        var suffix = new string('b', 10_000);
        var singleHugeLine = $"{prefix}TARGET_PHRASE_HERE{suffix}";

        var context = OllamaBasedTranslatorEngine.ExtractContextWindow(singleHugeLine, "TARGET_PHRASE_HERE");

        Assert.AreEqual(8000, context.Length);
        Assert.Contains("TARGET_PHRASE_HERE", context);
    }

    [TestMethod]
    public async Task TestTranslateWordInParagraphAsyncUsesBoundedContextForEscapedQuotes()
    {
        var options = Options.Create(new TranslateOptions
        {
            OllamaInstance = "http://localhost",
            OllamaModel = "test",
            OllamaToken = "test"
        });
        var retryEngine = new RetryEngine(NullLogger<RetryEngine>.Instance);
        var logger = NullLogger<OllamaBasedTranslatorEngine>.Instance;
        using var httpClient = new HttpClient();
        var capturingClient = new CapturingChatClient(httpClient);
        var engine = new OllamaBasedTranslatorEngine(
            options,
            retryEngine,
            logger,
            capturingClient,
            new MarkdownShredder());

        var sb = new StringBuilder();
        for (var i = 0; i < 1500; i++)
        {
            sb.AppendLine($"<p>Padding line {i} with enough text to exceed 16k tokens if sent untruncated.</p>");
        }

        sb.AppendLine("""<p>@Localizer["In fact, this is one of those \"set-it-and-forget-it\" distributions."]</p>""");

        const string key = """In fact, this is one of those "set-it-and-forget-it" distributions.""";
        var translated = await engine.TranslateWordInParagraphAsync(sb.ToString(), key, "hr-HR");

        Assert.AreEqual("Zapravo, ovo je jedna od onih distribucija.", translated);
        Assert.IsNotNull(capturingClient.LastPrompt);
        Assert.IsLessThan(12_000, capturingClient.LastPrompt.Length);
        Assert.Contains("set-it-and-forget-it", capturingClient.LastPrompt);
    }

    [TestMethod]
    public async Task TestTranslateWordInParagraphAsyncIncludesPlaceholderAndHtmlRulesWithoutTemplateCollision()
    {
        var options = Options.Create(new TranslateOptions
        {
            OllamaInstance = "http://localhost",
            OllamaModel = "test",
            OllamaToken = "test"
        });
        var retryEngine = new RetryEngine(NullLogger<RetryEngine>.Instance);
        var logger = NullLogger<OllamaBasedTranslatorEngine>.Instance;
        using var httpClient = new HttpClient();
        var capturingClient = new CapturingChatClient(httpClient);
        var engine = new OllamaBasedTranslatorEngine(
            options,
            retryEngine,
            logger,
            capturingClient,
            new MarkdownShredder());

        const string sourceWithTemplateTokens = "var tpl = \"Translate {WORD} into {LANG}\"; var s = Localizer[\"Explore {0} Free Recipes\", count];";
        await engine.TranslateWordInParagraphAsync(sourceWithTemplateTokens, "Explore {0} Free Recipes", "hr-HR");

        Assert.IsNotNull(capturingClient.LastPrompt);
        Assert.Contains("Preserve ALL .NET format placeholders", capturingClient.LastPrompt);
        Assert.Contains("Preserve ALL inline HTML tags", capturingClient.LastPrompt);
        Assert.Contains("var tpl = \"Translate {WORD} into {LANG}\";", capturingClient.LastPrompt);
    }

    private sealed class CapturingChatClient(HttpClient httpClient)
        : ChatClient(httpClient, NullLogger<ChatClient>.Instance)
    {
        public string? LastPrompt { get; private set; }

        public override Task<CompletionData> AskModel(
            OpenAiRequestModel model, string completionApiUrl, string? token,
            CancellationToken cancellationToken)
        {
            LastPrompt = model.Messages.FirstOrDefault()?.Content;
            return Task.FromResult(new CompletionData
            {
                Choices =
                [
                    new ChoicesItemData
                    {
                        Message = new MessageData
                        {
                            Content = "```\nZapravo, ovo je jedna od onih distribucija.\n```"
                        }
                    }
                ]
            });
        }
    }

    private sealed class StreamingChatClient(HttpClient httpClient)
        : ChatClient(httpClient, NullLogger<ChatClient>.Instance)
    {
        public override async IAsyncEnumerable<string> AskModelStream(
            OpenAiRequestModel model, string completionApiUrl, string? token,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            yield return "Here is ";
            yield return "the translation:\n";
            yield return "```markdown\n";
            yield return "Hello ";
            yield return "world\n";
            yield return "```";
            await Task.Yield();
        }
    }
}
