using System.Security;
using Microsoft.Extensions.Logging;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using Aiursoft.Canon;
using Aiursoft.Dotlang.AspNetTranslate.Models;
using Aiursoft.Dotlang.Shared;

namespace Aiursoft.Dotlang.AspNetTranslate.Services;

public class TranslateEntry(
    DataAnnotationKeyExtractor dataAnnotationKeyExtractor,
    CSharpKeyExtractor keyExtractor,
    ViewMetadataExtractor viewMetadataExtractor,
    CanonPool canonPool,
    CshtmlLocalizer htmlLocalizer,
    CachedTranslateEngine ollamaTranslate,
    ILogger<TranslateEntry> logger)
{
    private readonly string _sep = Path.DirectorySeparatorChar.ToString();

    private static readonly Regex CompositeFormatPlaceholderRegex = new(
        @"\{\d+(?:[,\-]\d+)?(?::[^{}]*)?\}",
        RegexOptions.Compiled);

    private static readonly Regex LiteralPlaceholderRegex = new(
        @"(?<!\{)\{(?=[A-Za-z_])[^{}]*\}(?!\})",
        RegexOptions.Compiled);

    private static readonly Regex EscapedLiteralPlaceholderRegex = new(
        @"(?<!\{)\{\{(?<inner>(?=[A-Za-z_])[^{}]*)\}\}(?!\})",
        RegexOptions.Compiled);

    // Match complete statements and comments in the generated method so braces
    // inside localization keys cannot terminate the body.
    private static readonly Regex ViewInjectionMethod = new(
        """
        (?<indent>^[\t\x20]*) private \s+ void \s+ _useless_for_localizer \s* \(\s*\) \s* \{
        (?>
            \s+
            | // [^\r\n]*
            | /\* [\s\S]*? \*/
            | _ \s* = \s* localizer \s* \[ \s* "(?<key>(?:\\[^\r\n]|[^"\\\r\n])*)" \s* \] \s* ;
        )*
        (?<close>\})
        """,
        RegexOptions.Multiline | RegexOptions.IgnorePatternWhitespace);

    private void EnsureCsprojFileExistsAsync(string path, bool force)
    {
        var files = Directory.GetFiles(path, "*.csproj", SearchOption.TopDirectoryOnly);
        if (files.Length == 0)
        {
            logger.LogWarning("No csproj file found in path: {Path}", path);
            if (!force)
            {
                throw new InvalidOperationException($"No csproj file found in path: '{path}'. This might be a mistake. Please change directory to the project root and try again.");
            }
        }
    }

    public async Task StartLocalizeContentInCsHtmlAsync(string path, string[] langs, bool takeAction,
        int concurentRequests, CancellationToken cancellationToken = default)
    {
        EnsureCsprojFileExistsAsync(path, false);
        foreach (var lang in langs)
        {
            if (cancellationToken.IsCancellationRequested) break;
            path = path.Replace("~", Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
            logger.LogTrace("Starting localization in CSHTML for language: {Lang}", lang);
            var cshtmls = Directory.GetFileSystemEntries(path, "*.cshtml", SearchOption.AllDirectories);
            foreach (var cshtml in cshtmls)
            {
                if (cancellationToken.IsCancellationRequested) break;
                var fileName = Path.GetFileName(cshtml);
                if (fileName.Contains("_ViewStart") || fileName.Contains("_ViewImports"))
                    continue;

                logger.LogTrace("Localizing content in CSHTML file: {Cshtml}", cshtml);
                await LocalizeContentInCsHtml(cshtml, lang, takeAction, concurentRequests, cancellationToken);
            }
        }
    }

    public async Task StartLocalizeContentInCSharpAsync(string path, string[] langs, bool takeAction,
        int concurrentRequests, CancellationToken cancellationToken = default)
    {
        EnsureCsprojFileExistsAsync(path, false);
        foreach (var lang in langs)
        {
            if (cancellationToken.IsCancellationRequested) break;
            path = path.Replace("~", Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
            logger.LogTrace("Starting localization in C# for language: {Lang}", lang);
            var csharpFiles = Directory.GetFileSystemEntries(path, "*.cs", SearchOption.AllDirectories);
            foreach (var csFile in csharpFiles)
            {
                if (cancellationToken.IsCancellationRequested) break;
                if (csFile.EndsWith(".Designer.cs") ||
                    csFile.Contains($"{_sep}obj{_sep}") ||
                    csFile.Contains($"{_sep}bin{_sep}"))
                {
                    continue;
                }

                logger.LogTrace("Localizing content in C# file: {CsFile}", csFile);
                await LocalizeContentInCSharp(path, csFile, lang, takeAction, concurrentRequests, cancellationToken);
            }
        }
    }

    public async Task StartLocalizeDataAnnotationsAsync(string path, string[] langs, bool takeAction,
        int concurrentRequests, CancellationToken cancellationToken = default)
    {
        EnsureCsprojFileExistsAsync(path, false);
        foreach (var lang in langs)
        {
            if (cancellationToken.IsCancellationRequested) break;
            path = path.Replace("~", Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
            logger.LogTrace("Starting localization for DataAnnotations in C# for language: {Lang}", lang);
            var modelsPath = Path.Combine(path, "Models");
            if (!Directory.Exists(modelsPath))
            {
                logger.LogInformation("No Models directory found at {ModelsPath}, skipping DataAnnotations localization.", modelsPath);
                continue;
            }
            var csharpFiles = Directory.GetFileSystemEntries(modelsPath, "*.cs", SearchOption.AllDirectories);
            foreach (var csFile in csharpFiles)
            {
                if (cancellationToken.IsCancellationRequested) break;
                if (csFile.EndsWith(".Designer.cs") ||
                    csFile.Contains($"{_sep}obj{_sep}") ||
                    csFile.Contains($"{_sep}bin{_sep}"))
                {
                    continue;
                }

                logger.LogTrace("Localizing DataAnnotations in C# file: {CsFile}", csFile);
                await LocalizeContentForDataAnnotationAsync(path, csFile, lang, takeAction, concurrentRequests, cancellationToken);
            }
        }
    }

    private List<string> DeduplicateKeys(IEnumerable<string> rawKeys, string filePath)
    {
        var uniqueKeys = new List<string>();
        var seenExact = new HashSet<string>(StringComparer.Ordinal);
        var seenIgnoreCase = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var k in rawKeys)
        {
            if (string.IsNullOrWhiteSpace(k)) continue;

            if (!seenExact.Add(k)) continue; // Already saw this exact string.

            if (seenIgnoreCase.TryGetValue(k, out var existingKey))
            {
                logger.LogWarning("Key case inconsistency detected in {File}: '{New}' and '{Existing}' will both be added to resources. Consider unifying them to reduce translation effort.",
                    filePath, k, existingKey);
            }
            else
            {
                seenIgnoreCase[k] = k;
            }

            uniqueKeys.Add(k);
        }
        return uniqueKeys;
    }

    private async Task LocalizeContentInCSharp(string projectPath, string csPath, string lang, bool takeAction,
        int concurrentRequests, CancellationToken cancellationToken)
    {
        if (!File.Exists(csPath))
        {
            logger.LogWarning("File not found: {CsPath}", csPath);
            return;
        }

        var original = await File.ReadAllTextAsync(csPath, cancellationToken);
        if (string.IsNullOrWhiteSpace(original))
        {
            logger.LogWarning("File is empty: {CsPath}", csPath);
            return;
        }

        // 1) Extract keys and deduplicate with "first-wins" logic
        var rawKeys = keyExtractor.ExtractLocalizerKeys(original);
        var keys = DeduplicateKeys(rawKeys, csPath);

        logger.LogTrace("Extracted {Count} keys from {File}: {Keys}", keys.Count, csPath, string.Join(", ", keys));

        // 2) Figure out where the .resx should live
        var relativePath = Path.GetRelativePath(projectPath, csPath);
        var resourcePath = Path.Combine(projectPath, "Resources", relativePath);
        var xmlPath = Path.ChangeExtension(resourcePath, $".{lang}.resx");
        logger.LogTrace("Resx path: {Resx}", xmlPath);

        // 3) Load what’s already been translated
        var existing = await GetResxContentsAsync(xmlPath, cancellationToken);

        // 4) Find keys that aren’t yet in the .resx
        var missingKeys = keys
            .Where(k => !existing.ContainsKey(k))
            .ToList();
        logger.LogTrace("Missing keys: {Count} in {Resx}", missingKeys.Count, xmlPath);

        if (!takeAction || missingKeys.Count == 0)
        {
            logger.LogTrace("No new localization needed for: {File}", csPath);
            // Only save if there was existing content (to avoid creating empty files for non-loc files)
            if (takeAction && existing.Count > 0)
            {
                var xml = GenerateXml(existing);
                Directory.CreateDirectory(Path.GetDirectoryName(xmlPath)!);
                await File.WriteAllTextAsync(xmlPath, xml, cancellationToken);
            }
            return;
        }

        // 5) Translate each missing key
        var newPairs = new List<TranslatePair>();
        foreach (var key in missingKeys)
        {
            logger.LogInformation("Translating: \"{Key}\"", key);
            canonPool.RegisterNewTaskToPool(async () =>
            {
                var translated = await ollamaTranslate.TranslateWordInParagraphAsync(
                    sourceContent: original,
                    word: key,
                    language: lang,
                    cancellationToken: cancellationToken);
                var trimmed = translated.Trim();
                lock (newPairs)
                {
                    newPairs.Add(new TranslatePair
                    {
                        SourceString = key,
                        TargetString = trimmed
                    });
                }

                logger.LogInformation("Translated: \"{Key}\" → \"{Trans}\"", key, trimmed);
            });
        }

        await canonPool.RunAllTasksInPoolAsync(maxDegreeOfParallelism: concurrentRequests);

        // 6) Merge in the new translations and rewrite the .resx
        foreach (var pair in newPairs)
        {
            existing[pair.SourceString] = pair.TargetString.Trim();
        }

        var finalXml = GenerateXml(existing);
        Directory.CreateDirectory(Path.GetDirectoryName(xmlPath)!);
        await File.WriteAllTextAsync(xmlPath, finalXml, cancellationToken);
        logger.LogInformation("Wrote resource file: {Resx}", xmlPath);
    }

    private async Task LocalizeContentInCsHtml(string cshtmlPath, string lang, bool takeAction, int concurentRequests, CancellationToken cancellationToken)
    {
        if (!File.Exists(cshtmlPath))
        {
            logger.LogWarning("File not found: {CshtmlPath}", cshtmlPath);
            return;
        }

        // Read the original content
        var original = await File.ReadAllTextAsync(cshtmlPath, cancellationToken);
        if (string.IsNullOrWhiteSpace(original))
        {
            logger.LogWarning("File is empty: {CshtmlPath}", cshtmlPath);
            return;
        }

        // 1) extract keys and deduplicate
        var rawKeys = htmlLocalizer.ExtractLocalizerKeys(original);
        var keys = DeduplicateKeys(rawKeys, cshtmlPath);

        logger.LogTrace("Extracted {Count} keys from {View}: {Keys}", keys.Count, cshtmlPath, string.Join(", ", keys));

        // 2) figure out where the .resx should live
        var xmlPath = cshtmlPath
            .Replace($"{_sep}Views{_sep}", $"{_sep}Resources{_sep}Views{_sep}")
            .Replace(".cshtml", $".{lang}.resx");
        logger.LogTrace("Resx path: {Resx}", xmlPath);

        // 3) load what’s already been translated
        var existing = await GetResxContentsAsync(xmlPath, cancellationToken);

        // 4) find keys that aren’t yet in the .resx
        var missingKeys = keys
            .Where(k => !existing.ContainsKey(k))
            .ToList();
        logger.LogTrace("Missing keys: {Count} in {Resx}", missingKeys.Count, xmlPath);

        if (!takeAction || missingKeys.Count == 0)
        {
            logger.LogTrace("No new localization needed for: {View}", cshtmlPath);
            // Only save if there was existing content (to avoid creating empty files for non-loc files)
            if (takeAction && existing.Count > 0)
            {
                var xml = GenerateXml(existing);
                Directory.CreateDirectory(Path.GetDirectoryName(xmlPath)!);
                await File.WriteAllTextAsync(xmlPath, xml, cancellationToken);
            }
            return;
        }

        // 5) translate each missing key
        var newPairs = new List<TranslatePair>();
        foreach (var key in missingKeys)
        {
            logger.LogInformation("Translating: \"{Key}\"", key);
            canonPool.RegisterNewTaskToPool(async () =>
            {
                var translated = await ollamaTranslate.TranslateWordInParagraphAsync(
                    sourceContent: original,
                    word: key,
                    language: lang,
                    cancellationToken: cancellationToken);
                var trimmed = translated.Trim();
                lock (newPairs)
                {
                    newPairs.Add(new TranslatePair
                    {
                        SourceString = key,
                        TargetString = trimmed
                    });
                }

                logger.LogInformation("Translated: \"{Key}\" → \"{Trans}\"", key, trimmed);
            });
        }

        await canonPool.RunAllTasksInPoolAsync(maxDegreeOfParallelism: concurentRequests);

        // 6) merge in the new translations and rewrite the .resx
        foreach (var pair in newPairs)
        {
            existing[pair.SourceString] = pair.TargetString.Trim();
        }

        var finalXml = GenerateXml(existing);
        Directory.CreateDirectory(Path.GetDirectoryName(xmlPath)!);
        await File.WriteAllTextAsync(xmlPath, finalXml, cancellationToken);
        logger.LogInformation("Wrote resource file: {Resx}", xmlPath);
    }

    private async Task<Dictionary<string, string>> GetResxContentsAsync(string path, CancellationToken cancellationToken)
    {
        if (path.StartsWith("~"))
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            path = Path.Combine(home, path[1..].TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        }

        if (!File.Exists(path))
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var resxContents = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var settings = new XmlReaderSettings
        {
            IgnoreComments = true,
            IgnoreWhitespace = true,
            Async = true
        };
        try
        {
            using var reader = XmlReader.Create(path, settings);
            while (await reader.ReadAsync())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (reader is { NodeType: XmlNodeType.Element, Name: "data" })
                {
                    var key = reader.GetAttribute("name");
                    if (string.IsNullOrEmpty(key)) continue;

                    var value = string.Empty;
                    while (await reader.ReadAsync())
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (reader is { NodeType: XmlNodeType.Element, Name: "value" })
                        {
                            value = await reader.ReadElementContentAsStringAsync();
                            break;
                        }

                        if (reader is { NodeType: XmlNodeType.EndElement, Name: "data" })
                            break;
                    }

                    // Store original key, case-sensitive
                    if (!resxContents.ContainsKey(key))
                    {
                        resxContents[key] = value;
                    }
                }
            }
        }
        catch (XmlException)
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        return resxContents;
    }

    private static string GenerateXml(IDictionary<string, string> entries)
    {
        if (entries.Count == 0)
            return string.Empty;

        var sb = new StringBuilder();
        // Ensure keys are unique case-insensitively before generating XML
        var uniqueEntries = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in entries)
        {
            if (!uniqueEntries.ContainsKey(kv.Key))
            {
                uniqueEntries[kv.Key] = kv.Value;
            }
        }

        // Sort specifically to make output deterministic
        foreach (var kv in uniqueEntries.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            // change " to &quot; for XML compatibility
            // change < to &lt; and > to &gt; for XML compatibility
            // change & to &amp; for XML compatibility
            // to do that, use SecurityElement.Escape
            var safeKey = SecurityElement.Escape(kv.Key);
            var safeValue = EscapeLiteralFormatPlaceholders(kv.Key, kv.Value);
            sb.AppendLine(
                $"  <data name=\"{safeKey}\" xml:space=\"preserve\">\n    <value>{SecurityElement.Escape(safeValue)}</value>\n  </data>");
        }


        var templatePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets", "Template.xml");
        var template = File.ReadAllText(templatePath);
        return template.Replace("{{CONTENT}}", sb.ToString());
    }

    private static string EscapeLiteralFormatPlaceholders(string key, string value)
    {
        // Only escape literal {word} segments when the entry contains composite .NET
        // format placeholders (such as {0} or {1:N2}). Plain strings rendered directly
        // via Localizer["..."] (without format arguments) must keep single braces intact.
        // If a previous run erroneously escaped a key's single-braced {word} placeholder
        // to {{word}}, heal it back to {word} while preserving intentional {{...}} values
        // whose names do not appear as single-braced placeholders in the key.
        if (!CompositeFormatPlaceholderRegex.IsMatch(key) &&
            !CompositeFormatPlaceholderRegex.IsMatch(value))
        {
            var literalNamesInKey = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match match in LiteralPlaceholderRegex.Matches(key))
            {
                literalNamesInKey.Add(match.Value[1..^1]);
            }

            if (literalNamesInKey.Count == 0)
            {
                return value;
            }

            return EscapedLiteralPlaceholderRegex.Replace(value, match =>
            {
                var inner = match.Groups["inner"].Value;
                return literalNamesInKey.Contains(inner) ? $"{{{inner}}}" : match.Value;
            });
        }

        return LiteralPlaceholderRegex.Replace(value, match => $"{{{match.Value}}}");
    }

    private static bool NeedsDoubleBraceRepair(string key, string value)
    {
        if (CompositeFormatPlaceholderRegex.IsMatch(key) ||
            CompositeFormatPlaceholderRegex.IsMatch(value))
        {
            return false;
        }

        return !string.Equals(EscapeLiteralFormatPlaceholders(key, value), value, StringComparison.Ordinal);
    }

    public async Task StartWrapWithLocalizerAsync(string path, bool takeAction, CancellationToken cancellationToken = default)
    {
        path = path.Replace("~", Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

        logger.LogInformation("Wrapping with Localizer on path {path}", path);
        var cshtmls = Directory.GetFileSystemEntries(path, "*.cshtml", SearchOption.AllDirectories);
        foreach (var cshtml in cshtmls)
        {
            if (cancellationToken.IsCancellationRequested) break;
            var fileName = Path.GetFileName(cshtml);
            if (fileName.Contains("_ViewStart") || fileName.Contains("_ViewImports"))
                continue;

            logger.LogInformation("Wrapping file with Localizer: {Cshtml}", cshtml);
            await WrapWithLocalizerAsync(cshtml, takeAction, cancellationToken);
        }
    }

    private async Task WrapWithLocalizerAsync(string cshtmlPath, bool takeAction, CancellationToken cancellationToken)
    {
        if (!File.Exists(cshtmlPath))
        {
            logger.LogWarning("File not found: {CshtmlPath}", cshtmlPath);
            return;
        }

        // Read the original content
        var original = await File.ReadAllTextAsync(cshtmlPath, cancellationToken);
        if (string.IsNullOrWhiteSpace(original))
        {
            logger.LogWarning("File is empty: {CshtmlPath}", cshtmlPath);
            return;
        }

        var (processed, keys) = htmlLocalizer.Process(original);
        if (takeAction)
        {
            foreach (var key in keys)
            {
                logger.LogInformation("Wrapped key: \"{Key}\" in {View}", key, cshtmlPath);
            }

            await File.WriteAllTextAsync(cshtmlPath, processed, cancellationToken);
        }
        else
        {
            logger.LogInformation("No new injection needed for: {View}", cshtmlPath);
        }
    }

    private async Task LocalizeContentForDataAnnotationAsync(string projectPath, string csPath, string lang,
        bool takeAction, int concurrentRequests, CancellationToken cancellationToken)
    {
        if (!File.Exists(csPath))
        {
            logger.LogWarning("File not found: {CsPath}", csPath);
            return;
        }

        var original = await File.ReadAllTextAsync(csPath, cancellationToken);
        if (string.IsNullOrWhiteSpace(original))
        {
            logger.LogWarning("File is empty: {CsPath}", csPath);
            return;
        }

        // 1) Extract keys and deduplicate
        var rawKeys = dataAnnotationKeyExtractor.ExtractKeys(original);
        var keys = DeduplicateKeys(rawKeys, csPath);

        logger.LogTrace("Extracted {Count} DataAnnotation keys from {File}: {Keys}", keys.Count, csPath,
            string.Join(", ", keys));

        // 2) Figure out where the .resx should live
        var relativePath = Path.GetRelativePath(projectPath, csPath);
        var resourcePath = Path.Combine(projectPath, "Resources", relativePath);
        var xmlPath = Path.ChangeExtension(resourcePath, $".{lang}.resx");
        logger.LogTrace("Resx path: {Resx}", xmlPath);

        // 3) Load what’s already been translated
        var existing = await GetResxContentsAsync(xmlPath, cancellationToken);

        // 4) Find keys that aren’t yet in the .resx
        var missingKeys = keys
            .Where(k => !existing.ContainsKey(k))
            .ToList();
        logger.LogTrace("Missing keys: {Count} in {Resx}", missingKeys.Count, xmlPath);

        if (!takeAction || missingKeys.Count == 0)
        {
            logger.LogTrace("No new localization needed for: {File}", csPath);
            // Only save if there was existing content (to avoid creating empty files for non-loc files)
            if (takeAction && existing.Count > 0)
            {
                var xml = GenerateXml(existing);
                Directory.CreateDirectory(Path.GetDirectoryName(xmlPath)!);
                await File.WriteAllTextAsync(xmlPath, xml, cancellationToken);
            }
            return;
        }

        // 5) Translate each missing key
        var newPairs = new List<TranslatePair>();
        foreach (var key in missingKeys)
        {
            logger.LogInformation("Translating: \"{Key}\"", key);
            canonPool.RegisterNewTaskToPool(async () =>
            {
                var translated = await ollamaTranslate.TranslateWordInParagraphAsync(
                    sourceContent: original,
                    word: key,
                    language: lang,
                    cancellationToken: cancellationToken);
                var trimmed = translated.Trim();
                lock (newPairs)
                {
                    newPairs.Add(new TranslatePair
                    {
                        SourceString = key,
                        TargetString = trimmed
                    });
                }

                logger.LogInformation("Translated: \"{Key}\" → \"{Trans}\"", key, trimmed);
            });
        }

        await canonPool.RunAllTasksInPoolAsync(maxDegreeOfParallelism: concurrentRequests);

        // 6) Merge in the new translations and rewrite the .resx
        foreach (var pair in newPairs)
        {
            existing[pair.SourceString] = pair.TargetString.Trim();
        }

        var finalXml = GenerateXml(existing);
        Directory.CreateDirectory(Path.GetDirectoryName(xmlPath)!);
        await File.WriteAllTextAsync(xmlPath, finalXml, cancellationToken);
        logger.LogInformation("Wrote resource file: {Resx}", xmlPath);
    }

    public async Task AutoGenerateViewInjectionsAsync(string path, bool takeAction, CancellationToken cancellationToken = default)
    {
        EnsureCsprojFileExistsAsync(path, false);
        path = path.Replace("~", Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        
        logger.LogInformation("Starting AutoGenerateViewInjections for Aiursoft Template at path: {Path}", path);
        
        var allKeys = new HashSet<string>(StringComparer.Ordinal);

        // 1) Scan all controller files
        var controllersPath = Path.Combine(path, "Controllers");
        if (!Directory.Exists(controllersPath))
        {
            logger.LogWarning("Controllers directory not found: {ControllersPath}", controllersPath);
        }
        else
        {
            var controllerFiles = Directory.GetFileSystemEntries(controllersPath, "*.cs", SearchOption.AllDirectories);
            foreach (var controllerFile in controllerFiles)
            {
                if (cancellationToken.IsCancellationRequested) break;
                if (controllerFile.EndsWith(".Designer.cs") ||
                    controllerFile.Contains($"{_sep}obj{_sep}") ||
                    controllerFile.Contains($"{_sep}bin{_sep}"))
                {
                    continue;
                }
                
                logger.LogTrace("Scanning controller: {ControllerFile}", controllerFile);
                var content = await File.ReadAllTextAsync(controllerFile, cancellationToken);
                var keys = viewMetadataExtractor.ExtractKeys(content);
                
                foreach (var key in keys)
                {
                    allKeys.Add(key);
                    logger.LogTrace("Found key: \"{Key}\" in {File}", key, Path.GetFileName(controllerFile));
                }
            }
        }

        if (cancellationToken.IsCancellationRequested) return;

        // 1.5) Scan all ViewModel files
        // We assume ViewModels are in "Models" folder or subfolders, and end with "ViewModel.cs"
        var modelsInputPath = Path.Combine(path, "Models");
        if (Directory.Exists(modelsInputPath))
        {
            var viewModelFiles = Directory.GetFileSystemEntries(modelsInputPath, "*ViewModel.cs", SearchOption.AllDirectories);
            foreach (var viewModelFile in viewModelFiles)
            {
                if (cancellationToken.IsCancellationRequested) break;
                if (viewModelFile.Contains($"{_sep}obj{_sep}") ||
                    viewModelFile.Contains($"{_sep}bin{_sep}"))
                {
                    continue;
                }

                logger.LogTrace("Scanning ViewModel: {ViewModelFile}", viewModelFile);
                var content = await File.ReadAllTextAsync(viewModelFile, cancellationToken);
                var keys = viewMetadataExtractor.ExtractKeys(content);

                foreach (var key in keys)
                {
                    allKeys.Add(key);
                    logger.LogTrace("Found key: \"{Key}\" in {File}", key, Path.GetFileName(viewModelFile));
                }
            }
        }
        
        if (cancellationToken.IsCancellationRequested) return;

        logger.LogInformation("Found total {Count} unique strings to inject (Controllers + ViewModels)", allKeys.Count);

        if (allKeys.Count == 0)
        {
            logger.LogInformation("No strings found to inject from Controllers or ViewModels");
            return;
        }
        
        // 2) Find ViewModelArgsInjector.cs
        var servicesPath = Path.Combine(path, "Services");
        if (!Directory.Exists(servicesPath))
        {
            logger.LogWarning("Services directory not found: {ServicesPath}. Cannot inject strings.", servicesPath);
            return;
        }
        
        var viewModelArgsInjectorPath = Path.Combine(servicesPath, "ViewModelArgsInjector.cs");
        if (!File.Exists(viewModelArgsInjectorPath))
        {
            logger.LogWarning("ViewModelArgsInjector.cs not found at: {Path}. Cannot inject strings.", viewModelArgsInjectorPath);
            return;
        }
        
        logger.LogInformation("Found ViewModelArgsInjector at: {Path}", viewModelArgsInjectorPath);
        
        // 3) Read the file and parse it
        var originalContent = await File.ReadAllTextAsync(viewModelArgsInjectorPath, cancellationToken);
        
        var methodMatch = ViewInjectionMethod.Match(originalContent);
        if (!methodMatch.Success || methodMatch.NextMatch().Success)
        {
            logger.LogWarning("Could not identify a single generated _useless_for_localizer() method in ViewModelArgsInjector.cs");
            return;
        }

        var existingKeys = methodMatch.Groups["key"].Captures
            .Select(capture => capture.Value)
            .ToHashSet(StringComparer.Ordinal);

        logger.LogInformation("Found {Count} existing keys in _useless_for_localizer", existingKeys.Count);
        
        // Find new keys that need to be added
        var newKeys = allKeys.Where(k => !existingKeys.Contains(k)).OrderBy(k => k, StringComparer.Ordinal).ToList();
        
        if (newKeys.Count == 0)
        {
            logger.LogInformation("All keys already exist in _useless_for_localizer. No changes needed.");
            return;
        }
        
        logger.LogInformation("Need to add {Count} new keys to _useless_for_localizer", newKeys.Count);
        foreach (var key in newKeys)
        {
            logger.LogInformation("  - \"{Key}\"", key);
        }
        
        if (!takeAction)
        {
            logger.LogInformation("Dry run mode. No changes will be made.");
            return;
        }
        
        var closingBraceIndex = methodMatch.Groups["close"].Index;
        var closingLineStart = originalContent.LastIndexOf('\n', closingBraceIndex) + 1;
        var braceOnOwnLine = originalContent.AsSpan(closingLineStart, closingBraceIndex - closingLineStart).IsWhiteSpace();
        var newLine = originalContent.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var indent = methodMatch.Groups["indent"].Value;
        var newLines = string.Concat(newKeys.Select(key => $"{indent}    _ = localizer[\"{key}\"];{newLine}"));
        var updatedContent = braceOnOwnLine
            ? originalContent.Insert(closingLineStart, newLines)
            : originalContent.Insert(closingBraceIndex, newLine + newLines + indent);

        await File.WriteAllTextAsync(viewModelArgsInjectorPath, updatedContent, cancellationToken);
        logger.LogInformation("Successfully injected {Count} new keys into ViewModelArgsInjector._useless_for_localizer()", newKeys.Count);
    }

    public async Task AutoDedupResxKeysAsync(string path, bool takeAction, CancellationToken cancellationToken = default)
    {
        EnsureCsprojFileExistsAsync(path, false);
        path = path.Replace("~", Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        
        logger.LogInformation("Starting AutoDedupResxKeys at path: {Path}", path);

        var resxFiles = Directory.GetFileSystemEntries(path, "*.resx", SearchOption.AllDirectories);
        foreach (var resxFile in resxFiles)
        {
            if (cancellationToken.IsCancellationRequested) break;
            
            var existing = await GetResxContentsAsync(resxFile, cancellationToken);
            
            var deduped = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var toRemove = new List<string>();
            foreach (var kvp in existing)
            {
                if (!deduped.ContainsKey(kvp.Key))
                {
                    deduped[kvp.Key] = kvp.Value;
                }
                else
                {
                    toRemove.Add(kvp.Key);
                }
            }

            int dataNodesCount = 0;
            try
            {
                var settings = new XmlReaderSettings { IgnoreComments = true, IgnoreWhitespace = true };
                using var reader = XmlReader.Create(resxFile, settings);
                while (reader.Read())
                {
                    if (reader is { NodeType: XmlNodeType.Element, Name: "data" })
                    {
                        dataNodesCount++;
                    }
                }
            }
            catch
            {
                // ignore
            }

            var hasCorruptedBracePlaceholders = deduped.Any(kv => NeedsDoubleBraceRepair(kv.Key, kv.Value));

            if (toRemove.Count > 0 || dataNodesCount > deduped.Count || hasCorruptedBracePlaceholders)
            {
                if (toRemove.Count > 0 || dataNodesCount > deduped.Count)
                {
                    logger.LogInformation("Found duplicates in {File}. Original keys: {OriginalCount}, Unique keys: {UniqueCount}", resxFile, dataNodesCount, deduped.Count);
                    if (toRemove.Count > 0)
                    {
                        foreach (var key in toRemove)
                        {
                            logger.LogInformation("  - Removing duplicate: \"{Key}\"", key);
                        }
                    }
                }

                if (hasCorruptedBracePlaceholders)
                {
                    logger.LogInformation("Found corrupted double-brace literal placeholders in {File}; normalizing...", resxFile);
                }

                if (takeAction)
                {
                    var xml = GenerateXml(deduped);
                    await File.WriteAllTextAsync(resxFile, xml, cancellationToken);
                    logger.LogInformation("Successfully deduped {File}", resxFile);
                }
            }
            else
            {
                logger.LogTrace("No duplicates found in {File}", resxFile);
            }
        }
    }
}
