using System.Text;
using SteamToolkit.Shared.Diagnostics;

namespace SteamToolkit.Shared.Vdf;

/// <summary>
/// Edits VDF text by replacing exact byte ranges rather than re-serialising the document.
/// <para>
/// This is a deliberate safety decision. <c>localconfig.vdf</c> is 1-5 MB of per-game
/// settings, controller bindings and download state that this app does not model. A
/// parse-and-rewrite round trip would risk mangling any construct the parser handles
/// imperfectly; a splice physically cannot touch a byte outside the range being replaced.
/// </para>
/// </summary>
public static class VdfWriter
{
    /// <summary>Replaces the value of an existing leaf, returning the full updated text.</summary>
    public static string SpliceValue(VdfDocument document, VdfNode leaf, string newValue)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(leaf);

        if (!leaf.IsLeaf)
        {
            throw new ArgumentException($"'{leaf.Key}' is a block, not a value.", nameof(leaf));
        }

        if (leaf.ValueSpan.IsEmpty)
        {
            throw new ArgumentException($"'{leaf.Key}' has no recorded source span to replace.", nameof(leaf));
        }

        var text = document.SourceText;
        var replacement = $"\"{VdfDocument.Escape(newValue)}\"";

        return string.Concat(
            text.AsSpan(0, leaf.ValueSpan.Start),
            replacement,
            text.AsSpan(leaf.ValueSpan.End));
    }

    /// <summary>
    /// Sets a value at a key path, splicing when the key exists and inserting a new entry into
    /// the parent block when it does not. Fails rather than guessing when the parent block is
    /// missing - creating intermediate blocks in a file Steam owns is not a risk worth taking.
    /// </summary>
    public static OpResult<string> SetValue(VdfDocument document, string[] path, string newValue)
    {
        ArgumentNullException.ThrowIfNull(document);

        if (path is not { Length: > 0 })
        {
            return OpResult<string>.Failure("A key path is required.");
        }

        var existing = document.Find(path);
        if (existing is { IsLeaf: true })
        {
            return OpResult<string>.Success(SpliceValue(document, existing, newValue), $"Updated '{path[^1]}'.");
        }

        if (existing is not null)
        {
            return OpResult<string>.Failure($"'{path[^1]}' is a block, not a value.");
        }

        if (path.Length == 1)
        {
            return OpResult<string>.Failure($"'{path[0]}' does not exist at the document root.");
        }

        var parent = document.Find(path[..^1]);
        if (parent is null)
        {
            return OpResult<string>.Failure($"Parent block '{string.Join("/", path[..^1])}' was not found.");
        }

        if (parent.IsLeaf)
        {
            return OpResult<string>.Failure($"'{parent.Key}' is a value, so '{path[^1]}' cannot be added to it.");
        }

        return OpResult<string>.Success(InsertLeaf(document, parent, path[^1], newValue), $"Added '{path[^1]}'.");
    }

    /// <summary>
    /// Inserts <c>"key" "value"</c> as the last entry of <paramref name="parent"/>, matching the
    /// surrounding indentation and line endings so the file stays visually consistent.
    /// </summary>
    private static string InsertLeaf(VdfDocument document, VdfNode parent, string key, string value)
    {
        var text = document.SourceText;
        var newline = DetectNewline(text);
        var indent = DetectChildIndent(text, parent);

        int insertAt;
        if (parent.Children.Count > 0)
        {
            insertAt = parent.Children[^1].Span.End;
        }
        else
        {
            // Empty block: insert immediately after the opening brace.
            var brace = text.IndexOf('{', parent.Span.Start);
            if (brace < 0 || brace >= parent.Span.End)
            {
                throw new InvalidOperationException($"Could not locate the opening brace of '{parent.Key}'.");
            }

            insertAt = brace + 1;
        }

        var entry = $"{newline}{indent}\"{VdfDocument.Escape(key)}\"\t\t\"{VdfDocument.Escape(value)}\"";

        return string.Concat(text.AsSpan(0, insertAt), entry, text.AsSpan(insertAt));
    }

    private static string DetectNewline(string text)
    {
        var index = text.IndexOf('\n');
        if (index < 0) return Environment.NewLine;
        return index > 0 && text[index - 1] == '\r' ? "\r\n" : "\n";
    }

    /// <summary>
    /// Works out the indentation a child of <paramref name="parent"/> should use: copy an
    /// existing sibling's indentation, or fall back to the parent's indentation plus one tab.
    /// </summary>
    private static string DetectChildIndent(string text, VdfNode parent)
    {
        if (parent.Children.Count > 0)
        {
            return LeadingWhitespace(text, parent.Children[^1].Span.Start);
        }

        return LeadingWhitespace(text, parent.Span.Start) + "\t";
    }

    private static string LeadingWhitespace(string text, int position)
    {
        var lineStart = position;
        while (lineStart > 0 && text[lineStart - 1] is not ('\n' or '\r')) lineStart--;

        var sb = new StringBuilder();
        for (var i = lineStart; i < position && (text[i] == ' ' || text[i] == '\t'); i++)
        {
            sb.Append(text[i]);
        }

        return sb.ToString();
    }
}
