using System.Diagnostics;
using Launcher.Core;
using Xunit;

namespace Launcher.Core.Tests;

/// <summary>Detecting a running game by its executable, with a real process.</summary>
public sealed class RunningClientProbeTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("launcher-probe-").FullName;

    /// <summary>Removes the temporary directory.</summary>
    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void IsRunning_IsFalseForAMissingFile() =>
        Assert.False(RunningClientProbe.IsRunning(Path.Combine(_directory, "Main.exe")));

    [Fact]
    public void IsRunning_IsFalseWhileAnotherProgramReadsTheFile()
    {
        var path = Path.Combine(_directory, "Main.exe");
        File.WriteAllText(path, "the client");
        using var reader = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

        Assert.False(RunningClientProbe.IsRunning(path));
    }

    [Fact]
    public void IsRunning_FollowsTheProcess()
    {
        // macOS lets a running program be opened for writing; the launcher doesn't ship there.
        if (OperatingSystem.IsMacOS())
        {
            return;
        }

        var path = Path.Combine(_directory, "Main.exe");
        var windows = OperatingSystem.IsWindows();
        File.Copy(windows ? Path.Combine(Environment.SystemDirectory, "PING.EXE") : "/bin/sleep", path);
        Assert.False(RunningClientProbe.IsRunning(path));

        var start = new ProcessStartInfo(path, windows ? "-n 60 127.0.0.1" : "60") { UseShellExecute = false };
        using (var process = Process.Start(start)!)
        {
            Assert.True(RunningClientProbe.IsRunning(path));
            process.Kill();
            process.WaitForExit();
        }

        Assert.False(RunningClientProbe.IsRunning(path));
    }
}
