using System.IO;

namespace SteamToolkit.Services;

public sealed class VdfNode
{
    public string Key { get; }
    public string? Value { get; }
    public Dictionary<string, VdfNode> Children { get; } = new(StringComparer.OrdinalIgnoreCase);
    public bool IsLeaf => Value != null;
    public VdfNode(string key, string? value = null) { Key = key; Value = value; }
    public VdfNode? Get(string key) => Children.TryGetValue(key, out var n) ? n : null;
    public string? GetString(string key) => Get(key)?.Value;
}

public static class VdfParser
{
    public static VdfNode Parse(string text) { int pos = 0; return ParseNode(text, ref pos); }
    public static VdfNode ParseFile(string path) => Parse(File.ReadAllText(path));

    private static VdfNode ParseNode(string s, ref int pos)
    {
        string key = ReadQuotedString(s, ref pos);
        SkipWhitespaceAndComments(s, ref pos);
        if (pos < s.Length && s[pos] == '{')
        {
            pos++;
            var node = new VdfNode(key);
            while (true)
            {
                SkipWhitespaceAndComments(s, ref pos);
                if (pos >= s.Length) break;
                if (s[pos] == '}') { pos++; break; }
                var child = ParseNode(s, ref pos);
                node.Children[child.Key] = child;
            }
            return node;
        }
        else
        {
            string value = ReadQuotedString(s, ref pos);
            return new VdfNode(key, value);
        }
    }

    private static string ReadQuotedString(string s, ref int pos)
    {
        SkipWhitespaceAndComments(s, ref pos);
        if (pos >= s.Length || s[pos] != '"') throw new FormatException($"Expected '\"' at position {pos}.");
        pos++;
        var sb = new System.Text.StringBuilder();
        while (pos < s.Length && s[pos] != '"')
        {
            if (s[pos] == '\\' && pos + 1 < s.Length) { sb.Append(s[pos + 1]); pos += 2; continue; }
            sb.Append(s[pos]); pos++;
        }
        pos++;
        return sb.ToString();
    }

    private static void SkipWhitespaceAndComments(string s, ref int pos)
    {
        while (pos < s.Length)
        {
            if (char.IsWhiteSpace(s[pos])) { pos++; continue; }
            if (pos + 1 < s.Length && s[pos] == '/' && s[pos + 1] == '/') { while (pos < s.Length && s[pos] != '\n') pos++; continue; }
            break;
        }
    }
}
