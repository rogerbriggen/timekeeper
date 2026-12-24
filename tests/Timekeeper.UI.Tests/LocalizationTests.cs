using System.Collections;
using System.Globalization;
using System.Resources;
using System.Text.RegularExpressions;
using Timekeeper.Core.Calculation;
using Timekeeper.Core.Sync;
using Timekeeper.UI.Resources;
using Timekeeper.UI.Services;

namespace Timekeeper.UI.Tests;

public sealed class LocalizationTests
{
    private static Dictionary<string, string> Load(CultureInfo culture)
    {
        var manager = new ResourceManager(typeof(Texts));
        var set = manager.GetResourceSet(culture, createIfNotExists: true, tryParents: false)!;
        return set.Cast<DictionaryEntry>().ToDictionary(e => (string)e.Key, e => (string)e.Value!);
    }

    private static string Placeholders(string text) =>
        string.Join(",", Regex.Matches(text, @"\{[^}]*\}").Select(m => m.Value).Order(StringComparer.Ordinal));

    [Fact]
    public void German_and_English_have_the_same_keys_and_placeholders()
    {
        var english = Load(CultureInfo.InvariantCulture);
        var german = Load(CultureInfo.GetCultureInfo("de"));

        Assert.Equal(english.Keys.Order(), german.Keys.Order());
        Assert.All(english, pair => Assert.Equal(Placeholders(pair.Value), Placeholders(german[pair.Key])));
        Assert.All(german.Values, value => Assert.NotEmpty(value));
    }

    [Fact]
    public void Every_key_built_from_an_enum_exists()
    {
        var keys = Load(CultureInfo.InvariantCulture).Keys.ToHashSet();
        var expected = Enum.GetNames<SyncStatus>().Select(n => $"Sync{n}")
            .Concat(Enum.GetNames<DayState>().Select(n => $"State{n}"))
            .Concat(Enum.GetNames<AddError>().Select(n => $"Add{n}"));

        Assert.All(expected, key => Assert.Contains(key, keys));
    }

    [Theory]
    [InlineData(null, "de-CH,en", "de-CH")]
    [InlineData(null, "fr-CH,en-US", "en-US")]
    [InlineData(null, "ja", "en-GB")]
    [InlineData("de", "en-US", "de-CH")]
    [InlineData("de", "en-US,de-DE", "de-DE")]
    [InlineData("en", "de-CH", "en-GB")]
    public void The_culture_follows_the_setting_and_keeps_the_region_of_the_device(string? setting, string preferred, string expected)
    {
        Assert.Equal(expected, LanguageResolver.Resolve(setting, preferred.Split(',')).Name);
    }
}
