using System.Diagnostics;
using System.Security.Cryptography;

namespace McServerLauncher.Tests;

/// <summary>
/// <c>sign-release.ps1</c>, run against a stand-in for <c>gh</c>: what it signs ends up installed on
/// Linux and macOS, so what it refuses matters as much as what it does.
/// </summary>
/// <remarks>Windows only, as the script is. The key is a throwaway one in a temporary folder.</remarks>
public class SignReleaseScriptTests : IDisposable
{
    private const string Password = "throwaway-password";

    private static readonly string[] Packages =
    [
        "MC-ServerLauncher-x86_64.AppImage",
        "MC-ServerLauncher-AppleSilicon.dmg",
        "MC-ServerLauncher-Intel.dmg",
    ];

    private readonly string _root = Path.Combine(Path.GetTempPath(), "mcl-release-" + Guid.NewGuid().ToString("N"));

    private string Assets => Path.Combine(_root, "assets");
    private string Uploaded => Path.Combine(_root, "uploaded.txt");

    public SignReleaseScriptTests()
    {
        Directory.CreateDirectory(Assets);
        foreach (var (name, i) in Packages.Select((n, i) => (n, i)))
        {
            var bytes = new byte[2 << 20];
            bytes[0] = (byte)(i + 1);
            File.WriteAllBytes(Path.Combine(Assets, name), bytes);
            File.WriteAllText(Path.Combine(Assets, name + ".sha256"), $"{Hash(name)}  {name}\n");
        }

        File.WriteAllText(Path.Combine(_root, "gh.ps1"), """
            $root = $PSScriptRoot
            if ($args[0] -eq 'release' -and $args[1] -eq 'view') {
                $names = Get-ChildItem "$root\assets" | ForEach-Object { @{ name = $_.Name } }
                @{ assets = @($names) } | ConvertTo-Json -Depth 3
            } elseif ($args[0] -eq 'release' -and $args[1] -eq 'download') {
                Copy-Item "$root\assets\$($args[6])" $args[8]
            } elseif ($args[0] -eq 'run' -and $args[1] -eq 'list') {
                Get-Content "$root\runs.json" -Raw
            } elseif ($args[0] -eq 'run' -and $args[1] -eq 'view') {
                Get-Content "$root\log-$($args[2]).txt"
            } elseif ($args[0] -eq 'release' -and $args[1] -eq 'upload') {
                if (Test-Path "$root\upload-fails") { exit 1 }
                $args | Out-File "$root\uploaded.txt"
            }
            exit 0
            """);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { /* temporary folder */ }
    }

    [Fact]
    public void ThePackagesTheWorkflowBuiltAreSignedAndUploaded()
    {
        if (!OperatingSystem.IsWindows()) return;
        Run(event_: "release", branch: "v9.9.9", logTag: "v9.9.9", Packages);

        var output = Sign();

        Assert.True(File.Exists(Uploaded), output);
        var uploaded = File.ReadAllText(Uploaded);
        Assert.All(Packages, name => Assert.Contains(name + ".sig2", uploaded));
    }

    [Theory]
    // A package swapped in the release after it was built: the log has the other two only.
    [InlineData("release", "v9.9.9", "v9.9.9", 2)]
    // Built by a run of another branch, or of another version.
    [InlineData("workflow_dispatch", "someones-branch", "v9.9.9", 3)]
    [InlineData("workflow_dispatch", "main", "v9.9.8", 3)]
    public void APackageNoRunOfThisVersionBuiltIsNotSigned(string event_, string branch, string logTag, int logged)
    {
        if (!OperatingSystem.IsWindows()) return;
        Run(event_, branch, logTag, Packages.Take(logged).ToArray());

        // Short deadline: with no run that counts it would wait a quarter of an hour.
        var output = Sign(patience: false);

        Assert.False(File.Exists(Uploaded), output);
        Assert.Contains("failed:", output);
    }

    [Fact]
    public void AnUploadThatFailsIsNotReportedAsDone()
    {
        if (!OperatingSystem.IsWindows()) return;
        Run("release", "v9.9.9", "v9.9.9", Packages);
        File.WriteAllText(Path.Combine(_root, "upload-fails"), "");

        var output = Sign();

        Assert.Contains("failed:", output);
        Assert.DoesNotContain("Firmas subidas", output);
    }

    private string Hash(string name) =>
        Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(Assets, name)))).ToLowerInvariant();

    /// <summary>One finished run of each workflow, with a log like GitHub's.</summary>
    private void Run(string event_, string branch, string logTag, string[] logged)
    {
        File.WriteAllText(Path.Combine(_root, "runs.json"),
            $$"""[{"databaseId":7,"headBranch":"{{branch}}","event":"{{event_}}","conclusion":"success"}]""");
        var lines = logged.Select(n => $"job\tstep\t2026-01-01T00:00:00.0000000Z {Hash(n)}  {n}")
            .Prepend($"job\tstep\t2026-01-01T00:00:00.0000000Z   TAG: {logTag}");
        File.WriteAllLines(Path.Combine(_root, "log-7.txt"), lines);
    }

    private string Sign(bool patience = true)
    {
        var signing = Path.Combine(LocalizationTests.RepoRoot(), "tools", "signing");
        // The waiting loop is timed by Get-Date: a stand-in that jumps ahead ends it at once.
        var hurry = patience ? "" :
            "$script:calls=0; function global:Get-Date { $script:calls++; " +
            "[datetime]::Now.AddHours($script:calls) }; function global:Start-Sleep {}; ";
        var command = $"$env:MCSL_SIGNING_DIR='{_root}\\key'; $env:PATH='{_root};' + $env:PATH; {hurry}" +
            $"try {{ & '{signing}\\new-key.ps1' -Passphrase '{Password}' | Out-Null; " +
            $"& '{signing}\\sign-release.ps1' -Tag v9.9.9 -Passphrase '{Password}' }} " +
            "catch { Write-Output \"failed: $_\" }";

        var info = new ProcessStartInfo("powershell.exe")
        {
            ArgumentList = { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", command },
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        using var process = Process.Start(info)!;
        var reading = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(90_000))
        {
            process.Kill(entireProcessTree: true);
            Assert.Fail("sign-release.ps1 did not finish");
        }
        return reading.Result + errors.Result;
    }
}
