// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Client;

/// <summary>What linking a sign-in provider to the player's online identity did.</summary>
public enum LinkOutcome
{
    /// <summary>The provider's account is linked now: signing in with it reaches the same player.</summary>
    Linked,
    /// <summary>It was already linked to this player.</summary>
    AlreadyLinked,
    /// <summary>That account already has its own player (another profile): it can't be linked (accounts are never merged).</summary>
    OtherProfile,
}

/// <summary>
/// Linking sign-in providers to the player's online identity (one identity, any number of providers). Only where the
/// online services' library runs (computers): elsewhere the game can sign in, but not link.
/// </summary>
public interface IAccountLinks
{
    /// <summary>The providers linked to the signed-in player (signs in first if needed).</summary>
    Task<IReadOnlyList<SignInProvider>> LinkedAsync(string displayName, CancellationToken cancel = default);

    /// <summary>Links the account behind <paramref name="token"/> (that provider's credential) to the signed-in player.</summary>
    Task<LinkOutcome> LinkAsync(SignInProvider provider, string token);

    /// <summary>
    /// Unlinks the provider's account from the player: the online services only unlink an account that has just signed in,
    /// so it signs in with <paramref name="token"/> first. Then <paramref name="forget"/> drops it from this device and
    /// the player signs in again with a provider still linked.
    /// </summary>
    Task UnlinkAsync(SignInProvider provider, string token, Action forget);

    /// <summary>Whether the account behind <paramref name="token"/> already has a player (without making one).</summary>
    Task<bool> HasPlayerAsync(SignInProvider provider, string token);
}

/// <summary>Linked providers without the online services, for screenshots of the settings (ARCANUM_FAKE_LINKS).</summary>
internal sealed class FakeAccountLinks(List<SignInProvider> linked) : IAccountLinks
{
    private static FakeAccountLinks? _made;

    public static FakeAccountLinks For(string providers) => _made ??= new FakeAccountLinks(providers.Split(',')
        .Select(p => Enum.TryParse<SignInProvider>(p.Trim(), true, out var provider) ? provider : (SignInProvider?)null)
        .OfType<SignInProvider>().Distinct().ToList());

    public Task<IReadOnlyList<SignInProvider>> LinkedAsync(string displayName, CancellationToken cancel = default) =>
        Task.FromResult<IReadOnlyList<SignInProvider>>(linked.ToList());

    public Task<LinkOutcome> LinkAsync(SignInProvider provider, string token)
    {
        if (linked.Contains(provider)) return Task.FromResult(LinkOutcome.AlreadyLinked);
        linked.Add(provider);
        return Task.FromResult(LinkOutcome.Linked);
    }

    public Task UnlinkAsync(SignInProvider provider, string token, Action forget)
    {
        linked.Remove(provider);
        forget();
        return Task.CompletedTask;
    }

    public Task<bool> HasPlayerAsync(SignInProvider provider, string token) => Task.FromResult(linked.Contains(provider));
}
