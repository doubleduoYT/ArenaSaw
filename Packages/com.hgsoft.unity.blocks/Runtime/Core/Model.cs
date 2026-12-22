using System;
using System.Collections.Generic;
using UnityEngine;

namespace UniBlocks
{
    public enum BlockShape { Hat, Command, CBlock, CElse, Reporter, Boolean }

    /// <summary>
    /// How an argument is edited and written to C#.
    /// Number/Text become literals of the slot's type, Dropdown/Code values are inserted as code,
    /// Boolean is a hexagonal hole for a true/false block.
    /// </summary>
    /// <summary>Ident: a name or type written as is (no quotes, no parentheses), e.g. a method or variable name.</summary>
    public enum ArgKind { Number, Text, Dropdown, Boolean, Code, Ident }

    public struct Opt
    {
        public string Label, Value;
        public Opt(string label, string value) { Label = label; Value = value; }
    }

    public class ArgSpec
    {
        public ArgKind Kind;
        public string Type = CType.Float;     // C# type the slot expects
        public string Default = "";
        public bool ForceFloat;               // always write "10f": the method also has an int overload
        public Opt[] Fixed;
        public Func<BlockDocument, List<Opt>> Dynamic;

        public static ArgSpec Num(double v, string type = CType.Float) =>
            new ArgSpec { Kind = ArgKind.Number, Type = type, Default = V.Fmt(v) };
        public static ArgSpec Int(int v) => Num(v, CType.Int);
        public static ArgSpec FNum(double v) => new ArgSpec { Kind = ArgKind.Number, Type = CType.Float, Default = V.Fmt(v), ForceFloat = true };
        public static ArgSpec Txt(string v) => new ArgSpec { Kind = ArgKind.Text, Type = CType.String, Default = v };
        public static ArgSpec Bool() => new ArgSpec { Kind = ArgKind.Boolean, Type = CType.Bool };
        public static ArgSpec Code(string v, string type = CType.Any) => new ArgSpec { Kind = ArgKind.Code, Type = type, Default = v };
        public static ArgSpec Ident(string v) => new ArgSpec { Kind = ArgKind.Ident, Type = CType.Any, Default = v };
        public static ArgSpec Drop(string type, params (string label, string value)[] o)
        {
            var arr = new Opt[o.Length];
            for (int i = 0; i < o.Length; i++) arr[i] = new Opt(o[i].label, o[i].value);
            return new ArgSpec { Kind = ArgKind.Dropdown, Type = type, Fixed = arr, Default = arr.Length > 0 ? arr[0].Value : "" };
        }
        public static ArgSpec Dyn(string type, Func<BlockDocument, List<Opt>> f) =>
            new ArgSpec { Kind = ArgKind.Dropdown, Type = type, Dynamic = f };

        public List<Opt> Options(BlockDocument doc)
        {
            if (Dynamic != null) return Dynamic(doc) ?? new List<Opt>();
            return Fixed != null ? new List<Opt>(Fixed) : new List<Opt>();
        }

        public string LabelFor(string value, BlockDocument doc)
        {
            foreach (var opt in Options(doc)) if (opt.Value == value) return L.T(opt.Label);
            return string.IsNullOrEmpty(value) ? "?" : value;
        }
    }

    public class Category
    {
        public string Id, Name;
        public Color Color;
        public Category(string id, string name, string hex)
        {
            Id = id; Name = name;
            ColorUtility.TryParseHtmlString(hex, out Color);
        }
        public Color Dark => Color.Lerp(Color, Color.black, 0.25f);
    }

    /// <summary>
    /// A block type. <see cref="Code"/> is a C# template: _0_, _1_ … are the arguments,
    /// a line "_S0_;" is the first inner stack, "_S1_;" the second, _L_ a loop variable name
    /// and _P_ the parameter name of the enclosing event (e.g. the Collision).
    /// The same template is used to read C# back into blocks.
    /// </summary>
    public class BlockDef
    {
        public string Id;
        public Category Cat;
        public BlockShape Shape;
        public string Template;
        public string ElseLabel;
        public ArgSpec[] Args = Array.Empty<ArgSpec>();
        public string Code;
        public string OutputType = CType.Any;  // reporters: C# type of the value
        public bool Yields;                    // needs a coroutine (wait, forever…)
        public bool Terminal;

        // event hats
        public string HatMethod;               // "Update", "OnCollisionEnter" …
        public string HatParamType;            // "Collision" (parameter named by Block.Meta, default "other")
        public string HatWrap;                 // e.g. "if (Input.GetKeyDown(_0_))" — body is wrapped inside HatMethod
        public bool Importable = true;         // false: never produced when reading C#
        public bool Generic;                   // general C# shape (call, assignment…): tried after every specific block

        public bool IsValue => Shape == BlockShape.Reporter || Shape == BlockShape.Boolean;
        public int MouthCount => Shape == BlockShape.CBlock ? 1 : Shape == BlockShape.CElse ? 2 : 0;
    }

    public class Block
    {
        public BlockDef Def;
        public object[] Args;          // string literal/code, or nested value Block
        public List<Block>[] Stacks;
        public string Meta;            // hat parameter name, function id …

        public Block(BlockDef def)
        {
            Def = def;
            Args = new object[def.Args.Length];
            for (int i = 0; i < Args.Length; i++) ResetArg(i);
            Stacks = new List<Block>[def.MouthCount];
            for (int i = 0; i < Stacks.Length; i++) Stacks[i] = new List<Block>();
        }

        public void ResetArg(int i) =>
            Args[i] = Def.Args[i].Kind == ArgKind.Boolean ? null : Def.Args[i].Default;

        public Block Clone()
        {
            var b = new Block(Def) { Meta = Meta };
            for (int i = 0; i < Args.Length; i++) b.Args[i] = Args[i] is Block nb ? nb.Clone() : Args[i];
            for (int i = 0; i < Stacks.Length; i++) b.Stacks[i] = CloneList(Stacks[i]);
            return b;
        }

        public static List<Block> CloneList(List<Block> l)
        {
            var r = new List<Block>(l.Count);
            foreach (var b in l) r.Add(b.Clone());
            return r;
        }

        public void SyncArgs()
        {
            if (Args.Length == Def.Args.Length) return;
            var old = Args;
            Args = new object[Def.Args.Length];
            for (int i = 0; i < Args.Length; i++)
                if (i < old.Length) Args[i] = old[i]; else ResetArg(i);
        }

        public void Walk(Action<Block> f)
        {
            f(this);
            foreach (var a in Args) if (a is Block b) b.Walk(f);
            foreach (var st in Stacks) foreach (var b in st) b.Walk(f);
        }

        public static void RemoveWhere(List<Block> list, Func<Block, bool> match)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (match(list[i])) { list.RemoveRange(i, list.Count - i); return; }
                RemoveNested(list[i], match);
                foreach (var st in list[i].Stacks) RemoveWhere(st, match);
            }
        }

        static void RemoveNested(Block b, Func<Block, bool> match)
        {
            for (int a = 0; a < b.Args.Length; a++)
                if (b.Args[a] is Block nb) { if (match(nb)) b.ResetArg(a); else RemoveNested(nb, match); }
        }
    }

    public class Script
    {
        public Vector2 Pos;
        public List<Block> Blocks = new List<Block>();
    }

    public static class Access
    {
        public const string Public = "public", Serialized = "serialized", Private = "private";
    }

    /// <summary>A field of the generated class (shown as a variable).</summary>
    public class FieldDef
    {
        public string Name = "speed";
        public string Type = CType.Float;
        public string Init = "";          // C# initializer code, may be empty
        public string Access = UniBlocks.Access.Public;
        public string Attributes = "";    // other attributes kept verbatim, e.g. "[Range(0, 10)]"
    }

    public class ParamDef
    {
        public string Name;
        public string Type = CType.Float;
    }

    public class FunctionDef
    {
        public string Id = Guid.NewGuid().ToString("N").Substring(0, 8);
        public string Name = "MyFunction";
        public string Modifiers = "";      // e.g. "public" — kept so other scripts can still call it
        public string ReturnType = "";     // "" = void, or IEnumerator when it waits; "IEnumerator" = always a coroutine
        public List<ParamDef> Params = new List<ParamDef>();
    }

    /// <summary>One C# script being edited.</summary>
    public class BlockDocument
    {
        public string ClassName = "NewBlockScript";
        public string BaseClass = "MonoBehaviour";
        public string Namespace = "";
        public List<string> Usings = new List<string> { "System.Collections", "UnityEngine" };
        public string ClassAttributes = "";
        public string ClassModifiers = "public";
        public List<FieldDef> Fields = new List<FieldDef>();
        public List<FunctionDef> Functions = new List<FunctionDef>();
        public List<Script> Scripts = new List<Script>();
        public string TrailingCode = "";   // other types declared in the same file, kept verbatim

        public FunctionDef FindFunction(string id) => Functions.Find(f => f.Id == id);
        public FieldDef FindField(string name) => Fields.Find(f => f.Name == name);
    }
}
