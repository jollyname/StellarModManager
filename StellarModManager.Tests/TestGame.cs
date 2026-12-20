using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;

namespace StellarModManager.Tests;

/// <summary>
/// A disposable StellarDrive-like game folder. The path contains spaces and non-ASCII characters on purpose.
/// Proxy DLLs are placeholder bytes: detection only checks that they exist.
/// </summary>
internal sealed class TestGame : IDisposable
{
    internal string Path { get; }

    internal TestGame(bool withExecutable = true, bool mono = true)
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "SMM tests", $"Stellar Drive ünïcode {Guid.NewGuid():N}");
        Directory.CreateDirectory(Path);
        if (withExecutable)
        {
            WriteX64Executable(System.IO.Path.Combine(Path, "StellarDrive.exe"));
            Directory.CreateDirectory(System.IO.Path.Combine(Path, "StellarDrive_Data"));
        }
        if (mono)
            Directory.CreateDirectory(System.IO.Path.Combine(Path, "MonoBleedingEdge"));
    }

    internal string this[string relative] => System.IO.Path.Combine([Path, .. relative.Split('/')]);

    internal void Write(string relative, string text = "placeholder")
    {
        var path = this[relative];
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    /// <summary>Lays out MelonLoader 0.6/0.7 files: net35 + net6 cores, the Mono support module and a proxy DLL.</summary>
    internal void InstallMelonLoader(Version version, string? proxy = "winhttp.dll") =>
        WriteMelonLoader(Path, version, proxy);

    internal static void WriteMelonLoader(string root, Version version, string? proxy)
    {
        WriteAssembly(System.IO.Path.Combine(root, "MelonLoader", "net35", "MelonLoader.dll"), "MelonLoader", version);
        WriteAssembly(System.IO.Path.Combine(root, "MelonLoader", "net6", "MelonLoader.dll"), "MelonLoader", version);
        WriteAssembly(System.IO.Path.Combine(root, "MelonLoader", "Dependencies", "SupportModules", "Mono.dll"), "Mono", version);
        File.WriteAllText(System.IO.Path.Combine(root, "MelonLoader", "Documentation", "README.md")
            .Also(p => Directory.CreateDirectory(System.IO.Path.GetDirectoryName(p)!)), "docs");
        if (proxy != null)
            File.WriteAllBytes(System.IO.Path.Combine(root, proxy), [0x4D, 0x5A, 1, 2, 3]);
    }

    /// <summary>Builds a MelonLoader release zip like LavaGang's: proxy at the root, MelonLoader folder beside it.</summary>
    internal static byte[] BuildReleaseZip(Version version, string proxy = "winhttp.dll", bool includeCore = true)
    {
        var staging = Directory.CreateTempSubdirectory("smm-zip-").FullName;
        try
        {
            WriteMelonLoader(staging, version, proxy);
            if (!includeCore)
            {
                File.Delete(System.IO.Path.Combine(staging, "MelonLoader", "net35", "MelonLoader.dll"));
                File.Delete(System.IO.Path.Combine(staging, "MelonLoader", "net6", "MelonLoader.dll"));
            }
            var zip = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"smm-{Guid.NewGuid():N}.zip");
            ZipFile.CreateFromDirectory(staging, zip);
            var bytes = File.ReadAllBytes(zip);
            File.Delete(zip);
            return bytes;
        }
        finally
        {
            Directory.Delete(staging, recursive: true);
        }
    }

    internal static void WriteAssembly(string path, string name, Version version)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        var builder = new PersistedAssemblyBuilder(new AssemblyName(name) { Version = version }, typeof(object).Assembly);
        var module = builder.DefineDynamicModule(name);
        module.DefineType($"{name}.Marker", TypeAttributes.Public | TypeAttributes.Class).CreateType();
        builder.Save(path);
    }

    /// <summary>A minimal PE header saying the image is x64, enough for the installer's architecture check.</summary>
    internal static void WriteX64Executable(string path) => WritePe(path, 0x8664);

    internal static void WritePe(string path, ushort machine)
    {
        var bytes = new byte[512];
        bytes[0] = (byte)'M';
        bytes[1] = (byte)'Z';
        BitConverter.GetBytes(0x80).CopyTo(bytes, 0x3C);
        "PE\0\0"u8.ToArray().CopyTo(bytes, 0x80);
        BitConverter.GetBytes(machine).CopyTo(bytes, 0x84);
        File.WriteAllBytes(path, bytes);
    }

    internal string Hash(string relative) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(this[relative])));

    public void Dispose()
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(Path, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

internal static class FluentExtensions
{
    internal static T Also<T>(this T value, Action<T> action)
    {
        action(value);
        return value;
    }
}
