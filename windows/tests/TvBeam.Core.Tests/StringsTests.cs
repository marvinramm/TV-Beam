using System.Globalization;
using System.Text.RegularExpressions;
using TvBeam.Core;
using Xunit;

namespace TvBeam.Core.Tests;

public class StringsTests
{
    [Fact]
    public void EveryLanguageHasEveryTextWithTheSamePlaceholders()
    {
        foreach (var key in Strings.Keys)
        {
            var english = Placeholders(Strings.Get(key, "en"));
            foreach (var language in Strings.Languages)
            {
                var text = Strings.Get(key, language);
                Assert.False(string.IsNullOrWhiteSpace(text), $"{key}/{language} is empty");
                Assert.Equal(english, Placeholders(text));
            }
        }
    }

    [Theory]
    [InlineData("de-AT", "de")]
    [InlineData("fr-CA", "fr")]
    [InlineData("nl-BE", "nl")]
    [InlineData("pl-PL", "en")]
    public void PicksTheUserLanguage(string culture, string expected)
    {
        Strings.SetLanguage(new CultureInfo(culture));
        try { Assert.Equal(expected, Strings.Language); }
        finally { Strings.SetLanguage(CultureInfo.CurrentUICulture); }
    }

    private static string[] Placeholders(string s) =>
        [.. Regex.Matches(s, @"\{\d\}").Select(m => m.Value).Order()];
}
