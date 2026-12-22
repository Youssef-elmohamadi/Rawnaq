namespace Rawnaq.Application.Storage;

// Private objects only. The caller authorizes access and supplies a server-generated key.
public interface IFileStorage
{
    Task PutAsync(string key, Stream source, CancellationToken cancellationToken);
    Task<Stream?> OpenAsync(string key, CancellationToken cancellationToken);
    Task DeleteAsync(string key, CancellationToken cancellationToken);
}
