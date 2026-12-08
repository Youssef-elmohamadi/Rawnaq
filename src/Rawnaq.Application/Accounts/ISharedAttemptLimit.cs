namespace Rawnaq.Application.Accounts;

public interface ISharedAttemptLimit
{
    Task<bool> AllowAsync(string key, int limit, TimeSpan duration, CancellationToken cancellationToken);
}
