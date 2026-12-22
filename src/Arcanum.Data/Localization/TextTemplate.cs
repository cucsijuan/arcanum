// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Runtime.CompilerServices;
using System.Text;

namespace Arcanum.Data.Localization;

/// <summary>
/// An interpolated text kept apart from its values, so it can be looked up in a catalog: $"Won {rate:P1} of {games}" is
/// the template "Won {0:P1} of {1}" and its two values. A translation may put them in another order or format.
/// The compiler builds it from an interpolated string given to <see cref="Loc"/>.
/// </summary>
[InterpolatedStringHandler]
public sealed class TextTemplate
{
    private readonly StringBuilder _template;
    private readonly List<object?> _values;

    public TextTemplate(int literalLength, int formattedCount)
    {
        _template = new StringBuilder(literalLength + formattedCount * 4);
        _values = new List<object?>(formattedCount);
    }

    public string Template => _template.ToString();
    public object?[] Values => _values.ToArray();

    public void AppendLiteral(string text) => _template.Append(text.Replace("{", "{{").Replace("}", "}}"));

    public void AppendFormatted<T>(T value) => Append(value, 0, null);
    public void AppendFormatted<T>(T value, string? format) => Append(value, 0, format);
    public void AppendFormatted<T>(T value, int alignment) => Append(value, alignment, null);
    public void AppendFormatted<T>(T value, int alignment, string? format) => Append(value, alignment, format);

    private void Append(object? value, int alignment, string? format)
    {
        _template.Append('{').Append(_values.Count);
        if (alignment != 0) _template.Append(',').Append(alignment);
        if (format is not null) _template.Append(':').Append(format);
        _template.Append('}');
        _values.Add(value);
    }
}
