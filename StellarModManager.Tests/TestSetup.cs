using System.IO;
using System.Runtime.CompilerServices;
using StellarModManager.Services;

namespace StellarModManager.Tests;

internal static class TestSetup
{
    /// <summary>Keeps test runs out of the real %LOCALAPPDATA%\StellarModManager folder.</summary>
    [ModuleInitializer]
    internal static void RedirectAppLog() =>
        AppLog.LogPath = Path.Combine(Path.GetTempPath(), "SMM tests", "manager.log");
}
