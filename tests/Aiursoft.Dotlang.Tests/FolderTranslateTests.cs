using Aiursoft.Canon;
using Aiursoft.Dotlang.AspNetTranslate.Services;
using Aiursoft.Dotlang.Shared;
using Aiursoft.GptClient.Services;
using Aiursoft.GptClient.Abstractions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Aiursoft.Dotlang.Tests;

[TestClass]
public class FolderTranslateTests
{
    private string _tempDir = null!;
    private string _sourceDir = null!;
    private string _destDir = null!;

    [TestInitialize]
    public void Init()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        _sourceDir = Path.Combine(_tempDir, "source");
        _destDir = Path.Combine(_tempDir, "dest");
        Directory.CreateDirectory(_sourceDir);
        Directory.CreateDirectory(_destDir);
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, true);
        }
    }

    [TestMethod]
    public async Task TestSkipExistingFiles()
    {
        // Arrange
        var sourceFile = Path.Combine(_sourceDir, "test.html");
        var destFile = Path.Combine(_destDir, "test.html");
        await File.WriteAllTextAsync(sourceFile, "Source Content");
        await File.WriteAllTextAsync(destFile, "Existing Destination Content");

        var services = new ServiceCollection();
        services.AddLogging(l => l.AddConsole());
        services.AddTransient<FolderFilesTranslateEngine>();
        services.AddTransient<OllamaBasedTranslatorEngine>();
        services.AddTransient<MarkdownShredder>();
        services.AddTransient<ChatClient>();
        services.AddTransient<RetryEngine>();
        services.AddHttpClient();
        services.Configure<TranslateOptions>(o =>
        {
            o.OllamaInstance = "http://localhost:11434"; // Dummy
            o.OllamaModel = "llama3";
            o.OllamaToken = "token";
        });

        var sp = services.BuildServiceProvider();
        var engine = sp.GetRequiredService<FolderFilesTranslateEngine>();

        // Act
        // This should NOT throw exception because it skips the file and thus skips the network call.
        await engine.TranslateAsync(
            sourceFolder: _sourceDir,
            destinationFolder: _destDir,
            language: "zh_CN",
            recursive: false,
            extensions: ["html"],
            skipExistingFiles: true);

        // Assert
        var content = await File.ReadAllTextAsync(destFile);
        Assert.AreEqual("Existing Destination Content", content);
    }
    
    [TestMethod]
    public async Task TestDoNotSkipExistingFiles()
    {
        var sourceFile = Path.Combine(_sourceDir, "test.html");
        var destFile = Path.Combine(_destDir, "test.html");
        await File.WriteAllTextAsync(sourceFile, "Source Content");
        await File.WriteAllTextAsync(destFile, "Existing Destination Content");

        using var httpClient = new HttpClient();
        var chatClient = new CanceledChatClient(httpClient);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddTransient<FolderFilesTranslateEngine>();
        services.AddTransient<OllamaBasedTranslatorEngine>();
        services.AddTransient<MarkdownShredder>();
        services.AddSingleton<ChatClient>(chatClient);
        services.AddTransient<RetryEngine>();
        services.Configure<TranslateOptions>(options =>
        {
            options.OllamaInstance = "http://localhost";
            options.OllamaModel = "test";
            options.OllamaToken = "test-token";
        });

        using var provider = services.BuildServiceProvider();
        var engine = provider.GetRequiredService<FolderFilesTranslateEngine>();

        var exception = await Assert.ThrowsExactlyAsync<TaskCanceledException>(() =>
            engine.TranslateAsync(
                sourceFolder: _sourceDir,
                destinationFolder: _destDir,
                language: "zh_CN",
                recursive: false,
                extensions: ["html"],
                skipExistingFiles: false));

        Assert.AreSame(chatClient.Failure, exception);
        Assert.AreEqual(1, chatClient.RequestCount);
        Assert.AreEqual("Existing Destination Content", await File.ReadAllTextAsync(destFile));
    }

    [TestMethod]
    public async Task TestTranslateRecursiveCreatesDestinationDirAndIgnoresTrash()
    {
        var nestedDir = Path.Combine(_sourceDir, "nested");
        var trashDir = Path.Combine(_sourceDir, ".trash");
        Directory.CreateDirectory(nestedDir);
        Directory.CreateDirectory(trashDir);

        await File.WriteAllTextAsync(Path.Combine(nestedDir, "page.md"), "Hello Nested");
        await File.WriteAllTextAsync(Path.Combine(nestedDir, "ignore.txt"), "Ignored Ext");
        await File.WriteAllTextAsync(Path.Combine(trashDir, "trashed.md"), "Trashed");

        using var httpClient = new HttpClient();
        var chatClient = new FakeSuccessChatClient(httpClient);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddTransient<FolderFilesTranslateEngine>();
        services.AddTransient<OllamaBasedTranslatorEngine>();
        services.AddTransient<MarkdownShredder>();
        services.AddSingleton<ChatClient>(chatClient);
        services.AddTransient<RetryEngine>();
        services.Configure<TranslateOptions>(options =>
        {
            options.OllamaInstance = "http://localhost";
            options.OllamaModel = "test";
            options.OllamaToken = "test-token";
        });

        using var provider = services.BuildServiceProvider();
        var engine = provider.GetRequiredService<FolderFilesTranslateEngine>();

        await engine.TranslateAsync(
            sourceFolder: _sourceDir,
            destinationFolder: _destDir,
            language: "zh-CN",
            recursive: true,
            extensions: ["md"],
            skipExistingFiles: false);

        var outFile = Path.Combine(_destDir, "nested", "page.md");
        Assert.IsTrue(File.Exists(outFile));
        Assert.AreEqual("Translated Markdown", (await File.ReadAllTextAsync(outFile)).Trim());
        Assert.IsFalse(File.Exists(Path.Combine(_destDir, "nested", "ignore.txt")));
        Assert.IsFalse(File.Exists(Path.Combine(_destDir, ".trash", "trashed.md")));

        // Cancellation stops before processing files.
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var countBefore = chatClient.RequestCount;
        await engine.TranslateAsync(
            sourceFolder: _sourceDir,
            destinationFolder: _destDir,
            language: "zh-CN",
            recursive: true,
            extensions: ["md"],
            skipExistingFiles: false,
            cancellationToken: cts.Token);
        Assert.AreEqual(countBefore, chatClient.RequestCount);
    }

    private sealed class FakeSuccessChatClient(HttpClient httpClient)
        : ChatClient(httpClient, NullLogger<ChatClient>.Instance)
    {
        public int RequestCount { get; private set; }

        public override Task<CompletionData> AskModel(OpenAiRequestModel model,
            string completionApiUrl, string? token, CancellationToken cancellationToken)
        {
            RequestCount++;
            return Task.FromResult(new CompletionData
            {
                Choices =
                [
                    new ChoicesItemData
                    {
                        Message = new MessageData { Content = "```\nTranslated Markdown\n```" }
                    }
                ]
            });
        }
    }

    private sealed class CanceledChatClient(HttpClient httpClient)
        : ChatClient(httpClient, NullLogger<ChatClient>.Instance)
    {
        public TaskCanceledException Failure { get; } = new("Translation request canceled.");
        public int RequestCount { get; private set; }

        public override Task<CompletionData> AskModel(OpenAiRequestModel model,
            string completionApiUrl, string? token, CancellationToken cancellationToken)
        {
            RequestCount++;
            return Task.FromException<CompletionData>(Failure);
        }
    }
}
