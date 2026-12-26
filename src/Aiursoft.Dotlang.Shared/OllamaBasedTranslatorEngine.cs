using System.Text;
using System.Text.RegularExpressions;
using Aiursoft.Canon;
using Aiursoft.GptClient.Abstractions;
using Aiursoft.GptClient.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Aiursoft.Dotlang.Shared;

public class OllamaBasedTranslatorEngine(
    IOptions<TranslateOptions> options,
    RetryEngine retryEngine,
    ILogger<OllamaBasedTranslatorEngine> logger,
    ChatClient chatClient,
    MarkdownShredder shredder)
{
    private static readonly Regex PromptPlaceholderRegex = new(@"\{(?:CONTENT|LANG|WORD)\}", RegexOptions.Compiled);

    private const string Prompt =
        """

        I am a programmer working on a software localization project. I need to localize some Markdown content into the target language {LANG}. Unfortunately, I don't understand the {LANG} language or the local culture. Therefore, I need you to act as an experienced translator who can accurately, fluently, and carefully choose words to translate the content into the {LANG} language.

        The Markdown content you need to translate is:
        ```
        {CONTENT}
        ```

        CRITICAL RULES — follow them exactly:

        1. **DO NOT translate inline code.** Text wrapped in backticks (`) is source code, a command, a package name, or a file name. Output it exactly as-is, including the backticks. Examples: `command`, `package-name`, `filename.ext`, `/etc/config`, `v2.0.1`

        2. **DO NOT translate these items.** Output them exactly as-is:
           - Package names and software names (e.g. anduinos-xxx, GNOME, Wayland, Ubuntu)
           - File paths (e.g. /etc/..., /usr/share/...)
           - URLs and hyperlinks — preserve both the URL and the link syntax
           - Version numbers (v2.0.1, 1.4.2, etc.)
           - CLI commands (sudo apt install, dotnet run, etc.)
           - Brand names, trademarks, product names
           - Protocol and technology names (ARM64, UEFI, Zram, Zswap, Secure Boot, LZ4, Wine, Proton)
           - Variable names, configuration keys, environment variable names

        3. **Preserve ALL Markdown formatting exactly.** Keep **bold**, *italic*, `inline code`, # headers, [link text](url), bullet markers (* - + 1.), table rows (|...|), admonitions (!!! note, ??? warning), blockquotes (>), horizontal rules (---), and all other Markdown syntax exactly as they appear. Only translate the human-readable natural-language text within them.

        4. Human names, nicknames, proper nouns, symbols, and trademarks must be output as-is — do not translate them.

        5. **Translate every sentence.** Even when a paragraph mixes proper nouns with natural language, translate the natural language parts. Only skip a sentence ENTIRELY if it contains nothing but proper nouns, code, paths, or commands — with zero natural language text.

        6. **Use strictly authentic target-language script.** Never mix foreign scripts (such as Devanagari, CJK, Cyrillic, Arabic, or Greek) into an unrelated target language. For `zh-TW` and `zh-HK`, use strictly Traditional Chinese characters (never Simplified Chinese characters), and use formal written Chinese for `zh-HK` (no colloquial spoken Cantonese particles). Keep a space between Latin brand/technical words and non-Latin words in spaced scripts.

        Please translate the content into the target language {LANG}. Do **NOT** output any other sentences or content. Only output the translated content and wrap it in three backticks (```), like this:

        ```
        Translated content here...
        ```

        """;


    private const string PromptWord =
        """

        I am a programmer working on a software localization project. I need to localize some words into the target language {LANG}. Unfortunately, I don't understand the {LANG} language or the local culture. Therefore, I need you to act as an experienced translator who can accurately, fluently, and carefully choose words to translate some files I see into the {LANG} language. Please output the translated conclusion and nothing else. Do not output any other content!

        I'm translating a sentence in a paragraph. The sentence is `{WORD}`. The paragraph is:

        ```
        {CONTENT}
        ```

        Please translate only the sentence or word `{WORD}` in the paragraph into the target language {LANG}.

        CRITICAL RULES:
        - If `{WORD}` is inline code (wrapped in backticks), a package name, a file path, a URL, a version number, a CLI command, a brand name, a protocol/technology name, or a proper noun — output it exactly as-is, do NOT translate.
        - Preserve ALL .NET format placeholders such as `{0}`, `{1}`, `{0:N0}` verbatim with exact indices and format specifiers. Never drop, rename, translate, or add unescaped curly braces `{` or `}`.
        - Preserve ALL inline HTML tags and their attributes verbatim (e.g., `<span class='text-primary'>...</span>`, `<strong class="text-white">{0}</strong>`, `<code>...</code>`). Only translate human-readable text outside tags, and NEVER strip HTML tags or convert them into Markdown backticks.
        - Preserve any Markdown formatting markers around `{WORD}` (do not introduce Markdown formatting if `{WORD}` uses HTML tags).
        - Human names, Nicknames, Proper nouns, symbols, trademarks, etc. must be output as it is and do not translate them! So please consider if the sentence or word `{WORD}` is one of them.
        - If you are absolutely certain the text contains nothing translatable (pure code, paths, commands, proper nouns only), output it as-is. Otherwise, translate the natural language parts.
        - Use strictly authentic target-language script: never mix foreign scripts (e.g., Devanagari, CJK, Cyrillic, Arabic, Greek) into an unrelated language. For `zh-TW` and `zh-HK`, use strictly Traditional Chinese characters (zero Simplified Chinese characters) and formal written Chinese for `zh-HK` (no colloquial Cantonese particles). Put a space between Latin technical/brand terms and non-Latin words in spaced scripts.

        Do **NOT** output any other content. Only output the translated content and wrap it in three backticks (```), like this:

        ```
        Translated word here...
        ```

        """;

    public async Task<string> TranslateAsync(
        string sourceContent,
        string language,
        CancellationToken cancellationToken = default)
    {
        var targetLanguage = LanguageMetadata.SupportedCultures.TryGetValue(language, out var fullName)
            ? $"{language}, {fullName}"
            : language;

        var chunks = shredder.Shred(sourceContent);
        var result = new StringBuilder();
        foreach (var chunk in chunks)
        {
            if (chunk.Type == ChunkType.Translatable)
            {
                var translated = await TranslateSingleChunkAsync(chunk.Content, language, targetLanguage, cancellationToken);
                result.Append(translated);
            }
            else
            {
                result.Append(chunk.Content);
            }
        }
        return result.ToString();
    }

    public async IAsyncEnumerable<string> TranslateStreamAsync(
        string sourceContent,
        string language,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var targetLanguage = LanguageMetadata.SupportedCultures.TryGetValue(language, out var fullName)
            ? $"{language}, {fullName}"
            : language;

        var chunks = shredder.Shred(sourceContent);
        foreach (var chunk in chunks)
        {
            if (chunk.Type == ChunkType.Translatable)
            {
                await foreach (var part in TranslateSingleChunkStreamAsync(chunk.Content, targetLanguage, cancellationToken))
                {
                    yield return part;
                }
            }
            else
            {
                yield return chunk.Content;
            }
        }
    }

    private async IAsyncEnumerable<string> TranslateSingleChunkStreamAsync(
        string sourceContent,
        string targetLanguage,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var leadingWhitespace = new string(sourceContent.TakeWhile(char.IsWhiteSpace).ToArray());
        var trailingWhitespace = new string(sourceContent.Reverse().TakeWhile(char.IsWhiteSpace).Reverse().ToArray());
        var trimmedSource = sourceContent.Trim();

        if (string.IsNullOrWhiteSpace(trimmedSource))
        {
            yield return sourceContent;
            yield break;
        }

        yield return leadingWhitespace;

        var message = RenderPrompt(Prompt, trimmedSource, targetLanguage);
        var content = new OpenAiRequestModel
        {
            Model = options.Value.OllamaModel,
            Stream = true,
            Messages =
            [
                new MessagesItem
                {
                    Role = "user",
                    Content = message
                }
            ]
        };

        logger.LogInformation(
            @"Calling Ollama stream to translate chunk ({Length} chars), Instance: ""{instance}"", Model: ""{model}""",
            trimmedSource.Length, options.Value.OllamaInstance, options.Value.OllamaModel);

        var buffer = new StringBuilder();
        var inCodeBlock = false;
        var skippingHeader = false;
        var firstPart = true;

        await foreach (var chunk in chatClient.AskModelStream(content, options.Value.OllamaInstance, options.Value.OllamaToken, cancellationToken))
        {
            buffer.Append(chunk);

            if (!inCodeBlock)
            {
                var currentText = buffer.ToString();
                var codeBlockStart = currentText.IndexOf("```", StringComparison.Ordinal);
                if (codeBlockStart >= 0)
                {
                    inCodeBlock = true;
                    skippingHeader = true;
                    // Drop everything before and including the opening backticks
                    buffer.Remove(0, codeBlockStart + 3);
                }
            }

            if (inCodeBlock && skippingHeader)
            {
                var currentText = buffer.ToString();
                var firstNewLine = currentText.IndexOf('\n');
                if (firstNewLine >= 0)
                {
                    // Found the newline, header is over.
                    buffer.Remove(0, firstNewLine + 1);
                    skippingHeader = false;
                }
                else if (currentText.Length > 20 || currentText.Contains(' '))
                {
                    // Too long or contains space, probably not a language identifier.
                    skippingHeader = false;
                }
            }

            if (inCodeBlock && !skippingHeader)
            {
                var currentText = buffer.ToString();
                var codeBlockEnd = currentText.IndexOf("```", StringComparison.Ordinal);
                if (codeBlockEnd >= 0)
                {
                    var resultPart = currentText.Substring(0, codeBlockEnd);
                    yield return resultPart.Trim('\n', '\r');
                    buffer.Clear();
                    break;
                }
                else
                {
                    // Still in code block, yield what we have so far if it's safe (not potentially part of closing backticks)
                    var safeLength = buffer.Length - 3;
                    if (safeLength > 0)
                    {
                        var toYield = buffer.ToString().Substring(0, safeLength);
                        if (firstPart)
                        {
                            toYield = toYield.TrimStart('\n', '\r');
                            firstPart = false;
                        }
                        yield return toYield;
                        buffer.Remove(0, safeLength);
                    }
                }
            }
        }

        yield return trailingWhitespace;
    }

    private async Task<string> TranslateSingleChunkAsync(
        string sourceContent,
        string language,
        string targetLanguage,
        CancellationToken cancellationToken)
    {
        var leadingWhitespace = new string(sourceContent.TakeWhile(char.IsWhiteSpace).ToArray());
        var trailingWhitespace = new string(sourceContent.Reverse().TakeWhile(char.IsWhiteSpace).Reverse().ToArray());
        var trimmedSource = sourceContent.Trim();

        if (string.IsNullOrWhiteSpace(trimmedSource))
        {
            return sourceContent;
        }

        var message = RenderPrompt(Prompt, trimmedSource, targetLanguage);

        logger.LogInformation(
            @"Calling Ollama to translate chunk ({Length} chars), Instance: ""{instance}"", Model: ""{model}""",
            trimmedSource.Length, options.Value.OllamaInstance, options.Value.OllamaModel);
        var aiResponseRaw = await AskAndValidateWithRetryAsync(
            basePrompt: message,
            sourceText: trimmedSource,
            language: language,
            targetLanguage: targetLanguage,
            checkCompositePlaceholders: false,
            cancellationToken: cancellationToken);
        logger.LogInformation(@"Ollama translation result ({Length} chars)", aiResponseRaw.Length);
        return leadingWhitespace + aiResponseRaw + trailingWhitespace;
    }

    public async Task<string> TranslateWordInParagraphAsync(
        string sourceContent,
        string word,
        string language,
        CancellationToken cancellationToken = default)
    {
        var targetLanguage = LanguageMetadata.SupportedCultures.TryGetValue(language, out var fullName)
            ? $"{language}, {fullName}"
            : language;

        var leadingWhitespace = new string(word.TakeWhile(char.IsWhiteSpace).ToArray());
        var trailingWhitespace = new string(word.Reverse().TakeWhile(char.IsWhiteSpace).Reverse().ToArray());
        var trimmedWord = word.Trim();

        if (string.IsNullOrWhiteSpace(trimmedWord))
        {
            return word;
        }

        // Limit context to 30 lines before and after the line containing the word,
        // accounting for escaped quotes/newlines in Razor/C# source files and capping total length.
        sourceContent = ExtractContextWindow(sourceContent, trimmedWord);

        var message = RenderPrompt(PromptWord, sourceContent, targetLanguage, trimmedWord);

        logger.LogInformation(@"Calling Ollama to translate: ""{trimmedWord}"" to ""{lang}"", Instance: ""{instance}"", Model: ""{model}""",
            trimmedWord, language, options.Value.OllamaInstance, options.Value.OllamaModel);
        var aiResponseRaw = await AskAndValidateWithRetryAsync(
            basePrompt: message,
            sourceText: trimmedWord,
            language: language,
            targetLanguage: targetLanguage,
            checkCompositePlaceholders: true,
            cancellationToken: cancellationToken);
        logger.LogInformation(@"Ollama translation result of ""{trimmedWord}"" is ""{result}""", trimmedWord, aiResponseRaw);
        return leadingWhitespace + aiResponseRaw + trailingWhitespace;
    }

    private async Task<string> AskAndValidateWithRetryAsync(
        string basePrompt,
        string sourceText,
        string language,
        string targetLanguage,
        bool checkCompositePlaceholders,
        CancellationToken cancellationToken)
    {
        string? previousRejected = null;
        string? previousFailureReason = null;

        return await retryEngine.RunWithRetry(async attempt =>
        {
            var messages = new List<MessagesItem>
            {
                new()
                {
                    Role = "user",
                    Content = basePrompt
                }
            };

            if (previousRejected != null && previousFailureReason != null)
            {
                messages.Add(new MessagesItem
                {
                    Role = "assistant",
                    Content = $"```\n{previousRejected}\n```"
                });
                messages.Add(new MessagesItem
                {
                    Role = "user",
                    Content =
                        $"Your previous translation was rejected by the automated quality check: {previousFailureReason} " +
                        $"Re-translate strictly into {targetLanguage}, fixing this exact issue while following all rules above. " +
                        "Output ONLY the corrected translation wrapped in three backticks (```)."
                });
            }

            var content = new OpenAiRequestModel
            {
                Model = options.Value.OllamaModel,
                Messages = messages
            };

            var result = await chatClient.AskModel(
                content,
                options.Value.OllamaInstance,
                options.Value.OllamaToken,
                cancellationToken);
            var extracted = ExtractTranslation(result.GetAnswerPart());

            if (!TranslationQualityValidator.TryValidate(
                    sourceText,
                    extracted,
                    language,
                    checkCompositePlaceholders,
                    out var failureReason))
            {
                previousRejected = extracted;
                previousFailureReason = failureReason;
                logger.LogWarning(
                    "Rejected LLM translation for language '{Language}' on attempt {Attempt}/5: {Reason}. Result: {Result}",
                    language,
                    attempt,
                    failureReason,
                    extracted);
                throw new InvalidOperationException(
                    $"Translation quality check failed for '{language}': {failureReason}");
            }

            return extracted;
        }, attempts: 5);
    }


    private static string RenderPrompt(string template, string content, string targetLanguage, string? word = null)
    {
        return PromptPlaceholderRegex.Replace(template, match => match.Value switch
        {
            "{CONTENT}" => content,
            "{LANG}" => targetLanguage,
            "{WORD}" => word ?? string.Empty,
            _ => match.Value
        });
    }

    public static string ExtractContextWindow(
        string sourceContent,
        string trimmedWord,
        int contextLines = 30,
        int maxContextChars = 8000)
    {
        if (string.IsNullOrEmpty(sourceContent))
        {
            return sourceContent;
        }

        var lines = sourceContent.Split(['\n', '\r'], StringSplitOptions.RemoveEmptyEntries);
        var searchCandidates = BuildSearchCandidates(trimmedWord);
        var targetLineIndex = -1;
        string? matchedCandidate = null;

        foreach (var candidate in searchCandidates)
        {
            targetLineIndex = Array.FindIndex(lines, l => l.Contains(candidate, StringComparison.Ordinal));
            if (targetLineIndex != -1)
            {
                matchedCandidate = candidate;
                break;
            }
        }

        if (targetLineIndex != -1)
        {
            var startLine = Math.Max(0, targetLineIndex - contextLines);
            var endLine = Math.Min(lines.Length - 1, targetLineIndex + contextLines);
            var window = string.Join("\n", lines.Skip(startLine).Take(endLine - startLine + 1));
            if (window.Length <= maxContextChars)
            {
                return window;
            }

            var focusIndex = matchedCandidate != null
                ? window.IndexOf(matchedCandidate, StringComparison.Ordinal)
                : -1;
            if (focusIndex < 0)
            {
                return window[..maxContextChars];
            }

            var focusEnd = focusIndex + matchedCandidate!.Length;
            var center = (focusIndex + focusEnd) / 2;
            var sliceStart = Math.Clamp(center - maxContextChars / 2, 0, window.Length - maxContextChars);
            return window.Substring(sliceStart, maxContextChars);
        }

        return sourceContent.Length > maxContextChars
            ? sourceContent[..maxContextChars]
            : sourceContent;
    }

    private static List<string> BuildSearchCandidates(string trimmedWord)
    {
        var candidates = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        void Add(string? value)
        {
            if (!string.IsNullOrWhiteSpace(value) && seen.Add(value))
            {
                candidates.Add(value);
            }
        }

        Add(trimmedWord);
        Add(trimmedWord.Replace("\"", "\\\""));
        Add(trimmedWord
            .Replace("\\", "\\\\")
            .Replace("\"", "\\\"")
            .Replace("\r", "\\r")
            .Replace("\n", "\\n")
            .Replace("\t", "\\t"));
        Add(trimmedWord.Replace("\"", "\"\""));

        if (trimmedWord.IndexOfAny(['\n', '\r']) >= 0)
        {
            var firstLine = trimmedWord
                .Split(['\n', '\r'], StringSplitOptions.RemoveEmptyEntries)
                .Select(l => l.Trim())
                .FirstOrDefault(l => !string.IsNullOrWhiteSpace(l));
            if (!string.IsNullOrWhiteSpace(firstLine))
            {
                Add(firstLine);
                Add(firstLine.Replace("\"", "\\\""));
            }
        }

        var longestPlainSegment = trimmedWord
            .Split(['\"', '\n', '\r', '\t', '\\'], StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim())
            .OrderByDescending(s => s.Length)
            .FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(longestPlainSegment) && longestPlainSegment.Length >= 12)
        {
            Add(longestPlainSegment);
        }

        return candidates;
    }

    public string ExtractTranslation(string rawResult)
    {
        var resultText = rawResult.Trim();
        var start = resultText.IndexOf("```", StringComparison.Ordinal);
        var end = resultText.LastIndexOf("```", StringComparison.Ordinal);

        string inner;
        if (start >= 0)
        {
            if (end > start)
            {
                inner = resultText.Substring(start + 3, end - start - 3);
            }
            else
            {
                // Found only one set of backticks, assume it's the opening one.
                inner = resultText.Substring(start + 3);
            }
        }
        else
        {
            // No backticks found, assume the whole response is the translation.
            inner = resultText;
        }

        if (!inner.StartsWith("\n") && !inner.StartsWith("\r"))
        {
            var firstNewLine = inner.IndexOf('\n');
            if (firstNewLine >= 0)
            {
                var firstLine = inner.Substring(0, firstNewLine).Trim();
                if (firstLine.All(c => char.IsLetterOrDigit(c) || c == '-'))
                {
                    inner = inner.Substring(firstNewLine + 1);
                }
            }
        }

        var resultTextWithoutCodeBlock = inner.Trim('\n', '\r', ' ');

        if (string.IsNullOrWhiteSpace(resultTextWithoutCodeBlock))
        {
            logger.LogWarning("LLM returned empty translation result. Raw string: {RawResult}", rawResult);
            throw new InvalidOperationException(
                $"The translation result is empty. Please check the input content and language. Actual result: \n{rawResult}");
        }

        return resultTextWithoutCodeBlock;
    }
}
