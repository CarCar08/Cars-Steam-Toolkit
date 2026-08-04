using System.IO;

namespace SteamToolkit.Shared.Vdf;

/// <summary>
/// Recursive-descent parser for Valve's KeyValues (VDF) format.
/// <para>
/// Rewritten for V2. The V1 parser threw a <c>FormatException</c> on anything that was not a
/// quoted token, which meant it could not read legal files containing unquoted keys,
/// platform conditionals (<c>[$WINDOWS]</c>), <c>#base</c> directives or multiple roots -
/// and because callers wrapped it in a bare <c>catch</c>, those files silently vanished from
/// the UI instead of reporting a problem.
/// </para>
/// </summary>
public static class VdfParser
{
    private enum TokenKind { String, LBrace, RBrace, Conditional, End }

    private readonly record struct Token(TokenKind Kind, string Text, int Start, int Length);

    public static VdfDocument Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var pos = 0;
        var roots = new List<VdfNode>();

        while (true)
        {
            var token = NextToken(text, ref pos);
            if (token.Kind == TokenKind.End) break;

            if (token.Kind != TokenKind.String)
            {
                throw Error(text, token.Start, $"Expected a key but found '{Describe(token)}'");
            }

            roots.Add(ParseEntry(text, ref pos, token));
        }

        return new VdfDocument(text, roots);
    }

    public static VdfDocument ParseFile(string path) => Parse(File.ReadAllText(path));

    /// <summary>
    /// Parses without throwing. Returns <c>null</c> on malformed input and reports why via
    /// <paramref name="error"/>, so callers can log the specific file that failed instead of
    /// silently dropping it.
    /// </summary>
    public static VdfDocument? TryParseFile(string path, out string? error)
    {
        try
        {
            error = null;
            return ParseFile(path);
        }
        catch (VdfParseException ex)
        {
            error = ex.Message;
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            error = ex.Message;
            return null;
        }
    }

    /// <summary>Parses one entry whose key token has already been consumed.</summary>
    private static VdfNode ParseEntry(string text, ref int pos, Token keyToken)
    {
        var afterKey = pos;
        var next = NextToken(text, ref pos);

        switch (next.Kind)
        {
            case TokenKind.LBrace:
            {
                var children = new List<VdfNode>();

                while (true)
                {
                    var child = NextToken(text, ref pos);

                    if (child.Kind == TokenKind.RBrace) break;

                    if (child.Kind == TokenKind.End)
                    {
                        throw Error(text, keyToken.Start,
                            $"Unterminated block: '{keyToken.Text}' was opened but never closed");
                    }

                    if (child.Kind != TokenKind.String)
                    {
                        throw Error(text, child.Start, $"Expected a key but found '{Describe(child)}'");
                    }

                    children.Add(ParseEntry(text, ref pos, child));
                }

                var closeEnd = pos;
                var condition = TryReadCondition(text, ref pos, ref closeEnd);

                var container = new VdfNode(keyToken.Text)
                {
                    Condition = condition,
                    Span = new SourceSpan(keyToken.Start, closeEnd - keyToken.Start)
                };
                container.Children.AddRange(children);
                return container;
            }

            case TokenKind.String:
            {
                var valueEnd = pos;
                var condition = TryReadCondition(text, ref pos, ref valueEnd);

                return new VdfNode(keyToken.Text)
                {
                    Value = next.Text,
                    Condition = condition,
                    ValueSpan = new SourceSpan(next.Start, next.Length),
                    Span = new SourceSpan(keyToken.Start, valueEnd - keyToken.Start)
                };
            }

            case TokenKind.End:
                throw Error(text, afterKey, $"Key '{keyToken.Text}' has no value");

            default:
                throw Error(text, next.Start, $"Unexpected '{Describe(next)}' after key '{keyToken.Text}'");
        }
    }

    /// <summary>
    /// Consumes a trailing <c>[$PLATFORM]</c> conditional if one follows. Rewinds when the next
    /// token is something else, so the caller's position is never disturbed.
    /// </summary>
    private static string? TryReadCondition(string text, ref int pos, ref int spanEnd)
    {
        var rewind = pos;
        var token = NextToken(text, ref pos);

        if (token.Kind == TokenKind.Conditional)
        {
            spanEnd = pos;
            return token.Text;
        }

        pos = rewind;
        return null;
    }

    private static Token NextToken(string text, ref int pos)
    {
        SkipTrivia(text, ref pos);

        if (pos >= text.Length) return new Token(TokenKind.End, string.Empty, pos, 0);

        var start = pos;
        var c = text[pos];

        switch (c)
        {
            case '{':
                pos++;
                return new Token(TokenKind.LBrace, "{", start, 1);

            case '}':
                pos++;
                return new Token(TokenKind.RBrace, "}", start, 1);

            case '"':
                return ReadQuoted(text, ref pos);

            case '[':
                return ReadConditional(text, ref pos);

            default:
                return ReadUnquoted(text, ref pos);
        }
    }

    private static Token ReadQuoted(string text, ref int pos)
    {
        var start = pos;
        pos++; // opening quote

        var body = new System.Text.StringBuilder();

        while (pos < text.Length)
        {
            var c = text[pos];

            if (c == '\\' && pos + 1 < text.Length)
            {
                // Copy the escape pair verbatim; VdfDocument.Unescape interprets it later.
                body.Append(c).Append(text[pos + 1]);
                pos += 2;
                continue;
            }

            if (c == '"')
            {
                pos++;
                return new Token(TokenKind.String, VdfDocument.Unescape(body.ToString()), start, pos - start);
            }

            body.Append(c);
            pos++;
        }

        throw Error(text, start, "Unterminated quoted string");
    }

    /// <summary>
    /// Reads a bare token such as <c>#base</c> or an unquoted key/value. Valve's format permits
    /// these; the V1 parser rejected them outright.
    /// </summary>
    private static Token ReadUnquoted(string text, ref int pos)
    {
        var start = pos;

        while (pos < text.Length)
        {
            var c = text[pos];
            if (char.IsWhiteSpace(c) || c is '{' or '}' or '"' or '[') break;

            // A "//" starts a comment even when it butts up against a token.
            if (c == '/' && pos + 1 < text.Length && text[pos + 1] == '/') break;

            pos++;
        }

        if (pos == start)
        {
            throw Error(text, start, $"Unexpected character '{text[start]}'");
        }

        return new Token(TokenKind.String, text[start..pos], start, pos - start);
    }

    private static Token ReadConditional(string text, ref int pos)
    {
        var start = pos;
        pos++; // '['

        while (pos < text.Length && text[pos] != ']') pos++;

        if (pos >= text.Length)
        {
            throw Error(text, start, "Unterminated platform conditional");
        }

        pos++; // ']'
        var inner = text[(start + 1)..(pos - 1)];
        return new Token(TokenKind.Conditional, inner, start, pos - start);
    }

    private static void SkipTrivia(string text, ref int pos)
    {
        while (pos < text.Length)
        {
            if (char.IsWhiteSpace(text[pos]))
            {
                pos++;
                continue;
            }

            if (text[pos] == '/' && pos + 1 < text.Length && text[pos + 1] == '/')
            {
                while (pos < text.Length && text[pos] is not ('\n' or '\r')) pos++;
                continue;
            }

            return;
        }
    }

    private static string Describe(Token token) => token.Kind switch
    {
        TokenKind.LBrace => "{",
        TokenKind.RBrace => "}",
        TokenKind.End => "end of file",
        TokenKind.Conditional => $"[{token.Text}]",
        _ => token.Text
    };

    private static VdfParseException Error(string text, int position, string message)
    {
        var (line, column) = LineColumn(text, position);
        return new VdfParseException(message, position, line, column);
    }

    private static (int Line, int Column) LineColumn(string text, int position)
    {
        var line = 1;
        var lastNewline = -1;
        var limit = Math.Min(position, text.Length);

        for (var i = 0; i < limit; i++)
        {
            if (text[i] == '\n')
            {
                line++;
                lastNewline = i;
            }
        }

        return (line, position - lastNewline);
    }
}
