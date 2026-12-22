using System;
using System.Text.RegularExpressions;

namespace UniBlocks
{
    /// <summary>Product name and version, shared by the editor, the bridge and the app.</summary>
    public static class UniBlocksInfo
    {
        public const string Name = "UniBlocks";
        public const string Developer = "HGSoft";
        public const string Id = "com.hgsoft.unity.blocks";
        /// <summary>Keep in step with package.json. "X.Y.Z", or "X.Y.Z-alpha", "X.Y.Z-beta.2" … for test releases.</summary>
        public const string Version = "0.9.0";
        public static string DisplayVersion => "v" + Version;
        /// <summary>Bridge protocol: the app and the server must share the same number to talk.</summary>
        public const int Protocol = 2;
    }

    /// <summary>Versions written "vX.Y.Z" with an optional "-alpha", "-beta", "-rc" (and a number, as in "-beta.2").</summary>
    public static class VersionNumber
    {
        static readonly Regex form = new Regex(@"^v?(\d+)\.(\d+)\.(\d+)(?:-(alpha|beta|rc)(?:\.?(\d+))?)?$", RegexOptions.IgnoreCase);

        public static bool IsValid(string v) => form.IsMatch((v ?? "").Trim());

        /// <summary>
        /// Android versionCode that grows with every release: 1.2.3-alpha &lt; 1.2.3-beta &lt; 1.2.3-rc &lt; 1.2.3 &lt; 1.2.4-alpha.
        /// ((X*100 + Y)*100 + Z)*100 + stage, stage = alpha 10+n, beta 40+n, rc 70+n, release 99.
        /// </summary>
        public static int AndroidCode(string v)
        {
            var m = form.Match((v ?? "").Trim());
            if (!m.Success) throw new ArgumentException("버전은 X.Y.Z 또는 X.Y.Z-alpha/-beta/-rc 형식이어야 해요: " + v);
            int major = int.Parse(m.Groups[1].Value), minor = int.Parse(m.Groups[2].Value), patch = int.Parse(m.Groups[3].Value);
            if (minor > 99 || patch > 99 || major > 200) throw new ArgumentException("버전 숫자가 너무 커요: " + v);
            int n = m.Groups[5].Success ? Math.Min(int.Parse(m.Groups[5].Value), 29) : 0;
            int stage = !m.Groups[4].Success ? 99 : m.Groups[4].Value.ToLowerInvariant() switch { "alpha" => 10 + n, "beta" => 40 + n, _ => 70 + n };
            return ((major * 100 + minor) * 100 + patch) * 100 + stage;
        }

        /// <summary>"0.1.0-alpha" → "v0.1.0-alpha".</summary>
        public static string Tag(string v)
        {
            v = (v ?? "").Trim();
            return v.StartsWith("v", StringComparison.OrdinalIgnoreCase) ? "v" + v.Substring(1) : "v" + v;
        }
    }
}
