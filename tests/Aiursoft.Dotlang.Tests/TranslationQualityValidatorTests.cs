using Aiursoft.Canon;
using Aiursoft.Dotlang.Shared;
using Aiursoft.GptClient.Services;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Aiursoft.Dotlang.Tests;

[TestClass]
public class TranslationQualityValidatorTests
{
    [TestMethod]
    public void TryValidate_RejectsDevanagariLeakInGreek()
    {
        var ok = TranslationQualityValidator.TryValidate(
            "Maximum file size in megabytes for private chat attachments (clamped between 1 and 500 MB).",
            "Μέγιστο μέγεθος αρχείου σε μεγαβαइट για προσαρτήματα ιδιωτικών συνομιλιών (περιορισμένο μεταξύ 1 και 500 MB).",
            "el-GR",
            checkCompositePlaceholders: true,
            out var reason);

        Assert.IsFalse(ok);
        Assert.IsNotNull(reason);
        StringAssert.Contains(reason, "Devanagari");
    }

    [TestMethod]
    public void TryValidate_RejectsSimplifiedChineseInTraditionalAndJapanese()
    {
        var okTw = TranslationQualityValidator.TryValidate(
            "When you use optional AI assistants on our public websites",
            "当您使用我们公共网站上的可选 AI 助手时",
            "zh-TW",
            checkCompositePlaceholders: true,
            out var reasonTw);
        Assert.IsFalse(okTw);
        Assert.IsNotNull(reasonTw);
        StringAssert.Contains(reasonTw, "Simplified Chinese");

        var okHk = TranslationQualityValidator.TryValidate(
            "Manage your settings",
            "管理你的设置",
            "zh-HK",
            checkCompositePlaceholders: true,
            out _);
        Assert.IsFalse(okHk);

        var okJa = TranslationQualityValidator.TryValidate(
            "Open settings",
            "设置を開く",
            "ja-JP",
            checkCompositePlaceholders: true,
            out _);
        Assert.IsFalse(okJa);
    }

    [TestMethod]
    public void TryValidate_RejectsCantoneseColloquialismInFormalZhHk()
    {
        var ok = TranslationQualityValidator.TryValidate(
            "What do you want to do?",
            "你想點樣做啲設定？",
            "zh-HK",
            checkCompositePlaceholders: true,
            out var reason);

        Assert.IsFalse(ok);
        Assert.IsNotNull(reason);
        StringAssert.Contains(reason, "Cantonese");
    }

    [TestMethod]
    public void TryValidate_RejectsIntraWordMixedScript_AllowsArabicWaPrefixAndInlineCode()
    {
        var mixed = TranslationQualityValidator.TryValidate(
            "Internal Docker settings",
            "आinternal Docker सेटिंग्स",
            "hi-IN",
            checkCompositePlaceholders: true,
            out var reason);
        Assert.IsFalse(mixed);
        Assert.IsNotNull(reason);
        StringAssert.Contains(reason, "Intra-word");

        var arabicWa = TranslationQualityValidator.TryValidate(
            "GitLab and Docker integration",
            "تكامل GitLab وDocker",
            "ar-SA",
            checkCompositePlaceholders: true,
            out var arReason);
        Assert.IsTrue(arabicWa, arReason);

        var htmlAndCode = TranslationQualityValidator.TryValidate(
            "Run <code>dotnet test</code> to verify.",
            "Εκτελέστε <code>dotnet test</code> για επαλήθευση.",
            "el-GR",
            checkCompositePlaceholders: true,
            out var elReason);
        Assert.IsTrue(htmlAndCode, elReason);
    }

    [TestMethod]
    public void TryValidate_AllowsForeignScriptWhenAlreadyInSource()
    {
        var ok = TranslationQualityValidator.TryValidate(
            "Switch language to 日本語 (Japanese)",
            "Aller à 日本語 (japonais)",
            "fr-FR",
            checkCompositePlaceholders: true,
            out var reason);

        Assert.IsTrue(ok, reason);
    }

    [TestMethod]
    public void TryValidate_RejectsBrokenPlaceholdersAndLiteralNewlineEscape()
    {
        var missingPlaceholder = TranslationQualityValidator.TryValidate(
            "Explore {0} free recipes in {1}",
            "Explora recetas gratis en {1}",
            "es-ES",
            checkCompositePlaceholders: true,
            out var reason1);
        Assert.IsFalse(missingPlaceholder);
        Assert.IsNotNull(reason1);
        StringAssert.Contains(reason1, "placeholder mismatch");

        var literalNewline = TranslationQualityValidator.TryValidate(
            "First sentence. Second sentence.",
            "第一句。\\n第二句。",
            "zh-CN",
            checkCompositePlaceholders: true,
            out var reason2);
        Assert.IsFalse(literalNewline);
        Assert.IsNotNull(reason2);
        StringAssert.Contains(reason2, "\\n");

        // Named non-composite placeholders remain valid single-braced strings.
        var namedPlaceholder = TranslationQualityValidator.TryValidate(
            "Use {documentTitle} as placeholder.",
            "使用 {documentTitle} 作為佔位符。",
            "zh-TW",
            checkCompositePlaceholders: true,
            out var reason3);
        Assert.IsTrue(namedPlaceholder, reason3);
    }

    [TestMethod]
    public async Task TranslateWordInParagraphAsync_RetriesWithCorrectiveFeedbackOnCrossScriptLeak()
    {
        var seenBodies = new List<string>();
        await using var server = new FakeOllamaServer(body =>
        {
            seenBodies.Add(body);
            if (seenBodies.Count == 1)
            {
                return "```\nΜέγιστο μέγεθος αρχείου σε μεγαβαइट (1-500 MB).\n```";
            }

            return "```\nΜέγιστο μέγεθος αρχείου σε megabytes (1-500 MB).\n```";
        });

        var options = Options.Create(new TranslateOptions
        {
            OllamaInstance = server.Url,
            OllamaModel = "test-model",
            OllamaToken = "test-token"
        });
        using var httpClient = new HttpClient();
        var engine = new OllamaBasedTranslatorEngine(
            options,
            new RetryEngine(NullLogger<RetryEngine>.Instance),
            NullLogger<OllamaBasedTranslatorEngine>.Instance,
            new ChatClient(httpClient, NullLogger<ChatClient>.Instance),
            new MarkdownShredder());

        var result = await engine.TranslateWordInParagraphAsync(
            "Description = \"Maximum file size in megabytes (1-500 MB).\"",
            "Maximum file size in megabytes (1-500 MB).",
            "el-GR");

        Assert.AreEqual("Μέγιστο μέγεθος αρχείου σε megabytes (1-500 MB).", result);
        Assert.AreEqual(2, seenBodies.Count);
        StringAssert.Contains(seenBodies[1], "Devanagari");
    }

    [TestMethod]
    public async Task TranslateAsync_RetriesMarkdownChunkOnSimplifiedLeakInZhTw()
    {
        var calls = 0;
        await using var server = new FakeOllamaServer(_ =>
        {
            calls++;
            return calls == 1
                ? "```\n请打开系统设置。\n```"
                : "```\n請開啟系統設定。\n```";
        });

        var options = Options.Create(new TranslateOptions
        {
            OllamaInstance = server.Url,
            OllamaModel = "test-model",
            OllamaToken = "test-token"
        });
        using var httpClient = new HttpClient();
        var engine = new OllamaBasedTranslatorEngine(
            options,
            new RetryEngine(NullLogger<RetryEngine>.Instance),
            NullLogger<OllamaBasedTranslatorEngine>.Instance,
            new ChatClient(httpClient, NullLogger<ChatClient>.Instance),
            new MarkdownShredder());

        var result = await engine.TranslateAsync("Please open system settings.", "zh-TW");
        Assert.AreEqual("請開啟系統設定。", result);
        Assert.AreEqual(2, calls);
    }

    [TestMethod]
    public async Task CachedTranslateEngine_DoesNotCacheRepeatedlyInvalidTranslations()
    {
        var calls = 0;
        await using var server = new FakeOllamaServer(_ =>
        {
            calls++;
            if (calls <= 5)
            {
                // First outer attempt exhausts all 5 inner retries with Devanagari leak.
                return "```\nΜέγιστο μέγεθος σε μεγαβαइट.\n```";
            }

            return "```\nΜέγιστο μέγεθος σε megabytes.\n```";
        });

        var options = Options.Create(new TranslateOptions
        {
            OllamaInstance = server.Url,
            OllamaModel = "test-model",
            OllamaToken = "test-token"
        });
        using var httpClient = new HttpClient();
        var retryEngine = new RetryEngine(NullLogger<RetryEngine>.Instance);
        var engine = new OllamaBasedTranslatorEngine(
            options,
            retryEngine,
            NullLogger<OllamaBasedTranslatorEngine>.Instance,
            new ChatClient(httpClient, NullLogger<ChatClient>.Instance),
            new MarkdownShredder());
        using var memoryCache = new MemoryCache(new MemoryCacheOptions());
        var cacheService = new CacheService(memoryCache, NullLogger<CacheService>.Instance);
        var cached = new CachedTranslateEngine(retryEngine, cacheService, engine);

        var result = await cached.TranslateWordInParagraphAsync(
            "Maximum size in megabytes.",
            "Maximum size in megabytes.",
            "el-GR");

        Assert.AreEqual("Μέγιστο μέγεθος σε megabytes.", result);
        Assert.AreEqual(6, calls);
    }
}
