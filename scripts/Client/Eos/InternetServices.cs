// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Net.Services;

namespace Arcanum.Client.Eos;

/// <summary>The internet service this build can use, if any (it needs the online services SDK and the product's keys).</summary>
public static class InternetServices
{
    public static IOnlineServices? Create(string version, Action<string> log)
    {
#if ARCANUM_EOS
        // The SDK's library exists only for desktop systems; elsewhere (a console) the build has no internet lobbies,
        // and the career's identity comes from the services' web interface instead.
        // ARCANUM_WEB_IDENTITY=1 (testing): a computer signs in as a console does, through the web interface only.
        if (Godot.OS.GetName() is not ("Windows" or "macOS" or "Linux") || Godot.OS.GetEnvironment("ARCANUM_WEB_IDENTITY") == "1") return null;
        if (EosKeys.Current is not { } keys) return null;
        var eos = new EosOnlineServices(keys, version, Account.CredentialAsync);
        eos.Log += log;
        return eos;
#else
        return null;
#endif
    }
}
