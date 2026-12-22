using System.Security.Cryptography;
using System.Text;

namespace RawnaqQA;

internal sealed class PrivatePickup(string dir)
{
    private string PathFor(string kind, string recipient)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(recipient.Trim().ToUpperInvariant()));
        return Path.Combine(dir, kind + "-" + Convert.ToHexString(hash) + ".dpapi");
    }

    public void Save(string kind, string recipient, string value)
    {
        var path = PathFor(kind, recipient);
        var temp = path + Guid.NewGuid().ToString("N");
        var bytes = Encoding.UTF8.GetBytes(value);
        try
        {
            File.WriteAllBytes(temp, ProtectedData.Protect(bytes, Encoding.UTF8.GetBytes(path), DataProtectionScope.CurrentUser));
            File.Move(temp, path, true);
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    public string Read(string kind, string recipient)
    {
        var path = PathFor(kind, recipient);
        var data = ProtectedData.Unprotect(File.ReadAllBytes(path), Encoding.UTF8.GetBytes(path), DataProtectionScope.CurrentUser);
        try { return Encoding.UTF8.GetString(data); }
        finally { CryptographicOperations.ZeroMemory(data); }
    }

    // The operator explicitly requests a single value. No terminal, command line or log output.
    public void Copy(string kind, string recipient)
    {
        Launcher.Require(kind is "Password" or "Mfa" or "Mail" && File.Exists(Path.Combine(dir, "ready")));
        var value = Read(kind, recipient);
        if (kind == "Mfa")
        {
            if (DateTimeOffset.UtcNow.ToUnixTimeSeconds() % 30 > 22)
                Thread.Sleep(TimeSpan.FromSeconds(31 - DateTimeOffset.UtcNow.ToUnixTimeSeconds() % 30));
            value = Authenticator.TestCode(value);
        }
        var data = new DataObject();
        data.SetText(value, TextDataFormat.UnicodeText);
        data.SetData("ExcludeClipboardContentFromMonitorProcessing", new MemoryStream(BitConverter.GetBytes(1)));
        data.SetData("CanIncludeInClipboardHistory", new MemoryStream(BitConverter.GetBytes(0)));
        data.SetData("CanUploadToCloudClipboard", new MemoryStream(BitConverter.GetBytes(0)));
        Clipboard.SetDataObject(data, true);
        Console.WriteLine("Copied for up to 25 seconds. Paste only into this QA session.");
        for (int i = 0; i < 25; i++)
        {
            Thread.Sleep(1000);
            if (Clipboard.GetText() != value) return;
            if (File.Exists(Path.Combine(dir, "stop"))) break;
        }
        if (Clipboard.GetText() == value) Clipboard.Clear();
    }
}
