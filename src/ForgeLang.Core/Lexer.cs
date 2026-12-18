using System.Globalization;
using System.Text;

namespace ForgeLang.Core;

public enum TokenType
{
    LeftParen, RightParen, LeftBrace, RightBrace, LeftBracket, RightBracket,
    Comma, Semicolon, Colon, Question,
    Minus, Plus, Slash, Star, Percent,
    Bang, BangEqual, Equal, EqualEqual,
    Greater, GreaterEqual, Less, LessEqual,
    PlusEqual, MinusEqual, StarEqual, SlashEqual,
    AndAnd, OrOr,
    Identifier, Number, String, InterpolatedString,
    Let, Fn, If, Else, While, For, Return, Break, Continue,
    True, False, Nil,
    Eof
}

/// <summary>
/// One token. For <see cref="TokenType.InterpolatedString"/>, <see cref="Parts"/>
/// alternates literal text (string) and embedded expression source (string),
/// starting and ending with literal text (possibly empty).
/// </summary>
public sealed record Token(TokenType Type, string Lexeme, object? Literal, int Line, List<string>? Parts = null);

/// <summary>Hand-written scanner: comments, string escapes, ${} interpolation.</summary>
public sealed class Lexer
{
    private static readonly Dictionary<string, TokenType> Keywords = new()
    {
        ["let"] = TokenType.Let, ["fn"] = TokenType.Fn, ["if"] = TokenType.If,
        ["else"] = TokenType.Else, ["while"] = TokenType.While, ["for"] = TokenType.For,
        ["return"] = TokenType.Return, ["break"] = TokenType.Break,
        ["continue"] = TokenType.Continue, ["true"] = TokenType.True,
        ["false"] = TokenType.False, ["nil"] = TokenType.Nil,
        ["and"] = TokenType.AndAnd, ["or"] = TokenType.OrOr, ["not"] = TokenType.Bang,
    };

    private readonly string _source;
    private int _start;
    private int _current;
    private int _line = 1;

    public Lexer(string source) => _source = source;

    private bool AtEnd => _current >= _source.Length;
    private char Advance() => _source[_current++];
    private char Peek() => AtEnd ? '\0' : _source[_current];
    private char PeekNext() => _current + 1 >= _source.Length ? '\0' : _source[_current + 1];
    private bool Match(char expected)
    {
        if (AtEnd || _source[_current] != expected) return false;
        _current++;
        return true;
    }

    public List<Token> ScanAll()
    {
        var tokens = new List<Token>();
        while (true)
        {
            var token = ScanToken();
            tokens.Add(token);
            if (token.Type == TokenType.Eof) return tokens;
        }
    }

    private Token Make(TokenType type, object? literal = null, List<string>? parts = null) =>
        new(type, _source[_start.._current], literal, _line, parts);

    private ForgeCompileError Error(string message) => new("lex", _line, message);

    private Token ScanToken()
    {
        SkipWhitespaceAndComments();
        _start = _current;
        if (AtEnd) return Make(TokenType.Eof);

        var c = Advance();
        if (char.IsDigit(c)) return Number();
        if (char.IsLetter(c) || c == '_') return Identifier();

        switch (c)
        {
            case '(': return Make(TokenType.LeftParen);
            case ')': return Make(TokenType.RightParen);
            case '{': return Make(TokenType.LeftBrace);
            case '}': return Make(TokenType.RightBrace);
            case '[': return Make(TokenType.LeftBracket);
            case ']': return Make(TokenType.RightBracket);
            case ',': return Make(TokenType.Comma);
            case ';': return Make(TokenType.Semicolon);
            case ':': return Make(TokenType.Colon);
            case '?': return Make(TokenType.Question);
            case '%': return Make(TokenType.Percent);
            case '-': return Make(Match('=') ? TokenType.MinusEqual : TokenType.Minus);
            case '+': return Make(Match('=') ? TokenType.PlusEqual : TokenType.Plus);
            case '*': return Make(Match('=') ? TokenType.StarEqual : TokenType.Star);
            case '/': return Make(Match('=') ? TokenType.SlashEqual : TokenType.Slash);
            case '!': return Make(Match('=') ? TokenType.BangEqual : TokenType.Bang);
            case '=': return Make(Match('=') ? TokenType.EqualEqual : TokenType.Equal);
            case '<': return Make(Match('=') ? TokenType.LessEqual : TokenType.Less);
            case '>': return Make(Match('=') ? TokenType.GreaterEqual : TokenType.Greater);
            case '&':
                if (Match('&')) return Make(TokenType.AndAnd);
                throw Error("unexpected '&' (did you mean '&&'?)");
            case '|':
                if (Match('|')) return Make(TokenType.OrOr);
                throw Error("unexpected '|' (did you mean '||'?)");
            case '"': return StringToken();
            default: throw Error($"unexpected character '{c}'");
        }
    }

    private void SkipWhitespaceAndComments()
    {
        while (!AtEnd)
        {
            var c = Peek();
            switch (c)
            {
                case ' ': case '\r': case '\t': Advance(); break;
                case '\n': _line++; Advance(); break;
                case '/':
                    if (PeekNext() == '/')
                    {
                        while (!AtEnd && Peek() != '\n') Advance();
                    }
                    else if (PeekNext() == '*')
                    {
                        Advance(); Advance();
                        var closed = false;
                        while (!AtEnd)
                        {
                            if (Peek() == '\n') _line++;
                            if (Peek() == '*' && PeekNext() == '/')
                            {
                                Advance(); Advance(); closed = true; break;
                            }
                            Advance();
                        }
                        if (!closed) throw Error("unterminated block comment");
                    }
                    else return;
                    break;
                default: return;
            }
        }
    }

    private Token Number()
    {
        while (char.IsDigit(Peek())) Advance();
        if (Peek() == '.' && char.IsDigit(PeekNext()))
        {
            Advance();
            while (char.IsDigit(Peek())) Advance();
        }
        if (Peek() is 'e' or 'E')
        {
            var save = _current;
            Advance();
            if (Peek() is '+' or '-') Advance();
            if (char.IsDigit(Peek()))
            {
                while (char.IsDigit(Peek())) Advance();
            }
            else _current = save; // "1e" is 1 followed by identifier e -> parse error later
        }
        var text = _source[_start.._current];
        return Make(TokenType.Number, double.Parse(text, CultureInfo.InvariantCulture));
    }

    private Token Identifier()
    {
        while (char.IsLetterOrDigit(Peek()) || Peek() == '_') Advance();
        var text = _source[_start.._current];
        return Make(Keywords.GetValueOrDefault(text, TokenType.Identifier));
    }

    private Token StringToken()
    {
        var parts = new List<string>();
        var literal = new StringBuilder();
        var interpolated = false;

        while (true)
        {
            if (AtEnd) throw Error("unterminated string");
            var c = Advance();
            switch (c)
            {
                case '"':
                    if (!interpolated) return Make(TokenType.String, literal.ToString());
                    parts.Add(literal.ToString());
                    return Make(TokenType.InterpolatedString, null, parts);
                case '\n':
                    throw Error("unterminated string (newline in string literal)");
                case '\\':
                    literal.Append(ReadEscape());
                    break;
                case '$' when Peek() == '{':
                    Advance(); // consume '{'
                    interpolated = true;
                    parts.Add(literal.ToString());
                    literal.Clear();
                    parts.Add(ReadInterpolation());
                    break;
                default:
                    literal.Append(c);
                    break;
            }
        }
    }

    private char ReadEscape()
    {
        if (AtEnd) throw Error("unterminated string escape");
        var e = Advance();
        switch (e)
        {
            case 'n': return '\n';
            case 't': return '\t';
            case 'r': return '\r';
            case '0': return '\0';
            case '"': return '"';
            case '\\': return '\\';
            case '$': return '$';
            case 'u':
                if (_current + 4 > _source.Length) throw Error("incomplete \\u escape");
                var hex = _source.Substring(_current, 4);
                if (!int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code))
                    throw Error($"invalid \\u escape '{hex}'");
                _current += 4;
                return (char)code;
            default: throw Error($"unknown escape '\\{e}'");
        }
    }

    /// <summary>Reads until the matching '}', skipping nested braces and strings.</summary>
    private string ReadInterpolation()
    {
        var sb = new StringBuilder();
        var depth = 1;
        while (!AtEnd)
        {
            var c = Advance();
            switch (c)
            {
                case '{': depth++; sb.Append(c); break;
                case '}':
                    depth--;
                    if (depth == 0) return sb.ToString();
                    sb.Append(c);
                    break;
                case '"':
                    sb.Append(c);
                    while (!AtEnd && Peek() != '"')
                    {
                        if (Peek() == '\\') sb.Append(Advance());
                        if (!AtEnd) sb.Append(Advance());
                    }
                    if (AtEnd) throw Error("unterminated string inside interpolation");
                    sb.Append(Advance()); // closing quote
                    break;
                case '\n': _line++; sb.Append(c); break;
                default: sb.Append(c); break;
            }
        }
        throw Error("unterminated ${...} interpolation");
    }
}
