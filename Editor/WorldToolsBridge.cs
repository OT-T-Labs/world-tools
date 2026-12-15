using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using OTTLabs.Editor.MCP;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// The way in for editor scripts of a world: OTTLabs.WorldTools.WorldTools.Call finds this type by name and hands
    /// it the endpoint path and the JSON body. An endpoint that answers on a later frame cannot be called this way.
    /// </summary>
    internal static class WorldToolsBridge
    {
        public static string Call(string path, string json)
        {
            JObject body;
            try { body = string.IsNullOrWhiteSpace(json) ? new JObject() : MCPJsonText.ParseObject(json); }
            catch (JsonException ex) { return MCPEnvelope.Error("The body is not a JSON object: " + ex.Message, McpReason.InvalidParams, false); }
            return McpToolClient.CallNow(path, body).ToString(Formatting.None);
        }
    }
}
