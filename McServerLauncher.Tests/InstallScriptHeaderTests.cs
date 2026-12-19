using System.Diagnostics;
using McServerLauncher.Models;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>The server's name, as the Windows script really prints it.</summary>
public class InstallScriptHeaderTests
{
    [Theory]
    [InlineData("Wow! Survival!")]
    [InlineData("a !PATH! b")]
    [InlineData("x^!y ^ 100% & more | <b>")]
    [InlineData("Plain server (2)")]
    public void TheNameIsPrintedAsWritten(string name)
    {
        if (!OperatingSystem.IsWindows()) return;

        var folder = Directory.CreateTempSubdirectory("mcsl-bat-").FullName;
        try
        {
            var script = InstallScriptBuilder
                .Build(name, ServerType.Fabric, "1.21.1", new DateTime(2026, 9, 17, 18, 45, 0))
                .Single(f => f.Name == InstallScriptBuilder.WindowsName);
            var path = Path.Combine(folder, script.Name);
            File.WriteAllText(path, script.Text.ReplaceLineEndings("\r\n"));

            // No mods folder beside it: it prints the header, says so and stops.
            var info = new ProcessStartInfo("cmd.exe", $"/d /c \"{path}\"")
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using var process = Process.Start(info)!;
            process.StandardInput.Close();
            var output = process.StandardOutput.ReadToEnd();
            Assert.True(process.WaitForExit(20_000));

            Assert.Contains(name, output);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }
}
