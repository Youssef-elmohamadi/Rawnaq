using System.Diagnostics;
using System.Text.Json;
using Rawnaq.Application.Processing;
using Rawnaq.Domain.Billing;
using Rawnaq.Domain.Processing;
using SkiaSharp;

namespace Rawnaq.Worker;

// A single long-lived process. No file paths, credentials or network listeners in the protocol.
public sealed class Segmentation(string python, string script) : IImageProcessingProvider, IDisposable
{
    private Process? process;

    public async Task ReadyAsync(CancellationToken token)
    {
        if (process is { HasExited: false }) return;
        Dispose();
        var info = new ProcessStartInfo(python)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            ArgumentList = { "-I", "-u", script }
        };
        foreach (var key in info.Environment.Keys.ToArray())
            if (!new[] { "LOCALAPPDATA", "SYSTEMROOT", "WINDIR", "TEMP", "TMP", "PATH" }.Contains(key, StringComparer.OrdinalIgnoreCase))
                info.Environment.Remove(key);
        process = Process.Start(info) ?? throw new IOException("Inference start failed.");
        process.BeginErrorReadLine();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(90));
        try
        {
            using var abort = timeout.Token.Register(Abort);
            if (await HeaderAsync(process.StandardOutput.BaseStream, timeout.Token) != "ready")
                throw new IOException("Inference initialization failed. Check model and runtime.");
        }
        catch { Dispose(); throw; }
    }

    private static async Task<string> HeaderAsync(Stream stream, CancellationToken token)
    {
        var buffer = new byte[20];
        for (var i = 0; i < buffer.Length; i++)
        {
            await stream.ReadExactlyAsync(buffer.AsMemory(i, 1), token);
            if (buffer[i] == 10) return System.Text.Encoding.ASCII.GetString(buffer, 0, i).TrimEnd('\r');
        }
        throw new InvalidDataException("Invalid inference header.");
    }

    public async Task<string?> ProcessAsync(Stream source, Stream destination, BillingService service, AiImageOptions settings, CancellationToken token)
    {
        if (!AiContracts.ImageOptions(settings) || source.Length - source.Position is <= 0 or > AiContracts.ImageLimit)
            return nameof(AiFailure.InvalidImage);
        await ReadyAsync(token);
        try
        {
            using var abort = token.Register(Abort);
            var stdin = process!.StandardInput.BaseStream;
            var stdout = process.StandardOutput.BaseStream;
            var request = JsonSerializer.SerializeToUtf8Bytes(new
            {
                Length = source.Length - source.Position, Service = service, settings.Size, settings.Padding,
                settings.Quality, settings.Format, settings.Background, settings.Contrast, settings.Brightness,
                settings.Style, settings.EndColor, settings.Reflection
            });
            await stdin.WriteAsync(request, token);
            await stdin.WriteAsync("\n"u8.ToArray(), token);
            await source.CopyToAsync(stdin, token);
            await stdin.FlushAsync(token);
            if (!int.TryParse(await HeaderAsync(stdout, token), out var size) || size is < 0 or > AiContracts.ImageLimit)
                throw new InvalidDataException("Invalid inference output.");
            if (size == 0) return nameof(AiFailure.InvalidImage);
            var data = new byte[size];
            await stdout.ReadExactlyAsync(data, token);
            using var codec = SKCodec.Create(new MemoryStream(data));
            var format = settings.Format switch { AiImageFormat.Png => SKEncodedImageFormat.Png,
                AiImageFormat.Jpeg => SKEncodedImageFormat.Jpeg, _ => SKEncodedImageFormat.Webp };
            if (codec is null || codec.Info.Width != settings.Size || codec.Info.Height != settings.Size ||
                codec.FrameCount > 1 || codec.EncodedFormat != format) return nameof(AiFailure.InvalidOutput);
            await destination.WriteAsync(data, token);
            return null;
        }
        catch { Dispose(); throw; }
    }

    private void Abort()
    {
        try { if (process is { HasExited: false }) process.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) when (process is null || process.HasExited) { }
    }

    public void Dispose()
    {
        if (process is null) return;
        Abort();
        process.Dispose();
        process = null;
    }
}
