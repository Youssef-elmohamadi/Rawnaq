using Rawnaq.Application.Stores;
using SkiaSharp;

namespace Rawnaq.Infrastructure.Stores;

internal static class StoreLogo
{
    internal static async Task<(MemoryStream? Image, string? Error)> ReadAsync(Stream input, CancellationToken cancellationToken)
    {
        using var bytes = new MemoryStream();
        var buffer = new byte[32 * 1024];
        int count;
        while ((count = await input.ReadAsync(buffer, cancellationToken)) > 0)
        {
            if (bytes.Length + count > StoreValidation.MaxLogoBytes) return (null, "Store.LogoSize");
            bytes.Write(buffer, 0, count);
        }

        bytes.Position = 0;
        using var codec = SKCodec.Create(bytes);
        if (codec is null || codec.EncodedFormat is not (SKEncodedImageFormat.Png or SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Webp))
            return (null, "Store.LogoFormat");

        var info = codec.Info;
        if (info.Width is < 1 or > 2048 || info.Height is < 1 or > 2048)
            return (null, "Store.LogoDimensions");
        if (codec.FrameCount > 1) return (null, "Store.LogoFormat");
        using var bitmap = new SKBitmap(new SKImageInfo(info.Width, info.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        if (codec.GetPixels(bitmap.Info, bitmap.GetPixels()) != SKCodecResult.Success)
            return (null, "Store.LogoFormat");

        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Webp, 90);
        return encoded is null ? (null, "Store.LogoFormat") : (new MemoryStream(encoded.ToArray(), writable: false), null);
    }
}
