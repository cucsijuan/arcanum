// SPDX-License-Identifier: AGPL-3.0-or-later
using Arcanum.Client;
using Arcanum.Net.Services;
using Arcanum.UI.Board;
using Godot;

namespace Arcanum.UI.Menu;

/// <summary>
/// Signing in with a provider: the code to type on a phone or computer where the game can't open a browser, and afterwards
/// the name there offered as the player's name (when it's another one).
/// </summary>
public static class AccountPrompt
{
    /// <summary>
    /// Shows a device sign-in's code until the sign-in ends (the caller frees the returned dialog); Cancel stops waiting.
    /// </summary>
    public static Control ShowCode(Control screen, SignInCode code, CancellationTokenSource cancel, SignInProvider provider = SignInProvider.Discord)
    {
        var page = code.Url.Replace("https://", "").Replace("http://", "");
        var content = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        content.AddThemeConstantOverride("separation", 8);
        // The page opened by the camera has the code filled in: the player only presses Continue there.
        var qr = new TextureRect
        {
            Texture = QrTexture($"{code.Url}?code={Uri.EscapeDataString(code.Code)}"),
            CustomMinimumSize = new Vector2(260, 260),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            // Scaled smoothly: the screen scale is rarely a whole number, and uneven modules don't scan.
            TextureFilter = CanvasItem.TextureFilterEnum.LinearWithMipmaps,
        };
        content.AddChild(qr);
        var shown = BoardStyle.MakeTitle(code.Code, 56);
        shown.HorizontalAlignment = HorizontalAlignment.Center;
        content.AddChild(shown);
        return MenuKit.Modal(screen, Loc.T($"Sign in with {Account.NameOf(provider)}"),
            Loc.T($"Scan this with your phone's camera, or open {page} on your phone or computer and type the code. The game " +
            $"continues by itself once you've signed in (the code lasts {code.Lasts.TotalMinutes:0} minutes)."), content,
            (Loc.T("Cancel"), cancel.Cancel));
    }

    /// <summary>A QR code of the text: dark modules on white, with its quiet zone, eight pixels per module, with mipmaps.</summary>
    private static ImageTexture QrTexture(string text)
    {
        const int Module = 8;
        using var generator = new QRCoder.QRCodeGenerator();
        using var data = generator.CreateQrCode(text, QRCoder.QRCodeGenerator.ECCLevel.M);
        var rows = data.ModuleMatrix;
        var image = Image.CreateEmpty(rows.Count * Module, rows.Count * Module, false, Image.Format.L8);
        image.Fill(Colors.White);
        for (int y = 0; y < rows.Count; y++)
        for (int x = 0; x < rows.Count; x++)
            if (rows[y][x]) image.FillRect(new Rect2I(x * Module, y * Module, Module, Module), Colors.Black);
        image.GenerateMipmaps();
        return ImageTexture.CreateFromImage(image);
    }

    /// <param name="used">After the provider's name became the player's.</param>
    public static void OfferName(Control screen, string? providerName, SignInProvider provider, Action? used = null)
    {
        if (providerName is not { Length: > 0 } name || !GodotObject.IsInstanceValid(screen)) return;
        if (name.Length > 32) name = name[..32];
        if (name == Settings.PlayerName) return;
        MenuKit.Modal(screen, Loc.T("Your name"), Loc.T($"Use your {Account.NameOf(provider)} name, {name}, as your name in Arcanum? You're {Settings.PlayerName} now; you can change it any time in Settings."), null,
            (Loc.T($"Keep {Settings.PlayerName}"), () => { }),
            (Loc.T($"Use {name}"), () =>
            {
                Settings.Current.PlayerNames[0] = name;
                Settings.Current.NameChosen = true;
                Settings.Save();
                used?.Invoke();
            }));
    }
}
