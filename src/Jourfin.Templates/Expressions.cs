using System.Collections;
using System.Globalization;
using System.Text;
using NodaTime;
using NodaTime.Text;

namespace Jourfin.Templates;

/// <summary>
/// The values an expression can see: parameters by their key and bindings by their dotted name (TEMPLATES.md §3),
/// such as <c>gap</c> or <c>chapter.title</c>. Values are text, numbers, booleans, dates, instants or lists.
/// </summary>
/// <param name="Values">The values by name.</param>
/// <param name="Culture">The culture texts are formatted in.</param>
public sealed record BindingScope(IReadOnlyDictionary<string, object?> Values, CultureInfo Culture)
{
    /// <summary>No values, in the invariant culture.</summary>
    public static BindingScope Empty { get; } = new(new Dictionary<string, object?>(), CultureInfo.InvariantCulture);

    /// <summary>This scope with more values; the new ones win.</summary>
    /// <param name="more">The values to add.</param>
    public BindingScope With(IEnumerable<KeyValuePair<string, object?>> more)
    {
        var values = new Dictionary<string, object?>(Values, StringComparer.Ordinal);
        foreach (var (k, v) in more) values[k] = v;
        return this with { Values = values };
    }
}

/// <summary>An expression that does not parse or calls what does not exist; the message names where.</summary>
public sealed class TemplateExpressionException(string message) : Exception(message);

/// <summary>
/// The expression language of templates: <c>{{ }}</c> holding a name (<c>chapter.title</c>, <c>gap</c>), a quoted text, a number,
/// <c>true</c> or <c>false</c>, or one of the functions <c>format_date</c>, <c>upper</c>, <c>join</c>, <c>count</c> and <c>km</c>.
/// No loops, no code: a template that needs more asks for a new function or element type.
/// </summary>
public static class Expressions
{
    /// <summary>The functions there are.</summary>
    public static IReadOnlySet<string> Functions { get; } = new HashSet<string>(StringComparer.Ordinal) { "format_date", "day_month", "upper", "join", "count", "km" };

    /// <summary>A text with its <c>{{ }}</c> parts replaced by their values, formatted for the scope's culture.</summary>
    /// <param name="text">The text.</param>
    /// <param name="scope">The values.</param>
    public static string Interpolate(string text, BindingScope scope)
    {
        if (!text.Contains("{{", StringComparison.Ordinal)) return text;
        var result = new StringBuilder();
        var i = 0;
        while (i < text.Length)
        {
            var open = text.IndexOf("{{", i, StringComparison.Ordinal);
            if (open < 0)
            {
                result.Append(text, i, text.Length - i);
                break;
            }
            var close = text.IndexOf("}}", open + 2, StringComparison.Ordinal);
            if (close < 0) throw new TemplateExpressionException($"'{{{{' without '}}}}' at {open} in \"{text}\"");
            result.Append(text, i, open - i);
            result.Append(Format(Evaluate(text[(open + 2)..close], scope), scope.Culture));
            i = close + 2;
        }
        return result.ToString();
    }

    /// <summary>
    /// The value of a property: a text that is one whole <c>{{ }}</c> gives the value itself (a number stays a number);
    /// any other text is interpolated.
    /// </summary>
    /// <param name="text">The property's text.</param>
    /// <param name="scope">The values.</param>
    public static object? Value(string text, BindingScope scope)
    {
        var t = text.Trim();
        if (t.StartsWith("{{", StringComparison.Ordinal) && t.EndsWith("}}", StringComparison.Ordinal) && t.IndexOf("{{", 2, StringComparison.Ordinal) < 0)
        {
            return Evaluate(t[2..^2], scope);
        }
        return Interpolate(text, scope);
    }

    /// <summary>Whether a value counts as true: <c>true</c>, a non-empty text other than "false", a number other than 0, a non-empty list.</summary>
    /// <param name="value">The value.</param>
    public static bool Truthy(object? value) => value switch
    {
        null => false,
        bool b => b,
        string s => s.Length > 0 && s != "false" && s != "0",
        double d => d != 0,
        long l => l != 0,
        int n => n != 0,
        IEnumerable e => e.Cast<object?>().Any(),
        _ => true,
    };

    /// <summary>The names an expression text refers to, for the checks of a template.</summary>
    /// <param name="text">A text with <c>{{ }}</c> parts.</param>
    public static IEnumerable<string> Names(string text)
    {
        var i = 0;
        while ((i = text.IndexOf("{{", i, StringComparison.Ordinal)) >= 0)
        {
            var close = text.IndexOf("}}", i + 2, StringComparison.Ordinal);
            if (close < 0) yield break;
            foreach (var token in Tokenize(text[(i + 2)..close]))
            {
                if (token.Kind == TokenKind.Name && !Functions.Contains(token.Text) && token.Text is not ("true" or "false")) yield return token.Text;
            }
            i = close + 2;
        }
    }

    /// <summary>Evaluates one expression (the inside of <c>{{ }}</c>).</summary>
    /// <param name="expression">The expression.</param>
    /// <param name="scope">The values.</param>
    public static object? Evaluate(string expression, BindingScope scope)
    {
        var tokens = Tokenize(expression).ToList();
        var position = 0;
        var value = Parse(tokens, ref position, scope);
        if (position != tokens.Count) throw new TemplateExpressionException($"unexpected '{tokens[position].Text}' in \"{expression.Trim()}\"");
        return value;
    }

    private static object? Parse(List<Token> tokens, ref int i, BindingScope scope)
    {
        if (i >= tokens.Count) throw new TemplateExpressionException("an empty expression");
        var token = tokens[i++];
        switch (token.Kind)
        {
            case TokenKind.Text:
                return token.Text;
            case TokenKind.Number:
                return double.Parse(token.Text, CultureInfo.InvariantCulture);
            case TokenKind.Name when token.Text == "true":
                return true;
            case TokenKind.Name when token.Text == "false":
                return false;
            case TokenKind.Name when i < tokens.Count && tokens[i].Kind == TokenKind.Open:
                i++;
                var args = new List<object?>();
                while (i < tokens.Count && tokens[i].Kind != TokenKind.Close)
                {
                    args.Add(Parse(tokens, ref i, scope));
                    if (i < tokens.Count && tokens[i].Kind == TokenKind.Comma) i++;
                }
                if (i >= tokens.Count) throw new TemplateExpressionException($"'(' without ')' after {token.Text}");
                i++;
                return Call(token.Text, args, scope.Culture);
            case TokenKind.Name:
                return scope.Values.TryGetValue(token.Text, out var v) ? v : null;
            default:
                throw new TemplateExpressionException($"unexpected '{token.Text}'");
        }
    }

    private static object? Call(string name, List<object?> args, CultureInfo culture)
    {
        object? Arg(int n) => n < args.Count ? args[n] : null;
        return name switch
        {
            "format_date" => Arg(0) switch
            {
                null => null,
                LocalDate d => d.ToString(Arg(1) as string ?? "D", culture),
                ZonedDateTime z => z.ToString(Arg(1) as string ?? "g", culture),
                Instant t => t.InUtc().ToString(Arg(1) as string ?? "g", culture),
                var other => Format(other, culture),
            },
            // A day with its month the way the language writes it: "27. Dezember", "December 27".
            "day_month" => Arg(0) is LocalDate dm ? dm.ToDateTimeUnspecified().ToString(culture.DateTimeFormat.MonthDayPattern, culture) : null,
            "upper" => Format(Arg(0), culture)?.ToUpper(culture),
            "join" => Arg(0) is IEnumerable e and not string ? string.Join(Arg(1) as string ?? ", ", e.Cast<object?>().Select(x => Format(x, culture))) : Format(Arg(0), culture),
            "count" => Arg(0) is IEnumerable c and not string ? (double)c.Cast<object?>().Count() : Arg(0) is null ? 0d : 1d,
            "km" => Number(Arg(0)) is { } km ? km.ToString(km < 10 ? "0.0" : "#,0", culture) + " km" : null,
            _ => throw new TemplateExpressionException($"there is no function {name}; there are {string.Join(", ", Functions.Order(StringComparer.Ordinal))}"),
        };
    }

    private static double? Number(object? value) => value switch
    {
        double d => d,
        int n => n,
        long l => l,
        string s when double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) => d,
        _ => null,
    };

    /// <summary>A value as text in a culture: numbers without needless decimals, dates long, lists joined.</summary>
    /// <param name="value">The value.</param>
    /// <param name="culture">The culture.</param>
    public static string Format(object? value, CultureInfo culture) => value switch
    {
        null => "",
        string s => s,
        bool b => b ? "true" : "false",
        double d => d.ToString(Math.Abs(d % 1) < 1e-9 ? "#,0" : "#,0.#", culture),
        int n => n.ToString(culture),
        long l => l.ToString(culture),
        LocalDate date => date.ToString("D", culture),
        ZonedDateTime z => z.ToString("g", culture),
        Instant t => InstantPattern.General.Format(t),
        IEnumerable e => string.Join(", ", e.Cast<object?>().Select(x => Format(x, culture))),
        _ => Convert.ToString(value, culture) ?? "",
    };

    private enum TokenKind
    {
        Name,
        Text,
        Number,
        Open,
        Close,
        Comma,
    }

    private readonly record struct Token(TokenKind Kind, string Text);

    private static IEnumerable<Token> Tokenize(string expression)
    {
        var i = 0;
        while (i < expression.Length)
        {
            var c = expression[i];
            if (char.IsWhiteSpace(c))
            {
                i++;
            }
            else if (c is '(' or ')' or ',')
            {
                yield return new Token(c == '(' ? TokenKind.Open : c == ')' ? TokenKind.Close : TokenKind.Comma, c.ToString());
                i++;
            }
            else if (c is '\'' or '"')
            {
                var end = expression.IndexOf(c, i + 1);
                if (end < 0) throw new TemplateExpressionException($"a text without its closing {c} in \"{expression.Trim()}\"");
                yield return new Token(TokenKind.Text, expression[(i + 1)..end]);
                i = end + 1;
            }
            else if (char.IsDigit(c) || c == '-' && i + 1 < expression.Length && char.IsDigit(expression[i + 1]))
            {
                var start = i++;
                while (i < expression.Length && (char.IsDigit(expression[i]) || expression[i] == '.')) i++;
                yield return new Token(TokenKind.Number, expression[start..i]);
            }
            else if (char.IsLetter(c) || c == '_')
            {
                var start = i++;
                while (i < expression.Length && (char.IsLetterOrDigit(expression[i]) || expression[i] is '_' or '.')) i++;
                yield return new Token(TokenKind.Name, expression[start..i]);
            }
            else
            {
                throw new TemplateExpressionException($"'{c}' is not allowed in \"{expression.Trim()}\"");
            }
        }
    }
}
