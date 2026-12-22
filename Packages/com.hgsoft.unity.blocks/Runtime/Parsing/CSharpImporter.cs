using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

namespace UniBlocks.Parsing
{
    /// <summary>
    /// Reads C# source into a <see cref="BlockDocument"/>. Each statement/expression is matched against the
    /// blocks' C# templates; whatever matches nothing is kept verbatim in a "C#" block, so no code is lost.
    /// </summary>
    public class CSharpImporter
    {
        // ------------------------------------------------------------------ template index

        class Template
        {
            public BlockDef Def;
            public Node Node;                 // statement or expression pattern
            public Dictionary<int, string> Ops = new Dictionary<int, string>();
        }

        static List<Template> stmtTemplates, exprTemplates;
        static readonly Regex opHole = new Regex(@"\b_op(\d+)_\b");

        static void BuildTemplates()
        {
            if (stmtTemplates != null) return;
            stmtTemplates = new List<Template>();
            exprTemplates = new List<Template>();
            foreach (var d in UnityBlocks.All)
            {
                if (!d.Importable || d.Code == null || d.Shape == BlockShape.Hat) continue;
                var codes = new List<string> { d.Code };
                if (d == UnityBlocks.StopFunction) codes.Add("yield break;");
                foreach (var code in codes)
                    foreach (var (text, ops) in ExpandOps(d, code))
                    {
                        try
                        {
                            var parser = new Parser(text);
                            if (d.IsValue)
                                exprTemplates.Add(new Template { Def = d, Node = parser.ParseSingleExpression(), Ops = ops });
                            else
                            {
                                var list = parser.ParseStatementList();
                                if (list.Count == 1 && list[0].Kind != NK.RawStmt)
                                    stmtTemplates.Add(new Template { Def = d, Node = list[0], Ops = ops });
                                else Debug.LogWarning($"[UniBlocks] template of '{d.Id}' did not parse");
                            }
                        }
                        catch (ParseError e) { Debug.LogWarning($"[UniBlocks] template of '{d.Id}': {e.Message}"); }
                    }
            }
        }

        static IEnumerable<(string, Dictionary<int, string>)> ExpandOps(BlockDef d, string code)
        {
            var m = opHole.Match(code);
            if (!m.Success) { yield return (code, new Dictionary<int, string>()); yield break; }
            int i = int.Parse(m.Groups[1].Value);
            foreach (var o in d.Args[i].Fixed ?? Array.Empty<Opt>())
                yield return (opHole.Replace(code, o.Value), new Dictionary<int, string> { [i] = o.Value });
        }

        // ------------------------------------------------------------------ state

        readonly Parser parser;
        readonly BlockDocument doc = new BlockDocument();
        FunctionDef currentFunction;
        string currentParam;
        public readonly List<string> Notes = new List<string>();
        int rawCount;

        CSharpImporter(string source)
        {
            parser = new Parser(source.Replace("\r\n", "\n"));
        }

        public static BlockDocument Import(string source, out List<string> notes)
        {
            BuildTemplates();
            var im = new CSharpImporter(source);
            im.Run();
            notes = im.Notes;
            return im.doc;
        }

        string Src(Node n) => parser.Slice(n);

        /// <summary>Source text of a span, with the first line's original indentation put back so dedenting works.</summary>
        string SourceText(int start, int end)
        {
            var src = parser.Source;
            int col = 0, k = start - 1;
            while (k >= 0 && (src[k] == ' ' || src[k] == '\t')) { k--; col++; }
            if (k >= 0 && src[k] != '\n') col = 0;
            return Dedent(new string(' ', col) + parser.Slice(start, end));
        }

        // ------------------------------------------------------------------ file

        void Run()
        {
            var f = parser.ParseFile();
            if (!f.Found) throw new Exception(L.T("클래스를 찾지 못했어요."));
            doc.Usings = f.Usings;
            doc.Namespace = f.Namespace;
            doc.ClassAttributes = f.ClassAttributes;
            doc.ClassName = f.ClassName;
            doc.BaseClass = f.BaseList;
            doc.ClassModifiers = f.ClassModifiers;
            doc.TrailingCode = f.Trailing.ToString().Trim();
            doc.Fields.Clear();

            // first pass: fields and the list of functions (calls need to know them)
            var methods = new List<(MemberInfo m, BlockDef hat)>();
            var rawMembers = new List<MemberInfo>();
            foreach (var m in f.Members)
            {
                if (m.Kind == "field" && TryField(m)) continue;
                if (m.Kind == "method" && m.Body != null && m.SimpleParams)
                {
                    var hat = EventHat(m);
                    if (hat != null) { methods.Add((m, hat)); continue; }
                    if (m.Type == "void" || m.Type == "IEnumerator")
                    {
                        var fn = new FunctionDef { Name = m.Name, Modifiers = string.Join(" ", m.Modifiers), ReturnType = m.Type == "IEnumerator" ? "IEnumerator" : "" };
                        foreach (var (pt, pn) in m.Params) fn.Params.Add(new ParamDef { Name = pn, Type = pt });
                        if (!string.IsNullOrEmpty(m.Attributes)) fn.Modifiers = (m.Attributes + " " + fn.Modifiers).Trim();
                        doc.Functions.Add(fn);
                        methods.Add((m, null));
                        continue;
                    }
                }
                rawMembers.Add(m);
            }
            FunctionDefs.Refresh(doc);

            // second pass: bodies
            int fnIndex = 0;
            foreach (var (m, hat) in methods)
            {
                Block head;
                if (hat != null)
                {
                    head = new Block(hat) { Meta = m.Params.Count > 0 ? m.Params[0].name : null };
                    currentFunction = null;
                    currentParam = head.Meta;
                }
                else
                {
                    var fn = doc.Functions[fnIndex++];
                    head = new Block(FunctionDefs.Definition(fn)) { Meta = fn.Id };
                    currentFunction = fn;
                    currentParam = null;
                }
                var blocks = new List<Block> { head };
                blocks.AddRange(Stmts(m.Body.Kids));
                doc.Scripts.Add(new Script { Blocks = blocks });
            }
            currentFunction = null;
            currentParam = null;
            foreach (var m in rawMembers)
            {
                var b = new Block(UnityBlocks.RawMember);
                b.Args[0] = SourceText(m.Start, m.End);
                doc.Scripts.Add(new Script { Blocks = new List<Block> { b } });
            }

            // simple initial layout (the editor tidies it once sizes are known)
            float y = 0;
            foreach (var s in doc.Scripts) { s.Pos = new Vector2(0, y); y += 60 + 40 * CountLines(s.Blocks); }
            if (rawCount > 0) Notes.Add(L.F("블록으로 바꾸지 못한 코드 {0}곳은 'C# 직접' 블록에 그대로 넣었어요.", rawCount));
            if (doc.TrailingCode.Length > 0) Notes.Add(L.T("같은 파일의 다른 타입(클래스/열거형 등)은 파일 끝에 그대로 둡니다."));
        }

        static int CountLines(List<Block> blocks)
        {
            int n = 0;
            foreach (var b in blocks) b.Walk(_ => n++);
            return n;
        }

        static string Dedent(string text) => string.Join("\n", CSharpGenerator.Lines(text));

        bool TryField(MemberInfo m)
        {
            var mods = m.Modifiers;
            if (m.DeclaratorCount != 1 || mods.Any(x => x != "public" && x != "private")) return false;
            var attrs = m.Attributes ?? "";
            bool serialized = Regex.IsMatch(attrs, @"\bSerializeField\b");
            var f = new FieldDef
            {
                Name = m.Name,
                Type = m.Type,
                Init = m.Init != null ? Src(m.Init) : "",
                Access = mods.Contains("public") ? Access.Public : serialized ? Access.Serialized : Access.Private,
                // [SerializeField] is implied by the "serialized" access; on a public field it is kept as written
                Attributes = mods.Contains("public") ? attrs.Trim() : Regex.Replace(attrs, @"\[\s*SerializeField\s*\]", "").Trim()
            };
            doc.Fields.Add(f);
            return true;
        }

        BlockDef EventHat(MemberInfo m)
        {
            if (m.Modifiers.Any(x => x != "private") || !string.IsNullOrEmpty(m.Attributes)) return null;
            bool co = m.Type == "IEnumerator";
            if (m.Type != "void" && !(co && m.Name == "Start")) return null;
            foreach (var d in UnityBlocks.All)
            {
                if (d.Shape != BlockShape.Hat || d.HatMethod != m.Name || !d.Importable) continue;
                if (d.HatParamType == null && m.Params.Count == 0) return d;
                if (d.HatParamType != null && m.Params.Count == 1 && m.Params[0].type == d.HatParamType) return d;
            }
            return null;
        }

        // ------------------------------------------------------------------ statements

        List<Block> Stmts(IEnumerable<Node> nodes)
        {
            var list = new List<Block>();
            foreach (var n in nodes)
            {
                if (n.Kind == NK.Empty) continue;
                if (n.Kind == NK.Block) { list.AddRange(Stmts(n.Kids)); continue; }
                list.Add(Stmt(n));
            }
            return list;
        }

        Block Stmt(Node n)
        {
            var call = FunctionCall(n);
            if (call != null) return call;
            if (n.Kind != NK.RawStmt)
                foreach (var t in stmtTemplates)
                {
                    if (t.Def == UnityBlocks.CallStatement && !(n.Kind == NK.ExprStmt && (Unparen(n.Kid(0)).Kind == NK.Call || Unparen(n.Kid(0)).Kind == NK.New))) continue;
                    var b = new Bind { Param = currentParam ?? "\0" };
                    if (!Match(t.Node, n, b)) continue;
                    var block = Build(t, b);
                    if (block != null) return block;
                }
            return RawStmt(n);
        }

        Block RawStmt(Node n)
        {
            rawCount++;
            var b = new Block(UnityBlocks.RawStatement);
            b.Args[0] = SourceText(n.Start, n.End);
            return b;
        }

        /// <summary>f(a, b); / StartCoroutine(f(a, b)); / yield return StartCoroutine(f(a, b));</summary>
        Block FunctionCall(Node n)
        {
            Node e = n.Kind == NK.ExprStmt || n.Kind == NK.YieldReturn ? n.Kid(0) : null;
            if (e == null || e.Kind != NK.Call) return null;
            bool started = false;
            if (e.Kid(0).Kind == NK.Name && e.Kid(0).Text == "StartCoroutine" && e.Kids.Count == 2 && e.Kid(1).Kind == NK.Call)
            {
                e = e.Kid(1);
                started = true;
            }
            else if (n.Kind == NK.YieldReturn) return null;
            if (e.Kid(0).Kind != NK.Name) return null;
            var fn = doc.Functions.Find(f => f.Name == e.Kid(0).Text && f.Params.Count == e.Kids.Count - 1);
            if (fn == null) return null;
            // a coroutine must be started, a plain method must not be: anything else stays as written
            if (started != (fn.ReturnType == "IEnumerator")) return null;
            var block = new Block(FunctionDefs.Call(fn));
            if (started && n.Kind != NK.YieldReturn) block.Meta = "nowait";
            for (int i = 0; i < fn.Params.Count; i++)
            {
                if (!ConvertArg(block, i, e.Kid(i + 1), out var v)) return null;
                block.Args[i] = v;
            }
            return block;
        }

        // ------------------------------------------------------------------ matching

        class Bind
        {
            public readonly Dictionary<int, Node> Exprs = new Dictionary<int, Node>();
            public readonly Dictionary<int, List<Node>> Stacks = new Dictionary<int, List<Node>>();
            public readonly Dictionary<int, string> Texts = new Dictionary<int, string>();   // names/types matched by "_n_" inside a name
            public string Loop;
            public string Param;
        }

        static readonly Regex argName = new Regex(@"^_(\d+)_$");
        static readonly Regex stackName = new Regex(@"^_S(\d+)_$");

        static Node Unparen(Node n)
        {
            while (n != null && n.Kind == NK.Paren) n = n.Kid(0);
            return n;
        }

        bool Match(Node t, Node s, Bind b)
        {
            t = Unparen(t);
            s = Unparen(s);
            if (t == null || s == null) return t == s;
            if (t.Kind == NK.Name)
            {
                var m = argName.Match(t.Text);
                if (m.Success)
                {
                    int i = int.Parse(m.Groups[1].Value);
                    if (b.Texts.TryGetValue(i, out var txt)) return s.Kind == NK.Name && s.Text == txt;
                    if (b.Exprs.TryGetValue(i, out var prev)) return Match(prev, s, new Bind());
                    if (!IsExpression(s)) return false;
                    b.Exprs[i] = s;
                    return true;
                }
                if (t.Text == "_L_")
                {
                    if (s.Kind != NK.Name && s.Kind != NK.Declarator) return false;
                    if (b.Loop == null) { b.Loop = s.Text; return true; }
                    return b.Loop == s.Text;
                }
                if (t.Text == "_P_")
                {
                    if (s.Kind != NK.Name) return false;
                    if (b.Param == null) { b.Param = s.Text; return true; }
                    return b.Param == s.Text;
                }
            }
            if (t.Kind == NK.Declarator && t.Text == "_L_")
            {
                if (s.Kind != NK.Declarator) return false;
                if (b.Loop == null) b.Loop = s.Text;
                else if (b.Loop != s.Text) return false;
                return MatchKids(t, s, b);
            }
            if (t.Kind != s.Kind) return false;
            switch (t.Kind)
            {
                case NK.Literal: return LiteralEqual(t, s);
                case NK.Name: case NK.Declarator: case NK.LocalDecl: case NK.Cast: case NK.New: case NK.Typeof: case NK.Lambda:
                case NK.Member: case NK.Binary: case NK.Unary: case NK.Postfix: case NK.Assign:
                    return TextMatch(t.Text, s.Text, b) && MatchKids(t, s, b);
                case NK.Foreach:
                    return TextMatch(t.Text, s.Text, b) && Match(t.Kid(0), s.Kid(0), b) && Match(t.Kid(1), s.Kid(1), b)
                           && MatchBody(t.Kid(2), s.Kid(2), b);
                case NK.Block: return MatchList(t.Kids, s.Kids, b);
                case NK.If:
                    if (t.Kids.Count != s.Kids.Count) return false;
                    return Match(t.Kid(0), s.Kid(0), b) && MatchBody(t.Kid(1), s.Kid(1), b)
                           && (t.Kids.Count < 3 || MatchBody(t.Kid(2), s.Kid(2), b));
                case NK.While:
                    return Match(t.Kid(0), s.Kid(0), b) && MatchBody(t.Kid(1), s.Kid(1), b);
                case NK.For:
                    return Match(t.Kid(0), s.Kid(0), b) && Match(t.Kid(1), s.Kid(1), b) && Match(t.Kid(2), s.Kid(2), b)
                           && MatchBody(t.Kid(3), s.Kid(3), b);
                default:
                    return MatchKids(t, s, b);
            }
        }

        static readonly Regex textHole = new Regex(@"_(\d+)_");

        /// <summary>
        /// Compares a name/type from a template with one from the script. "_n_" inside the template text matches
        /// any name there and binds it to arg n ("GetComponent<_1_>" matches "GetComponent<Rigidbody>").
        /// </summary>
        static bool TextMatch(string t, string s, Bind b)
        {
            t ??= "";
            s ??= "";
            if (!textHole.IsMatch(t)) return t == s;
            var pattern = new StringBuilder("^");
            var order = new List<int>();
            int last = 0;
            foreach (Match m in textHole.Matches(t))
            {
                pattern.Append(Regex.Escape(t.Substring(last, m.Index - last)));
                pattern.Append(@"([A-Za-z_][\w\.]*(?:<[^()]*>)?(?:\[\])*\??)");
                order.Add(int.Parse(m.Groups[1].Value));
                last = m.Index + m.Length;
            }
            pattern.Append(Regex.Escape(t.Substring(last))).Append('$');
            var mm = Regex.Match(s, pattern.ToString());
            if (!mm.Success) return false;
            for (int k = 0; k < order.Count; k++)
            {
                int i = order[k];
                var v = mm.Groups[k + 1].Value;
                if (b.Texts.TryGetValue(i, out var prev)) { if (prev != v) return false; continue; }
                if (b.Exprs.TryGetValue(i, out var pe)) { if (pe.Kind != NK.Name || pe.Text != v) return false; continue; }
                b.Texts[i] = v;
            }
            return true;
        }

        bool MatchKids(Node t, Node s, Bind b)
        {
            if (t.Kids.Count != s.Kids.Count) return false;
            for (int i = 0; i < t.Kids.Count; i++)
                if (!Match(t.Kids[i], s.Kids[i], b)) return false;
            return true;
        }

        static bool IsExpression(Node n) => n.Kind <= NK.Typeof;

        bool MatchBody(Node t, Node s, Bind b)
        {
            var tl = t.Kind == NK.Block ? t.Kids : new List<Node> { t };
            var sl = s.Kind == NK.Block ? s.Kids : new List<Node> { s };
            return MatchList(tl, sl, b);
        }

        bool MatchList(List<Node> t, List<Node> s, Bind b)
        {
            s = s.Where(x => x.Kind != NK.Empty).ToList();
            int hole = -1, holeIndex = -1;
            for (int i = 0; i < t.Count; i++)
                if (t[i].Kind == NK.ExprStmt && t[i].Kid(0).Kind == NK.Name)
                {
                    var m = stackName.Match(t[i].Kid(0).Text);
                    if (m.Success) { hole = i; holeIndex = int.Parse(m.Groups[1].Value); break; }
                }
            if (hole < 0)
            {
                if (t.Count != s.Count) return false;
                for (int i = 0; i < t.Count; i++) if (!Match(t[i], s[i], b)) return false;
                return true;
            }
            int pre = hole, post = t.Count - hole - 1;
            if (s.Count < pre + post) return false;
            for (int i = 0; i < pre; i++) if (!Match(t[i], s[i], b)) return false;
            for (int i = 0; i < post; i++) if (!Match(t[hole + 1 + i], s[s.Count - post + i], b)) return false;
            b.Stacks[holeIndex] = s.GetRange(pre, s.Count - pre - post);
            return true;
        }

        static bool LiteralEqual(Node a, Node b)
        {
            if (a.LitKind == "num" && b.LitKind == "num")
                return TryNumber(a.Text, out var x) && TryNumber(b.Text, out var y) && Math.Abs(x - y) < 1e-12;
            return a.LitKind == b.LitKind && a.Text == b.Text;
        }

        static bool TryNumber(string text, out double v)
        {
            var s = text.Replace("_", "").TrimEnd('f', 'F', 'd', 'D', 'm', 'M', 'u', 'U', 'l', 'L');
            if (s.StartsWith("0x") || s.StartsWith("0X"))
            {
                bool ok = long.TryParse(s.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var h);
                v = h;
                return ok;
            }
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v);
        }

        // ------------------------------------------------------------------ building blocks

        Block Build(Template t, Bind b)
        {
            var block = new Block(t.Def);
            foreach (var kv in t.Ops) block.Args[kv.Key] = kv.Value;
            // dropdowns first: other slot types may depend on them ("$0")
            var order = Enumerable.Range(0, block.Args.Length)
                .OrderBy(i => t.Def.Args[i].Kind == ArgKind.Dropdown ? 0 : 1).ToList();
            foreach (var i in order)
            {
                if (t.Ops.ContainsKey(i)) continue;
                if (!b.Exprs.TryGetValue(i, out var e)) continue;
                if (!ConvertArg(block, i, e, out var v)) return null;
                block.Args[i] = v;
            }
            foreach (var kv in b.Texts)
            {
                if (kv.Key >= block.Args.Length) continue;
                var k = t.Def.Args[kv.Key].Kind;
                if (k != ArgKind.Ident && k != ArgKind.Code) return null;
                block.Args[kv.Key] = kv.Value;
            }
            foreach (var kv in b.Stacks)
                if (kv.Key < block.Stacks.Length) block.Stacks[kv.Key] = Stmts(kv.Value);
            if (b.Loop != null) block.Meta = b.Loop;
            return block;
        }

        bool ConvertArg(Block block, int i, Node e, out object value)
        {
            value = null;
            e = Unparen(e);
            var spec = block.Def.Args[i];
            var type = CSharpGenerator.SlotType(block, i, doc);
            switch (spec.Kind)
            {
                case ArgKind.Dropdown:
                {
                    var text = Compact(Src(e));
                    foreach (var o in spec.Options(doc))
                        if (Compact(o.Value) == text) { value = o.Value; return true; }
                    return false;
                }
                case ArgKind.Number:
                {
                    if (type == CType.Int && e.Kind == NK.Cast && e.Text == "int")
                    {
                        // the generator only puts "(int)" back in front of float values
                        var inner = Expr(e.Kid(0));
                        if (CSharpGenerator.TypeOf(inner, doc) == CType.Float) { value = inner; return true; }
                    }
                    if (NumberValue(e, out var num))
                    {
                        if (type == CType.String) return false;
                        if (type == CType.Int && !IsIntegerLiteral(e)) return false;
                        // a whole number written into a slot that always writes "10f" would pick another overload
                        if (spec.ForceFloat && IsIntegerLiteral(e)) return false;
                        value = num;
                        return true;
                    }
                    if (e.Kind == NK.Literal)
                    {
                        if (type == CType.String && e.LitKind == "str") { value = Unescape(e.Text); return true; }
                        if (CType.IsNumeric(type) || type == CType.String) return false;
                        value = Src(e);
                        return true;
                    }
                    if (!CType.IsNumeric(type) && type != CType.String && type != CType.Any && type != CType.Bool)
                    {
                        value = AsCodeOrBlock(e);   // e.g. a Vector3 field set to "Vector3.zero"
                        return true;
                    }
                    var nb = Expr(e);
                    // an int slot would add an (int) cast in front of a float value: that changes the code
                    if (type == CType.Int && CSharpGenerator.TypeOf(nb, doc) == CType.Float) return false;
                    value = nb;
                    return true;
                }
                case ArgKind.Text:
                    if (e.Kind == NK.Literal && e.LitKind == "str") { value = Unescape(e.Text); return true; }
                    if (e.Kind == NK.Literal && e.LitKind == "num" && type == CType.String) return false;
                    value = Expr(e);
                    return true;
                case ArgKind.Boolean:
                    value = Expr(e);
                    return true;
                case ArgKind.Ident:
                    // only a plain name (or a dotted chain of names) can go into a name slot
                    if (!IsNameChain(e)) return false;
                    value = Src(e);
                    return true;
                default: // Code
                    value = AsCodeOrBlock(e);
                    return true;
            }
        }

        object AsCodeOrBlock(Node e)
        {
            // "speed", "Minigame.game.currentItem": plain names read best as written
            if (IsNameChain(e) && !IsParamOrField(e)) return Src(e);
            var b = MatchExpr(e);
            return b != null ? (object)b : Src(e);
        }

        static string Compact(string s)
        {
            var sb = new StringBuilder();
            bool inStr = false;
            foreach (var c in s)
            {
                if (c == '"') inStr = !inStr;
                if (!inStr && char.IsWhiteSpace(c)) continue;
                sb.Append(c);
            }
            return sb.ToString();
        }

        static bool NumberValue(Node e, out string value)
        {
            value = null;
            bool neg = false;
            if (e.Kind == NK.Unary && e.Text == "-" && e.Kid(0).Kind == NK.Literal) { neg = true; e = e.Kid(0); }
            if (e.Kind != NK.Literal || e.LitKind != "num") return false;
            if (!TryNumber(e.Text, out _)) return false;
            // keep the literal as written; a decimal without suffix is a double, so say so explicitly
            var text = e.Text;
            bool suffixed = char.IsLetter(text[text.Length - 1]) && !(text.StartsWith("0x") || text.StartsWith("0X"));
            if (!suffixed && (text.Contains(".") || text.Contains("e") || text.Contains("E")) && !text.StartsWith("0x")) text += "d";
            value = (neg ? "-" : "") + text;
            return true;
        }

        static bool IsIntegerLiteral(Node e)
        {
            if (e.Kind == NK.Unary) e = e.Kid(0);
            var t = e.Text ?? "";
            if (t.StartsWith("0x") || t.StartsWith("0X")) return true;
            return t.IndexOfAny(new[] { '.', 'e', 'E', 'f', 'F', 'd', 'D', 'm', 'M' }) < 0;
        }

        static string Unescape(string lit)
        {
            if (lit.StartsWith("@\"")) return lit.Substring(2, lit.Length - 3).Replace("\"\"", "\"");
            var s = lit.Substring(1, lit.Length - 2);
            var sb = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] != '\\' || i + 1 >= s.Length) { sb.Append(s[i]); continue; }
                char c = s[++i];
                sb.Append(c switch { 'n' => '\n', 'r' => '\r', 't' => '\t', '0' => '\0', _ => c });
            }
            return sb.ToString();
        }

        /// <summary>An expression as a value block (falls back to a raw "C#" value block).</summary>
        Block Expr(Node e)
        {
            e = Unparen(e);
            return MatchExpr(e) ?? RawExpr(e);
        }

        Block MatchExpr(Node e)
        {
            e = Unparen(e);
            if (e.Kind == NK.Name && currentFunction != null)
            {
                int pi = currentFunction.Params.FindIndex(x => x.Name == e.Text);
                if (pi >= 0) return new Block(FunctionDefs.Param(currentFunction, pi));
            }
            foreach (var t in exprTemplates)
            {
                if (t.Def.Generic) continue;
                var block = TryTemplate(t, e);
                if (block != null) return block;
            }
            if (IsNameChain(e)) return NameBlock(Src(e));
            foreach (var t in exprTemplates)
            {
                if (!t.Def.Generic) continue;
                var block = TryTemplate(t, e);
                if (block != null) return block;
            }
            return null;
        }

        Block TryTemplate(Template t, Node e)
        {
            var b = new Bind { Param = currentParam ?? "\0" };
            return Match(t.Node, e, b) ? Build(t, b) : null;
        }

        static Block NameBlock(string text)
        {
            var nb = new Block(UnityBlocks.NameValue);
            nb.Args[0] = text;
            return nb;
        }

        /// <summary>a, a.b, a.b.c — names only (no calls, indexes or generic arguments).</summary>
        static bool IsNameChain(Node e)
        {
            e = Unparen(e);
            if (e == null) return false;
            if (e.Kind == NK.Name) return V.IsIdentifier(e.Text);
            if (e.Kind == NK.Member) return V.IsIdentifier(e.Text) && e.Kids.Count == 1 && IsNameChain(e.Kid(0));
            return false;
        }

        bool IsParamOrField(Node e)
        {
            e = Unparen(e);
            if (e.Kind != NK.Name) return false;
            if (currentFunction != null && currentFunction.Params.Exists(x => x.Name == e.Text)) return true;
            return doc.FindField(e.Text) != null;
        }

        Block RawExpr(Node e)
        {
            var b = new Block(UnityBlocks.RawExpression);
            b.Args[0] = Src(e);
            return b;
        }
    }
}
