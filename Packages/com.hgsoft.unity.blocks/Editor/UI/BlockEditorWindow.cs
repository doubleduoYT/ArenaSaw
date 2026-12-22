using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace UniBlocks.UI
{
    /// <summary>
    /// Window ▸ UniBlocks. Hosts <see cref="BlockEditorView"/> with files from this project:
    /// build a MonoBehaviour from Entry-style blocks, see the C# live, save it as a normal .cs file,
    /// or open an existing script as blocks.
    /// </summary>
    public class BlockEditorWindow : EditorWindow, IBlockHost
    {
        public const string StylePath = "Packages/com.hgsoft.unity.blocks/Runtime/UI/BlockEditor.uss";

        // survives script reloads (saving a .cs recompiles the project)
        [SerializeField] BlockEditorState state = new BlockEditorState();

        public BlockEditorView View { get; private set; }
        public BlockDocument Doc => View?.Doc;
        public BoardView Board => View?.Board;

        [MenuItem("Window/UniBlocks")]
        public static BlockEditorWindow Open()
        {
            var w = GetWindow<BlockEditorWindow>();
            w.minSize = new Vector2(900, 500);
            return w;
        }

        [MenuItem("Assets/Open with UniBlocks", false, 81)]
        static void OpenSelected()
        {
            var path = AssetDatabase.GetAssetPath(Selection.activeObject);
            Open().LoadFile(path);
        }

        [MenuItem("Assets/Open with UniBlocks", true)]
        static bool OpenSelectedValid() =>
            Selection.activeObject is MonoScript && AssetDatabase.GetAssetPath(Selection.activeObject).EndsWith(".cs");

        [MenuItem("Assets/Create/UniBlocks Script", false, 81)]
        static void CreateNew() => Open().View.NewDocument(true);

        /// <summary>Builds the UI without showing the window (offscreen preview/tests).</summary>
        internal void BuildForPreview() => CreateGUI();

        void CreateGUI()
        {
            rootVisualElement.Clear();
            var sheet = AssetDatabase.LoadAssetAtPath<StyleSheet>(StylePath);
            var mono = EditorGUIUtility.Load("Fonts/RobotoMono/RobotoMono-Regular.ttf") as Font;
            if (NewInputSystemOnly())
            {
                rootVisualElement.Add(new HelpBox(L.T("이 프로젝트는 새 Input System만 켜져 있어서 '입력' 블록(Input.GetKey 등)은 실행할 때 오류가 나요. ") +
                                                  L.T("Edit ▸ Project Settings ▸ Player ▸ Active Input Handling을 'Both'로 바꾸면 쓸 수 있어요."), HelpBoxMessageType.Warning));
            }
            View = new BlockEditorView(this, state, sheet, mono);
            View.style.flexGrow = 1;
            rootVisualElement.Add(View);
        }

        /// <summary>Player setting "Active Input Handling" = Input System Package (New) only: the old Input class throws.</summary>
        static bool NewInputSystemOnly()
        {
            try
            {
                foreach (var line in File.ReadLines("ProjectSettings/ProjectSettings.asset"))
                {
                    var t = line.Trim();
                    if (t.StartsWith("activeInputHandler:")) return t.EndsWith(" 1");
                }
            }
            catch (System.Exception) { }
            return false;
        }

        public void LoadFile(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
            View.LoadText(path, File.ReadAllText(path));
        }

        // ================================================================== IBlockHost

        public void Browse(BlockEditorView view)
        {
            var abs = EditorUtility.OpenFilePanel(L.T("C# 스크립트 열기"), Application.dataPath, "cs");
            if (string.IsNullOrEmpty(abs)) return;
            LoadFile(ToProjectPath(abs) ?? abs);
        }

        static string ToProjectPath(string abs)
        {
            var root = Path.GetFullPath(Path.Combine(Application.dataPath, "..")).Replace('\\', '/') + "/";
            abs = Path.GetFullPath(abs).Replace('\\', '/');
            return abs.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? abs.Substring(root.Length) : null;
        }

        public void ChooseSavePath(BlockEditorView view, string className, Action<string> chosen) =>
            chosen(EditorUtility.SaveFilePanelInProject(L.T("C# 스크립트 저장"), className, "cs", L.T("저장할 위치를 고르세요")));

        public void Write(BlockEditorView view, string path, string text, Action<bool, string> done)
        {
            try
            {
                File.WriteAllText(path, text, new UTF8Encoding(false));
                AssetDatabase.ImportAsset(path);
                done(true, L.T("저장했어요. 유니티가 컴파일하는 동안 잠시 기다려 주세요."));
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                done(false, L.T("저장하지 못했어요: ") + e.Message);
            }
        }

        public bool CanAttach => true;

        public void Attach(BlockEditorView view)
        {
            var targets = Selection.gameObjects;
            if (targets.Length == 0) { view.Popups.Toast(L.T("하이어라키에서 오브젝트를 먼저 선택하세요")); return; }
            if (view.Dirty || string.IsNullOrEmpty(view.FilePath))
                view.Save(ok => { if (ok) AttachAfterReload.Request(view.FilePath, targets); });
            else AttachAfterReload.Request(view.FilePath, targets);
        }

        public void TitleChanged(string title) => titleContent = new GUIContent(title);
    }

    /// <summary>Adds the saved script to GameObjects, waiting for the compile if needed.</summary>
    [InitializeOnLoad]
    static class AttachAfterReload
    {
        const string Key = "UniBlocks.PendingAttach";

        static AttachAfterReload() => EditorApplication.delayCall += TryPending;

        public static void Request(string path, GameObject[] targets)
        {
            SessionState.SetString(Key, path + "|" + string.Join(",", targets.Select(t => t.GetInstanceID())));
            TryPending();
        }

        static void TryPending()
        {
            var pending = SessionState.GetString(Key, "");
            if (pending.Length == 0) return;
            if (EditorApplication.isCompiling) { EditorApplication.delayCall += TryPending; return; }
            var parts = pending.Split('|');
            var script = AssetDatabase.LoadAssetAtPath<MonoScript>(parts[0]);
            var type = script != null ? script.GetClass() : null;
            if (type == null)
            {
                // not compiled yet (or has errors): try again after the next reload
                if (!EditorApplication.isCompiling && !EditorUtility.scriptCompilationFailed) return;
                if (EditorUtility.scriptCompilationFailed)
                {
                    SessionState.EraseString(Key);
                    Debug.LogWarning("[UniBlocks] 스크립트에 컴파일 오류가 있어 오브젝트에 붙이지 못했어요. 콘솔을 확인하세요.");
                }
                return;
            }
            SessionState.EraseString(Key);
            foreach (var idText in parts.Length > 1 ? parts[1].Split(',') : Array.Empty<string>())
            {
                if (!int.TryParse(idText, out var id)) continue;
                if (EditorUtility.InstanceIDToObject(id) is GameObject go && go.GetComponent(type) == null)
                {
                    UnityEditor.Undo.AddComponent(go, type);
                    Debug.Log($"[UniBlocks] '{go.name}'에 {type.Name}을(를) 붙였어요.");
                }
            }
        }
    }
}
