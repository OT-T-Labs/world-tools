using Newtonsoft.Json.Linq;
using OTTLabs.Editor.MCP;
using UnityEditor;
using UnityEngine;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// OTT Labs > World Tools > Overview: what the package finds in this project and the state of its shaders. It asks
    /// the package's own endpoints, as every World Tools window does.
    /// </summary>
    internal sealed class WorldToolsWindow : McpToolWindow
    {
        public const string WorldMenu = Menu + "World Tools/";

        private JObject _status, _shaders;
        private string _error;
        private Vector2 _scroll;
        private bool _showAll;

        [MenuItem(WorldMenu + "Overview", false, 2)]
        private static void Open()
        {
            var window = GetWindow<WorldToolsWindow>(false, "World Tools", true);
            window.minSize = new Vector2(420, 360);
        }

        private void OnEnable() => McpToolClient.Later(Refresh);

        private void Refresh()
        {
            _error = null;
            var status = McpToolClient.CallNow("world/status", new JObject());
            var shaders = McpToolClient.CallNow("world/shaders", new JObject());
            _status = Result(status);
            _shaders = Result(shaders);
            Repaint();
        }

        private JObject Result(JObject envelope)
        {
            if (envelope?["success"]?.Value<bool>() == true) return envelope["result"] as JObject;
            _error = envelope?["error"]?.ToString() ?? "no answer";
            return null;
        }

        private void OnGUI()
        {
            McpToolUi.PageBackground(position);
            using (var scroll = new EditorGUILayout.ScrollViewScope(_scroll))
            {
                _scroll = scroll.scrollPosition;
                using (new EditorGUILayout.VerticalScope(McpToolUi.CardStyle))
                {
                    string version = _status?["package"]?["version"]?.ToString();
                    McpToolUi.Header("World Tools", version != null ? "Version " + version : null);
                    if (_error != null) EditorGUILayout.HelpBox(_error, MessageType.Error);
                    if (McpToolUi.SmallButton("Refresh")) McpToolClient.Later(Refresh);
                }

                if (_status != null) DrawStacks();
                if (_shaders != null) DrawShaders();
            }
        }

        private void DrawStacks()
        {
            using (new EditorGUILayout.VerticalScope(McpToolUi.CardStyle))
            {
                EditorGUILayout.LabelField("Found in this project", McpToolUi.HeadText);
                foreach (var stack in ((JObject)_status["stacks"]).Properties())
                {
                    bool installed = stack.Value["installed"]?.Value<bool>() == true;
                    string version = stack.Value["version"]?.ToString();
                    string state = installed ? (version ?? "installed") : "not installed";
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        EditorGUILayout.LabelField(ObjectNames.NicifyVariableName(stack.Name), McpToolUi.BodyText, GUILayout.Width(150));
                        EditorGUILayout.LabelField(McpToolUi.Colored(state, installed ? McpToolUi.Good : McpToolUi.Warn), McpToolUi.RichText, GUILayout.Width(110));
                        EditorGUILayout.LabelField(stack.Value["usedFor"]?.ToString(), McpToolUi.DimText);
                    }
                }
            }
        }

        private void DrawShaders()
        {
            using (new EditorGUILayout.VerticalScope(McpToolUi.CardStyle))
            {
                int count = _shaders["count"].Value<int>();
                int broken = _shaders["withErrors"].Value<int>();
                var materials = _shaders["materials"] as JObject;
                int missing = materials?["shaderMissing"]?.Value<int>() ?? 0;

                EditorGUILayout.LabelField("Shaders", McpToolUi.HeadText);
                string line = count + " shaders, " + _shaders["includes"] + " include files, " +
                              McpToolUi.Colored(broken + " with errors", broken == 0 ? McpToolUi.Good : McpToolUi.Bad);
                if (materials != null)
                    line += "  -  " + materials["onPackage"] + " of " + materials["inProject"] + " materials use them, " +
                            McpToolUi.Colored(missing + " without a shader", missing == 0 ? McpToolUi.Good : McpToolUi.Bad);
                EditorGUILayout.LabelField(line, McpToolUi.RichText);

                foreach (var path in (materials?["missing"] as JArray) ?? new JArray())
                    EditorGUILayout.LabelField(path.ToString(), McpToolUi.DimText);

                _showAll = McpToolUi.Foldout(_showAll, "All shaders");
                foreach (JObject shader in (JArray)_shaders["shaders"])
                {
                    var errors = shader["errors"] as JArray;
                    if (!_showAll && errors == null) continue;
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        string name = shader["name"]?.ToString() ?? shader["file"].ToString();
                        EditorGUILayout.LabelField(errors == null ? name : McpToolUi.Colored(name, McpToolUi.Bad), McpToolUi.RichText);
                        if (shader["materials"] != null)
                            EditorGUILayout.LabelField(shader["materials"] + " materials", McpToolUi.DimRight, GUILayout.Width(90));
                    }
                    if (errors != null)
                        foreach (var error in errors) EditorGUILayout.LabelField(error.ToString(), McpToolUi.MiniWrap);
                }
            }
        }
    }
}
