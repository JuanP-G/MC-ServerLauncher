using System.Text;
using McServerLauncher.Services;

namespace McServerLauncher.Tests;

/// <summary>
/// <c>tools/signing/sign-package.ps1</c> refuses to sign a file that begins like one of the messages the
/// app verifies. That refusal is only complete while every such message begins with the same prefix.
/// </summary>
public class SigningGuardTests
{
    private const string Prefix = "mcsl-";

    [Fact]
    public void EverySignedMessageBeginsWithThePrefixTheScriptRefuses()
    {
        Assert.StartsWith(Prefix, Encoding.UTF8.GetString(UpdateSignature.SignedMessage("1.0.0", "a.exe", "00")));
        Assert.StartsWith(Prefix, Encoding.UTF8.GetString(UpdateSignature.NewsMessage("00")));

        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "McServerLauncher.sln")))
            folder = folder.Parent;
        Assert.NotNull(folder);
        var script = File.ReadAllText(Path.Combine(folder.FullName, "tools", "signing", "sign-package.ps1"));
        Assert.Contains($"-eq \"{Prefix}\"", script);
    }
}
