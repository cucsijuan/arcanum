// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Arcanum.Client;

/// <summary>
/// On Linux, .NET does its cryptography (hashes, HTTPS) with the system's OpenSSL, and it knows only versions 3, 1.1 and
/// 1.0: on a system that has only a newer one it stops the game at once. The Linux build carries OpenSSL 3 next to its
/// libraries (tools/linux_openssl.sh); when the system has none of the versions .NET knows, these are loaded before any
/// other code of the game runs, so that .NET's own loading finds them already there.
/// </summary>
internal static class OpenSslLoader
{
    /// <summary>The names .NET 8 tries, in its order.</summary>
    private static readonly string[] Known = { "libssl.so.3", "libssl.so.1.1", "libssl.so.1.0.2", "libssl.so.1.0.0", "libssl.so.10" };

    /// <summary>Certificate bundles of the usual systems, for when the carried OpenSSL's own (Red Hat's) isn't there.</summary>
    private static readonly string[] Bundles =
    {
        "/etc/ssl/certs/ca-certificates.crt", "/etc/pki/ca-trust/extracted/pem/tls-ca-bundle.pem", "/etc/ssl/ca-bundle.pem",
        "/etc/ssl/cert.pem", "/etc/pki/tls/cacert.pem",
    };

    [ModuleInitializer]
    [SuppressMessage("Usage", "CA2255", Justification = "Has to run before any code of the game touches cryptography.")]
    internal static void Load()
    {
        if (!OperatingSystem.IsLinux() || Environment.GetEnvironmentVariable("DOTNET_OPENSSL_VERSION_OVERRIDE") is { Length: > 0 }) return;
        foreach (var name in Known)
            if (NativeLibrary.TryLoad(name, out var system))
            {
                NativeLibrary.Free(system);
                return;
            }
        var folder = Folders().FirstOrDefault(f => File.Exists(Path.Combine(f, "libssl.so.3")) && File.Exists(Path.Combine(f, "libcrypto.so.3")));
        if (folder is null)
        {
            Console.Error.WriteLine("This system has no OpenSSL 3 or 1.1, and the game's own copy isn't next to it.");
            return;
        }
        // libssl needs libcrypto: loaded first, it's found by its name.
        if (!NativeLibrary.TryLoad(Path.Combine(folder, "libcrypto.so.3"), out _) || !NativeLibrary.TryLoad(Path.Combine(folder, "libssl.so.3"), out _))
        {
            Console.Error.WriteLine($"The game's own OpenSSL 3 in {folder} couldn't be loaded.");
            return;
        }
        // It looks for trusted certificates where Red Hat systems keep them; elsewhere it's told where they are.
        if (Environment.GetEnvironmentVariable("SSL_CERT_FILE") is not { Length: > 0 } && Environment.GetEnvironmentVariable("SSL_CERT_DIR") is not { Length: > 0 }
            && !File.Exists("/etc/pki/tls/cert.pem") && Bundles.FirstOrDefault(File.Exists) is { } bundle)
            SetEnvironment("SSL_CERT_FILE", bundle);
        Console.WriteLine($"No OpenSSL 3 or 1.1 on this system: using the game's own, from {folder}.");
    }

    /// <summary>Where the exported game's libraries may be: its assembly's folder, or the data folder next to the executable.</summary>
    private static IEnumerable<string> Folders()
    {
        if (Path.GetDirectoryName(typeof(OpenSslLoader).Assembly.Location) is { Length: > 0 } assembly) yield return assembly;
        if (AppContext.BaseDirectory is { Length: > 0 } baseDirectory) yield return baseDirectory;
        if (Path.GetDirectoryName(Environment.ProcessPath) is { Length: > 0 } executable)
            yield return Path.Combine(executable, $"data_{Path.GetFileNameWithoutExtension(Environment.ProcessPath)}_linuxbsd_x86_64");
    }

    /// <summary>Sets a variable in the process's own environment, where native code (OpenSSL) reads it.</summary>
    private static void SetEnvironment(string name, string value)
    {
        setenv(name, value, 1);
        Environment.SetEnvironmentVariable(name, value);
    }

    [DllImport("libc", CharSet = CharSet.Ansi)]
    private static extern int setenv(string name, string value, int overwrite);
}
