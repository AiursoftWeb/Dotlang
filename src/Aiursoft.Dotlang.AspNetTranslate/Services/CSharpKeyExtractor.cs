using System.Text.RegularExpressions;

namespace Aiursoft.Dotlang.AspNetTranslate.Services;

/// <summary>
/// A service to extract localizer keys from C# source code.
/// </summary>
public class CSharpKeyExtractor
{
    // This regex is designed to find `localizer["..."]`, `_localizer["..."]`, and `Localizer["..."]` patterns,
    // with or without format arguments (e.g. `localizer["Error: {0}", message]`).
    // It correctly handles escaped quotes (`\"`) inside the string and avoids matching distinct
    // localizer identifiers such as `permissionLocalizer["..."]`.
    private static readonly Regex LocalizerRegex = new(
        @"(?<![A-Za-z0-9])[Ll]ocalizer\[\s*""((?:\\.|[^""\\])*)""\s*(?:,|\])",
        RegexOptions.Compiled);

    /// <summary>
    /// Extracts all distinct strings wrapped in `localizer["..."]` (with or without format arguments) from a given C# code string.
    /// </summary>
    /// <param name="csharpContent">The C# source code content.</param>
    /// <returns>A list of distinct keys found.</returns>
    public List<string> ExtractLocalizerKeys(string csharpContent)
    {
        if (string.IsNullOrWhiteSpace(csharpContent))
        {
            return new List<string>();
        }

        return LocalizerRegex.Matches(csharpContent)
            .Select(match => match.Groups[1].Value) // Get the content of the first capturing group
            .Where(k => k.Length > 0)
            .Distinct()
            .ToList();
    }
}
