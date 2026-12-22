using System.Diagnostics;

namespace McServerLauncher.Tests;

/// <summary>
/// The scripts that make and re-encrypt the signing key, run against a throwaway key in a temporary
/// folder. The key file is what somebody who copies it has to break, at their leisure.
/// </summary>
/// <remarks>Windows only, as the scripts are; openssl comes with Git.</remarks>
public class SigningKeyScriptTests : IDisposable
{
    private const string Password = "throwaway-password";
    private const string Iterations = "0927C0";   // 600,000, as asn1parse writes it
    private readonly string _root = Path.Combine(Path.GetTempPath(), "mcl-key-" + Guid.NewGuid().ToString("N"));

    public SigningKeyScriptTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { /* temporary folder */ }
    }

    private string Key => Path.Combine(_root, "update-signing.key.pem");

    [Fact]
    public void ANewKeyIsCostlyToGuess()
    {
        if (!OperatingSystem.IsWindows()) return;

        var output = Run($"& '{Script("new-key.ps1")}' -Passphrase '{Password}'");

        Assert.True(File.Exists(Key), output);
        Assert.Contains(Iterations, Parse());
        Assert.Equal([Key], Directory.GetFiles(_root, "*key*"));
    }

    [Fact]
    public void AShortPasswordMakesNoKey()
    {
        if (!OperatingSystem.IsWindows()) return;

        var output = Run($"& '{Script("new-key.ps1")}' -Passphrase 'short'");

        Assert.False(File.Exists(Key), output);
        Assert.Contains("failed:", output);
    }

    [Fact]
    public void AnOldKeyIsReEncryptedAndStillSignsForTheSamePublicKey()
    {
        if (!OperatingSystem.IsWindows()) return;
        MakeOldKey();
        var publicKey = File.ReadAllText(Path.Combine(_root, "update-signing.pub.pem"));

        var output = Run($"& '{Script("reencrypt-key.ps1")}' -Passphrase '{Password}'");

        Assert.True(Parse().Contains(Iterations), output);
        Assert.Equal(publicKey, File.ReadAllText(Path.Combine(_root, "update-signing.pub.pem")));
        // No weakly encrypted copy is left beside it.
        Assert.Equal([Key], Directory.GetFiles(_root, "*key*"));

        var package = Path.Combine(_root, "package.exe");
        File.WriteAllBytes(package, new byte[2 << 20]);
        output = Run($"& '{Script("sign-package.ps1")}' -Path '{package}' -Version 1.0.0 -Passphrase '{Password}'");
        Assert.True(File.Exists(package + ".sig2"), output);
    }

    [Fact]
    public void AWrongPasswordLeavesTheKeyAsItWas()
    {
        if (!OperatingSystem.IsWindows()) return;
        MakeOldKey();
        var before = File.ReadAllBytes(Key);

        var output = Run($"& '{Script("reencrypt-key.ps1")}' -Passphrase 'not-the-password'");

        Assert.Equal(before, File.ReadAllBytes(Key));
        Assert.Equal([Key], Directory.GetFiles(_root, "*key*"));
        Assert.Contains("failed:", output);
        Assert.Contains("left=[]", output);
    }

    /// <summary>A key as the first version of new-key.ps1 left it: OpenSSL's own iteration count.</summary>
    private void MakeOldKey()
    {
        var output = Run($". '{Script("common.ps1")}'; $env:P='{Password}'; " +
            "Invoke-OpenSsl @('genpkey','-algorithm','EC','-pkeyopt','ec_paramgen_curve:P-256','-aes-256-cbc'," +
            "'-pass','env:P','-out',$script:PrivateKeyPath) | Out-Null; " +
            "Invoke-OpenSsl @('pkey','-in',$script:PrivateKeyPath,'-passin','env:P','-pubout','-out'," +
            "$script:PublicKeyPath) | Out-Null");
        Assert.True(File.Exists(Key), output);
        Assert.DoesNotContain(Iterations, Parse());
    }

    private string Parse() => Run($". '{Script("common.ps1")}'; " +
        "Invoke-OpenSsl @('asn1parse','-in',$script:PrivateKeyPath)");

    private static string Script(string name) =>
        Path.Combine(LocalizationTests.RepoRoot(), "tools", "signing", name);

    private string Run(string command)
    {
        var info = new ProcessStartInfo("powershell.exe")
        {
            ArgumentList =
            {
                // Non-interactive: a script that asks for something fails instead of waiting for ever.
                "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command",
                // Never the maintainer's own key folder.
                $"$env:MCSL_SIGNING_DIR='{_root}'; try {{ {command} }} catch {{ Write-Output \"failed: $_\" }}; " +
                "Write-Output \"left=[$env:MCSL_KEY_PASS$env:MCSL_NEW_PASS]\"",
            },
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        using var process = Process.Start(info)!;
        process.StandardInput.Close();
        var output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        Assert.True(process.WaitForExit(60_000));
        return output;
    }
}
