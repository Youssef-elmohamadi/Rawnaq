using System.Globalization;
using System.Reflection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Rawnaq.IntegrationTests;

public sealed class LocalizedIdentityErrorsTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public void AllIdentityErrorsHaveBothTranslationsAndDuplicateMessagesAreGeneric()
    {
        using var scope = factory.Services.CreateScope();
        var describer = scope.ServiceProvider.GetRequiredService<IdentityErrorDescriber>();
        var methods = typeof(IdentityErrorDescriber).GetMethods(BindingFlags.Public | BindingFlags.Instance |
            BindingFlags.DeclaredOnly).Where(method => method.ReturnType == typeof(IdentityError)).ToArray();
        Assert.NotEmpty(methods);
        var original = CultureInfo.CurrentUICulture;

        try
        {
            foreach (var method in methods)
            {
                var arguments = method.GetParameters().Select(parameter =>
                    parameter.ParameterType == typeof(int) ? (object)12 : "test@example.invalid").ToArray();
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
                var english = (IdentityError)method.Invoke(describer, arguments)!;
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("ar");
                var arabic = (IdentityError)method.Invoke(describer, arguments)!;

                Assert.Equal(method.Name, english.Code);
                Assert.Equal(english.Code, arabic.Code);
                Assert.DoesNotContain("Identity.", english.Description);
                Assert.DoesNotContain("Identity.", arabic.Description);
                Assert.NotEqual(english.Description, arabic.Description);
            }

            foreach (var culture in new[] { "en", "ar" })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
                Assert.Equal(describer.DefaultError().Description,
                    describer.DuplicateEmail("test@example.invalid").Description);
                Assert.Equal(describer.DefaultError().Description,
                    describer.DuplicateUserName("test@example.invalid").Description);
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = original;
        }
    }
}
