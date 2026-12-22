using System.Diagnostics;
using System.Text;

namespace McServerLauncher.Tests;

/// <summary>The maintainer's PowerShell scripts: what reading them does not catch.</summary>
public class ScriptSafetyTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "mcl-scripts-" + Guid.NewGuid().ToString("N"));

    public ScriptSafetyTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { /* temporary folder */ }
    }

    /// <summary>Windows PowerShell 5.1 reads a script without a mark as ANSI, so accents come out broken.</summary>
    [Fact]
    public void EveryScriptWithAccentsHasAByteOrderMark()
    {
        var root = LocalizationTests.RepoRoot();
        var scripts = new[] { "tools", "installer" }
            .SelectMany(d => Directory.EnumerateFiles(Path.Combine(root, d), "*.ps1", SearchOption.AllDirectories))
            .Concat(Directory.EnumerateFiles(root, "*.ps1"))
            .ToList();
        Assert.Contains(scripts, s => Path.GetFileName(s) == "publish.ps1");

        foreach (var script in scripts)
        {
            var bytes = File.ReadAllBytes(script);
            if (bytes.All(b => b < 128)) continue;
            Assert.True(bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble), script + " has no UTF-8 BOM");
        }
    }

    [Theory]
    [InlineData("sign-package.ps1")]
    [InlineData("sign-news.ps1")]
    public void AFailureBeforeSigningDoesNotLeaveThePasswordInTheSession(string script)
    {
        if (!OperatingSystem.IsWindows()) return;

        File.WriteAllText(Path.Combine(_root, "update-signing.key.pem"), "not a key");
        var package = Path.Combine(_root, "package.exe");
        File.WriteAllBytes(package, new byte[2 << 20]);
        var news = Path.Combine(_root, "news.json");
        File.WriteAllText(news, "{\n  \"schema\": 1,\n  \"seq\": 1,\n  \"issued\": \"2026-01-01T00:00:00Z\",\n  \"items\": []\n}\n");
        var notAFolder = Path.Combine(_root, "not-a-folder");
        File.WriteAllText(notAFolder, "");

        var target = script == "sign-package.ps1" ? $"-Path '{package}' -Version 1.0.0" : $"-Path '{news}'";
        var full = Path.Combine(LocalizationTests.RepoRoot(), "tools", "signing", script);
        // The temporary folder points at a file, so creating the work folder fails.
        var command = $"$env:MCSL_SIGNING_DIR='{_root}'; $env:TMP='{notAFolder}'; $env:TEMP='{notAFolder}'; " +
            $"try {{ & '{full}' {target} -Passphrase 'top-secret' }} catch {{ Write-Output \"failed: $_\" }}; " +
            "Write-Output \"left=[$env:MCSL_KEY_PASS]\"";

        var output = PowerShell(command);

        Assert.Contains("failed:", output);
        Assert.Contains("left=[]", output);
    }

    private static string PowerShell(string command)
    {
        var info = new ProcessStartInfo("powershell.exe")
        {
            ArgumentList = { "-NoProfile", "-ExecutionPolicy", "Bypass", "-Command", command },
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        using var process = Process.Start(info)!;
        var output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        Assert.True(process.WaitForExit(60_000));
        return output;
    }
}
