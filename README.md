# Aiursoft Dotlang

<a name="aspnet-core-app-translator"></a>
[![MIT licensed](https://img.shields.io/badge/license-MIT-blue.svg)](https://github.com/AiursoftWeb/dotlang/blob/master/LICENSE)
[![Pipeline stat](https://badge-proxy.aiursoft.com/aiursoft/dotlang/badges/master/pipeline.svg)](https://gitlab.aiursoft.com/aiursoft/dotlang/-/pipelines)
[![Test Coverage](https://badge-proxy.aiursoft.com/aiursoft/dotlang/badges/master/coverage.svg)](https://gitlab.aiursoft.com/aiursoft/dotlang/-/pipelines)
[![S360 compliance](https://s360.aiursoft.com/badge.svg?project=aiursoft%2Fdotlang)](https://s360.aiursoft.com/SupplyChain?tab=projects&project=aiursoft%2Fdotlang&scope=baseline&ecosystem=all)
[![NuGet version (Aiursoft.DotLang)](https://img.shields.io/nuget/v/Aiursoft.Dotlang.svg)](https://www.nuget.org/packages/Aiursoft.Dotlang/)
[![Man hours](https://manhours.aiursoft.com/r/github.com/aiursoftweb/dotlang.svg)](https://manhours.aiursoft.com/r/github.com/aiursoftweb/dotlang.html)

This app helps you generate translated `.cshtml` files and `resources` files. Based on the [Ollama](https://ollama.com/) AI model, it translates the content inside `@Localizer[""]` tags in your ASP.NET Core project.

## Overview

### What is Dotlang?

Extract and translate ASP.NET Core localization resources, translate folders and reuse the translation engines from .NET applications.

## Installation

Install the CLI with the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0):

```bash
dotnet tool install --global Aiursoft.Dotlang
```

Update an existing installation:

```bash
dotnet tool update --global Aiursoft.Dotlang
```

Remove the CLI:

```bash
dotnet tool uninstall --global Aiursoft.Dotlang
```

## Usage

Run the command to see available options:

```bash
dotlang --help
```

After getting the binary, run it directly in the terminal.

```cmd
dotlang translate-aspnet --path ~/Code --instance http://ollama:11434/api/chat --model "qwen:32b" --token "your-ollama-token"
Description:
  The command to start translation on an ASP.NET Core project.

Usage:
  dotlang translate-aspnet [options]

Options:
  -v, --verbose                           Show detailed log
  -d, --dry-run                           Preview changes without actually making them
  -p, --path <path> (REQUIRED)            Path of the videos to be parsed.
  -l, --languages <languages> (REQUIRED)  The target languages code. Connect with ','. For example: zh_CN,en_US,ja_JP [default: 
                                          zh-CN,zh-TW,zh-HK,ja-JP,ko-KR,vi-VN,th-TH,de-DE,fr-FR,es-ES,ru-RU,it-IT,pt-PT,pt-BR,ar-SA,nl-NL,sv-SE,pl-PL,tr-TR]
  --instance <instance> (REQUIRED)        The Ollama instance to use.
  --model <model> (REQUIRED)              The Ollama model to use.
  --token <token> (REQUIRED)              The Ollama token to use.
  -?, -h, --help                          Show help and usage information
```

For example, if you want to localize entire project with `deepseek`, you can run:

```bash
DEEPSEEK_API_KEY="sk-aaaaaaaa"
dotlang auto-generate-view-injections-for-aiursoft-template --path .
dotlang generate-resx-csharp      --path . --model "deepseek-chat" --token $DEEPSEEK_API_KEY --instance "https://api.deepseek.com/chat/completions" -c 8
dotlang generate-resx-view        --path . --model "deepseek-chat" --token $DEEPSEEK_API_KEY --instance "https://api.deepseek.com/chat/completions" -c 8
dotlang generate-resx-annotations --path . --model "deepseek-chat" --token $DEEPSEEK_API_KEY --instance "https://api.deepseek.com/chat/completions" -c 8
```

For example, if you want to localize entire project with Aiursoft Ollama server, you can run:

```bash
OLLAMA_API_KEY="CONFIDENTIAL"
dotlang auto-generate-view-injections-for-aiursoft-template --path .
dotlang generate-resx-csharp      --path . --model "qwen3.5:27b-q8_0" --token $OLLAMA_API_KEY --instance "https://ollama.aiursoft.com/api/chat/completions" -c 8
dotlang generate-resx-view        --path . --model "qwen3.5:27b-q8_0" --token $OLLAMA_API_KEY --instance "https://ollama.aiursoft.com/api/chat/completions" -c 8
dotlang generate-resx-annotations --path . --model "qwen3.5:27b-q8_0" --token $OLLAMA_API_KEY --instance "https://ollama.aiursoft.com/api/chat/completions" -c 8
```

Will help you generate `.resx` files for all the `.cshtml` files in the current folder.

### Workflow Overview

| Step | Command | Purpose |
|------|---------|---------|
| 1 | `auto-generate-view-injections` | Scans all Controllers for `[RenderInNavBar]` attributes and ViewModel strings, then injects them into the `ViewModelArgsInjector._useless_for_localizer()` placeholder method so that dotlang can subsequently detect these keys. |
| 2 | `generate-resx-csharp` | Scans `.cs` files for `localizer["..."]` calls, translates them into all target languages using the Ollama model, and writes results to `Resources/Services/*.{locale}.resx`. |
| 3 | `generate-resx-view` | Scans `.cshtml` files for `@Localizer["..."]` calls, translates them, and writes results to `Resources/Views/**/*.{locale}.resx`. |
| 4 | `generate-resx-annotations` | Scans strings in `[Display]`, `[Required]`, and other DataAnnotation attributes, then translates and writes them to the appropriate resource files. |
| 5 | `auto-dedup-resx-keys` | Removes duplicate keys from all `.resx` files. |

<a name="use-as-a-simple-translator"></a>
### Use as a simple translator

This tool can also be used to simply translate a folder of files from one language to another.

```bash
dotlang folder-translate --source "./src" --destination "./dist" --language "zh-CN" --extensions "txt" --extensions "md" --recursive --model "qwen:32b" --token "your-ollama-token" --instance "http://ollama:11434/api/chat"
```

Options:

* `-s`, `--source` (REQUIRED): Path of the folder to translate files.
* `-d`, `--destination` (REQUIRED): Path of the folder to save translated files.
* `-l`, `--language` (REQUIRED): The target language code.
* `-r`, `--recursive`: Recursively search for files in subdirectories.
* `-e`, `--extensions`: Extensions of files to translate. Can be used multiple times. Default is `html`.
* `--instance`: The Ollama instance to use.
* `--model`: The Ollama model to use.
* `--token`: The Ollama token to use.
* `-k`, `--skip-existing-files`: Skip existing files.

<a name="auto-generate-view-injections"></a>
### Auto-generate View Injections

This command scans your project for localizable strings in Controllers and ViewModels, specifically looking for:

* `[RenderInNavBar]` attributes (properties: `NavGroupName`, `CascadedLinksGroupName`, `LinkText`)
* `PageTitle` assignments in ViewModels (e.g., `PageTitle = "Dashboard"`)

It then injects these strings into a `ViewModelArgsInjector` service to ensure they can be picked up by the localizer.

```bash
dotlang auto-generate-view-injections-for-aiursoft-template --path .
```

<a name="use-as-a-library"></a>
### Use as a library

You can also use the core logic as a library in your own project.

First, install the package:

```bash
dotnet add package Aiursoft.Dotlang.AspNetTranslate
```

Then, register the services in your `IServiceCollection`:

```csharp
using Aiursoft.Dotlang.AspNetTranslate;
using Aiursoft.Dotlang.Shared;
using Aiursoft.Canon;
using Aiursoft.GptClient;

// ...
services.AddLogging();
services.AddHttpClient();
services.AddMemoryCache();
services.AddTaskCanon();
services.AddGptClient();

services.AddScoped<MarkdownShredder>();
services.AddScoped<OllamaBasedTranslatorEngine>();
services.AddScoped<CachedTranslateEngine>();
services.AddScoped<FolderFilesTranslateEngine>();
services.AddScoped<TranslateEntry>();

// Add necessary specialized services for TranslateEntry
services.AddScoped<DataAnnotationKeyExtractor>();
services.AddScoped<CshtmlLocalizer>();
services.AddScoped<CSharpKeyExtractor>();
services.AddScoped<ViewMetadataExtractor>();
services.AddTransient<DocumentAnalyser>();

new StartUp().ConfigureServices(services);
services.Configure<TranslateOptions>(options =>
{
    options.OllamaInstance = "https://ollama.example.com/api/chat/completions";
    options.OllamaModel = "qwen3:30b";
    options.OllamaToken = "your-token";
});
```

Finally, you can use `TranslateEntry` to perform translation tasks:

```csharp
var entry = serviceProvider.GetRequiredService<TranslateEntry>();
```

Or use `FolderFilesTranslateEngine` for simple file translation:

```csharp
var folderEngine = serviceProvider.GetRequiredService<FolderFilesTranslateEngine>();

await folderEngine.TranslateAsync(
    sourceFolder: "./src",
    destinationFolder: "./dist",
    language: "zh-CN",
    recursive: true,
    extensions: [".txt", ".md"],
    skipExistingFiles: false);
```

<a name="translate-plain-text"></a>
**Translate plain text**

You can also use the `OllamaBasedTranslatorEngine` to translate plain text strings directly.

```csharp
var translator = serviceProvider.GetRequiredService<OllamaBasedTranslatorEngine>();

var englishText = "Hello, world!";
var chineseText = await translator.TranslateAsync(englishText, "zh-CN");

Console.WriteLine(chineseText); // 你好，世界！
```

<a name="advanced-usage-with-translateentry"></a>
**Advanced Usage with TranslateEntry**

```csharp
var entry = serviceProvider.GetRequiredService<TranslateEntry>();

// Localize all .cshtml files in a project
await entry.StartLocalizeContentInCsHtmlAsync(
    path: "./MyProject", 
    langs: ["zh-CN", "ja-JP"], 
    takeAction: true, 
    concurentRequests: 8);

// Localize all .cs files
await entry.StartLocalizeContentInCSharpAsync(path, langs, true, 8);

// Localize DataAnnotations
await entry.StartLocalizeDataAnnotationsAsync(path, langs, true, 8);

// Wrap plain text with @Localizer[""]
await entry.StartWrapWithLocalizerAsync(path, true);
```

<a name="how-does-this-work"></a>
### How does this work?

* Find all files ends with `.cshtml`.
* foreach `cshtml` file, replace all text in tag surrounded with `@Localizer[""]` with the content inside.
* Call ollama to translate all the content. (The entire file will be sent to ollama to make sure AI understands the context.)
* Save the translated file as `Resource` file in the `Resources` folder.

The Core Translator won't override any existing translation nor resources files. If your content was already surrounded with `@Localizer[""]`, we won't touch it.

<a name="caution"></a>
### Caution

Running this under your project folder may ruin your project! It may change your `cshtml`! Do run `git commit` under your project before running this app.

### Compile-Time Analyzer (`Aiursoft.Dotlang.Analyzers`)

Because Dotlang extracts localization keys statically from source files, dynamic expressions such as `@Localizer[Model.Message]` or `localizer[status.ToString()]` cannot be extracted and silently fall back to English at runtime.

Install the companion Roslyn analyzer package to turn non-literal localization keys into compile-time errors (`DL0001`):

```xml
<PackageReference Include="Aiursoft.Dotlang.Analyzers" Version="10.0.79">
  <PrivateAssets>all</PrivateAssets>
  <IncludeAssets>runtime; build; native; contentfiles; analyzers; buildtransitive</IncludeAssets>
</PackageReference>
```

- **What `DL0001` checks**: Any indexer access on `Localizer`, `localizer`, or `_localizer` (in both `.cs` and Razor `.cshtml`) whose first argument is not a compile-time string literal fails the build with **Error `DL0001`**.
- **Scoped by design**: Dedicated metadata/table localizers with distinct receiver names (e.g. `PermissionLocalizer`, `SettingsLocalizer`) are intentionally excluded to avoid false positives.
- **Intentional dynamic lookups**: For centralized lookup wrappers whose keys are generated or registered elsewhere (such as `ViewModelArgsInjector`), opt out explicitly at the call site:

```csharp
#pragma warning disable DL0001
return _localizer[key];
#pragma warning restore DL0001
```

## Configuration

Configuration is supplied through command-line options and, for library consumers, `TranslateOptions`. The complete existing command examples, folder options and service-registration sample are retained in Usage.

Use `dotlang --help` and `dotlang <command> --help` for current options. Translation commands require a model, endpoint and credential as documented for each command; concurrent requests are controlled by the applicable command options. Configure an endpoint that implements the API expected by that command, and keep real provider credentials out of committed files.

Install and configure Ollama when using an Ollama endpoint. A configured compatible remote provider is used directly; a local model server is not supplied by installing the CLI.

<a name="before-running-the-translator"></a>
**Before running the translator**

* Follow the document here [ASP.NET Core Localization](https://docs.microsoft.com/en-us/aspnet/core/fundamentals/localization?view=aspnetcore-2.1)

Use the following code to register the localizer service:

```csharp
// In StartUp.cs ConfigureServices method:
services.AddLocalization(options => options.ResourcesPath = "Resources");

services.AddMvc()
    .AddViewLocalization(LanguageViewLocationExpanderFormat.Suffix)
    .AddDataAnnotationsLocalization();
```

Use the following code to add localizer middleware:

```csharp
// In StartUp.cs Configure method
var SupportedCultures = new CultureInfo[]
{
    new CultureInfo("en"),
    new CultureInfo("zh")
};
app.UseRequestLocalization(new RequestLocalizationOptions
{
    DefaultRequestCulture = new RequestCulture(defaultLanguage),
    SupportedCultures = SupportedCultures,
    SupportedUICultures = SupportedCultures
});
```

Use the following code to inject localizer:

```cshtml
@using Microsoft.AspNetCore.Mvc.Localization
@inject IViewLocalizer Localizer
@addTagHelper *, Microsoft.AspNetCore.Mvc.TagHelpers
```

Now run this app!

## Development

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

From the repository root, restore and build:

```bash
dotnet restore Aiursoft.Dotlang.sln
dotnet build Aiursoft.Dotlang.sln --no-restore
```

<a name="run-locally"></a>
<a name="local-run"></a>
Run the tool from source, with the prerequisites and configuration above:

```bash
dotnet run --project src/Aiursoft.Dotlang/Aiursoft.Dotlang.csproj -- --help
```

<a name="run-in-microsoft-visual-studio"></a>
In Microsoft Visual Studio, open `Aiursoft.Dotlang.sln`, select `Aiursoft.Dotlang` as the startup project and press `F5`. Configure the arguments and environment for the task you want to run.

Run the existing tests:

```bash
dotnet test Aiursoft.Dotlang.sln --no-restore
```


## How to contribute

There are many ways to contribute to the project: logging bugs, submitting pull requests, reporting issues, and creating suggestions.

Even if you have push rights on the repository, you should create a personal fork and create feature branches there when you need them. This keeps the main repository clean and your workflow cruft out of sight.

We're also interested in your feedback on the future of this project. You can submit a suggestion or feature request through the issue tracker. To make this process more effective, we're asking that these include more information to help define them more clearly.

## License

Licensed under the [MIT License](https://github.com/AiursoftWeb/dotlang/blob/master/LICENSE).
