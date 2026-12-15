using System;
using System.Reflection;

namespace OTTLabs.WorldTools
{
    /// <summary>
    /// The World Tools for a world's own editor scripts: every endpoint of the package by its path, with a JSON body,
    /// answered with the JSON envelope {"success": true, "result": ...} or {"success": false, "error": "..."}.
    /// This assembly has no dependencies, so a script that calls it compiles in any project that has the package; when
    /// the tools themselves are absent (they need OTT Labs Editor Core 1.2.3), a call answers with an error envelope.
    /// </summary>
    public static class WorldTools
    {
        private const string BridgeAssembly = "OttLabs.WorldTools.Editor";
        private const string BridgeType = "OTTLabs.Editor.World.WorldToolsBridge";
        private static MethodInfo _call;

        /// <summary>True when the tools are compiled into this project.</summary>
        public static bool Available => Bridge() != null;

        /// <summary>Calls an endpoint, for example Call("world/rain_stop_maps", "{\"write\": false}"). Main thread, edit mode.</summary>
        public static string Call(string path, string json = null)
        {
            var call = Bridge();
            if (call == null)
                return "{\"success\":false,\"error\":\"The OTT Labs World Tools are not compiled in this project: they need OTT Labs Editor Core 1.2.3 or newer\"}";
            try
            {
                return (string)call.Invoke(null, new object[] { path, json });
            }
            catch (TargetInvocationException ex)
            {
                string message = (ex.InnerException ?? ex).Message.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", " ").Replace("\r", " ");
                return "{\"success\":false,\"error\":\"" + message + "\"}";
            }
        }

        /// <summary>True when the envelope Call returned reports success.</summary>
        public static bool Succeeded(string envelope) =>
            envelope != null && envelope.StartsWith("{\"success\":true", StringComparison.Ordinal);

        private static MethodInfo Bridge()
        {
            if (_call != null) return _call;
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (assembly.GetName().Name != BridgeAssembly) continue;
                _call = assembly.GetType(BridgeType)?.GetMethod("Call", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                break;
            }
            return _call;
        }
    }
}
