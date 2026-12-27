using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace McServerLauncher.Services;

/// <summary>
/// Asks Windows whether a program is signed, unaltered, and by whom.
/// </summary>
/// <remarks>
/// For a download whose publisher gives no checksum but does sign what it publishes, which is the
/// stronger of the two: a checksum from the same place as the file says only that it arrived whole.
/// </remarks>
internal static class PublisherSignature
{
    /// <summary>Whether <paramref name="path"/> carries a valid signature by <paramref name="organisation"/>.</summary>
    [SupportedOSPlatform("windows")]
    internal static bool IsSignedBy(string path, string organisation) =>
        IsTrusted(path) && SignerOrganisation(path) == organisation;

    [SupportedOSPlatform("windows")]
    private static string? SignerOrganisation(string path)
    {
        try
        {
#pragma warning disable SYSLIB0057 // Its replacement, X509CertificateLoader, reads certificate files and not signed programs.
            using var signer = X509Certificate.CreateFromSignedFile(path);
#pragma warning restore SYSLIB0057
            using var certificate = new X509Certificate2(signer);
            foreach (var part in certificate.SubjectName.EnumerateRelativeDistinguishedNames())
                if (!part.HasMultipleElements && part.GetSingleElementType().Value == OrganisationOid)
                    return part.GetSingleElementValue();
            return null;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    private const string OrganisationOid = "2.5.4.10";

    /// <summary>Whether the signature is there, matches the file, and leads to a root Windows trusts.</summary>
    [SupportedOSPlatform("windows")]
    private static bool IsTrusted(string path)
    {
        var info = new FileInfoToVerify { Size = (uint)Marshal.SizeOf<FileInfoToVerify>(), Path = path };
        var file = Marshal.AllocHGlobal(Marshal.SizeOf<FileInfoToVerify>());
        try
        {
            Marshal.StructureToPtr(info, file, fDeleteOld: false);
            var data = new TrustData
            {
                Size = (uint)Marshal.SizeOf<TrustData>(),
                UiChoice = NoUi,
                UnionChoice = FileChoice,
                File = file,
                StateAction = Verify,
                // Only what is already on the machine: a server must install with the revocation
                // service unreachable, and the download itself came from Mojang's own host.
                ProviderFlags = CacheOnlyUrlRetrieval,
            };
            var result = WinVerifyTrust(InvalidWindow, GenericVerify, ref data);

            data.StateAction = Close;
            _ = WinVerifyTrust(InvalidWindow, GenericVerify, ref data);
            return result == 0;
        }
        finally
        {
            Marshal.DestroyStructure<FileInfoToVerify>(file);
            Marshal.FreeHGlobal(file);
        }
    }

    private static readonly Guid GenericVerify = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
    private static readonly nint InvalidWindow = -1;
    private const uint NoUi = 2;
    private const uint FileChoice = 1;
    private const uint Verify = 1;
    private const uint Close = 2;
    private const uint CacheOnlyUrlRetrieval = 0x1000;

    // WINTRUST_FILE_INFO and WINTRUST_DATA of wintrust.h.
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FileInfoToVerify
    {
        public uint Size;
        [MarshalAs(UnmanagedType.LPWStr)] public string Path;
        public nint Handle;
        public nint KnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TrustData
    {
        public uint Size;
        public nint PolicyCallback;
        public nint SipClient;
        public uint UiChoice;
        public uint RevocationChecks;
        public uint UnionChoice;
        public nint File;
        public uint StateAction;
        public nint StateData;
        public nint UrlReference;
        public uint ProviderFlags;
        public uint UiContext;
        public nint SignatureSettings;
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("wintrust.dll")]
    private static extern int WinVerifyTrust(nint window, [MarshalAs(UnmanagedType.LPStruct)] Guid action,
        ref TrustData data);
}
