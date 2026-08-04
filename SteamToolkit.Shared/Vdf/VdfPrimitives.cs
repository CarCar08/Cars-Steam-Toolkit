using System.Text;

namespace SteamToolkit.Shared.Vdf;

/// <summary>
/// A byte range in the original source text. Recorded for every node so
/// <see cref="VdfWriter"/> can replace a single value in place without re-serialising the
/// whole document - essential for files like <c>localconfig.vdf</c>, which are megabytes of
/// settings we deliberately do not model.
/// </summary>
public readonly record struct SourceSpan(int Start, int Length)
{
    public int End => Start + Length;
    public static SourceSpan Empty => new(0, 0);
    public bool IsEmpty => Length == 0;
}

/// <summary>Raised when the source text is not valid VDF. Carries line/column for diagnostics.</summary>
public sealed class VdfParseException : Exception
{
    public int Position { get; }
    public int Line { get; }
    public int Column { get; }

    public VdfParseException(string message, int position, int line, int column)
        : base($"{message} (line {line}, column {column})")
    {
        Position = position;
        Line = line;
        Column = column;
    }
}

/// <summary>
/// A single VDF entry. Either a leaf (<see cref="Value"/> is non-null) or a container
/// (<see cref="Children"/> holds the nested entries).
/// <para>
/// Children are stored as an ordered <b>list</b>, not a dictionary. V1 used a dictionary keyed
/// by name, so genuinely repeated keys - which real Valve files contain - silently overwrote
/// one another and data was lost on parse.
/// </para>
/// </summary>
public sealed class VdfNode
{
    public VdfNode(string key)
    {
        Key = key;
    }

    public string Key { get; init; }

    /// <summary>Unescaped value for a leaf; <c>null</c> for a container.</summary>
    public string? Value { get; init; }

    /// <summary>
    /// A platform conditional attached to this entry, e.g. <c>$WINDOWS</c> from
    /// <c>"key" "value" [$WINDOWS]</c>. Preserved so round-tripping does not drop it.
    /// </summary>
    public string? Condition { get; init; }

    public List<VdfNode> Children { get; } = new();

    public bool IsLeaf => Value is not null;

    /// <summary>Span covering the whole entry, from the start of the key to the end of the value or closing brace.</summary>
    public SourceSpan Span { get; init; }

    /// <summary>For a leaf, the span of the raw value token including its surrounding quotes.</summary>
    public SourceSpan ValueSpan { get; init; }

    /// <summary>First child with this key, case-insensitively. <c>null</c> when absent.</summary>
    public VdfNode? Get(string key)
    {
        foreach (var child in Children)
        {
            if (string.Equals(child.Key, key, StringComparison.OrdinalIgnoreCase)) return child;
        }

        return null;
    }

    /// <summary>Every child with this key - the reason children are a list rather than a dictionary.</summary>
    public IEnumerable<VdfNode> GetAll(string key)
    {
        foreach (var child in Children)
        {
            if (string.Equals(child.Key, key, StringComparison.OrdinalIgnoreCase)) yield return child;
        }
    }

    /// <summary>Value of the first child with this key, or <c>null</c> if absent or a container.</summary>
    public string? GetString(string key) => Get(key)?.Value;

    /// <summary>Walks a chain of keys, returning <c>null</c> as soon as any step is missing.</summary>
    public VdfNode? Find(params string[] path)
    {
        var current = this;
        foreach (var key in path)
        {
            current = current.Get(key);
            if (current is null) return null;
        }

        return current;
    }

    public long GetInt64(string key, long fallback = 0) =>
        long.TryParse(GetString(key), out var parsed) ? parsed : fallback;

    public override string ToString() => IsLeaf ? $"\"{Key}\" \"{Value}\"" : $"\"{Key}\" {{ {Children.Count} }}";
}

/// <summary>
/// A parsed document plus the exact source text it came from. Keeping the source is what makes
/// surgical edits possible - see <see cref="VdfWriter"/>.
/// </summary>
public sealed class VdfDocument
{
    public VdfDocument(string sourceText, IReadOnlyList<VdfNode> roots)
    {
        SourceText = sourceText;
        Roots = roots;
    }

    public string SourceText { get; }

    /// <summary>
    /// All top-level entries. V1 parsed only the first and silently discarded the rest;
    /// multi-root VDF files are legal and Valve ships them.
    /// </summary>
    public IReadOnlyList<VdfNode> Roots { get; }

    public VdfNode? Root => Roots.Count > 0 ? Roots[0] : null;

    /// <summary>Walks a key path from the first root that matches the first key.</summary>
    public VdfNode? Find(params string[] path)
    {
        if (path.Length == 0) return Root;

        foreach (var root in Roots)
        {
            if (!string.Equals(root.Key, path[0], StringComparison.OrdinalIgnoreCase)) continue;

            var found = path.Length == 1 ? root : root.Find(path[1..]);
            if (found is not null) return found;
        }

        return null;
    }

    /// <summary>Unescapes a raw VDF string body (the text between the quotes).</summary>
    public static string Unescape(string raw)
    {
        if (!raw.Contains('\\', StringComparison.Ordinal)) return raw;

        var sb = new StringBuilder(raw.Length);
        for (var i = 0; i < raw.Length; i++)
        {
            if (raw[i] != '\\' || i + 1 >= raw.Length)
            {
                sb.Append(raw[i]);
                continue;
            }

            i++;
            switch (raw[i])
            {
                case 'n': sb.Append('\n'); break;
                case 't': sb.Append('\t'); break;
                case 'r': sb.Append('\r'); break;
                case '\\': sb.Append('\\'); break;
                case '"': sb.Append('"'); break;
                default:
                    // Valve keeps the backslash for sequences it does not recognise; matching
                    // that preserves round-trip fidelity for odd paths.
                    sb.Append('\\').Append(raw[i]);
                    break;
            }
        }

        return sb.ToString();
    }

    /// <summary>Escapes a value for writing back into a quoted VDF string.</summary>
    public static string Escape(string value)
    {
        var sb = new StringBuilder(value.Length + 8);
        foreach (var c in value)
        {
            switch (c)
            {
                case '\\': sb.Append(@"\\"); break;
                case '"': sb.Append("\\\""); break;
                case '\n': sb.Append(@"\n"); break;
                case '\t': sb.Append(@"\t"); break;
                case '\r': sb.Append(@"\r"); break;
                default: sb.Append(c); break;
            }
        }

        return sb.ToString();
    }
}
