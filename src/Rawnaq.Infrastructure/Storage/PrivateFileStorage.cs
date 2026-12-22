using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Rawnaq.Application.Storage;

namespace Rawnaq.Infrastructure.Storage;

internal sealed class PrivateFileStorage(IConfiguration configuration, IHostEnvironment environment) : IFileStorage
{
    private string Root()
    {
        var configured = configuration["Storage:PrivateDirectory"];
        if (string.IsNullOrWhiteSpace(configured) && (environment.IsDevelopment() || environment.IsEnvironment("Testing")))
            configured = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Rawnaq", environment.EnvironmentName, "PrivateFiles");
        if (string.IsNullOrWhiteSpace(configured) || !Path.IsPathFullyQualified(configured))
            throw new IOException("Configure Storage__PrivateDirectory with an absolute private path.");
        var root = Path.GetFullPath(configured);
        var webRoot = (environment as IWebHostEnvironment)?.WebRootPath ?? Path.Combine(environment.ContentRootPath, "wwwroot");
        // Use case-insensitive containment even when the volume is case-sensitive.
        if (Under(root, environment.ContentRootPath) || Under(root, webRoot) || Under(webRoot, root))
            throw new IOException("Private storage must be outside the application and web roots.");
        return root;
    }

    private static bool Under(string path, string parent)
    {
        var directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(parent));
        return string.Equals(path, directory, StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith(directory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private string FilePath(string key)
    {
        if (key.StartsWith("ai-", StringComparison.Ordinal) && Guid.TryParseExact(key[3..], "N", out _))
            return Path.Combine(Root(), "processing", key[3..]);
        const string receiptPrefix = "receipt-";
        if (key.StartsWith(receiptPrefix, StringComparison.Ordinal) &&
            Guid.TryParseExact(key[receiptPrefix.Length..], "N", out _))
            return Path.Combine(Root(), "payment-receipts", key[receiptPrefix.Length..]);
        const string projectPrefix = "project-";
        const string thumbnailSuffix = "-thumbnail";
        if (key.StartsWith(projectPrefix, StringComparison.Ordinal))
        {
            var name = key[projectPrefix.Length..];
            if (name.Length == 32 + thumbnailSuffix.Length && name.EndsWith(thumbnailSuffix, StringComparison.Ordinal) &&
                Guid.TryParseExact(name[..32], "N", out _))
                return Path.Combine(Root(), "project-thumbnails", name[..32]);
            if (Guid.TryParseExact(name, "N", out _))
                return Path.Combine(Root(), "project-files", name);
        }
        if (!Guid.TryParseExact(key, "N", out _)) throw new ArgumentException("Invalid object key.", nameof(key));
        return Path.Combine(Root(), "store-logos", key + ".webp");
    }

    public async Task PutAsync(string key, Stream source, CancellationToken cancellationToken)
    {
        var path = FilePath(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var staging = path + ".tmp";
        try
        {
            await using (var file = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None, 8192, useAsync: true))
                await source.CopyToAsync(file, cancellationToken);
            File.Move(staging, path);
        }
        finally
        {
            File.Delete(staging);
        }
    }

    public Task<Stream?> OpenAsync(string key, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            return Task.FromResult<Stream?>(new FileStream(FilePath(key), FileMode.Open, FileAccess.Read,
                FileShare.Read | FileShare.Delete, 8192, useAsync: true));
        }
        catch (FileNotFoundException) { return Task.FromResult<Stream?>(null); }
        catch (DirectoryNotFoundException) { return Task.FromResult<Stream?>(null); }
    }

    public Task DeleteAsync(string key, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var path = FilePath(key);
        try
        {
            File.Delete(path);
            if (key.StartsWith("project-", StringComparison.Ordinal) || key.StartsWith("receipt-", StringComparison.Ordinal) || key.StartsWith("ai-", StringComparison.Ordinal))
                File.Delete(path + ".tmp");
        }
        catch (DirectoryNotFoundException) { }
        return Task.CompletedTask;
    }
}
