using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Rawnaq.Infrastructure.Accounts;

public sealed class EmailConfirmationOptions : DataProtectionTokenProviderOptions
{
    public EmailConfirmationOptions()
    {
        Name = "Rawnaq.EmailConfirmation";
        TokenLifespan = TimeSpan.FromHours(24);
    }
}

internal sealed class EmailConfirmationTokens(
    IDataProtectionProvider provider, IOptions<EmailConfirmationOptions> options,
    ILogger<DataProtectorTokenProvider<RawnaqUser>> logger)
    : DataProtectorTokenProvider<RawnaqUser>(provider, options, logger);
