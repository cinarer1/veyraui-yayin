using System.Text;

namespace VeyraUI.Core.Launchers;

/// <summary>Node of a Valve KeyValues (VDF/ACF) document.</summary>
public sealed class VdfNode
{
    public string? Value { get; set; }
    public Dictionary<string, VdfNode> Children { get; } = new(StringComparer.OrdinalIgnoreCase);
    public VdfNode? this[string key] => Children.TryGetValue(key, out var n) ? n : null;
    public string? GetString(string key) => this[key]?.Value;
}

/// <summary>Minimal text VDF parser. Duplicate keys: last one wins.</summary>
public static class Vdf
{
    public static VdfNode Parse(string text)
    {
        var p = new Parser(text);
        var root = new VdfNode();
        p.ParseInto(root, nested: false);
        return root;
    }

    private enum Tok { Str, Open, Close, Eof }

    private sealed class Parser(string s)
    {
        private int _i;
        private string _tokText = "";

        public void ParseInto(VdfNode node, bool nested)
        {
            while (true)
            {
                var t = Next();
                if (t == Tok.Eof)
                {
                    if (nested) throw new FormatException("VDF: unexpected end of file (missing '}').");
                    return;
                }
                if (t == Tok.Close)
                {
                    if (!nested) throw new FormatException("VDF: unexpected '}'.");
                    return;
                }
                if (t == Tok.Open) throw new FormatException("VDF: unexpected '{'.");

                var key = _tokText;
                var t2 = Next();
                var child = new VdfNode();
                if (t2 == Tok.Str) child.Value = _tokText;
                else if (t2 == Tok.Open) ParseInto(child, nested: true);
                else throw new FormatException($"VDF: missing value for key '{key}'.");
                node.Children[key] = child;
            }
        }

        private Tok Next()
        {
            while (_i < s.Length)
            {
                var c = s[_i];
                if (char.IsWhiteSpace(c)) { _i++; continue; }
                if (c == '/' && _i + 1 < s.Length && s[_i + 1] == '/')
                {
                    while (_i < s.Length && s[_i] != '\n') _i++;
                    continue;
                }
                break;
            }
            if (_i >= s.Length) return Tok.Eof;

            var ch = s[_i];
            if (ch == '{') { _i++; return Tok.Open; }
            if (ch == '}') { _i++; return Tok.Close; }

            var sb = new StringBuilder();
            if (ch == '"')
            {
                _i++;
                while (_i < s.Length && s[_i] != '"')
                {
                    if (s[_i] == '\\' && _i + 1 < s.Length)
                    {
                        _i++;
                        sb.Append(s[_i] switch { 'n' => '\n', 't' => '\t', '\\' => '\\', '"' => '"', var o => o });
                    }
                    else sb.Append(s[_i]);
                    _i++;
                }
                if (_i >= s.Length) throw new FormatException("VDF: unterminated string.");
                _i++;
            }
            else
            {
                while (_i < s.Length && !char.IsWhiteSpace(s[_i]) && s[_i] is not ('{' or '}' or '"')) sb.Append(s[_i++]);
            }
            _tokText = sb.ToString();
            return Tok.Str;
        }
    }
}
