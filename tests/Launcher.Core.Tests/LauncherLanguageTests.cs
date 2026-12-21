using Launcher.Core;
using Xunit;

namespace Launcher.Core.Tests;

/// <summary>Which language the launcher starts in, switches to, and keeps.</summary>
public class LauncherLanguageTests
{
    [Theory]
    [InlineData(null, "vi")]
    [InlineData("", "vi")]
    [InlineData("de", "vi")]
    [InlineData("vi", "vi")]
    [InlineData("EN", "en")]
    public void Normalize_GivesAKnownLanguage_AndVietnameseByDefault(string? stored, string expected)
    {
        Assert.Equal(expected, LauncherLanguage.Normalize(stored));
    }

    [Theory]
    [InlineData("vi", "en")]
    [InlineData("en", "vi")]
    [InlineData(null, "en")]
    public void Other_IsTheLanguageTheButtonSwitchesTo(string? current, string expected)
    {
        Assert.Equal(expected, LauncherLanguage.Other(current));
    }

    [Fact]
    public void WithLanguage_IsSaved_AndKeepsTheLinuxSettings()
    {
        var directory = Directory.CreateTempSubdirectory().FullName;
        try
        {
            new LinuxLaunchConfig { Mode = ClientMode.Native, WinePrefix = "/prefix" }.Save(directory);

            LinuxLaunchConfig.Load(directory).WithLanguage("en").Save(directory);

            var loaded = LinuxLaunchConfig.Load(directory);
            Assert.Equal("en", loaded.Language);
            Assert.Equal(ClientMode.Native, loaded.Mode);
            Assert.Equal("/prefix", loaded.WinePrefix);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
