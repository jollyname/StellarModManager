using System;
using System.IO;
using StellarModManager.Models;
using StellarModManager.Services;
using Xunit;

namespace StellarModManager.Tests;

public class SettingsServiceTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("smm-settings-").FullName;
    private string GameProfile => Path.Combine(_folder, "settings.json");
    private string AppSettings => Path.Combine(_folder, "appsettings.json");
    private SettingsService Service => new(GameProfile, AppSettings);

    [Fact]
    public void CorruptAppSettings_FallBackToDefaults_AndKeepACopy()
    {
        File.WriteAllText(AppSettings, "{ \"Theme\": \"Purple\", ");
        var settings = Service.LoadAppSettings();
        Assert.Equal("Purple", settings.Theme);
        Assert.True(File.Exists(AppSettings + ".corrupt"));
    }

    [Fact]
    public void CorruptGameProfile_IsTreatedAsNoGameSelected()
    {
        File.WriteAllText(GameProfile, "not json");
        Assert.Null(Service.LoadGameProfile());
    }

    [Fact]
    public void EmptyGamePath_IsTreatedAsNoGameSelected()
    {
        File.WriteAllText(GameProfile, "{\"GamePath\":null}");
        Assert.Null(Service.LoadGameProfile());
    }

    [Fact]
    public void Settings_RoundTrip()
    {
        Service.SaveAppSettings(new AppSettings { Theme = "Ocean", HideMelonLoaderConsole = false });
        Service.SaveGameProfile(new GameProfile { GamePath = @"C:\Games\Stellar Drive" });
        Assert.Equal("Ocean", Service.LoadAppSettings().Theme);
        Assert.False(Service.LoadAppSettings().HideMelonLoaderConsole);
        Assert.Equal(@"C:\Games\Stellar Drive", Service.LoadGameProfile()!.GamePath);
        Assert.Empty(Directory.GetFiles(_folder, "*.tmp"));
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);
}

public class MelonLoaderConfigTests
{
    [Theory]
    [InlineData("[console]\nhide_warnings = false\nhide_console = false\n", false)]
    [InlineData("[console]\r\nhide_console = true\r\n", true)]
    [InlineData("console.hide_console = true\n", true)]
    [InlineData("[loader]\ndebug_mode = false\n", null)]
    [InlineData("this is = = not toml", null)]
    public void ReadConsoleHidden(string text, bool? expected)
    {
        using var game = new TestGame();
        game.Write("UserData/Loader.cfg", text);
        Assert.Equal(expected, MelonLoaderConfig.ReadConsoleHidden(game.Path));
    }

    [Fact]
    public void ReadConsoleHidden_IsNullWithoutLoaderCfg()
    {
        using var game = new TestGame();
        Assert.Null(MelonLoaderConfig.ReadConsoleHidden(game.Path));
    }

    [Fact]
    public void ReadingDoesNotChangeTheFile()
    {
        using var game = new TestGame();
        game.Write("UserData/Loader.cfg", "[console]\nhide_console = false\n");
        var before = File.GetLastWriteTimeUtc(game["UserData/Loader.cfg"]);
        MelonLoaderConfig.ReadConsoleHidden(game.Path);
        Assert.Equal(before, File.GetLastWriteTimeUtc(game["UserData/Loader.cfg"]));
        Assert.Equal("[console]\nhide_console = false\n", File.ReadAllText(game["UserData/Loader.cfg"]));
    }
}

public class GameLocatorTests
{
    [Fact]
    public void FindGameFolder_FromTheGameFolder()
    {
        using var game = new TestGame();
        Assert.Equal(game.Path, GameLocatorService.FindGameFolder(game.Path));
        Assert.Equal(game.Path, GameLocatorService.FindGameFolder(game.Path + Path.DirectorySeparatorChar));
    }

    [Fact]
    public void FindGameFolder_FromASubfolder()
    {
        using var game = new TestGame();
        Directory.CreateDirectory(game["Mods/Sub"]);
        Assert.Equal(game.Path, GameLocatorService.FindGameFolder(game["Mods/Sub"]));
        Assert.Equal(game.Path, GameLocatorService.FindGameFolder(game["StellarDrive_Data"]));
    }

    [Fact]
    public void FindGameFolder_FromTheLibraryFolderHoldingOneGame()
    {
        using var game = new TestGame();
        var parent = Path.GetDirectoryName(game.Path)!;
        var library = Directory.CreateTempSubdirectory("smm-library-").FullName;
        try
        {
            var inside = Path.Combine(library, "StellarDrive Demo");
            Directory.CreateDirectory(inside);
            TestGame.WriteX64Executable(Path.Combine(inside, "StellarDrive.exe"));
            Assert.Equal(inside, GameLocatorService.FindGameFolder(library));

            var second = Path.Combine(library, "StellarDrive");
            Directory.CreateDirectory(second);
            TestGame.WriteX64Executable(Path.Combine(second, "StellarDrive.exe"));
            Assert.Null(GameLocatorService.FindGameFolder(library)); // ambiguous: let the user choose
        }
        finally
        {
            Directory.Delete(library, recursive: true);
        }
        Assert.True(Directory.Exists(parent));
    }

    [Fact]
    public void FindGameFolder_NothingThere()
    {
        var empty = Directory.CreateTempSubdirectory("smm-empty-").FullName;
        try
        {
            Assert.Null(GameLocatorService.FindGameFolder(empty));
            Assert.Null(GameLocatorService.FindGameFolder("relative"));
            Assert.Null(GameLocatorService.FindGameFolder(null));
        }
        finally
        {
            Directory.Delete(empty);
        }
    }

    [Theory]
    [InlineData("winhttp.dll", "WINEDLLOVERRIDES=\"winhttp=n,b\" %command%")]
    [InlineData("version.dll", "WINEDLLOVERRIDES=\"version=n,b\" %command%")]
    [InlineData(null, "WINEDLLOVERRIDES=\"winhttp=n,b\" %command%")]
    public void WineOverride_NamesTheInstalledProxy(string? proxy, string expected) =>
        Assert.Equal(expected, GameLaunchService.FormatWineOverride(proxy));
}
