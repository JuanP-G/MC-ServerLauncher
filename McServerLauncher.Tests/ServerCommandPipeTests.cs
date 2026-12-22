using System.Diagnostics;
using System.Text;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>What a server is told through its input, against a real process that echoes it back.</summary>
public class ServerCommandPipeTests
{
    /// <summary>A process that prints every line it reads, until its input closes.</summary>
    private static Process Echo()
    {
        var info = OperatingSystem.IsWindows()
            ? new ProcessStartInfo("findstr", "\"^\"")
            : new ProcessStartInfo("cat");
        info.UseShellExecute = false;
        info.CreateNoWindow = true;
        info.RedirectStandardInput = true;
        info.RedirectStandardOutput = true;
        info.StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        return Process.Start(info)!;
    }

    [Fact]
    public async Task LinesArriveInOrderAndABreakNeverMakesASecondCommand()
    {
        using var process = Echo();
        var pipe = new ServerCommandPipe(process);

        pipe.Send("say hello\nop mallory");
        pipe.Send("list");
        await pipe.WriteAsync("stop").WaitAsync(TimeSpan.FromSeconds(10));
        process.StandardInput.Close();

        var output = await process.StandardOutput.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(["say hello op mallory", "list", "stop"],
            output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.TrimEnd('\r')));
    }

    [Fact]
    public void AClosedPipeDropsACommandAndRefusesToPromiseOne()
    {
        using var process = Echo();
        var pipe = new ServerCommandPipe(process);

        pipe.Close();
        pipe.Send("list");

        Assert.Throws<InvalidOperationException>(() => { _ = pipe.WriteAsync("stop"); });
        process.StandardInput.Close();
        Assert.Equal("", process.StandardOutput.ReadToEnd());
    }
}
