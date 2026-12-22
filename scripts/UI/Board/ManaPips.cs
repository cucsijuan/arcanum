// SPDX-License-Identifier: AGPL-3.0-or-later
using Godot;

namespace Arcanum.UI.Board;

/// <summary>The classic game's mana symbols as the round badges of a cost.</summary>
public static class ManaPips
{
    /// <summary>Color for a mana symbol badge, as in the hand cost pips.</summary>
    public static (Color Bg, Color Fg) Colors(char symbol) => symbol switch
    {
        'W' => (new Color("f8f3d8"), new Color("222")),
        'U' => (new Color("4ea4e6"), new Color("fff")),
        'B' => (new Color("8a8090"), new Color("fff")),
        'R' => (new Color("e8573e"), new Color("fff")),
        'G' => (new Color("2fa45a"), new Color("fff")),
        _ => (new Color("c9c6c0"), new Color("222")),
    };

    /// <summary>The badge of one symbol ("2", "G", ...).</summary>
    public static CostPip Pip(string symbol)
    {
        var (bg, fg) = Colors(symbol.Length == 1 ? symbol[0] : '0');
        return new CostPip(symbol, bg, fg);
    }

    /// <summary>The badges of a cost, e.g. "{1}{G}" → (1)(G).</summary>
    public static IReadOnlyList<CostPip> Of(string? cost) => Symbols(cost).Select(Pip).ToArray();

    /// <summary>A row of badges for a cost.</summary>
    public static HBoxContainer Row(string cost, float diameter = 22, int fontSize = 13)
    {
        var row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        row.AddThemeConstantOverride("separation", 3);
        foreach (var pip in Of(cost)) row.AddChild(BoardStyle.MakePip(pip, diameter, fontSize));
        return row;
    }

    /// <summary>Splits "{2}{B}{B}" into ["2", "B", "B"].</summary>
    public static IEnumerable<string> Symbols(string? cost)
    {
        if (string.IsNullOrEmpty(cost) || cost == "{0}") yield break;
        int i = 0;
        while ((i = cost.IndexOf('{', i)) >= 0)
        {
            int close = cost.IndexOf('}', i);
            if (close < 0) yield break;
            yield return cost.Substring(i + 1, close - i - 1);
            i = close + 1;
        }
    }
}
