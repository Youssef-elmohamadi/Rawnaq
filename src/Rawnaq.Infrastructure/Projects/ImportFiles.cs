using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using Rawnaq.Application.Projects;
using SkiaSharp;

namespace Rawnaq.Infrastructure.Projects;

internal sealed class IntakeLimits(IConfiguration config)
{
    private int Limit(string key, int fallback, int ceiling) =>
        Math.Clamp(config.GetValue("CatalogIntake:" + key, fallback), 1, ceiling);

    internal long CatalogBytes => Limit("CatalogMiB", 32, 96) * 1024L * 1024;
    internal long ArchiveBytes => Limit("ArchiveMiB", 96, 128) * 1024L * 1024;
    internal long ImageBytes => Limit("ImageMiB", 12, 32) * 1024L * 1024;
    internal long ExpandedBytes => Limit("ExpandedMiB", 192, 512) * 1024L * 1024;
    internal int Entries => Limit("Entries", 2000, 10000);
    internal int Images => Limit("Images", 4000, 25000);
    internal int Products => Limit("Products", 30000, 100000);
    internal int Assets => Limit("Uploads", 120, 300);
    internal int Width => Limit("ImageSide", 6000, 12000);
    internal long Pixels => Limit("ImageMegapixels", 18, 40) * 1_000_000L;
}

internal sealed class IntakeException(string key) : Exception(key)
{
    internal string Key { get; } = key;
}

internal static class ImportFiles
{
    internal static UploadKind Kind(string name) => Path.GetExtension(name).ToLowerInvariant() switch
    {
        ".csv" or ".xlsx" => UploadKind.Catalog,
        ".zip" => UploadKind.Archive,
        ".jpg" or ".jpeg" or ".png" or ".webp" => UploadKind.Image,
        _ => throw new IntakeException("Project.FileType")
    };

    internal static bool IsImage(string name) => Path.GetExtension(name).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png" or ".webp";

    internal static string ThumbnailKey(string originalKey) => originalKey + "-thumbnail";

    internal static FileStream Temporary()
    {
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew, Access = FileAccess.ReadWrite, Share = FileShare.None,
            BufferSize = 65536, Options = FileOptions.Asynchronous | FileOptions.DeleteOnClose
        };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        return new FileStream(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")), options);
    }

    internal static async Task<(long Bytes, string Digest)> CopyAsync(Stream source, Stream destination, long maximum, CancellationToken token)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[65536];
        long total = 0;
        int count;
        while ((count = await source.ReadAsync(buffer, token)) != 0)
        {
            total += count;
            if (total > maximum) throw new IntakeException("Project.FileSize");
            hash.AppendData(buffer, 0, count);
            await destination.WriteAsync(buffer.AsMemory(0, count), token);
        }
        if (total == 0) throw new IntakeException("Project.FileEmpty");
        destination.Position = 0;
        return (total, Convert.ToHexString(hash.GetHashAndReset()));
    }

    internal static (string MediaType, byte[] Thumbnail) ReadImage(Stream source, IntakeLimits limits)
    {
        using var codec = SKCodec.Create(new SKManagedStream(source, false));
        if (codec is null) throw new IntakeException("Project.ImageFormat");
        var mediaType = codec.EncodedFormat switch
        {
            SKEncodedImageFormat.Jpeg => "image/jpeg",
            SKEncodedImageFormat.Png => "image/png",
            SKEncodedImageFormat.Webp => "image/webp",
            _ => throw new IntakeException("Project.ImageFormat")
        };
        var info = codec.Info;
        if (info.Width < 1 || info.Height < 1 || info.Width > limits.Width || info.Height > limits.Width ||
            (long)info.Width * info.Height > limits.Pixels) throw new IntakeException("Project.ImageSize");
        if (codec.FrameCount > 1) throw new IntakeException("Project.ImageFormat");
        using var bitmap = new SKBitmap(new SKImageInfo(info.Width, info.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        if (bitmap.GetPixels() == IntPtr.Zero || codec.GetPixels(bitmap.Info, bitmap.GetPixels()) != SKCodecResult.Success)
            throw new IntakeException("Project.ImageFormat");
        return (mediaType, EncodeThumbnail(bitmap, codec.EncodedOrigin));
    }

    private static byte[] EncodeThumbnail(SKBitmap source, SKEncodedOrigin origin)
    {
        const int longestSide = 192;
        var scale = Math.Min(1d, (double)longestSide / Math.Max(source.Width, source.Height));
        var width = Math.Max(1, (int)Math.Round(source.Width * scale));
        var height = Math.Max(1, (int)Math.Round(source.Height * scale));
        var x = (float)width / source.Width;
        var y = (float)height / source.Height;
        // Apply the same orientation a browser uses for the original.
        var (matrix, sideways) = origin switch
        {
            SKEncodedOrigin.TopRight => (new SKMatrix(-x, 0, width, 0, y, 0, 0, 0, 1), false),
            SKEncodedOrigin.BottomRight => (new SKMatrix(-x, 0, width, 0, -y, height, 0, 0, 1), false),
            SKEncodedOrigin.BottomLeft => (new SKMatrix(x, 0, 0, 0, -y, height, 0, 0, 1), false),
            SKEncodedOrigin.LeftTop => (new SKMatrix(0, y, 0, x, 0, 0, 0, 0, 1), true),
            SKEncodedOrigin.RightTop => (new SKMatrix(0, -y, height, x, 0, 0, 0, 0, 1), true),
            SKEncodedOrigin.RightBottom => (new SKMatrix(0, -y, height, -x, 0, width, 0, 0, 1), true),
            SKEncodedOrigin.LeftBottom => (new SKMatrix(0, y, 0, -x, 0, width, 0, 0, 1), true),
            _ => (SKMatrix.CreateScale(x, y), false)
        };
        using var thumbnail = new SKBitmap(sideways ? height : width, sideways ? width : height);
        using var canvas = new SKCanvas(thumbnail);
        canvas.Clear(SKColors.Transparent);
        canvas.SetMatrix(in matrix);
        canvas.DrawBitmap(source, 0, 0, new SKSamplingOptions(SKFilterMode.Linear), null);
        canvas.Flush();
        using var encoded = thumbnail.Encode(SKEncodedImageFormat.Webp, 82);
        return encoded?.ToArray() ?? throw new IntakeException("Project.ImageFormat");
    }

    internal static bool SafePath(string path) =>
        path.Length is > 0 and <= 500 && !path.Any(char.IsControl) && !path.Contains(':') && !path.Contains('\\') &&
        path.TrimEnd('/').Split('/').All(part => part.Length != 0 && part is not "." and not "..");

    internal static ZipArchive OpenZip(Stream stream, IntakeLimits limits)
    {
        // Bound central-directory allocation before ZipArchive reads it and reject multi-disk and ZIP64 archives.
        var tail = new byte[(int)Math.Min(stream.Length, 65557)];
        stream.Position = stream.Length - tail.Length;
        stream.ReadExactly(tail);
        var found = false;
        for (var index = tail.Length - 22; index >= 0; index--)
        {
            var entry = tail.AsSpan(index);
            if (BinaryPrimitives.ReadUInt32LittleEndian(entry) != 0x06054b50 ||
                BinaryPrimitives.ReadUInt16LittleEndian(entry[20..]) != entry.Length - 22) continue;
            var count = BinaryPrimitives.ReadUInt16LittleEndian(entry[10..]);
            var size = BinaryPrimitives.ReadUInt32LittleEndian(entry[12..]);
            var offset = BinaryPrimitives.ReadUInt32LittleEndian(entry[16..]);
            if (BinaryPrimitives.ReadUInt32LittleEndian(entry[4..]) != 0 ||
                BinaryPrimitives.ReadUInt16LittleEndian(entry[8..]) != count ||
                count > limits.Entries || size > (long)limits.Entries * 2048 ||
                (long)offset + size != stream.Length - entry.Length)
                throw new IntakeException("Project.ArchiveLimits");
            CheckDirectory(stream, offset, size, count);
            found = true;
            break;
        }
        if (!found) throw new IntakeException("Project.ArchiveInvalid");
        stream.Position = 0;
        var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true, Encoding.UTF8);
        try
        {
            long total = 0;
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in archive.Entries)
            {
                if (names.Count >= limits.Entries || entry.Length > limits.ExpandedBytes - total)
                    throw new IntakeException("Project.ArchiveLimits");
                if (!SafePath(entry.FullName) || !names.Add(entry.FullName) ||
                    ((entry.ExternalAttributes >> 16) & 0xf000) == 0xa000)
                    throw new IntakeException("Project.ArchivePath");
                total += entry.Length;
            }
            return archive;
        }
        catch
        {
            archive.Dispose();
            throw;
        }
    }

    private static void CheckDirectory(Stream stream, long offset, long size, int entries)
    {
        stream.Position = offset;
        var end = offset + size;
        Span<byte> header = stackalloc byte[46];
        for (var entry = 0; entry < entries; entry++)
        {
            if (end - stream.Position < header.Length) throw new IntakeException("Project.ArchiveInvalid");
            stream.ReadExactly(header);
            if (BinaryPrimitives.ReadUInt32LittleEndian(header) != 0x02014b50 ||
                BinaryPrimitives.ReadUInt16LittleEndian(header[34..]) != 0 ||
                BinaryPrimitives.ReadUInt32LittleEndian(header[42..]) >= offset)
                throw new IntakeException("Project.ArchiveInvalid");
            var length = BinaryPrimitives.ReadUInt16LittleEndian(header[28..]) +
                BinaryPrimitives.ReadUInt16LittleEndian(header[30..]) + BinaryPrimitives.ReadUInt16LittleEndian(header[32..]);
            if (length > end - stream.Position) throw new IntakeException("Project.ArchiveInvalid");
            stream.Position += length;
        }
        if (stream.Position != end) throw new IntakeException("Project.ArchiveInvalid");
    }
}
