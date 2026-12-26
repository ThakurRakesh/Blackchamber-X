using System.Globalization;
using System.Text;
using System.Text.Json;

namespace BlackchamberX.Infrastructure.LocalModels;

/// <summary>
/// In-house Jinja subset for GGUF chat templates (tokenizer.chat_template): text, {{ }}, {% if/elif/else %},
/// {% for %} with loop.*, {% set %} (incl. namespace attributes), whitespace control, filters, tests,
/// string/dict methods, slicing and python-style truthiness. Anything unsupported throws
/// <see cref="TemplateException"/>, and the caller falls back to a built-in chat format.
/// </summary>
public sealed class MiniJinja
{
    public sealed class TemplateException(string message) : Exception(message);

    private abstract record Node;
    private sealed record TextNode(string Text) : Node;
    private sealed record OutNode(Expr E) : Node;
    private sealed record IfNode(List<(Expr? Cond, List<Node> Body)> Branches) : Node;
    private sealed record ForNode(List<string> Vars, Expr Iter, Expr? Filter, List<Node> Body, List<Node> Else) : Node;
    private sealed record SetNode(string Target, string? Attr, Expr E) : Node;

    private abstract record Expr;
    private sealed record Lit(object? V) : Expr;
    private sealed record Name(string N) : Expr;
    private sealed record ListE(List<Expr> Items) : Expr;
    private sealed record DictE(List<(Expr K, Expr V)> Items) : Expr;
    private sealed record Attr(Expr Obj, string Name) : Expr;
    private sealed record Index(Expr Obj, Expr Key) : Expr;
    private sealed record Slice(Expr Obj, Expr? Start, Expr? Stop) : Expr;
    private sealed record Call(Expr Fn, List<Expr> Args, List<(string, Expr)> Kwargs) : Expr;
    private sealed record Filter(Expr Value, string Name, List<Expr> Args) : Expr;
    private sealed record Test(Expr Value, string Name, bool Negate, List<Expr> Args) : Expr;
    private sealed record Unary(string Op, Expr E) : Expr;
    private sealed record Binary(string Op, Expr L, Expr R) : Expr;
    private sealed record Cond(Expr Then, Expr Test, Expr? Else) : Expr;

    public sealed class Namespace : Dictionary<string, object?> { }

    private readonly List<Node> _root;

    /// <summary>Compiles a Jinja template.</summary>
    /// <remarks>How it works: Lexes and parses the template into a node tree once. Purpose: Render it many times without re-parsing.</remarks>
    public MiniJinja(string template) => _root = new Parser(Lex(template)).ParseBlock(out _);

    /// <summary>Compiles and renders a template once.</summary>
    /// <remarks>How it works: new MiniJinja(template).Render(vars). Purpose: One-off rendering.</remarks>
    public static string Render(string template, IDictionary<string, object?> vars) => new MiniJinja(template).Render(vars);

    /// <summary>Renders the compiled template.</summary>
    /// <remarks>How it works: Copies the variables into a scope and executes the nodes. Purpose: Chat prompts from the model's template.</remarks>
    public string Render(IDictionary<string, object?> vars)
    {
        var scope = new Dictionary<string, object?>(vars);
        var sb = new StringBuilder();
        Exec(_root, scope, sb, 0);
        return sb.ToString();
    }

    // ------------------------------------------------------------------ lexer
    private enum TokKind { Text, Out, Stmt }
    private sealed record Tok(TokKind Kind, string Body);

    /// <summary>Splits a template into text, output and statement tokens.</summary>
    /// <remarks>How it works: Finds {{ }}, {% %} and {# #} outside string literals and applies whitespace control. Purpose: First stage of the template engine.</remarks>
    private static List<Tok> Lex(string src)
    {
        var toks = new List<Tok>();
        var i = 0;
        var trimNextLeading = false;
        while (i < src.Length)
        {
            var open = src.IndexOf('{', i);
            while (open >= 0 && open + 1 < src.Length && src[open + 1] is not ('{' or '%' or '#')) open = src.IndexOf('{', open + 1);
            if (open < 0 || open + 1 >= src.Length) { AddText(src[i..]); break; }
            var text = src[i..open];
            var kind = src[open + 1];
            var trimLeft = open + 2 < src.Length && src[open + 2] == '-';
            if (trimLeft) text = text.TrimEnd();
            AddText(text);
            var close = kind == '{' ? "}}" : kind == '%' ? "%}" : "#}";
            var end = kind == '#' ? src.IndexOf(close, open + 2, StringComparison.Ordinal) : FindClose(src, open + 2, close);
            if (end < 0) throw new TemplateException("unclosed tag");
            var body = src[(open + 2 + (trimLeft ? 1 : 0))..end];
            var trimRight = body.EndsWith('-');
            if (trimRight) body = body[..^1];
            if (kind == '{') toks.Add(new Tok(TokKind.Out, body.Trim()));
            else if (kind == '%') toks.Add(new Tok(TokKind.Stmt, body.Trim()));
            i = end + 2;
            trimNextLeading = trimRight;
        }
        return toks;

        // the closing "}}" / "%}" outside string literals
        static int FindClose(string src, int from, string close)
        {
            char quote = '\0';
            for (var j = from; j < src.Length - 1; j++)
            {
                var c = src[j];
                if (quote != '\0') { if (c == '\\') j++; else if (c == quote) quote = '\0'; continue; }
                if (c is '"' or '\'') { quote = c; continue; }
                if (c == close[0] && src[j + 1] == close[1]) return j;
            }
            return -1;
        }

        void AddText(string t)
        {
            if (trimNextLeading) { t = t.TrimStart(); trimNextLeading = false; }
            if (t.Length > 0) toks.Add(new Tok(TokKind.Text, t));
        }
    }

    // ------------------------------------------------------------------ statement parser
    private sealed class Parser(List<Tok> toks)
    {
        private int _p;

        /// <summary>Parses statements until an end keyword.</summary>
        /// <remarks>How it works: Builds text, output, if, for and set nodes. Purpose: Template parser.</remarks>
        public List<Node> ParseBlock(out string? terminator, params string[] ends)
        {
            var nodes = new List<Node>();
            while (_p < toks.Count)
            {
                var t = toks[_p++];
                if (t.Kind == TokKind.Text) { nodes.Add(new TextNode(t.Body)); continue; }
                if (t.Kind == TokKind.Out) { nodes.Add(new OutNode(new ExprParser(t.Body).ParseAll())); continue; }
                var word = t.Body.Split(' ', 2)[0];
                if (ends.Contains(word)) { terminator = t.Body; return nodes; }
                switch (word)
                {
                    case "if": nodes.Add(ParseIf(t.Body[2..])); break;
                    case "for": nodes.Add(ParseFor(t.Body[3..])); break;
                    case "set": nodes.Add(ParseSet(t.Body[3..])); break;
                    case "generation": case "endgeneration": break;   // HF assistant-mask markers
                    default: throw new TemplateException($"unsupported statement '{word}'");
                }
            }
            if (ends.Length > 0) throw new TemplateException($"missing {string.Join("/", ends)}");
            terminator = null;
            return nodes;
        }

        /// <summary>Parses an if/elif/else block.</summary>
        /// <remarks>How it works: Collects each condition and body. Purpose: Conditional sections.</remarks>
        private Node ParseIf(string cond)
        {
            var branches = new List<(Expr?, List<Node>)>();
            var c = new ExprParser(cond).ParseAll();
            while (true)
            {
                var body = ParseBlock(out var term, "elif", "else", "endif");
                branches.Add((c, body));
                if (term!.StartsWith("elif")) { c = new ExprParser(term[4..]).ParseAll(); continue; }
                if (term == "else") { branches.Add((null, ParseBlock(out _, "endif"))); }
                return new IfNode(branches);
            }
        }

        /// <summary>Parses a for loop.</summary>
        /// <remarks>How it works: Reads loop variables, the iterable, an optional filter and else block. Purpose: Loops over messages.</remarks>
        private Node ParseFor(string head)
        {
            var inIdx = head.IndexOf(" in ", StringComparison.Ordinal);
            if (inIdx < 0) throw new TemplateException("bad for");
            var vars = head[..inIdx].Split(',').Select(v => v.Trim()).ToList();
            var rest = head[(inIdx + 4)..];
            Expr? filter = null;
            var ep = new ExprParser(rest);
            var iter = ep.ParseNoCond();
            if (ep.TryWord("if")) filter = ep.ParseExpr();
            ep.ExpectEnd();
            var body = ParseBlock(out var term, "else", "endfor");
            var els = term == "else" ? ParseBlock(out _, "endfor") : new List<Node>();
            return new ForNode(vars, iter, filter, body, els);
        }

        /// <summary>Parses a set statement.</summary>
        /// <remarks>How it works: Supports name = expr and namespace.attr = expr. Purpose: Template variables.</remarks>
        private Node ParseSet(string body)
        {
            var eq = body.IndexOf('=');
            if (eq < 0) throw new TemplateException("block set is not supported");
            var target = body[..eq].Trim();
            var expr = new ExprParser(body[(eq + 1)..]).ParseAll();
            var dot = target.IndexOf('.');
            return dot > 0 ? new SetNode(target[..dot], target[(dot + 1)..], expr) : new SetNode(target, null, expr);
        }
    }

    // ------------------------------------------------------------------ expression parser
    private sealed class ExprParser
    {
        private readonly List<string> _t = new();
        private int _p;

        /// <summary>Creates an expression parser.</summary>
        /// <remarks>How it works: Tokenises the expression text. Purpose: Jinja expressions.</remarks>
        public ExprParser(string s)
        {
            var i = 0;
            while (i < s.Length)
            {
                var c = s[i];
                if (char.IsWhiteSpace(c)) { i++; continue; }
                if (c is '"' or '\'')
                {
                    var sb = new StringBuilder("\"");
                    i++;
                    while (i < s.Length && s[i] != c)
                    {
                        if (s[i] == '\\' && i + 1 < s.Length)
                        {
                            i++;
                            sb.Append(s[i] switch { 'n' => '\n', 't' => '\t', 'r' => '\r', _ => s[i] });
                        }
                        else sb.Append(s[i]);
                        i++;
                    }
                    if (i >= s.Length) throw new TemplateException("unclosed string");
                    i++;
                    _t.Add(sb.ToString());
                    continue;
                }
                if (char.IsDigit(c))
                {
                    var st = i;
                    while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '.')) i++;
                    _t.Add(s[st..i]);
                    continue;
                }
                if (char.IsLetter(c) || c == '_')
                {
                    var st = i;
                    while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] == '_')) i++;
                    _t.Add(s[st..i]);
                    continue;
                }
                var two = i + 1 < s.Length ? s.Substring(i, 2) : "";
                if (two is "==" or "!=" or "<=" or ">=" or "//" or "**") { _t.Add(two); i += 2; continue; }
                _t.Add(c.ToString());
                i++;
            }
        }

        private string? Peek => _p < _t.Count ? _t[_p] : null;
        /// <summary>Returns the next expression token.</summary>
        /// <remarks>How it works: Throws at the end of input. Purpose: Expression parser.</remarks>
        private string Next() => _p < _t.Count ? _t[_p++] : throw new TemplateException("unexpected end of expression");
        /// <summary>Requires a specific token.</summary>
        /// <remarks>How it works: Throws when the next token differs. Purpose: Expression parser.</remarks>
        private void Expect(string s) { if (Next() != s) throw new TemplateException($"expected '{s}'"); }
        /// <summary>Consumes a word when it is next.</summary>
        /// <remarks>How it works: Returns whether it was consumed. Purpose: Optional keywords.</remarks>
        public bool TryWord(string w) { if (Peek == w) { _p++; return true; } return false; }
        /// <summary>Checks the whole expression was read.</summary>
        /// <remarks>How it works: Throws on leftover tokens. Purpose: Catches unsupported syntax.</remarks>
        public void ExpectEnd() { if (_p != _t.Count) throw new TemplateException($"unexpected '{Peek}'"); }

        /// <summary>Parses a complete expression.</summary>
        /// <remarks>How it works: ParseExpr then ExpectEnd. Purpose: Output and condition expressions.</remarks>
        public Expr ParseAll() { var e = ParseExpr(); ExpectEnd(); return e; }

        /// <summary>Parses an expression with an optional inline if/else.</summary>
        /// <remarks>How it works: Parses 'a if cond else b'. Purpose: Conditional expressions.</remarks>
        public Expr ParseExpr()
        {
            var e = ParseOr();
            if (Peek == "if")
            {
                _p++;
                var test = ParseOr();
                Expr? els = null;
                if (TryWord("else")) els = ParseExpr();
                return new Cond(e, test, els);
            }
            return e;
        }

        /// <summary>Parses an expression without inline if.</summary>
        /// <remarks>How it works: Used where 'if' starts a loop filter. Purpose: For-loop iterables.</remarks>
        public Expr ParseNoCond() => ParseOr();

        /// <summary>Parses 'or' chains.</summary>
        /// <remarks>How it works: Left-associative binary nodes. Purpose: Operator precedence.</remarks>
        private Expr ParseOr() { var l = ParseAnd(); while (TryWord("or")) l = new Binary("or", l, ParseAnd()); return l; }
        /// <summary>Parses 'and' chains.</summary>
        /// <remarks>How it works: Left-associative binary nodes. Purpose: Operator precedence.</remarks>
        private Expr ParseAnd() { var l = ParseNot(); while (TryWord("and")) l = new Binary("and", l, ParseNot()); return l; }
        /// <summary>Parses 'not'.</summary>
        /// <remarks>How it works: Unary node. Purpose: Operator precedence.</remarks>
        private Expr ParseNot() => TryWord("not") ? new Unary("not", ParseNot()) : ParseCompare();

        /// <summary>Parses comparisons, 'in', 'not in' and 'is' tests.</summary>
        /// <remarks>How it works: Builds binary and test nodes. Purpose: Conditions.</remarks>
        private Expr ParseCompare()
        {
            var l = ParseConcat();
            while (true)
            {
                if (Peek is "==" or "!=" or "<" or ">" or "<=" or ">=") { var op = Next(); l = new Binary(op, l, ParseConcat()); continue; }
                if (Peek == "in") { _p++; l = new Binary("in", l, ParseConcat()); continue; }
                if (Peek == "not" && _p + 1 < _t.Count && _t[_p + 1] == "in") { _p += 2; l = new Unary("not", new Binary("in", l, ParseConcat())); continue; }
                if (Peek == "is")
                {
                    _p++;
                    var neg = TryWord("not");
                    var name = Next();
                    var args = new List<Expr>();
                    if (Peek == "(") { _p++; while (Peek != ")") { args.Add(ParseExpr()); TryWord(","); } _p++; }
                    else if (name is "equalto" or "sameas") args.Add(ParsePrimary());
                    l = new Test(l, name, neg, args);
                    continue;
                }
                return l;
            }
        }

        /// <summary>Parses '~' string concatenation.</summary>
        /// <remarks>How it works: Binary nodes. Purpose: Operator precedence.</remarks>
        private Expr ParseConcat() { var l = ParseAdd(); while (Peek == "~") { _p++; l = new Binary("~", l, ParseAdd()); } return l; }
        /// <summary>Parses + and -.</summary>
        /// <remarks>How it works: Binary nodes. Purpose: Operator precedence.</remarks>
        private Expr ParseAdd() { var l = ParseMul(); while (Peek is "+" or "-") { var op = Next(); l = new Binary(op, l, ParseMul()); } return l; }
        /// <summary>Parses *, /, // and %.</summary>
        /// <remarks>How it works: Binary nodes. Purpose: Operator precedence.</remarks>
        private Expr ParseMul() { var l = ParseUnary(); while (Peek is "*" or "/" or "//" or "%") { var op = Next(); l = new Binary(op, l, ParseUnary()); } return l; }
        /// <summary>Parses unary minus.</summary>
        /// <remarks>How it works: Unary node, else postfix. Purpose: Operator precedence.</remarks>
        private Expr ParseUnary()
        {
            if (Peek == "-") { _p++; return new Unary("-", ParseUnary()); }
            return ParsePostfix(ParsePrimary());
        }

        /// <summary>Parses attribute access, indexing, slicing, calls and filters.</summary>
        /// <remarks>How it works: Loops while a postfix token follows. Purpose: Expressions such as messages[0]['content'] | trim.</remarks>
        private Expr ParsePostfix(Expr e)
        {
            while (true)
            {
                if (Peek == ".") { _p++; e = new Attr(e, Next()); continue; }
                if (Peek == "[")
                {
                    _p++;
                    Expr? a = Peek == ":" ? null : ParseExpr();
                    if (Peek == ":")
                    {
                        _p++;
                        Expr? b = Peek == "]" ? null : ParseExpr();
                        Expect("]");
                        e = new Slice(e, a, b);
                    }
                    else { Expect("]"); e = new Index(e, a!); }
                    continue;
                }
                if (Peek == "(")
                {
                    _p++;
                    var args = new List<Expr>();
                    var kw = new List<(string, Expr)>();
                    while (Peek != ")")
                    {
                        if (_p + 1 < _t.Count && _t[_p + 1] == "=" && IsIdent(Peek!)) { var k = Next(); _p++; kw.Add((k, ParseExpr())); }
                        else args.Add(ParseExpr());
                        TryWord(",");
                    }
                    _p++;
                    e = new Call(e, args, kw);
                    continue;
                }
                if (Peek == "|")
                {
                    _p++;
                    var name = Next();
                    var args = new List<Expr>();
                    if (Peek == "(") { _p++; while (Peek != ")") { if (_p + 1 < _t.Count && _t[_p + 1] == "=") _p += 2; args.Add(ParseExpr()); TryWord(","); } _p++; }
                    e = new Filter(e, name, args);
                    continue;
                }
                return e;
            }
        }

        /// <summary>Checks whether a token is an identifier.</summary>
        /// <remarks>How it works: Starts with a letter or underscore. Purpose: Keyword-argument detection.</remarks>
        private static bool IsIdent(string s) => s.Length > 0 && (char.IsLetter(s[0]) || s[0] == '_');

        /// <summary>Parses a literal, name, list, dict or parenthesised expression.</summary>
        /// <remarks>How it works: Switches on the next token. Purpose: Expression atoms.</remarks>
        private Expr ParsePrimary()
        {
            var t = Next();
            if (t.StartsWith('"')) return new Lit(t[1..]);
            if (char.IsDigit(t[0])) return t.Contains('.') ? new Lit(double.Parse(t, CultureInfo.InvariantCulture)) : new Lit(long.Parse(t, CultureInfo.InvariantCulture));
            switch (t)
            {
                case "true" or "True": return new Lit(true);
                case "false" or "False": return new Lit(false);
                case "none" or "None": return new Lit(null);
                case "(":
                {
                    var e = ParseExpr();
                    Expect(")");
                    return e;
                }
                case "[":
                {
                    var items = new List<Expr>();
                    while (Peek != "]") { items.Add(ParseExpr()); TryWord(","); }
                    _p++;
                    return new ListE(items);
                }
                case "{":
                {
                    var items = new List<(Expr, Expr)>();
                    while (Peek != "}") { var k = ParseExpr(); Expect(":"); items.Add((k, ParseExpr())); TryWord(","); }
                    _p++;
                    return new DictE(items);
                }
            }
            if (IsIdent(t)) return new Name(t);
            throw new TemplateException($"unexpected '{t}'");
        }
    }

    // ------------------------------------------------------------------ evaluation
    /// <summary>Executes template nodes into the output.</summary>
    /// <remarks>How it works: Text, output, if, set and for (with the loop variable), with a depth limit. Purpose: Template evaluation.</remarks>
    private void Exec(List<Node> nodes, Dictionary<string, object?> scope, StringBuilder sb, int depth)
    {
        if (depth > 50) throw new TemplateException("template nests too deeply");
        foreach (var n in nodes)
        {
            switch (n)
            {
                case TextNode t: sb.Append(t.Text); break;
                case OutNode o: sb.Append(Str(Eval(o.E, scope))); break;
                case IfNode i:
                    foreach (var (c, body) in i.Branches)
                        if (c is null || Truthy(Eval(c, scope))) { Exec(body, scope, sb, depth + 1); break; }
                    break;
                case SetNode s:
                    var v = Eval(s.E, scope);
                    if (s.Attr is null) scope[s.Target] = v;
                    else if (scope.TryGetValue(s.Target, out var ns) && ns is Dictionary<string, object?> d) d[s.Attr] = v;
                    else throw new TemplateException($"cannot set {s.Target}.{s.Attr}");
                    break;
                case ForNode f:
                {
                    var items = Iterate(Eval(f.Iter, scope)).ToList();
                    if (f.Filter is not null)
                        items = items.Where(x => { var tmp = new Dictionary<string, object?>(scope); Bind(f.Vars, x, tmp); return Truthy(Eval(f.Filter, tmp)); }).ToList();
                    if (items.Count == 0) { Exec(f.Else, scope, sb, depth + 1); break; }
                    var outer = scope.TryGetValue("loop", out var ol) ? ol : null;
                    for (var k = 0; k < items.Count; k++)
                    {
                        Bind(f.Vars, items[k], scope);
                        scope["loop"] = new Dictionary<string, object?>
                        {
                            ["index"] = (long)k + 1, ["index0"] = (long)k, ["first"] = k == 0, ["last"] = k == items.Count - 1,
                            ["length"] = (long)items.Count, ["revindex"] = (long)(items.Count - k), ["revindex0"] = (long)(items.Count - k - 1),
                            ["previtem"] = k > 0 ? items[k - 1] : null, ["nextitem"] = k + 1 < items.Count ? items[k + 1] : null
                        };
                        Exec(f.Body, scope, sb, depth + 1);
                    }
                    scope["loop"] = outer;
                    break;
                }
            }
        }
    }

    /// <summary>Binds loop variables to an item.</summary>
    /// <remarks>How it works: One variable, or unpacking for several. Purpose: for a, b in items.</remarks>
    private static void Bind(List<string> vars, object? item, Dictionary<string, object?> scope)
    {
        if (vars.Count == 1) { scope[vars[0]] = item; return; }
        var parts = Iterate(item).ToList();
        for (var i = 0; i < vars.Count; i++) scope[vars[i]] = i < parts.Count ? parts[i] : null;
    }

    /// <summary>Iterates a value the Jinja way.</summary>
    /// <remarks>How it works: Strings by character, dicts by key, lists by item, undefined as empty. Purpose: Loops and filters.</remarks>
    private static IEnumerable<object?> Iterate(object? v) => v switch
    {
        null or Undefined => Array.Empty<object?>(),
        string s => s.Select(c => (object?)c.ToString()),
        Dictionary<string, object?> d => d.Keys,
        IEnumerable<object?> e => e,
        _ => throw new TemplateException("value is not iterable")
    };

    /// <summary>Python-style truthiness.</summary>
    /// <remarks>How it works: Empty and zero values are false, undefined is false. Purpose: Conditions.</remarks>
    public static bool Truthy(object? v) => v switch
    {
        null or Undefined => false,
        bool b => b,
        long l => l != 0,
        double d => d != 0,
        string s => s.Length > 0,
        Dictionary<string, object?> d => d.Count > 0,
        ICollection<object?> c => c.Count > 0,
        _ => true
    };

    /// <summary>Converts a value to output text.</summary>
    /// <remarks>How it works: Python-style booleans and numbers, JSON for collections. Purpose: Output.</remarks>
    public static string Str(object? v) => v switch
    {
        null or Undefined => "",
        bool b => b ? "True" : "False",
        double d => d.ToString(CultureInfo.InvariantCulture),
        long l => l.ToString(CultureInfo.InvariantCulture),
        string s => s,
        _ => ToJson(v)
    };

    /// <summary>Serialises a value as JSON.</summary>
    /// <remarks>How it works: System.Text.Json. Purpose: Collections in output.</remarks>
    private static string ToJson(object? v) => JsonSerializer.Serialize(v);

    /// <summary>Evaluates an expression.</summary>
    /// <remarks>How it works: Literals, names, lists, dicts, attributes, indexes, slices, operators, tests, filters and calls. Purpose: Template evaluation.</remarks>
    private object? Eval(Expr e, Dictionary<string, object?> s)
    {
        switch (e)
        {
            case Lit l: return l.V;
            case Name n: return n.N switch
            {
                "namespace" or "range" or "raise_exception" or "strftime_now" or "dict" => n.N,
                _ => s.TryGetValue(n.N, out var v) ? v : Undefined.Value
            };
            case ListE le: return le.Items.Select(x => Eval(x, s)).ToList();
            case DictE de:
            {
                var d = new Dictionary<string, object?>();
                foreach (var (k, v) in de.Items) d[Str(Eval(k, s))] = Eval(v, s);
                return d;
            }
            case Attr a:
            {
                var o = Eval(a.Obj, s);
                if (o is Dictionary<string, object?> d)
                    return d.TryGetValue(a.Name, out var v) ? v : a.Name is "get" or "items" or "keys" or "values" ? new BoundMethod(o, a.Name) : Undefined.Value;
                return o is string or List<object?> ? new BoundMethod(o, a.Name) : Undefined.Value;
            }
            case Index ix:
            {
                var o = Eval(ix.Obj, s);
                var k = Eval(ix.Key, s);
                return o switch
                {
                    Dictionary<string, object?> d => d.TryGetValue(Str(k), out var v) ? v : Undefined.Value,
                    List<object?> list when k is long i => i < 0 ? (list.Count + i >= 0 ? list[(int)(list.Count + i)] : Undefined.Value) : i < list.Count ? list[(int)i] : Undefined.Value,
                    string str when k is long i => i < 0 ? str[(int)(str.Length + i)].ToString() : str[(int)i].ToString(),
                    _ => Undefined.Value
                };
            }
            case Slice sl:
            {
                var o = Eval(sl.Obj, s);
                long? a = sl.Start is null ? null : (long)Num(Eval(sl.Start, s)), b = sl.Stop is null ? null : (long)Num(Eval(sl.Stop, s));
                if (o is List<object?> list) { var (st, en) = Range(list.Count, a, b); return list.Skip(st).Take(Math.Max(0, en - st)).ToList(); }
                if (o is string str) { var (st, en) = Range(str.Length, a, b); return en > st ? str[st..en] : ""; }
                throw new TemplateException("cannot slice");
            }
            case Unary u:
                return u.Op == "not" ? !Truthy(Eval(u.E, s)) : (object)(-Num(Eval(u.E, s)));
            case Binary b: return EvalBinary(b, s);
            case Cond c: return Truthy(Eval(c.Test, s)) ? Eval(c.Then, s) : c.Else is null ? "" : Eval(c.Else, s);
            case Test t:
            {
                var v = Eval(t.Value, s);
                var r = t.Name switch
                {
                    "defined" => v is not Undefined,
                    "undefined" => v is Undefined,
                    "none" => v is null,
                    "string" => v is string,
                    "number" => v is long or double,
                    "integer" => v is long,
                    "boolean" => v is bool,
                    "mapping" => v is Dictionary<string, object?>,
                    "iterable" or "sequence" => v is string or List<object?> or Dictionary<string, object?>,
                    "true" => v is true,
                    "false" => v is false,
                    "even" => Num(v) % 2 == 0,
                    "odd" => Num(v) % 2 != 0,
                    "equalto" or "sameas" => Equals2(v, Eval(t.Args[0], s)),
                    _ => throw new TemplateException($"unknown test '{t.Name}'")
                };
                return t.Negate ? !r : r;
            }
            case Filter f: return ApplyFilter(f.Name, Eval(f.Value, s), f.Args.Select(x => Eval(x, s)).ToList());
            case Call c: return EvalCall(c, s);
            default: throw new TemplateException("unknown expression");
        }
    }

    /// <summary>Normalises slice bounds.</summary>
    /// <remarks>How it works: Handles negative and missing bounds. Purpose: Python-style slicing.</remarks>
    private static (int, int) Range(int len, long? a, long? b)
    {
        int Norm(long v) => (int)Math.Clamp(v < 0 ? len + v : v, 0, len);
        return (a is null ? 0 : Norm(a.Value), b is null ? len : Norm(b.Value));
    }

    private sealed class Undefined { public static readonly Undefined Value = new(); public override string ToString() => ""; }
    private sealed record BoundMethod(object? Target, string Name);

    /// <summary>Evaluates a binary operator.</summary>
    /// <remarks>How it works: Short-circuit and/or, concatenation, arithmetic, comparison and 'in'. Purpose: Template evaluation.</remarks>
    private object? EvalBinary(Binary b, Dictionary<string, object?> s)
    {
        if (b.Op == "and") { var l = Eval(b.L, s); return Truthy(l) ? Eval(b.R, s) : l; }
        if (b.Op == "or") { var l = Eval(b.L, s); return Truthy(l) ? l : Eval(b.R, s); }
        var x = Eval(b.L, s);
        var y = Eval(b.R, s);
        switch (b.Op)
        {
            case "~": return Str(x) + Str(y);
            case "+":
                if (x is string || y is string) return Str(x) + Str(y);
                if (x is List<object?> la && y is List<object?> lb) return la.Concat(lb).ToList();
                return Arith(x, y, (p, q) => p + q);
            case "-": return Arith(x, y, (p, q) => p - q);
            case "*": return x is string str && y is long n ? string.Concat(Enumerable.Repeat(str, (int)Math.Max(0, n))) : Arith(x, y, (p, q) => p * q);
            case "/": return Num(x) / Num(y);
            case "//": return (long)Math.Floor(Num(x) / Num(y));
            case "%": return Arith(x, y, (p, q) => p % q);
            case "==": return Equals2(x, y);
            case "!=": return !Equals2(x, y);
            case "<": return Compare(x, y) < 0;
            case ">": return Compare(x, y) > 0;
            case "<=": return Compare(x, y) <= 0;
            case ">=": return Compare(x, y) >= 0;
            case "in": return y switch
            {
                string hay => hay.Contains(Str(x), StringComparison.Ordinal),
                Dictionary<string, object?> d => d.ContainsKey(Str(x)),
                List<object?> list => list.Any(i => Equals2(i, x)),
                _ => false
            };
        }
        throw new TemplateException($"unknown operator {b.Op}");
    }

    /// <summary>Applies arithmetic and keeps integers as integers.</summary>
    /// <remarks>How it works: Computes on doubles, returns long when both inputs are long. Purpose: Python-like numbers.</remarks>
    private static object Arith(object? x, object? y, Func<double, double, double> f)
    {
        var r = f(Num(x), Num(y));
        return x is long && y is long ? (long)r : r;
    }

    /// <summary>Reads a value as a number.</summary>
    /// <remarks>How it works: Numbers, booleans and numeric strings. Purpose: Arithmetic and comparisons.</remarks>
    private static double Num(object? v) => v switch
    {
        long l => l, double d => d, bool b => b ? 1 : 0,
        string s when double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) => d,
        _ => 0
    };

    /// <summary>Compares two values for equality.</summary>
    /// <remarks>How it works: Treats undefined as none and numbers by value. Purpose: == and in.</remarks>
    private static bool Equals2(object? a, object? b)
    {
        if (a is Undefined) a = null;
        if (b is Undefined) b = null;
        if (a is long or double && b is long or double) return Num(a) == Num(b);
        return Equals(a, b) || (a is string sa && b is string sb && sa == sb);
    }

    /// <summary>Orders two values.</summary>
    /// <remarks>How it works: Strings ordinally, otherwise as numbers. Purpose: &lt; &gt; &lt;= &gt;=.</remarks>
    private static int Compare(object? a, object? b)
        => a is string sa && b is string sb ? string.CompareOrdinal(sa, sb) : Num(a).CompareTo(Num(b));

    /// <summary>Applies a filter.</summary>
    /// <remarks>How it works: trim, length, upper, lower, default, tojson, join, items, replace and more. Purpose: Template filters.</remarks>
    private object? ApplyFilter(string name, object? v, List<object?> args) => name switch
    {
        "trim" => Str(v).Trim(),
        "length" or "count" => (long)(v switch { string s => s.Length, Dictionary<string, object?> d => d.Count, List<object?> l => l.Count, _ => 0 }),
        "upper" => Str(v).ToUpperInvariant(),
        "lower" => Str(v).ToLowerInvariant(),
        "capitalize" => Str(v) is { Length: > 0 } s ? char.ToUpperInvariant(s[0]) + s[1..].ToLowerInvariant() : "",
        "title" => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(Str(v).ToLowerInvariant()),
        "default" or "d" => v is Undefined || (args.Count > 1 && Truthy(args[1]) && !Truthy(v)) ? (args.Count > 0 ? args[0] : "") : v,
        "tojson" => JsonSerializer.Serialize(Plain(v), new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping, WriteIndented = args.Count > 0 && args[0] is long and > 0 }),
        "string" => Str(v),
        "int" => (long)Num(v),
        "float" => Num(v),
        "abs" => Math.Abs(Num(v)),
        "first" => Iterate(v).FirstOrDefault(),
        "last" => Iterate(v).LastOrDefault(),
        "list" => Iterate(v).ToList(),
        "join" => string.Join(args.Count > 0 ? Str(args[0]) : "", Iterate(v).Select(Str)),
        "items" => v is Dictionary<string, object?> d ? d.Select(kv => (object?)new List<object?> { kv.Key, kv.Value }).ToList() : new List<object?>(),
        "safe" or "e" or "escape" => v,
        "replace" => Str(v).Replace(Str(args[0]), Str(args.ElementAtOrDefault(1))),
        "reverse" => v is string rs ? new string(rs.Reverse().ToArray()) : Iterate(v).Reverse().ToList(),
        "unique" => Iterate(v).Distinct().ToList(),
        _ => throw new TemplateException($"unknown filter '{name}'")
    };

    /// <summary>Turns undefined into null.</summary>
    /// <remarks>How it works: Used before JSON output. Purpose: tojson of missing values.</remarks>
    private static object? Plain(object? v) => v is Undefined ? null : v;

    /// <summary>Evaluates a function or method call.</summary>
    /// <remarks>How it works: Built-ins (namespace, range, raise_exception, strftime_now, dict) and string, dict and list methods. Purpose: Template functions.</remarks>
    private object? EvalCall(Call c, Dictionary<string, object?> s)
    {
        var fn = Eval(c.Fn, s);
        var args = c.Args.Select(a => Eval(a, s)).ToList();
        if (fn is string builtin && c.Fn is Name)
        {
            switch (builtin)
            {
                case "namespace":
                {
                    var ns = new Dictionary<string, object?>();
                    foreach (var (k, e) in c.Kwargs) ns[k] = Eval(e, s);
                    return ns;
                }
                case "dict":
                {
                    var d = new Dictionary<string, object?>();
                    foreach (var (k, e) in c.Kwargs) d[k] = Eval(e, s);
                    return d;
                }
                case "range":
                {
                    long a = 0, b2, st = 1;
                    if (args.Count == 1) b2 = (long)Num(args[0]);
                    else { a = (long)Num(args[0]); b2 = (long)Num(args[1]); if (args.Count > 2) st = (long)Num(args[2]); }
                    var list = new List<object?>();
                    if (st == 0) throw new TemplateException("range step 0");
                    for (var i = a; st > 0 ? i < b2 : i > b2; i += st) { list.Add(i); if (list.Count > 100_000) break; }
                    return list;
                }
                case "raise_exception": throw new TemplateException("template raised: " + Str(args.FirstOrDefault()));
                case "strftime_now": return DateTime.Now.ToString(ConvertStrftime(Str(args.FirstOrDefault())), CultureInfo.InvariantCulture);
            }
        }
        if (fn is BoundMethod m)
        {
            if (m.Target is string str)
            {
                return m.Name switch
                {
                    "strip" => args.Count > 0 ? str.Trim(Str(args[0]).ToCharArray()) : str.Trim(),
                    "lstrip" => args.Count > 0 ? str.TrimStart(Str(args[0]).ToCharArray()) : str.TrimStart(),
                    "rstrip" => args.Count > 0 ? str.TrimEnd(Str(args[0]).ToCharArray()) : str.TrimEnd(),
                    "upper" => str.ToUpperInvariant(),
                    "lower" => str.ToLowerInvariant(),
                    "title" => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(str.ToLowerInvariant()),
                    "startswith" => str.StartsWith(Str(args[0]), StringComparison.Ordinal),
                    "endswith" => str.EndsWith(Str(args[0]), StringComparison.Ordinal),
                    "replace" => str.Replace(Str(args[0]), Str(args[1])),
                    "split" => (args.Count > 0 ? str.Split(Str(args[0])) : str.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Select(x => (object?)x).ToList(),
                    "find" => (long)str.IndexOf(Str(args[0]), StringComparison.Ordinal),
                    "format" => string.Format(CultureInfo.InvariantCulture, str.Replace("{}", "{0}"), args.Select(Str).ToArray<object>()),
                    _ => throw new TemplateException($"unknown string method '{m.Name}'")
                };
            }
            if (m.Target is Dictionary<string, object?> d)
            {
                return m.Name switch
                {
                    "get" => d.TryGetValue(Str(args[0]), out var v) ? v : args.ElementAtOrDefault(1),
                    "items" => d.Select(kv => (object?)new List<object?> { kv.Key, kv.Value }).ToList(),
                    "keys" => d.Keys.Select(k => (object?)k).ToList(),
                    "values" => d.Values.ToList(),
                    _ => throw new TemplateException($"unknown dict method '{m.Name}'")
                };
            }
            if (m.Target is List<object?> list && m.Name == "append") { list.Add(args.FirstOrDefault()); return ""; }
        }
        throw new TemplateException("unsupported call");
    }

    /// <summary>Converts a strftime format to .NET.</summary>
    /// <remarks>How it works: Maps common % codes. Purpose: strftime_now in templates.</remarks>
    private static string ConvertStrftime(string f) => f.Replace("%d", "dd").Replace("%b", "MMM").Replace("%B", "MMMM").Replace("%Y", "yyyy").Replace("%m", "MM").Replace("%H", "HH").Replace("%M", "mm");
}
