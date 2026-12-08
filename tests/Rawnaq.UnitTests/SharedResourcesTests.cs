using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Rawnaq.Web.Localization;

namespace Rawnaq.UnitTests;

public sealed class SharedResourcesTests
{
    [Fact]
    public void BothLanguagesProvideTheSameMessageKeys()
    {
        using var services = new ServiceCollection().AddLogging()
            .AddLocalization(options => options.ResourcesPath = "Resources").BuildServiceProvider();
        var text = services.GetRequiredService<IStringLocalizer<SharedResources>>();
        var previousCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            var english = text.GetAllStrings(includeParentCultures: true).ToDictionary(item => item.Name);
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("ar");
            var arabic = text.GetAllStrings(includeParentCultures: false).ToDictionary(item => item.Name);

            Assert.NotEmpty(english);
            Assert.Equal(english.Keys.Order(), arabic.Keys.Order());
            foreach (var key in english.Keys)
            {
                Assert.False(string.IsNullOrWhiteSpace(arabic[key].Value));
                Assert.NotEqual(english[key].Value, arabic[key].Value);
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = previousCulture;
        }
    }
}
