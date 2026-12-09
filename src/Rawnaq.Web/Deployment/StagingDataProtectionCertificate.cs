using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Rawnaq.Web.Deployment;

internal static class StagingDataProtectionCertificate
{
    internal const X509KeyStorageFlags ImportFlags =
        X509KeyStorageFlags.MachineKeySet | X509KeyStorageFlags.EphemeralKeySet;

    internal static X509Certificate2 Load(string path, string? password)
    {
        if (string.IsNullOrEmpty(password))
            throw new InvalidOperationException("Rawnaq DP-PFX-PASSWORD-MISSING: set DataProtection__CertificatePassword in the hosting environment.");

        byte[] bytes;
        try { bytes = File.ReadAllBytes(path); }
        catch (IOException error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new InvalidOperationException("Rawnaq DP-PFX-PATH: the configured PFX file or directory was not found.");
        }
        catch (UnauthorizedAccessException)
        {
            throw new InvalidOperationException("Rawnaq DP-PFX-READ-DENIED: grant the IIS application identity read access to the PFX and traversal of its directory.");
        }
        catch (IOException error)
        {
            throw new InvalidOperationException($"Rawnaq DP-PFX-READ: the configured file could not be read (0x{error.HResult:X8}).");
        }

        X509Certificate2 certificate;
        try
        {
            certificate = X509CertificateLoader.LoadPkcs12(bytes, password, ImportFlags);
        }
        catch (CryptographicException error)
        {
            // The platform may report the same password error for a damaged PFX.
            var code = error.HResult is unchecked((int)0x80070056) or unchecked((int)0x80090033)
                ? "DP-PFX-PASSWORD-OR-DAMAGED" : "DP-PFX-IMPORT";
            throw new InvalidOperationException($"Rawnaq {code}: the file was readable, but PKCS#12 import with {ImportFlags} failed (0x{error.HResult:X8}).");
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }

        try
        {
            if (!certificate.HasPrivateKey)
                throw new InvalidOperationException("Rawnaq DP-PFX-PRIVATE-KEY-MISSING: export the certificate together with its private key.");
            using var privateKey = certificate.GetRSAPrivateKey();
            if (privateKey is null)
                throw new InvalidOperationException("Rawnaq DP-PFX-KEY-TYPE: Data Protection requires a certificate with an RSA private key.");
            return certificate;
        }
        catch (CryptographicException error)
        {
            certificate.Dispose();
            throw new InvalidOperationException($"Rawnaq DP-PFX-KEY-ACCESS: the imported RSA private key could not be opened (0x{error.HResult:X8}).");
        }
        catch
        {
            certificate.Dispose();
            throw;
        }
    }
}
