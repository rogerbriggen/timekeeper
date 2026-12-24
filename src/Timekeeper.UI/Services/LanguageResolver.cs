using System.Globalization;

namespace Timekeeper.UI.Services;

public static class LanguageResolver
{
    /// <summary>
    /// The culture for texts and formats. The regional variant of the device is kept where it matches the language.
    /// </summary>
    /// <param name="setting">"de", "en" or null for automatic.</param>
    /// <param name="preferred">Languages of the device, most preferred first.</param>
    public static CultureInfo Resolve(string? setting, IEnumerable<string> preferred)
    {
        var tags = preferred.Where(t => !string.IsNullOrWhiteSpace(t)).ToList();
        var language = setting is "de" or "en"
            ? setting
            : tags.Select(Language).FirstOrDefault(l => l is "de" or "en") ?? "en";

        var tag = tags.FirstOrDefault(t => Language(t) == language && t.Contains('-'))
            ?? (language == "de" ? "de-CH" : "en-GB");
        try
        {
            return CultureInfo.GetCultureInfo(tag);
        }
        catch (CultureNotFoundException)
        {
            return CultureInfo.GetCultureInfo(language);
        }
    }

    private static string Language(string tag) => tag.Split('-', '_')[0].ToLowerInvariant();
}
