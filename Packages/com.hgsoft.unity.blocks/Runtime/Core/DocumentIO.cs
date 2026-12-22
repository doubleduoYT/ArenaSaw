using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UniBlocks.Parsing;
using UnityEngine;

namespace UniBlocks
{
    /// <summary>
    /// Reads and writes .cs files. The generated code is followed by a comment holding the block layout,
    /// so a file saved by the editor reopens exactly. If the code was edited by hand (hash differs) or the
    /// comment is missing, the C# itself is read back into blocks.
    /// </summary>
    public static class DocumentIO
    {
        const string Marker = "/* UNIBLOCKS-DATA v1";
        const string OldMarker = "/* BLOCKCODING-DATA v1";   // files saved before v0.2.0

        // ------------------------------------------------------------------ JSON

        [Serializable] class DocDto
        {
            public string className, baseClass, ns, classAttributes, trailing, classModifiers;
            public List<string> usings = new List<string>();
            public List<FieldDto> fields = new List<FieldDto>();
            public List<FnDto> functions = new List<FnDto>();
            public List<ScriptDto> scripts = new List<ScriptDto>();
            public List<BlockDto> blocks = new List<BlockDto>();
        }
        [Serializable] class FieldDto { public string name, type, init, access, attributes; }
        [Serializable] class ParamDto { public string name, type; }
        [Serializable] class FnDto { public string id, name, modifiers, returnType; public List<ParamDto> parameters = new List<ParamDto>(); }
        [Serializable] class ScriptDto { public float x, y; public List<int> blocks = new List<int>(); }
        [Serializable] class IntList { public List<int> items = new List<int>(); }
        [Serializable] class BlockDto
        {
            public string type, meta;
            public List<string> literals = new List<string>();
            public List<int> nested = new List<int>();
            public List<IntList> stacks = new List<IntList>();
        }

        public static string ToJson(BlockDocument doc, bool pretty = false)
        {
            var d = new DocDto
            {
                className = doc.ClassName, baseClass = doc.BaseClass, ns = doc.Namespace,
                classAttributes = doc.ClassAttributes, trailing = doc.TrailingCode, usings = new List<string>(doc.Usings),
                classModifiers = doc.ClassModifiers
            };
            foreach (var f in doc.Fields)
                d.fields.Add(new FieldDto { name = f.Name, type = f.Type, init = f.Init, access = f.Access, attributes = f.Attributes });
            foreach (var f in doc.Functions)
            {
                var fd = new FnDto { id = f.Id, name = f.Name, modifiers = f.Modifiers, returnType = f.ReturnType };
                foreach (var p in f.Params) fd.parameters.Add(new ParamDto { name = p.Name, type = p.Type });
                d.functions.Add(fd);
            }
            foreach (var s in doc.Scripts)
                d.scripts.Add(new ScriptDto { x = s.Pos.x, y = s.Pos.y, blocks = WriteList(d, s.Blocks) });
            return JsonUtility.ToJson(d, pretty);
        }

        static List<int> WriteList(DocDto d, List<Block> l)
        {
            var r = new List<int>();
            foreach (var b in l) r.Add(WriteBlock(d, b));
            return r;
        }

        static int WriteBlock(DocDto d, Block b)
        {
            var bd = new BlockDto { type = b.Def.Id, meta = b.Meta };
            int idx = d.blocks.Count;
            d.blocks.Add(bd);
            foreach (var a in b.Args)
            {
                if (a is Block nb) { bd.literals.Add(""); bd.nested.Add(WriteBlock(d, nb)); }
                else { bd.literals.Add(a as string ?? ""); bd.nested.Add(-1); }
            }
            foreach (var st in b.Stacks) bd.stacks.Add(new IntList { items = WriteList(d, st) });
            return idx;
        }

        public static BlockDocument FromJson(string json)
        {
            var d = JsonUtility.FromJson<DocDto>(json);
            var doc = new BlockDocument
            {
                ClassName = d.className, BaseClass = d.baseClass, Namespace = d.ns ?? "",
                ClassAttributes = d.classAttributes ?? "", TrailingCode = d.trailing ?? "",
                ClassModifiers = d.classModifiers ?? "public",
                Usings = d.usings ?? new List<string>()
            };
            foreach (var f in d.fields)
                doc.Fields.Add(new FieldDef { Name = f.name, Type = f.type, Init = f.init ?? "", Access = f.access ?? Access.Public, Attributes = f.attributes ?? "" });
            foreach (var fd in d.functions)
            {
                var f = new FunctionDef { Id = fd.id, Name = fd.name, Modifiers = fd.modifiers ?? "", ReturnType = fd.returnType ?? "" };
                foreach (var p in fd.parameters) f.Params.Add(new ParamDef { Name = p.name, Type = p.type });
                doc.Functions.Add(f);
            }
            FunctionDefs.Refresh(doc);
            foreach (var sd in d.scripts)
            {
                var s = new Script { Pos = new Vector2(sd.x, sd.y), Blocks = ReadList(d, sd.blocks) };
                if (s.Blocks.Count > 0) doc.Scripts.Add(s);
            }
            return doc;
        }

        static List<Block> ReadList(DocDto d, List<int> ids)
        {
            var r = new List<Block>();
            foreach (var i in ids)
            {
                var b = ReadBlock(d, i);
                if (b != null) r.Add(b);
            }
            return r;
        }

        static Block ReadBlock(DocDto d, int i)
        {
            if (i < 0 || i >= d.blocks.Count) return null;
            var bd = d.blocks[i];
            var def = UnityBlocks.Get(bd.type);
            if (def == null) { Debug.LogWarning($"[UniBlocks] unknown block '{bd.type}' skipped"); return null; }
            var b = new Block(def) { Meta = string.IsNullOrEmpty(bd.meta) ? null : bd.meta };
            for (int a = 0; a < b.Args.Length && a < bd.literals.Count; a++)
            {
                int n = a < bd.nested.Count ? bd.nested[a] : -1;
                if (n >= 0) b.Args[a] = ReadBlock(d, n);
                else if (def.Args[a].Kind != ArgKind.Boolean) b.Args[a] = bd.literals[a];
            }
            for (int s = 0; s < b.Stacks.Length && s < bd.stacks.Count; s++) b.Stacks[s] = ReadList(d, bd.stacks[s].items);
            return b;
        }

        // ------------------------------------------------------------------ .cs files

        public static string Compose(BlockDocument doc)
        {
            var code = CSharpGenerator.Generate(doc);
            var b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(ToJson(doc)));
            var sb = new StringBuilder(code);
            sb.Append('\n').Append(Marker).Append(" hash=").Append(Hash(code)).Append('\n');
            for (int i = 0; i < b64.Length; i += 100) sb.Append(b64, i, Math.Min(100, b64.Length - i)).Append('\n');
            sb.Append("*/\n");
            return sb.ToString();
        }

        public static void Save(BlockDocument doc, string path) => File.WriteAllText(path, Compose(doc), new UTF8Encoding(false));

        public static BlockDocument Load(string path, out List<string> notes) => Read(File.ReadAllText(path), out notes);

        public static BlockDocument Read(string text, out List<string> notes)
        {
            notes = new List<string>();
            text = text.Replace("\r\n", "\n");
            int m = text.LastIndexOf(Marker, StringComparison.Ordinal);
            if (m < 0) m = text.LastIndexOf(OldMarker, StringComparison.Ordinal);
            if (m >= 0)
            {
                var code = text.Substring(0, m).TrimEnd('\n') + "\n";
                var tail = text.Substring(m);
                var hashMatch = System.Text.RegularExpressions.Regex.Match(tail, @"hash=(\w+)");
                int dataStart = tail.IndexOf('\n') + 1, dataEnd = tail.IndexOf("*/", StringComparison.Ordinal);
                if (hashMatch.Success && dataStart > 0 && dataEnd > dataStart)
                {
                    if (hashMatch.Groups[1].Value == Hash(code))
                    {
                        try
                        {
                            var json = Encoding.UTF8.GetString(Convert.FromBase64String(tail.Substring(dataStart, dataEnd - dataStart).Replace("\n", "")));
                            return FromJson(json);
                        }
                        catch (Exception e) { notes.Add(L.T("저장된 블록 정보를 읽지 못해 C# 코드에서 다시 만들었어요: ") + e.Message); }
                    }
                    else notes.Add(L.T("파일이 블록 창 밖에서 고쳐져서, C# 코드를 다시 블록으로 바꿨어요."));
                }
                text = code;
            }
            var doc = CSharpImporter.Import(text, out var importNotes);
            notes.AddRange(importNotes);
            return doc;
        }

        public static string Hash(string code)
        {
            code = code.Replace("\r\n", "\n").TrimEnd();
            uint h = 2166136261;
            foreach (var c in code) { h ^= c; h *= 16777619; }
            return h.ToString("x8");
        }
    }
}
