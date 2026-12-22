using Rawnaq.Application.Processing;
using Rawnaq.Domain.Billing;
using Rawnaq.Domain.Processing;
using SkiaSharp;

namespace Rawnaq.Worker;

public sealed class LocalImages : IImageProcessingProvider
{
    public Task<string?> ProcessAsync(Stream source, Stream destination, BillingService service, AiImageOptions settings, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!AiContracts.Supports(AiProviderKind.LocalImage, service) || !AiContracts.ImageOptions(settings))
            return Task.FromResult<string?>(nameof(AiFailure.Rejected));
        if (service == BillingService.DimensionOverlay && !AiContracts.Measurement(settings.Dimensions))
            return Task.FromResult<string?>(nameof(AiFailure.MissingDimensions));

        using var codec = SKCodec.Create(new SKManagedStream(source, false));
        if (codec is null || codec.EncodedFormat is not (SKEncodedImageFormat.Png or SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Webp) ||
            codec.Info.Width is < 1 or > 6000 || codec.Info.Height is < 1 or > 6000 ||
            (long)codec.Info.Width * codec.Info.Height > 12_000_000 || codec.FrameCount > 1)
            return Task.FromResult<string?>(nameof(AiFailure.InvalidImage));

        using var decoded = new SKBitmap(new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        if (decoded.GetPixels() == IntPtr.Zero || codec.GetPixels(decoded.Info, decoded.GetPixels()) != SKCodecResult.Success)
            return Task.FromResult<string?>(nameof(AiFailure.InvalidImage));

        using var oriented = Orient(decoded, codec.EncodedOrigin);
        if (service == BillingService.BackgroundRemoval && !RemoveBackground(oriented, token))
            return Task.FromResult<string?>(nameof(AiFailure.AmbiguousBackground));
        var bounds = AlphaBounds(oriented);
        if (bounds.Width == 0 || bounds.Height == 0) return Task.FromResult<string?>(nameof(AiFailure.InvalidImage));

        var band = service == BillingService.DimensionOverlay ? Math.Min(64, settings.Size / 6) : 0;
        var area = settings.Size - 2 * settings.Padding;
        var height = area - band;
        var scale = Math.Min((float)area / bounds.Width, (float)height / bounds.Height);
        var width = bounds.Width * scale;
        var placedHeight = bounds.Height * scale;
        var left = (settings.Size - width) / 2;
        var top = (settings.Size - band - placedHeight) / 2;
        using var bitmap = new SKBitmap(settings.Size, settings.Size);
        using var canvas = new SKCanvas(bitmap);
        var background = settings.Background is { Length: > 0 } solid ? SKColor.Parse(solid) :
            settings.Format == AiImageFormat.Jpeg ? SKColors.White : SKColors.Transparent;
        canvas.Clear(background);
        using var paint = new SKPaint();
        var light = settings.Brightness != 0 ? settings.Brightness : service == BillingService.LightingCorrection ? 4 : 0;
        var contrast = settings.Contrast != 0 ? settings.Contrast : service == BillingService.ImageEnhancement ? 4 : 0;
        if (light != 0 || contrast != 0)
        {
            var gain = 1 + contrast / 100f;
            var offset = 0.5f * (1 - gain) + light / 100f;
            paint.ColorFilter = SKColorFilter.CreateColorMatrix(
                [gain, 0, 0, 0, offset, 0, gain, 0, 0, offset, 0, 0, gain, 0, offset, 0, 0, 0, 1, 0]);
        }
        canvas.DrawBitmap(oriented, bounds, new SKRect(left, top, left + width, top + placedHeight),
            new SKSamplingOptions(SKFilterMode.Linear), paint);
        if (band > 0)
        {
            using var dimensionPaint = new SKPaint { Color = SKColors.Black, IsAntialias = true };
            using var bandPaint = new SKPaint { Color = SKColors.White };
            using var font = new SKFont(SKTypeface.Default, Math.Min(27, settings.Size / 32f));
            var label = settings.Dimensions!.Replace("سم", "cm").Replace("مم", "mm").Replace("م", "m");
            canvas.DrawRect(0, settings.Size - band, settings.Size, band, bandPaint);
            canvas.DrawText(label, settings.Size / 2f, settings.Size - band / 3f, SKTextAlign.Center, font, dimensionPaint);
        }
        canvas.Flush();
        var format = settings.Format switch
        {
            AiImageFormat.Jpeg => SKEncodedImageFormat.Jpeg,
            AiImageFormat.Png => SKEncodedImageFormat.Png,
            _ => SKEncodedImageFormat.Webp
        };
        using var data = bitmap.Encode(format, settings.Quality);
        if (data is null || data.Size > AiContracts.ImageLimit) return Task.FromResult<string?>(nameof(AiFailure.InvalidImage));
        token.ThrowIfCancellationRequested();
        data.SaveTo(destination);
        return Task.FromResult<string?>(null);
    }

    private static SKBitmap Orient(SKBitmap source, SKEncodedOrigin origin)
    {
        var w = source.Width;
        var h = source.Height;
        var (matrix, side) = origin switch
        {
            SKEncodedOrigin.TopRight => (new SKMatrix(-1, 0, w, 0, 1, 0, 0, 0, 1), false),
            SKEncodedOrigin.BottomRight => (new SKMatrix(-1, 0, w, 0, -1, h, 0, 0, 1), false),
            SKEncodedOrigin.BottomLeft => (new SKMatrix(1, 0, 0, 0, -1, h, 0, 0, 1), false),
            SKEncodedOrigin.LeftTop => (new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1), true),
            SKEncodedOrigin.RightTop => (new SKMatrix(0, -1, h, 1, 0, 0, 0, 0, 1), true),
            SKEncodedOrigin.RightBottom => (new SKMatrix(0, -1, h, -1, 0, w, 0, 0, 1), true),
            SKEncodedOrigin.LeftBottom => (new SKMatrix(0, 1, 0, -1, 0, w, 0, 0, 1), true),
            _ => (SKMatrix.Identity, false)
        };
        var result = new SKBitmap(side ? h : w, side ? w : h);
        using var canvas = new SKCanvas(result);
        canvas.Clear(SKColors.Transparent);
        canvas.SetMatrix(in matrix);
        canvas.DrawBitmap(source, 0, 0, new SKSamplingOptions(SKFilterMode.Nearest));
        canvas.Flush();
        return result;
    }

    private static bool RemoveBackground(SKBitmap bitmap, CancellationToken token)
    {
        var pixels = bitmap.Pixels;
        var width = bitmap.Width;
        var height = bitmap.Height;
        var color = pixels[0];
        if (pixels[0].Alpha == 0 && pixels[^1].Alpha == 0) return true;
        if (color.Alpha < 248 || !Near(pixels[width - 1], color) || !Near(pixels[^width], color) || !Near(pixels[^1], color)) return false;
        var queue = new int[pixels.Length];
        var start = 0;
        var end = 0;
        for (var x = 0; x < width; x++)
        {
            Add(x);
            Add((height - 1) * width + x);
        }
        for (var y = 1; y < height - 1; y++)
        {
            Add(y * width);
            Add((y + 1) * width - 1);
        }
        while (start < end)
        {
            if ((start & 8191) == 0) token.ThrowIfCancellationRequested();
            var index = queue[start++];
            var x = index % width;
            if (x > 0) Add(index - 1);
            if (x < width - 1) Add(index + 1);
            if (index >= width) Add(index - width);
            if (index < pixels.Length - width) Add(index + width);
        }
        if (end * 100L < pixels.Length * 3L || end * 100L > pixels.Length * 92L) return false;
        bitmap.Pixels = pixels;
        return true;

        void Add(int index)
        {
            if (!Near(pixels[index], color)) return;
            pixels[index] = SKColors.Transparent;
            queue[end++] = index;
        }
    }

    private static bool Near(SKColor first, SKColor second) => first.Alpha >= 248 &&
        Math.Abs(first.Red - second.Red) <= 16 && Math.Abs(first.Green - second.Green) <= 16 && Math.Abs(first.Blue - second.Blue) <= 16;

    private static SKRect AlphaBounds(SKBitmap bitmap)
    {
        var pixels = bitmap.Pixels;
        var left = bitmap.Width;
        var top = bitmap.Height;
        var right = -1;
        var bottom = -1;
        for (var y = 0; y < bitmap.Height; y++)
            for (var x = 0; x < bitmap.Width; x++)
                if (pixels[y * bitmap.Width + x].Alpha > 8)
                {
                    left = Math.Min(left, x);
                    top = Math.Min(top, y);
                    right = Math.Max(right, x);
                    bottom = Math.Max(bottom, y);
                }
        return right < left || bottom < top ? SKRect.Empty : new(left, top, right + 1, bottom + 1);
    }
}
