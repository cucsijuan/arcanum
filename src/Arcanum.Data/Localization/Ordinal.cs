// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Arcanum.Data.Localization;

/// <summary>A place in an order, as a value of a text: "8th" in English; a translation that writes it another way asks for the bare number with {0:n}.</summary>
public readonly record struct Ordinal(int Number) : IFormattable
{
    public override string ToString() => Career.CareerRules.Ordinal(Number);
    public string ToString(string? format, IFormatProvider? provider) => format == "n" ? Number.ToString(provider) : ToString();
}
