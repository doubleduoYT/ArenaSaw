using System;
using System.Globalization;
using System.Text;

namespace UniBlocks
{
    /// <summary>C# type names used by slots and value blocks.</summary>
    public static class CType
    {
        public const string Float = "float", Int = "int", Bool = "bool", String = "string",
            Vector3 = "Vector3", Vector2 = "Vector2", GameObject = "GameObject", Transform = "Transform",
            Color = "Color", KeyCode = "KeyCode", Any = "any", Void = "void";

        public static readonly string[] Common =
        {
            Float, Int, Bool, String, Vector3, Vector2, GameObject, Transform, Color,
            "Rigidbody", "Rigidbody2D", "AudioSource", "Animator", "SpriteRenderer"
        };

        public static readonly (string type, string label)[] Labels =
        {
            (Float, "소수 (float)"), (Int, "정수 (int)"), (Bool, "참/거짓 (bool)"), (String, "글자 (string)"),
            (Vector3, "벡터3 (Vector3)"), (Vector2, "벡터2 (Vector2)"), (GameObject, "게임오브젝트"),
            (Transform, "트랜스폼"), (Color, "색깔 (Color)"), ("Rigidbody", "Rigidbody"), ("Rigidbody2D", "Rigidbody2D"),
            ("AudioSource", "AudioSource"), ("Animator", "Animator"), ("SpriteRenderer", "SpriteRenderer")
        };

        public static bool IsNumeric(string t) => t == Float || t == Int || t == "double";

        /// <summary>Default initializer shown for a new field of this type (empty = none).</summary>
        public static string DefaultInit(string t) => t switch
        {
            Float => "0f", Int => "0", Bool => "false", String => "\"\"", _ => ""
        };
    }

    /// <summary>Literal helpers.</summary>
    public static class V
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static string Fmt(double d)
        {
            if (Math.Abs(d - Math.Round(d)) < 1e-9 && Math.Abs(d) < 1e15) return ((long)Math.Round(d)).ToString(Inv);
            return d.ToString("R", Inv);
        }

        public static bool IsNumber(string s, out double d) =>
            double.TryParse((s ?? "").Trim(), NumberStyles.Float, Inv, out d);

        /// <summary>A number as a C# literal of the given type ("10" → "10f" for float).</summary>
        public static string NumberLiteral(string s, string type) => NumberLiteral(s, type, false);

        /// <summary>
        /// Whole numbers stay int literals in float slots (they convert implicitly), so code read from a script keeps
        /// its literals. forceFloat writes "10f" for methods that also have an int overload (Random.Range, Mathf.Clamp…).
        /// </summary>
        public static string NumberLiteral(string s, string type, bool forceFloat)
        {
            s = (s ?? "").Trim();
            if (!IsNumber(s, out var d)) return s.Length == 0 ? "0" : s;   // not a number: user wrote code
            string txt = d.ToString("R", Inv);
            if (type == CType.Int)
                return ((long)Math.Round(d)).ToString(Inv);
            if (type == "double") return txt.Contains(".") || txt.Contains("E") ? txt : txt + ".0";
            bool integral = !txt.Contains(".") && !txt.Contains("E");
            if (integral && !forceFloat) return txt;
            return txt + "f";
        }

        public static string StringLiteral(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (var c in s ?? "")
            {
                switch (c)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '"': sb.Append("\\\""); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default: sb.Append(c); break;
                }
            }
            return sb.Append('"').ToString();
        }

        public static bool IsIdentifier(string s)
        {
            if (string.IsNullOrEmpty(s) || !(char.IsLetter(s[0]) || s[0] == '_')) return false;
            foreach (var c in s) if (!(char.IsLetterOrDigit(c) || c == '_')) return false;
            return true;
        }
    }
}
