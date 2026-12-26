using System.Text.RegularExpressions;

namespace Aiursoft.Dotlang.Shared;

/// <summary>
/// Deterministic post-translation quality gate shared across Dotlang translators.
/// Catches cross-script LLM hallucinations (e.g. Devanagari inside Greek),
/// Simplified Chinese leaking into zh-TW/zh-HK/ja-JP, colloquial Cantonese in
/// formal zh-HK UI copy, intra-word mixed scripts, literal \n escapes, and
/// broken .NET composite format placeholders before bad output is cached or written.
/// </summary>
public static class TranslationQualityValidator
{
    private static readonly Regex CompositePlaceholderRegex = new(
        @"\{\d+(?:[,\-]\d+)?(?::[^{}]*)?\}",
        RegexOptions.Compiled);

    private static readonly Regex InlineCodeRegex = new(
        @"`[^`]*`",
        RegexOptions.Compiled);

    private static readonly Regex HtmlTagRegex = new(
        @"<[^>]+>",
        RegexOptions.Compiled);

    private static readonly Regex KanaRegex = new(@"[\u3040-\u30ff]", RegexOptions.Compiled);
    private static readonly Regex HangulRegex = new(@"[\uac00-\ud7af\u1100-\u11ff\u3130-\u318f]", RegexOptions.Compiled);
    private static readonly Regex CjkRegex = new(@"[\u4e00-\u9fff]", RegexOptions.Compiled);
    private static readonly Regex CyrillicRegex = new(@"[\u0400-\u04ff]", RegexOptions.Compiled);
    private static readonly Regex ArabicRegex = new(@"[\u0600-\u06ff]", RegexOptions.Compiled);
    private static readonly Regex ThaiRegex = new(@"[\u0e00-\u0e7f]", RegexOptions.Compiled);
    private static readonly Regex DevanagariRegex = new(@"[\u0900-\u097f]", RegexOptions.Compiled);
    private static readonly Regex GreekRegex = new(@"[\u0370-\u03ff]", RegexOptions.Compiled);

    private static readonly Regex SimplifiedOnlyForJaRegex = new(
        @"[们这为从个时发对说还给进让无经种题该应驱软网码证统备设启检认闭仅虽并录盘]",
        RegexOptions.Compiled);

    private static readonly Regex SimplifiedOnlyForTcRegex = new(
        @"[们这为从个时发对会说还给进让将无经种题该应驱软网码证统备设启检认闭仅虽并录盘装随处键]",
        RegexOptions.Compiled);

    private static readonly Regex CantoneseColloquialRegex = new(
        @"[喺嘅嚟啲咗唔咩咁嘢冇乜佢撳]|呢[個啲樣度位]|嗰[個啲樣度]|點樣|點解|邊度|鍾意|睇落|同埋|係咪|唔使畀|返嚟|我哋",
        RegexOptions.Compiled);

    private static readonly Regex LatinNonLatinMixedRegex = new(
        @"[A-Za-z][\u0370-\u03ff\u0400-\u04ff\u0621-\u064a\u0900-\u097f\u0e00-\u0e7f\u3040-\u30ff\u4e00-\u9fff\uac00-\ud7af]|[\u0370-\u03ff\u0400-\u04ff\u0621-\u064a\u0900-\u097f\u0e00-\u0e7f\u3040-\u30ff\u4e00-\u9fff\uac00-\ud7af][A-Za-z]",
        RegexOptions.Compiled);

    private static readonly HashSet<string> SupportedCultureSet = new(
        LanguageMetadata.SupportedCultures.Keys,
        StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> SpacingOptionalCultures = new(StringComparer.OrdinalIgnoreCase)
    {
        "zh-CN", "zh-TW", "zh-HK", "ja-JP", "ko-KR", "th-TH"
    };

    public static bool TryValidate(
        string source,
        string translated,
        string language,
        bool checkCompositePlaceholders,
        out string? failureReason)
    {
        if (string.IsNullOrWhiteSpace(translated))
        {
            failureReason = "Translation result is empty or whitespace.";
            return false;
        }

        if (checkCompositePlaceholders)
        {
            var sourcePlaceholders = CompositePlaceholderRegex.Matches(source)
                .Select(m => m.Value)
                .OrderBy(v => v, StringComparer.Ordinal)
                .ToArray();
            var translatedPlaceholders = CompositePlaceholderRegex.Matches(translated)
                .Select(m => m.Value)
                .OrderBy(v => v, StringComparer.Ordinal)
                .ToArray();

            if (!sourcePlaceholders.SequenceEqual(translatedPlaceholders))
            {
                failureReason =
                    $"Composite format placeholder mismatch: expected [{string.Join(", ", sourcePlaceholders)}] but got [{string.Join(", ", translatedPlaceholders)}].";
                return false;
            }

            if (translated.Contains("\\n", StringComparison.Ordinal) &&
                !source.Contains("\\n", StringComparison.Ordinal))
            {
                failureReason = "Translation introduced a literal '\\n' escape sequence that does not appear in the source.";
                return false;
            }
        }

        if (!SupportedCultureSet.Contains(language))
        {
            failureReason = null;
            return true;
        }

        var cleanSource = StripCodeAndTags(source);
        var cleanTranslated = StripCodeAndTags(translated);

        if (!language.StartsWith("zh", StringComparison.OrdinalIgnoreCase) &&
            !language.Equals("ja-JP", StringComparison.OrdinalIgnoreCase) &&
            !language.Equals("ko-KR", StringComparison.OrdinalIgnoreCase) &&
            CjkRegex.IsMatch(cleanTranslated) && !CjkRegex.IsMatch(cleanSource))
        {
            failureReason = $"Unexpected CJK characters leaked into {language} translation.";
            return false;
        }

        if (!language.Equals("ja-JP", StringComparison.OrdinalIgnoreCase) &&
            KanaRegex.IsMatch(cleanTranslated) && !KanaRegex.IsMatch(cleanSource))
        {
            failureReason = $"Unexpected Japanese Kana characters leaked into {language} translation.";
            return false;
        }

        if (!language.Equals("ko-KR", StringComparison.OrdinalIgnoreCase) &&
            HangulRegex.IsMatch(cleanTranslated) && !HangulRegex.IsMatch(cleanSource))
        {
            failureReason = $"Unexpected Korean Hangul characters leaked into {language} translation.";
            return false;
        }

        if (!language.Equals("ru-RU", StringComparison.OrdinalIgnoreCase) &&
            !language.Equals("uk-UA", StringComparison.OrdinalIgnoreCase) &&
            CyrillicRegex.IsMatch(cleanTranslated) && !CyrillicRegex.IsMatch(cleanSource))
        {
            failureReason = $"Unexpected Cyrillic characters leaked into {language} translation.";
            return false;
        }

        if (!language.Equals("ar-SA", StringComparison.OrdinalIgnoreCase) &&
            ArabicRegex.IsMatch(cleanTranslated) && !ArabicRegex.IsMatch(cleanSource))
        {
            failureReason = $"Unexpected Arabic characters leaked into {language} translation.";
            return false;
        }

        if (!language.Equals("th-TH", StringComparison.OrdinalIgnoreCase) &&
            ThaiRegex.IsMatch(cleanTranslated) && !ThaiRegex.IsMatch(cleanSource))
        {
            failureReason = $"Unexpected Thai characters leaked into {language} translation.";
            return false;
        }

        if (!language.Equals("hi-IN", StringComparison.OrdinalIgnoreCase) &&
            DevanagariRegex.IsMatch(cleanTranslated) && !DevanagariRegex.IsMatch(cleanSource))
        {
            failureReason = $"Unexpected Devanagari characters leaked into {language} translation.";
            return false;
        }

        if (!language.Equals("el-GR", StringComparison.OrdinalIgnoreCase) &&
            GreekRegex.IsMatch(cleanTranslated) && !GreekRegex.IsMatch(cleanSource))
        {
            failureReason = $"Unexpected Greek characters leaked into {language} translation.";
            return false;
        }

        if ((language.Equals("zh-TW", StringComparison.OrdinalIgnoreCase) ||
             language.Equals("zh-HK", StringComparison.OrdinalIgnoreCase)) &&
            SimplifiedOnlyForTcRegex.IsMatch(cleanTranslated) && !SimplifiedOnlyForTcRegex.IsMatch(cleanSource))
        {
            failureReason = $"Simplified Chinese character leaked into Traditional Chinese ({language}) translation.";
            return false;
        }

        if (language.Equals("zh-HK", StringComparison.OrdinalIgnoreCase) &&
            CantoneseColloquialRegex.IsMatch(cleanTranslated) && !CantoneseColloquialRegex.IsMatch(cleanSource))
        {
            failureReason = "Colloquial spoken Cantonese particle appeared in formal zh-HK written Chinese translation.";
            return false;
        }

        if (language.Equals("ja-JP", StringComparison.OrdinalIgnoreCase) &&
            SimplifiedOnlyForJaRegex.IsMatch(cleanTranslated) && !SimplifiedOnlyForJaRegex.IsMatch(cleanSource))
        {
            failureReason = "Simplified Chinese character leaked into ja-JP translation.";
            return false;
        }

        if (!SpacingOptionalCultures.Contains(language))
        {
            var normalizedTranslated = language.Equals("ar-SA", StringComparison.OrdinalIgnoreCase)
                ? Regex.Replace(cleanTranslated, @"(^|\s)و(?=[A-Za-z])", "$1")
                : cleanTranslated;

            if (LatinNonLatinMixedRegex.IsMatch(normalizedTranslated) && !LatinNonLatinMixedRegex.IsMatch(cleanSource))
            {
                failureReason = $"Intra-word mixed Latin and non-Latin script token appeared in {language} translation.";
                return false;
            }
        }

        failureReason = null;
        return true;
    }

    private static string StripCodeAndTags(string text)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;

        var withoutCode = InlineCodeRegex.Replace(text, " ");
        return HtmlTagRegex.Replace(withoutCode, " ");
    }
}
