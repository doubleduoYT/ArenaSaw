using System.Collections.Generic;
using System.Text;

namespace UniBlocks
{
    /// <summary>
    /// Blocks generated for the document's own methods: the definition hat (Meta = function id),
    /// the call block and one value block per parameter. Updated in place so existing blocks follow edits.
    /// </summary>
    public static class FunctionDefs
    {
        static readonly Dictionary<string, BlockDef> defs = new Dictionary<string, BlockDef>();

        public static BlockDef Get(string id) => defs.TryGetValue(id, out var d) ? d : null;
        public static bool IsDefinition(BlockDef d) => d != null && d.Id.StartsWith("funcdef_");
        public static bool IsCall(BlockDef d) => d != null && d.Id.StartsWith("call_");
        public static string FunctionIdOf(BlockDef d)
        {
            if (d.Id.StartsWith("funcdef_")) return d.Id.Substring(8);
            if (d.Id.StartsWith("call_")) return d.Id.Substring(5);
            if (d.Id.StartsWith("param_")) return d.Id.Substring(6, d.Id.LastIndexOf('_') - 6);
            return null;
        }

        public static string Signature(FunctionDef f)
        {
            var sb = new StringBuilder(f.Name).Append('(');
            for (int i = 0; i < f.Params.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(f.Params[i].Type).Append(' ').Append(f.Params[i].Name);
            }
            return sb.Append(')').ToString();
        }

        public static void Refresh(BlockDocument doc)
        {
            foreach (var f in doc.Functions)
            {
                Definition(f);
                Call(f);
                for (int i = 0; i < f.Params.Count; i++) Param(f, i);
            }
            foreach (var s in doc.Scripts)
                foreach (var b in s.Blocks) b.Walk(x => x.SyncArgs());
        }

        static BlockDef Ensure(string id)
        {
            if (!defs.TryGetValue(id, out var d)) defs[id] = d = new BlockDef { Id = id };
            d.Cat = UnityBlocks.Funcs;
            return d;
        }

        public static BlockDef Definition(FunctionDef f)
        {
            var d = Ensure("funcdef_" + f.Id);
            d.Shape = BlockShape.Hat;
            d.Template = "함수 정의하기  " + Signature(f);
            return d;
        }

        public static BlockDef Call(FunctionDef f)
        {
            var d = Ensure("call_" + f.Id);
            d.Shape = BlockShape.Command;
            var sb = new StringBuilder(f.Name);
            var args = new ArgSpec[f.Params.Count];
            for (int i = 0; i < f.Params.Count; i++)
            {
                sb.Append(" %").Append(i + 1);
                args[i] = ArgFor(f.Params[i].Type);
            }
            d.Template = sb.ToString();
            d.Args = args;
            return d;
        }

        public static ArgSpec ArgFor(string type)
        {
            switch (type)
            {
                case CType.Float: return ArgSpec.Num(1);
                case CType.Int: return ArgSpec.Int(1);
                case "double": return ArgSpec.Num(1, "double");
                case CType.String: return ArgSpec.Txt("");
                case CType.Bool: return ArgSpec.Bool();
                case CType.Vector3: return ArgSpec.Code("Vector3.zero", type);
                case CType.Vector2: return ArgSpec.Code("Vector2.zero", type);
                case CType.GameObject: return ArgSpec.Code("gameObject", type);
                case CType.Transform: return ArgSpec.Code("transform", type);
                default: return ArgSpec.Code("default", type);
            }
        }

        public static BlockDef Param(FunctionDef f, int i)
        {
            var d = Ensure($"param_{f.Id}_{i}");
            var p = f.Params[i];
            d.Shape = p.Type == CType.Bool ? BlockShape.Boolean : BlockShape.Reporter;
            d.Template = p.Name;
            d.Code = p.Name;
            d.OutputType = p.Type;
            return d;
        }
    }
}
