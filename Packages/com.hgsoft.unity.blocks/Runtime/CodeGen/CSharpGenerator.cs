using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace UniBlocks
{
    /// <summary>Turns a <see cref="BlockDocument"/> into a MonoBehaviour C# source file.</summary>
    public static class CSharpGenerator
    {
        public const string Header = "// Coded with HGSoft UniBlocks";

        static readonly Regex argHole = new Regex(@"\b_(\d+)_\b");
        static readonly Regex opHole = new Regex(@"\b_op(\d+)_\b");
        static readonly Regex loopHole = new Regex(@"\b_L_\b");
        static readonly Regex paramHole = new Regex(@"\b_P_\b");
        static readonly string[] loopNames = { "i", "j", "k", "l", "m", "n" };
        static readonly HashSet<string> frameEvents = new HashSet<string> { "Update", "FixedUpdate", "LateUpdate" };

        class Ctx
        {
            public BlockDocument Doc;
            public bool Coroutine;
            public string Param = "other";
            public int LoopDepth;
            public HashSet<string> YieldingFunctions;
        }

        // ------------------------------------------------------------------ file

        public static string Generate(BlockDocument doc)
        {
            FunctionDefs.Refresh(doc);
            var sb = new StringBuilder();
            sb.Append(Header).Append('\n');
            var usings = new List<string>(doc.Usings);
            foreach (var need in new[] { "System.Collections", "UnityEngine" })
                if (!usings.Contains(need)) usings.Add(need);
            foreach (var u in usings) sb.Append("using ").Append(u).Append(";\n");
            sb.Append('\n');

            int ind = 0;
            bool ns = !string.IsNullOrWhiteSpace(doc.Namespace);
            if (ns) { sb.Append("namespace ").Append(doc.Namespace.Trim()).Append("\n{\n"); ind = 1; }

            foreach (var line in Lines(doc.ClassAttributes)) Line(sb, ind, line);
            var classMods = string.IsNullOrWhiteSpace(doc.ClassModifiers) ? "" : doc.ClassModifiers.Trim() + " ";
            var baseList = string.IsNullOrWhiteSpace(doc.BaseClass) ? "" : " : " + doc.BaseClass.Trim();
            Line(sb, ind, $"{classMods}class {doc.ClassName}{baseList}");
            Line(sb, ind, "{");
            var members = new List<string>();

            // fields
            var fields = new StringBuilder();
            foreach (var f in doc.Fields) Line(fields, ind + 1, FieldCode(f));
            if (fields.Length > 0) members.Add(fields.ToString());

            var yielding = YieldingFunctions(doc);

            // events, merged by method
            var events = new List<(string method, BlockDef hat, List<(Block hat, List<Block> body)> parts)>();
            foreach (var s in doc.Scripts)
            {
                if (s.Blocks.Count == 0) continue;
                var hat = s.Blocks[0];
                if (hat.Def.Shape != BlockShape.Hat || hat.Def.HatMethod == null) continue;
                var key = hat.Def.HatMethod;
                var e = events.Find(x => x.method == key);
                if (e.method == null) { e = (key, hat.Def, new List<(Block, List<Block>)>()); events.Add(e); }
                e.parts.Add((hat, s.Blocks.GetRange(1, s.Blocks.Count - 1)));
            }
            foreach (var e in events) members.Add(EventMethod(doc, e.method, e.parts, ind + 1, yielding));

            // functions
            foreach (var s in doc.Scripts)
            {
                if (s.Blocks.Count == 0 || !FunctionDefs.IsDefinition(s.Blocks[0].Def)) continue;
                var f = doc.FindFunction(s.Blocks[0].Meta);
                if (f != null) members.Add(FunctionMethod(doc, f, s.Blocks.GetRange(1, s.Blocks.Count - 1), ind + 1, yielding));
            }

            // raw members
            foreach (var s in doc.Scripts)
                if (s.Blocks.Count > 0 && s.Blocks[0].Def == UnityBlocks.RawMember)
                {
                    var m = new StringBuilder();
                    foreach (var line in Lines(s.Blocks[0].Args[0] as string)) Line(m, ind + 1, line);
                    members.Add(m.ToString());
                }

            sb.Append(string.Join("\n", members));
            Line(sb, ind, "}");
            if (!string.IsNullOrWhiteSpace(doc.TrailingCode))
            {
                // other types from the same file, inside the same namespace
                sb.Append('\n');
                foreach (var line in Lines(doc.TrailingCode)) Line(sb, ind, line);
            }
            if (ns) sb.Append("}\n");
            return sb.ToString();
        }

        public static string FieldCode(FieldDef f)
        {
            var sb = new StringBuilder();
            if (!string.IsNullOrWhiteSpace(f.Attributes)) sb.Append(f.Attributes.Trim()).Append(' ');
            if (f.Access == Access.Serialized) sb.Append("[SerializeField] private ");
            else if (f.Access == Access.Private) sb.Append("private ");
            else sb.Append("public ");
            sb.Append(f.Type).Append(' ').Append(f.Name);
            if (!string.IsNullOrWhiteSpace(f.Init)) sb.Append(" = ").Append(f.Init.Trim());
            return sb.Append(';').ToString();
        }

        /// <summary>Functions whose body (directly or through calls) waits, so they must be coroutines.</summary>
        static HashSet<string> YieldingFunctions(BlockDocument doc)
        {
            var bodies = new Dictionary<string, List<Block>>();
            foreach (var s in doc.Scripts)
                if (s.Blocks.Count > 0 && FunctionDefs.IsDefinition(s.Blocks[0].Def) && s.Blocks[0].Meta != null)
                    bodies[s.Blocks[0].Meta] = s.Blocks.GetRange(1, s.Blocks.Count - 1);
            var result = new HashSet<string>(doc.Functions.Where(f => f.ReturnType == "IEnumerator").Select(f => f.Id));
            bool changed = true;
            while (changed)
            {
                changed = false;
                foreach (var kv in bodies)
                    if (!result.Contains(kv.Key) && Yields(kv.Value, result)) { result.Add(kv.Key); changed = true; }
            }
            return result;
        }

        static bool Yields(List<Block> blocks, HashSet<string> yieldingFns)
        {
            bool y = false;
            foreach (var b in blocks)
                b.Walk(x =>
                {
                    if (x.Def.Yields) y = true;
                    else if (x.Def.Id.StartsWith("raw_stmt") && x.Args[0] is string code && code.Contains("yield ")) y = true;
                });
            return y;
        }

        static string EventMethod(BlockDocument doc, string method, List<(Block hat, List<Block> body)> parts, int ind,
            HashSet<string> yielding)
        {
            var hatDef = parts[0].hat.Def;
            string param = parts[0].hat.Meta ?? "other";
            string sig = hatDef.HatParamType != null ? $"{hatDef.HatParamType} {param}" : "";
            string call = hatDef.HatParamType != null ? param : "";
            bool yields = parts.Any(p => Yields(p.body, yielding));
            var ctx = new Ctx { Doc = doc, Coroutine = yields, Param = param, YieldingFunctions = yielding };

            var body = new StringBuilder();
            foreach (var (hat, blocks) in parts)
            {
                if (hat.Def.HatWrap != null)
                {
                    Line(body, ind + 1, Substitute(hat.Def.HatWrap, hat, ctx));
                    Line(body, ind + 1, "{");
                    Stmts(body, blocks, ind + 2, ctx);
                    Line(body, ind + 1, "}");
                }
                else Stmts(body, blocks, ind + 1, ctx);
            }

            var sb = new StringBuilder();
            if (!yields)
            {
                Line(sb, ind, $"void {method}({sig})");
                Line(sb, ind, "{");
                sb.Append(body);
                Line(sb, ind, "}");
            }
            else if (method == "Start")
            {
                Line(sb, ind, "IEnumerator Start()");
                Line(sb, ind, "{");
                sb.Append(body);
                Line(sb, ind, "}");
            }
            else if (frameEvents.Contains(method))
            {
                // waiting inside Update: run one copy of the body at a time
                string flag = $"_{method.ToLowerInvariant()}Running";
                Line(sb, ind, $"bool {flag};");
                sb.Append('\n');
                Line(sb, ind, $"void {method}()");
                Line(sb, ind, "{");
                Line(sb, ind + 1, $"if (!{flag}) StartCoroutine({method}Routine());");
                Line(sb, ind, "}");
                sb.Append('\n');
                Line(sb, ind, $"IEnumerator {method}Routine()");
                Line(sb, ind, "{");
                Line(sb, ind + 1, $"{flag} = true;");
                sb.Append(body);
                Line(sb, ind + 1, $"{flag} = false;");
                Line(sb, ind, "}");
            }
            else
            {
                Line(sb, ind, $"void {method}({sig})");
                Line(sb, ind, "{");
                Line(sb, ind + 1, $"StartCoroutine({method}Routine({call}));");
                Line(sb, ind, "}");
                sb.Append('\n');
                Line(sb, ind, $"IEnumerator {method}Routine({sig})");
                Line(sb, ind, "{");
                sb.Append(body);
                Line(sb, ind, "}");
            }
            return sb.ToString();
        }

        static string FunctionMethod(BlockDocument doc, FunctionDef f, List<Block> body, int ind, HashSet<string> yielding)
        {
            bool co = yielding.Contains(f.Id);
            var ctx = new Ctx { Doc = doc, Coroutine = co, YieldingFunctions = yielding };
            var sb = new StringBuilder();
            string ps = string.Join(", ", f.Params.Select(p => p.Type + " " + p.Name));
            var mods = string.IsNullOrWhiteSpace(f.Modifiers) ? "" : f.Modifiers.Trim() + " ";
            Line(sb, ind, $"{mods}{(co ? "IEnumerator" : "void")} {f.Name}({ps})");
            Line(sb, ind, "{");
            Stmts(sb, body, ind + 1, ctx);
            Line(sb, ind, "}");
            return sb.ToString();
        }

        // ------------------------------------------------------------------ statements

        static void Stmts(StringBuilder sb, List<Block> blocks, int ind, Ctx ctx)
        {
            foreach (var b in blocks) Stmt(sb, b, ind, ctx);
        }

        static void Stmt(StringBuilder sb, Block b, int ind, Ctx ctx)
        {
            var def = b.Def;
            if (def == UnityBlocks.RawStatement)
            {
                foreach (var line in Lines(b.Args[0] as string)) Line(sb, ind, line);
                return;
            }
            if (FunctionDefs.IsCall(def))
            {
                var f = ctx.Doc.FindFunction(FunctionDefs.FunctionIdOf(def));
                if (f == null) { Line(sb, ind, "// (지워진 함수)"); return; }
                var args = string.Join(", ", Enumerable.Range(0, b.Args.Length).Select(i => Arg(b, i, ctx)));
                // Meta "nowait": start the coroutine and carry on; otherwise a coroutine waits for it
                Line(sb, ind, ctx.YieldingFunctions.Contains(f.Id)
                    ? (ctx.Coroutine && b.Meta != "nowait" ? $"yield return StartCoroutine({f.Name}({args}));" : $"StartCoroutine({f.Name}({args}));")
                    : $"{f.Name}({args});");
                return;
            }
            if (def.Code == null || def.IsValue || def.Shape == BlockShape.Hat) return;

            if (def.Id == "if_else" && b.Stacks[1].Count == 1 && (b.Stacks[1][0].Def.Id == "if" || b.Stacks[1][0].Def.Id == "if_else"))
            {
                // else { if … } → else if …
                Line(sb, ind, "if (" + StripParens(Arg(b, 0, ctx)) + ")");
                Line(sb, ind, "{");
                Stmts(sb, b.Stacks[0], ind + 1, ctx);
                Line(sb, ind, "}");
                var nested = new StringBuilder();
                Stmt(nested, b.Stacks[1][0], ind, ctx);
                var text = nested.ToString();
                sb.Append(' ', ind * 4).Append("else ").Append(text.Substring(ind * 4));
                return;
            }
            string code = def == UnityBlocks.StopFunction && ctx.Coroutine ? "yield break;" : def.Code;
            bool usesLoop = loopHole.IsMatch(code);
            string loopVar = !string.IsNullOrEmpty(b.Meta) && V.IsIdentifier(b.Meta) ? b.Meta
                : loopNames[System.Math.Min(ctx.LoopDepth, loopNames.Length - 1)] + (ctx.LoopDepth >= loopNames.Length ? ctx.LoopDepth.ToString() : "");
            int depth = 0;
            foreach (var raw in code.Split('\n'))
            {
                var line = raw.Trim();
                if (line.StartsWith("}")) depth--;
                var m = Regex.Match(line, @"^_S(\d+)_;$");
                if (m.Success)
                {
                    int si = int.Parse(m.Groups[1].Value);
                    if (si < b.Stacks.Length)
                    {
                        if (usesLoop) ctx.LoopDepth++;
                        Stmts(sb, b.Stacks[si], ind + depth, ctx);
                        if (usesLoop) ctx.LoopDepth--;
                    }
                }
                else
                {
                    var text = Substitute(line, b, ctx);
                    if (usesLoop) text = loopHole.Replace(text, loopVar);
                    Line(sb, ind + depth, text);
                }
                if (line.EndsWith("{")) depth++;
            }
        }

        // ------------------------------------------------------------------ expressions

        public static string Expr(Block b, BlockDocument doc) => Expr(b, new Ctx { Doc = doc, YieldingFunctions = new HashSet<string>() });

        static string Expr(Block b, Ctx ctx)
        {
            if (b.Def == UnityBlocks.RawExpression) return Wrap(b.Args[0] as string ?? "");
            if (b.Def.Code == null) return "default";
            return Substitute(b.Def.Code, b, ctx);
        }

        static string Substitute(string template, Block b, Ctx ctx)
        {
            var s = opHole.Replace(template, m =>
            {
                int i = int.Parse(m.Groups[1].Value);
                return i < b.Args.Length ? (b.Args[i] as string ?? "").Trim() : m.Value;
            });
            s = argHole.Replace(s, m =>
            {
                int i = int.Parse(m.Groups[1].Value);
                if (i >= b.Args.Length) return m.Value;
                var code = Arg(b, i, ctx);
                // a whole argument / condition / right-hand side never needs its own outer parentheses
                string head = m.Result("$`").TrimEnd();
                char before = PrevNonSpace(head);
                // "=" only when it is an assignment, not part of ==, !=, <=, >=
                if (before == '=' && head.Length >= 2 && "=!<>".IndexOf(head[head.Length - 2]) >= 0) before = ' ';
                char after = NextNonSpace(m.Result("$'"));
                if ((before == '(' || before == ',' || before == '=') && (after == ')' || after == ',' || after == ';'))
                    code = StripParens(code);
                return code;
            });
            return paramHole.Replace(s, ctx.Param ?? "other");
        }

        /// <summary>The C# type an arg slot expects ("$0" = the type of the field picked in arg 0).</summary>
        public static string SlotType(Block b, int i, BlockDocument doc)
        {
            var t = b.Def.Args[i].Type;
            if (t != null && t.StartsWith("$") && int.TryParse(t.Substring(1), out var k) && k < b.Args.Length)
                return doc.FindField(b.Args[k] as string)?.Type ?? CType.Any;
            return t ?? CType.Any;
        }

        public static string TypeOf(Block b, BlockDocument doc)
        {
            var t = b.Def.OutputType ?? CType.Any;
            if (t.StartsWith("$") && int.TryParse(t.Substring(1), out var k) && k < b.Args.Length)
                return doc.FindField(b.Args[k] as string)?.Type ?? CType.Any;
            return t;
        }

        static string Arg(Block b, int i, Ctx ctx)
        {
            var spec = b.Def.Args[i];
            var type = SlotType(b, i, ctx.Doc);
            var val = b.Args[i];
            if (val is Block nb)
            {
                var code = Expr(nb, ctx);
                var t = TypeOf(nb, ctx.Doc);
                if (type == CType.Int && t == CType.Float) return $"(int)({code})";
                return code;
            }
            var s = val as string ?? "";
            switch (spec.Kind)
            {
                case ArgKind.Number:
                    if (type == CType.Float || type == CType.Int || type == "double" || type == CType.Any) return Wrap(V.NumberLiteral(s, type, spec.ForceFloat));
                    if (type == CType.String) return V.StringLiteral(s);
                    return s.Trim().Length == 0 ? "default" : Wrap(s.Trim());
                case ArgKind.Text:
                    return V.StringLiteral(s);
                case ArgKind.Boolean:
                    return "false";
                case ArgKind.Dropdown:
                    return s.Trim().Length == 0 ? (spec.Default.Length > 0 ? spec.Default : "default") : s.Trim();
                case ArgKind.Ident:
                    return s.Trim().Length == 0 ? spec.Default : s.Trim();
                default:
                    return s.Trim().Length == 0 ? (spec.Default.Length > 0 ? spec.Default : "default") : Wrap(s.Trim());
            }
        }

        /// <summary>
        /// Code typed by the user (or kept from a script) goes into templates such as "(_0_ * _1_)":
        /// anything that is not a single operand gets parentheses so operator precedence cannot change.
        /// Redundant ones are removed again where the value is a whole argument.
        /// </summary>
        public static string Wrap(string code)
        {
            code = code.Trim();
            return IsAtomic(code) ? code : "(" + code + ")";
        }

        static bool IsAtomic(string code)
        {
            if (code.Length == 0) return true;
            if (StripParens(code) != code) return true;   // already fully wrapped
            bool atomic = true;
            int depth = 0;
            Scan(code, (i, c) =>
            {
                if (c == '(' || c == '[' || c == '{') depth++;
                else if (c == ')' || c == ']' || c == '}') depth--;
                else if (depth == 0 && "+-*/%<>=!&|^?:~ ".IndexOf(c) >= 0)
                {
                    // allow generic arguments like GetComponent<Rigidbody>() and a leading minus on a number
                    if ((c == '<' || c == '>') && IsGenericBracket(code, i)) return true;
                    if (c == '-' && i == 0 && code.Length > 1 && char.IsDigit(code[1]) && code.Skip(1).All(ch => char.IsLetterOrDigit(ch) || ch == '.')) return true;
                    atomic = false;
                    return false;
                }
                return true;
            });
            return atomic;
        }

        static bool IsGenericBracket(string code, int i)
        {
            // "Name<Type>(" or "Name<Type>." with only type characters in between
            if (code[i] == '<')
            {
                int close = code.IndexOf('>', i);
                if (close < 0 || i == 0 || !(char.IsLetterOrDigit(code[i - 1]) || code[i - 1] == '_')) return false;
                var inner = code.Substring(i + 1, close - i - 1);
                return inner.All(ch => char.IsLetterOrDigit(ch) || ch == '_' || ch == '.' || ch == ',' || ch == ' ' || ch == '[' || ch == ']')
                       && close + 1 < code.Length && (code[close + 1] == '(' || code[close + 1] == '.');
            }
            int open = code.LastIndexOf('<', i);
            return open >= 0 && IsGenericBracket(code, open);
        }

        /// <summary>Calls f for every character outside string and char literals; f returns false to stop.</summary>
        static void Scan(string code, System.Func<int, char, bool> f)
        {
            for (int i = 0; i < code.Length; i++)
            {
                char c = code[i];
                if (c == '\'' )
                {
                    i++;
                    while (i < code.Length && code[i] != '\'') { if (code[i] == '\\') i++; i++; }
                    continue;
                }
                if (c == '"')
                {
                    bool verbatim = i > 0 && code[i - 1] == '@';
                    i++;
                    while (i < code.Length)
                    {
                        if (!verbatim && code[i] == '\\') { i += 2; continue; }
                        if (code[i] == '"')
                        {
                            if (verbatim && i + 1 < code.Length && code[i + 1] == '"') { i += 2; continue; }
                            break;
                        }
                        i++;
                    }
                    continue;
                }
                if (!f(i, c)) return;
            }
        }

        static char PrevNonSpace(string s)
        {
            for (int i = s.Length - 1; i >= 0; i--) if (!char.IsWhiteSpace(s[i])) return s[i];
            return '\0';
        }

        static char NextNonSpace(string s)
        {
            foreach (var c in s) if (!char.IsWhiteSpace(c)) return c;
            return '\0';
        }

        /// <summary>"(a + b)" → "a + b", but "(a) + (b)" stays as it is.</summary>
        public static string StripParens(string code)
        {
            code = code.Trim();
            while (code.Length >= 2 && code[0] == '(' && code[code.Length - 1] == ')')
            {
                int depth = 0;
                bool wraps = true;
                var text = code;
                Scan(text, (i, c) =>
                {
                    if (c == '(') depth++;
                    else if (c == ')') { depth--; if (depth == 0 && i < text.Length - 1) { wraps = false; return false; } }
                    return true;
                });
                if (!wraps) break;
                code = code.Substring(1, code.Length - 2).Trim();
            }
            return code;
        }

        // ------------------------------------------------------------------ text helpers

        static void Line(StringBuilder sb, int ind, string text)
        {
            if (text.Length == 0) { sb.Append('\n'); return; }
            sb.Append(' ', ind * 4).Append(text).Append('\n');
        }

        public static IEnumerable<string> Lines(string text)
        {
            if (string.IsNullOrEmpty(text)) yield break;
            var lines = text.Replace("\r\n", "\n").Split('\n');
            // strip common indentation
            int common = int.MaxValue;
            foreach (var l in lines)
            {
                if (l.Trim().Length == 0) continue;
                int n = 0;
                while (n < l.Length && (l[n] == ' ' || l[n] == '\t')) n++;
                common = System.Math.Min(common, n);
            }
            if (common == int.MaxValue) common = 0;
            int start = 0, end = lines.Length - 1;
            while (start <= end && lines[start].Trim().Length == 0) start++;
            while (end >= start && lines[end].Trim().Length == 0) end--;
            for (int i = start; i <= end; i++)
                yield return lines[i].Length >= common ? lines[i].Substring(common).TrimEnd() : lines[i].Trim();
        }
    }
}
