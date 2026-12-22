using System;
using System.Collections.Generic;
using System.Text;

namespace UniBlocks.Parsing
{
    public enum TK { Ident, Number, String, Char, Punct, Directive, EOF }

    public class Token
    {
        public TK Kind;
        public string Text;
        public int Start, End;
        public override string ToString() => Text;
    }

    public enum NK
    {
        // expressions
        Literal, Name, Member, Call, Index, Binary, Unary, Postfix, Assign, Cond, Paren, New, Cast, Lambda, Typeof,
        // statements
        ExprStmt, Block, If, While, For, Return, Break, Continue, YieldReturn, YieldBreak, LocalDecl, Declarator, Empty, RawStmt, Foreach
    }

    public class Node
    {
        public NK Kind;
        public string Text;          // name, operator, type …
        public string LitKind;       // num, str, char, bool, null, istr
        public readonly List<Node> Kids = new List<Node>();
        public int Start, End;       // source span

        public Node(NK k, string text = null) { Kind = k; Text = text; }
        public Node Kid(int i) => i < Kids.Count ? Kids[i] : null;
    }

    public class ParseError : Exception
    {
        public ParseError(string m) : base(m) { }
    }

    // ====================================================================== lexer

    public static class Lexer
    {
        static readonly string[] ops =
        {
            "<<=", "??=", "=>", "==", "!=", "<=", ">=", "&&", "||", "++", "--", "+=", "-=", "*=", "/=", "%=",
            "&=", "|=", "^=", "<<", "??", "?.", "::", "->"
        };

        public static List<Token> Lex(string s)
        {
            var list = new List<Token>();
            int i = 0, n = s.Length;
            bool lineStart = true;
            while (i < n)
            {
                char c = s[i];
                if (c == '\n') { lineStart = true; i++; continue; }
                if (char.IsWhiteSpace(c)) { i++; continue; }
                int start = i;
                if (c == '#' && lineStart)
                {
                    while (i < n && s[i] != '\n') i++;
                    list.Add(new Token { Kind = TK.Directive, Text = s.Substring(start, i - start).TrimEnd(), Start = start, End = i });
                    continue;
                }
                lineStart = false;
                if (c == '/' && i + 1 < n && s[i + 1] == '/') { while (i < n && s[i] != '\n') i++; continue; }
                if (c == '/' && i + 1 < n && s[i + 1] == '*')
                {
                    i += 2;
                    while (i + 1 < n && !(s[i] == '*' && s[i + 1] == '/')) i++;
                    i = Math.Min(n, i + 2);
                    continue;
                }
                // strings: "…", @"…", $"…", $@"…", @$"…"
                int q = i;
                bool verbatim = false, interp = false;
                while (q < n && (s[q] == '@' || s[q] == '$') && q - i < 2)
                {
                    if (s[q] == '@') verbatim = true; else interp = true;
                    q++;
                }
                if (q < n && s[q] == '"' && (q > i || c == '"'))
                {
                    i = q + 1;
                    int depth = 0;
                    while (i < n)
                    {
                        char d = s[i];
                        if (!verbatim && d == '\\') { i += 2; continue; }
                        if (verbatim && d == '"' && i + 1 < n && s[i + 1] == '"') { i += 2; continue; }
                        if (interp && d == '{') { if (i + 1 < n && s[i + 1] == '{') { i += 2; continue; } depth++; }
                        else if (interp && d == '}' && depth > 0) depth--;
                        else if (d == '"' && depth == 0) { i++; break; }
                        i++;
                    }
                    list.Add(new Token { Kind = TK.String, Text = s.Substring(start, i - start), Start = start, End = i });
                    continue;
                }
                if (c == '\'')
                {
                    i++;
                    while (i < n && s[i] != '\'') { if (s[i] == '\\') i++; i++; }
                    i = Math.Min(n, i + 1);
                    list.Add(new Token { Kind = TK.Char, Text = s.Substring(start, i - start), Start = start, End = i });
                    continue;
                }
                if (char.IsLetter(c) || c == '_' || (c == '@' && i + 1 < n && (char.IsLetter(s[i + 1]) || s[i + 1] == '_')))
                {
                    i++;
                    while (i < n && (char.IsLetterOrDigit(s[i]) || s[i] == '_')) i++;
                    list.Add(new Token { Kind = TK.Ident, Text = s.Substring(start, i - start), Start = start, End = i });
                    continue;
                }
                if (char.IsDigit(c) || (c == '.' && i + 1 < n && char.IsDigit(s[i + 1])))
                {
                    if (c == '0' && i + 1 < n && (s[i + 1] == 'x' || s[i + 1] == 'X'))
                    {
                        i += 2;
                        while (i < n && (Uri.IsHexDigit(s[i]) || s[i] == '_')) i++;
                    }
                    else
                    {
                        while (i < n && (char.IsDigit(s[i]) || s[i] == '_')) i++;
                        if (i + 1 < n && s[i] == '.' && char.IsDigit(s[i + 1])) { i++; while (i < n && char.IsDigit(s[i])) i++; }
                        if (i < n && (s[i] == 'e' || s[i] == 'E'))
                        {
                            int k = i + 1;
                            if (k < n && (s[k] == '+' || s[k] == '-')) k++;
                            if (k < n && char.IsDigit(s[k])) { i = k; while (i < n && char.IsDigit(s[i])) i++; }
                        }
                    }
                    while (i < n && "fFdDmMuUlL".IndexOf(s[i]) >= 0) i++;
                    list.Add(new Token { Kind = TK.Number, Text = s.Substring(start, i - start), Start = start, End = i });
                    continue;
                }
                string op = null;
                foreach (var o in ops)
                    if (string.CompareOrdinal(s, i, o, 0, o.Length) == 0) { op = o; break; }
                op ??= c.ToString();
                i += op.Length;
                list.Add(new Token { Kind = TK.Punct, Text = op, Start = start, End = i });
            }
            list.Add(new Token { Kind = TK.EOF, Text = "", Start = n, End = n });
            return list;
        }
    }

    // ====================================================================== file structure

    public class MemberInfo
    {
        public string Kind;                 // "field", "method", "raw"
        public string Attributes = "";      // attribute text, e.g. "[SerializeField] [Range(0,1)]"
        public List<string> Modifiers = new List<string>();
        public string Type;                 // field type / method return type
        public string Name;
        public Node Init;                   // field initializer
        public List<(string type, string name)> Params = new List<(string, string)>();
        public bool SimpleParams = true;
        public Node Body;                   // method body (Block) or null for expression-bodied
        public int Start, End;
        public int DeclaratorCount = 1;
    }

    public class FileInfo
    {
        public List<string> Usings = new List<string>();
        public string Namespace = "";
        public string ClassAttributes = "";
        public string ClassName;
        public string BaseList = "";
        public string ClassModifiers = "public";
        public List<MemberInfo> Members = new List<MemberInfo>();
        public StringBuilder Trailing = new StringBuilder();
        public bool Found;
    }

    // ====================================================================== parser

    public class Parser
    {
        readonly string src;
        readonly List<Token> t;
        int p;

        public Parser(string source)
        {
            src = source;
            t = Lexer.Lex(source);
        }

        public string Source => src;
        public string Slice(int start, int end) => src.Substring(start, Math.Max(0, end - start));
        public string Slice(Node n) => Slice(n.Start, n.End);

        Token Cur => t[p];
        Token Peek(int k = 1) => t[Math.Min(p + k, t.Count - 1)];
        bool Is(string s) => (Cur.Kind == TK.Punct || Cur.Kind == TK.Ident) && Cur.Text == s;
        bool IsAt(int k, string s) => (Peek(k).Kind == TK.Punct || Peek(k).Kind == TK.Ident) && Peek(k).Text == s;
        Token Next() => t[p < t.Count - 1 ? p++ : p];
        int PrevEnd => p > 0 ? t[p - 1].End : 0;

        Token Expect(string s)
        {
            if (!Is(s)) throw new ParseError($"'{s}' expected near '{Cur.Text}'");
            return Next();
        }

        bool Accept(string s)
        {
            if (!Is(s)) return false;
            Next();
            return true;
        }

        static readonly HashSet<string> modifiers = new HashSet<string>
        {
            "public", "private", "protected", "internal", "static", "readonly", "const", "virtual", "override",
            "abstract", "sealed", "new", "async", "extern", "partial", "unsafe", "volatile"
        };

        static readonly HashSet<string> keywords = new HashSet<string>
        {
            "if", "else", "while", "for", "foreach", "do", "switch", "case", "default", "return", "break", "continue",
            "yield", "new", "class", "struct", "enum", "interface", "using", "namespace", "try", "catch", "finally",
            "throw", "lock", "goto", "is", "as", "in", "out", "ref", "params", "this", "base", "typeof", "true", "false",
            "null", "void", "var", "await", "checked", "unchecked", "fixed", "delegate", "event", "operator"
        };

        // ------------------------------------------------------------------ file

        public FileInfo ParseFile()
        {
            var f = new FileInfo();
            p = 0;
            while (Cur.Kind != TK.EOF)
            {
                if (Is("using") && !IsAt(1, "("))
                {
                    Next();
                    int s = Cur.Start;
                    while (!Is(";") && Cur.Kind != TK.EOF) Next();
                    f.Usings.Add(Slice(s, Cur.Start).Trim());
                    Accept(";");
                    continue;
                }
                if (Is("namespace") && !f.Found)
                {
                    Next();
                    int s = Cur.Start;
                    while (!Is("{") && !Is(";") && Cur.Kind != TK.EOF) Next();
                    f.Namespace = Slice(s, Cur.Start).Trim();
                    Next();   // '{' or ';' — types inside are read by the same loop; a trailing '}' is skipped below
                    continue;
                }
                if (Is("}") || Is(";")) { Next(); continue; }

                int declStart = Cur.Start, declTok = p;
                var attrs = Attributes();
                var mods = new List<string>();
                while (Cur.Kind == TK.Ident && modifiers.Contains(Cur.Text)) mods.Add(Next().Text);
                if (Is("class") && !f.Found)
                {
                    f.ClassModifiers = string.Join(" ", mods);
                    Next();
                    f.ClassName = Next().Text;
                    if (Is("<")) throw new ParseError("generic classes are not supported");
                    if (Accept(":"))
                    {
                        int s = Cur.Start;
                        while (!Is("{") && Cur.Kind != TK.EOF) Next();
                        f.BaseList = Slice(s, Cur.Start).Trim();
                    }
                    f.ClassAttributes = attrs;
                    Expect("{");
                    f.Found = true;
                    ClassBody(f);
                    continue;
                }
                // any other type: keep its text verbatim
                p = declTok;
                int end = SkipMember();
                if (end <= declStart) { Next(); continue; }
                f.Trailing.Append(Indented(declStart, end)).Append("\n\n");
            }
            return f;
        }

        /// <summary>A source span with its first line's indentation restored, then dedented.</summary>
        public string Indented(int start, int end)
        {
            int col = 0, k = start - 1;
            while (k >= 0 && (src[k] == ' ' || src[k] == '\t')) { k--; col++; }
            if (k >= 0 && src[k] != '\n') col = 0;
            return string.Join("\n", UniBlocks.CSharpGenerator.Lines(new string(' ', col) + Slice(start, end)));
        }

        string Attributes()
        {
            var sb = new StringBuilder();
            while (Is("["))
            {
                int s = Cur.Start, depth = 0;
                do
                {
                    if (Is("[")) depth++;
                    else if (Is("]")) depth--;
                    Next();
                } while (depth > 0 && Cur.Kind != TK.EOF);
                if (sb.Length > 0) sb.Append(' ');
                sb.Append(Slice(s, PrevEnd));
            }
            return sb.ToString();
        }

        /// <summary>Skips one member/type declaration; returns its end offset.</summary>
        int SkipMember()
        {
            int depth = 0;
            while (Cur.Kind != TK.EOF)
            {
                if (Cur.Kind == TK.Directive && depth == 0) { var d = Next(); return d.End; }
                if (Is("{") || Is("(") || Is("[")) depth++;
                else if (Is("}") || Is(")") || Is("]"))
                {
                    if (depth == 0) return Cur.Start;   // closing brace of the enclosing scope
                    depth--;
                    if (depth == 0 && Is("}"))
                    {
                        var e = Next();
                        if (Is(";") || Is("=")) continue;   // "{ get; set; } = x;" or "};"
                        return e.End;
                    }
                }
                else if (Is(";") && depth == 0) return Next().End;
                Next();
            }
            return src.Length;
        }

        void ClassBody(FileInfo f)
        {
            while (!Is("}") && Cur.Kind != TK.EOF)
            {
                int startTok = p, start = Cur.Start;
                if (Cur.Kind == TK.Directive && Cur.Text.StartsWith("#if"))
                {
                    // keep a whole #if … #endif region together, in place
                    int depth = 0, end = Cur.End;
                    while (Cur.Kind != TK.EOF)
                    {
                        if (Cur.Kind == TK.Directive)
                        {
                            if (Cur.Text.StartsWith("#if")) depth++;
                            else if (Cur.Text.StartsWith("#endif")) depth--;
                        }
                        end = Next().End;
                        if (depth == 0) break;
                    }
                    f.Members.Add(new MemberInfo { Kind = "raw", Start = start, End = end });
                    continue;
                }
                try
                {
                    var m = Member();
                    m.Start = start;
                    m.End = PrevEnd;
                    f.Members.Add(m);
                }
                catch (ParseError)
                {
                    p = startTok;
                    int end = SkipMember();
                    if (end <= start) { Next(); continue; }
                    f.Members.Add(new MemberInfo { Kind = "raw", Start = start, End = end });
                }
            }
            Accept("}");
        }

        MemberInfo Member()
        {
            if (Cur.Kind == TK.Directive) throw new ParseError("directive");
            var m = new MemberInfo { Attributes = Attributes() };
            while (Cur.Kind == TK.Ident && modifiers.Contains(Cur.Text)) m.Modifiers.Add(Next().Text);
            if (Cur.Kind != TK.Ident || Is("class") || Is("struct") || Is("enum") || Is("interface") || Is("delegate")
                || Is("event") || Is("operator") || Is("implicit") || Is("explicit") || Is("~"))
                throw new ParseError("unsupported member");
            m.Type = ParseType();
            if (Is("(")) throw new ParseError("constructor");
            if (Cur.Kind != TK.Ident) throw new ParseError("member name expected");
            m.Name = Next().Text;
            if (Is("("))
            {
                m.Kind = "method";
                Next();
                while (!Is(")"))
                {
                    if (Is("[") || Is("ref") || Is("out") || Is("in") || Is("params") || Is("this")) m.SimpleParams = false;
                    Attributes();
                    while (Is("ref") || Is("out") || Is("in") || Is("params") || Is("this")) Next();
                    var pt = ParseType();
                    var pn = Next().Text;
                    if (Accept("=")) { m.SimpleParams = false; ParseExpression(); }
                    m.Params.Add((pt, pn));
                    if (!Accept(",")) break;
                }
                Expect(")");
                if (Is("where")) throw new ParseError("constraints");
                if (Is("{")) m.Body = ParseBlock();
                else if (Accept("=>")) { ParseExpression(); Expect(";"); }
                else Expect(";");
                return m;
            }
            if (Is("{") || Is("=>")) throw new ParseError("property");
            m.Kind = "field";
            if (Accept("=")) m.Init = ParseExpression();
            while (Accept(","))
            {
                m.DeclaratorCount++;
                Next();
                if (Accept("=")) ParseExpression();
            }
            Expect(";");
            return m;
        }

        // ------------------------------------------------------------------ types

        public string ParseType()
        {
            int s = Cur.Start;
            if (Is("(")) throw new ParseError("tuple type");
            if (Cur.Kind != TK.Ident) throw new ParseError("type expected");
            Next();
            while (true)
            {
                if (Is("<")) TypeArgs();
                if ((Is(".") || Is("::")) && Peek().Kind == TK.Ident) { Next(); Next(); continue; }
                break;
            }
            while (Is("[") && (IsAt(1, "]") || IsAt(1, ",")))
            {
                Next();
                while (Accept(",")) { }
                Expect("]");
            }
            if (Is("?") && !(Peek().Kind == TK.Ident || Peek().Kind == TK.Number || IsAt(1, "(") || IsAt(1, "!") || IsAt(1, "-"))) Next();
            return Compact(Slice(s, PrevEnd));
        }

        void TypeArgs()
        {
            Expect("<");
            ParseType();
            while (Accept(",")) ParseType();
            Expect(">");
        }

        static string Compact(string s)
        {
            var sb = new StringBuilder();
            foreach (var c in s) if (!char.IsWhiteSpace(c)) sb.Append(c);
            return sb.ToString();
        }

        bool TryTypeArgs(out string text)
        {
            int save = p, s = Cur.Start;
            text = null;
            try
            {
                TypeArgs();
                if (Is("(") || Is(".") || Is(")") || Is(";") || Is(",")) { text = Compact(Slice(s, PrevEnd)); return true; }
            }
            catch (ParseError) { }
            p = save;
            return false;
        }

        // ------------------------------------------------------------------ statements

        public List<Node> ParseStatementList()
        {
            p = 0;
            var l = new List<Node>();
            while (Cur.Kind != TK.EOF) l.Add(Statement());
            return l;
        }

        public Node ParseSingleExpression()
        {
            p = 0;
            var e = ParseExpression();
            if (Cur.Kind != TK.EOF) throw new ParseError("extra tokens");
            return e;
        }

        Node ParseBlock()
        {
            var b = new Node(NK.Block) { Start = Cur.Start };
            Expect("{");
            while (!Is("}") && Cur.Kind != TK.EOF) b.Kids.Add(Statement());
            Expect("}");
            b.End = PrevEnd;
            return b;
        }

        static readonly HashSet<string> rawKeywords = new HashSet<string>
        { "do", "switch", "try", "using", "lock", "goto", "throw", "fixed", "unsafe", "checked", "unchecked" };

        Node Statement()
        {
            int startTok = p, start = Cur.Start;
            if (Cur.Kind == TK.Directive) { var d = Next(); return new Node(NK.RawStmt, d.Text) { Start = d.Start, End = d.End }; }
            if (Is("{")) return ParseBlock();
            try
            {
                if (Cur.Kind == TK.Ident && rawKeywords.Contains(Cur.Text)) throw new ParseError("raw keyword");
                var n = StatementCore();
                n.Start = start;
                n.End = PrevEnd;
                return n;
            }
            catch (ParseError)
            {
                p = startTok;
                int end = RawCapture();
                if (p == startTok) { Next(); end = PrevEnd; }   // always make progress
                return new Node(NK.RawStmt, Slice(start, end)) { Start = start, End = end };
            }
        }

        /// <summary>Consumes one statement of any shape and returns its end offset.</summary>
        int RawCapture()
        {
            bool isDo = Is("do");
            int depth = 0;
            while (Cur.Kind != TK.EOF)
            {
                if (Is("{") || Is("(") || Is("[")) { depth++; Next(); continue; }
                if (Is("}") || Is(")") || Is("]"))
                {
                    if (depth == 0) return PrevEnd;
                    depth--;
                    var e = Next();
                    if (depth == 0 && e.Text == "}")
                    {
                        if (Is("else") || Is("catch") || Is("finally")) continue;
                        if (isDo && Is("while")) continue;
                        if (Is(";") || Is(")") || Is(",") || Is(".")) continue;
                        return e.End;
                    }
                    continue;
                }
                if (Is(";") && depth == 0)
                {
                    var e = Next();
                    if (Is("else")) continue;
                    return e.End;
                }
                Next();
            }
            return src.Length;
        }

        Node StatementCore()
        {
            if (Accept(";")) return new Node(NK.Empty);
            if (Is("if"))
            {
                Next(); Expect("(");
                var n = new Node(NK.If);
                n.Kids.Add(ParseExpression());
                Expect(")");
                n.Kids.Add(Statement());
                if (Accept("else")) n.Kids.Add(Statement());
                return n;
            }
            if (Is("while"))
            {
                Next(); Expect("(");
                var n = new Node(NK.While);
                n.Kids.Add(ParseExpression());
                Expect(")");
                n.Kids.Add(Statement());
                return n;
            }
            if (Is("for"))
            {
                Next(); Expect("(");
                var n = new Node(NK.For);
                // init
                if (Is(";")) n.Kids.Add(new Node(NK.Empty));
                else n.Kids.Add(TryLocalDecl(out var decl) ? decl : ExprList());
                Expect(";");
                n.Kids.Add(Is(";") ? new Node(NK.Empty) : ParseExpression());
                Expect(";");
                n.Kids.Add(Is(")") ? new Node(NK.Empty) : ExprList());
                Expect(")");
                n.Kids.Add(Statement());
                return n;
            }
            if (Is("foreach"))
            {
                // foreach (Type name in expr) body  →  Foreach(Text = type) [Declarator name, expr, body]
                Next(); Expect("(");
                var type = ParseType();
                if (Cur.Kind != TK.Ident || keywords.Contains(Cur.Text)) throw new ParseError("foreach variable");
                var n = new Node(NK.Foreach, type);
                n.Kids.Add(new Node(NK.Declarator, Next().Text));
                Expect("in");
                n.Kids.Add(ParseExpression());
                Expect(")");
                n.Kids.Add(Statement());
                return n;
            }
            if (Is("return"))
            {
                Next();
                var n = new Node(NK.Return);
                if (!Is(";")) n.Kids.Add(ParseExpression());
                Expect(";");
                return n;
            }
            if (Is("break")) { Next(); Expect(";"); return new Node(NK.Break); }
            if (Is("continue")) { Next(); Expect(";"); return new Node(NK.Continue); }
            if (Is("yield") && (IsAt(1, "return") || IsAt(1, "break")))
            {
                Next();
                if (Accept("break")) { Expect(";"); return new Node(NK.YieldBreak); }
                Next();
                var n = new Node(NK.YieldReturn);
                n.Kids.Add(ParseExpression());
                Expect(";");
                return n;
            }
            if (TryLocalDecl(out var local))
            {
                Expect(";");
                return local;
            }
            var es = new Node(NK.ExprStmt);
            es.Kids.Add(ParseExpression());
            Expect(";");
            return es;
        }

        Node ExprList()
        {
            var b = new Node(NK.Block) { Start = Cur.Start };
            do
            {
                var es = new Node(NK.ExprStmt) { Start = Cur.Start };
                es.Kids.Add(ParseExpression());
                es.End = PrevEnd;
                b.Kids.Add(es);
            } while (Accept(","));
            b.End = PrevEnd;
            return b;
        }

        bool TryLocalDecl(out Node decl)
        {
            decl = null;
            if (Cur.Kind != TK.Ident || (keywords.Contains(Cur.Text) && !Is("var"))) return false;
            int save = p, start = Cur.Start;
            try
            {
                var type = ParseType();
                if (Cur.Kind != TK.Ident || keywords.Contains(Cur.Text) || !(IsAt(1, "=") || IsAt(1, ";") || IsAt(1, ",")))
                {
                    p = save;
                    return false;
                }
                decl = new Node(NK.LocalDecl, type) { Start = start };
                do
                {
                    var d = new Node(NK.Declarator, Next().Text);
                    if (Accept("=")) d.Kids.Add(ParseExpression());
                    decl.Kids.Add(d);
                } while (Accept(","));
                decl.End = PrevEnd;
                return true;
            }
            catch (ParseError)
            {
                p = save;
                return false;
            }
        }

        // ------------------------------------------------------------------ expressions

        static readonly HashSet<string> assignOps = new HashSet<string>
        { "=", "+=", "-=", "*=", "/=", "%=", "&=", "|=", "^=", "<<=", "??=" };

        static readonly string[][] binaryLevels =
        {
            new[] { "??" }, new[] { "||" }, new[] { "&&" }, new[] { "|" }, new[] { "^" }, new[] { "&" },
            new[] { "==", "!=" }, new[] { "<", ">", "<=", ">=" }, new[] { "<<", ">>" }, new[] { "+", "-" }, new[] { "*", "/", "%" }
        };

        public Node ParseExpression()
        {
            int start = Cur.Start;
            if (LooksLikeLambda())
            {
                var lam = new Node(NK.Lambda) { Start = start };
                int ps = Cur.Start;
                while (!Is("=>")) Next();
                lam.Text = Compact(Slice(ps, Cur.Start));
                Next();
                if (Is("{")) throw new ParseError("block lambda");
                lam.Kids.Add(ParseExpression());
                lam.End = PrevEnd;
                return lam;
            }
            var left = Conditional();
            if (Cur.Kind == TK.Punct && (assignOps.Contains(Cur.Text) || (Is(">") && IsAt(1, ">=") && Peek().Start == Cur.End)))
            {
                string op = Next().Text;
                if (op == ">") { Next(); op = ">>="; }
                var n = new Node(NK.Assign, op) { Start = start };
                n.Kids.Add(left);
                n.Kids.Add(ParseExpression());
                n.End = PrevEnd;
                return n;
            }
            return left;
        }

        bool LooksLikeLambda()
        {
            if (Cur.Kind == TK.Ident && IsAt(1, "=>")) return true;
            if (!Is("(")) return false;
            int depth = 0, k = 0;
            while (true)
            {
                var tk = Peek(k);
                if (tk.Kind == TK.EOF) return false;
                if (tk.Text == "(") depth++;
                else if (tk.Text == ")") { depth--; if (depth == 0) return Peek(k + 1).Text == "=>"; }
                k++;
            }
        }

        Node Conditional()
        {
            int start = Cur.Start;
            var c = Binary(0);
            if (Is("?") && !IsAt(1, "."))
            {
                Next();
                var n = new Node(NK.Cond) { Start = start };
                n.Kids.Add(c);
                n.Kids.Add(ParseExpression());
                Expect(":");
                n.Kids.Add(ParseExpression());
                n.End = PrevEnd;
                return n;
            }
            return c;
        }

        Node Binary(int level)
        {
            if (level >= binaryLevels.Length) return Unary();
            int start = Cur.Start;
            var left = Binary(level + 1);
            while (true)
            {
                string op = null;
                if (Cur.Kind == TK.Punct)
                {
                    foreach (var o in binaryLevels[level])
                    {
                        if (o == ">>") { if (Is(">") && IsAt(1, ">") && Peek().Start == Cur.End) { op = ">>"; } }
                        else if (Is(o)) { op = o; }
                    }
                    if (op == ">" && IsAt(1, ">") && Peek().Start == Cur.End) op = null;   // part of >>
                }
                if (level == 7 && (Is("is") || Is("as"))) throw new ParseError("is/as");
                if (op == null) return left;
                Next();
                if (op == ">>") Next();
                var n = new Node(NK.Binary, op) { Start = start };
                n.Kids.Add(left);
                n.Kids.Add(Binary(level + 1));
                n.End = PrevEnd;
                left = n;
            }
        }

        static readonly HashSet<string> primitive = new HashSet<string>
        { "int", "float", "double", "bool", "string", "long", "short", "byte", "char", "decimal", "uint", "ulong", "ushort", "sbyte", "object" };

        Node Unary()
        {
            int start = Cur.Start;
            if (Cur.Kind == TK.Punct && (Is("!") || Is("-") || Is("+") || Is("~") || Is("++") || Is("--")))
            {
                var n = new Node(NK.Unary, Next().Text) { Start = start };
                n.Kids.Add(Unary());
                n.End = PrevEnd;
                return n;
            }
            if (Is("await")) throw new ParseError("await");
            if (Is("(") && TryCast(out var cast)) return cast;
            return Postfix(Primary());
        }

        bool TryCast(out Node cast)
        {
            cast = null;
            int save = p, start = Cur.Start;
            try
            {
                Next();
                var type = ParseType();
                if (!Is(")")) { p = save; return false; }
                Next();
                bool prim = primitive.Contains(type);
                var nt = Cur;
                bool ok = nt.Kind == TK.Ident && !keywords.Contains(nt.Text) || nt.Kind == TK.Number || nt.Kind == TK.String
                          || nt.Kind == TK.Char || nt.Text == "(" || nt.Text == "this" || nt.Text == "new" || nt.Text == "true"
                          || nt.Text == "false" || nt.Text == "null" || (prim && (nt.Text == "-" || nt.Text == "!" || nt.Text == "~" || nt.Text == "+"));
                if (!ok) { p = save; return false; }
                cast = new Node(NK.Cast, type) { Start = start };
                cast.Kids.Add(Unary());
                cast.End = PrevEnd;
                return true;
            }
            catch (ParseError)
            {
                p = save;
                return false;
            }
        }

        Node Primary()
        {
            var tk = Cur;
            int start = tk.Start;
            switch (tk.Kind)
            {
                case TK.Number: Next(); return new Node(NK.Literal, tk.Text) { LitKind = "num", Start = start, End = tk.End };
                case TK.String:
                    Next();
                    return new Node(NK.Literal, tk.Text) { LitKind = tk.Text.StartsWith("$") || tk.Text.StartsWith("@$") ? "istr" : "str", Start = start, End = tk.End };
                case TK.Char: Next(); return new Node(NK.Literal, tk.Text) { LitKind = "char", Start = start, End = tk.End };
            }
            if (Is("("))
            {
                Next();
                var n = new Node(NK.Paren) { Start = start };
                n.Kids.Add(ParseExpression());
                Expect(")");
                n.End = PrevEnd;
                return n;
            }
            if (Is("true") || Is("false")) { Next(); return new Node(NK.Literal, tk.Text) { LitKind = "bool", Start = start, End = tk.End }; }
            if (Is("null")) { Next(); return new Node(NK.Literal, "null") { LitKind = "null", Start = start, End = tk.End }; }
            if (Is("new"))
            {
                Next();
                if (Is("[") || Is("{") || Is("(")) throw new ParseError("anonymous new");
                var type = ParseType();
                if (!Is("(")) throw new ParseError("array/initializer new");
                var n = new Node(NK.New, type) { Start = start };
                Args(n, ")");
                if (Is("{")) throw new ParseError("object initializer");
                n.End = PrevEnd;
                return n;
            }
            if (Is("typeof"))
            {
                Next(); Expect("(");
                var n = new Node(NK.Typeof, ParseType()) { Start = start };
                Expect(")");
                n.End = PrevEnd;
                return n;
            }
            if (Is("default") && IsAt(1, "(")) throw new ParseError("default(T)");
            if (tk.Kind == TK.Ident && (!keywords.Contains(tk.Text) || Is("this") || Is("base") || Is("default") || Is("var")))
            {
                Next();
                string name = tk.Text;
                if (primitive.Contains(name) && Is(".")) { /* int.Parse etc. */ }
                if (Is("<") && TryTypeArgs(out var targs)) name += targs;
                return new Node(NK.Name, name) { Start = start, End = PrevEnd };
            }
            throw new ParseError($"unexpected '{tk.Text}'");
        }

        Node Postfix(Node e)
        {
            while (true)
            {
                int start = e.Start;
                if (Is(".") && Peek().Kind == TK.Ident)
                {
                    Next();
                    string name = Next().Text;
                    if (Is("<") && TryTypeArgs(out var targs)) name += targs;
                    var m = new Node(NK.Member, name) { Start = start };
                    m.Kids.Add(e);
                    m.End = PrevEnd;
                    e = m;
                    continue;
                }
                if (Is("?.")) throw new ParseError("null-conditional");
                if (Is("("))
                {
                    var c = new Node(NK.Call) { Start = start };
                    c.Kids.Add(e);
                    Args(c, ")");
                    c.End = PrevEnd;
                    e = c;
                    continue;
                }
                if (Is("["))
                {
                    var ix = new Node(NK.Index) { Start = start };
                    ix.Kids.Add(e);
                    Args(ix, "]");
                    ix.End = PrevEnd;
                    e = ix;
                    continue;
                }
                if (Is("++") || Is("--"))
                {
                    var pf = new Node(NK.Postfix, Next().Text) { Start = start };
                    pf.Kids.Add(e);
                    pf.End = PrevEnd;
                    e = pf;
                    continue;
                }
                return e;
            }
        }

        void Args(Node n, string close)
        {
            Next(); // ( or [
            while (!Is(close))
            {
                if (Is("ref") || Is("out") || Is("in")) throw new ParseError("ref/out argument");
                if (Cur.Kind == TK.Ident && IsAt(1, ":") && !IsAt(2, ":")) throw new ParseError("named argument");
                n.Kids.Add(ParseExpression());
                if (!Accept(",")) break;
            }
            Expect(close);
        }
    }
}
