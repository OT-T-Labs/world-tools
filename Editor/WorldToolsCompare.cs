using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// Whether two assets hold the same data: what a tool would write against what is there. Each answers null for
    /// "the same", else what differs. Values are compared exactly.
    /// </summary>
    internal static class WorldToolsCompare
    {
        public static bool Colours(List<Color32> a, Color32[] b)
        {
            if (a.Count != b.Length) return false;
            for (int i = 0; i < b.Length; i++)
                if (a[i].r != b[i].r || a[i].g != b[i].g || a[i].b != b[i].b || a[i].a != b[i].a) return false;
            return true;
        }

        /// <summary>What differs first between two meshes. An asset's name is its file's: it is not compared.</summary>
        public static string Meshes(Mesh a, Mesh b)
        {
            if (a.vertexCount != b.vertexCount) return "vertex count " + a.vertexCount + " / " + b.vertexCount;
            if (a.subMeshCount != b.subMeshCount) return "submeshes";
            if (a.indexFormat != b.indexFormat) return "index format";
            for (int s = 0; s < a.subMeshCount; s++)
                if (!a.GetTriangles(s).SequenceEqual(b.GetTriangles(s))) return "triangles of submesh " + s;
            var va = new List<Vector3>();
            var vb = new List<Vector3>();
            a.GetVertices(va); b.GetVertices(vb);
            if (!va.SequenceEqual(vb)) return "positions";
            a.GetNormals(va); b.GetNormals(vb);
            if (!va.SequenceEqual(vb)) return "normals";
            var ta = new List<Vector4>();
            var tb = new List<Vector4>();
            a.GetTangents(ta); b.GetTangents(tb);
            if (!ta.SequenceEqual(tb)) return "tangents";
            var ca = new List<Color32>();
            var cb = new List<Color32>();
            a.GetColors(ca); b.GetColors(cb);
            if (!Colours(ca, cb.ToArray())) return "colours";
            for (int c = 0; c < 8; c++)
            {
                var attribute = (VertexAttribute)((int)VertexAttribute.TexCoord0 + c);
                if (a.HasVertexAttribute(attribute) != b.HasVertexAttribute(attribute)) return "uv" + c + " present";
                if (!a.HasVertexAttribute(attribute)) continue;
                if (a.GetVertexAttributeDimension(attribute) != b.GetVertexAttributeDimension(attribute)) return "uv" + c + " dimension";
                a.GetUVs(c, ta); b.GetUVs(c, tb);
                if (!ta.SequenceEqual(tb)) return "uv" + c;
            }
            if (!a.bounds.center.Equals(b.bounds.center) || !a.bounds.extents.Equals(b.bounds.extents)) return "bounds";
            return null;
        }

        /// <summary>
        /// What differs between two materials: the shader, the keywords, the queue, the flags, and every property the
        /// shader declares. At most five names.
        /// </summary>
        public static string Materials(Material a, Material b)
        {
            if (a.shader != b.shader) return "shader";
            var differs = new List<string>();
            if (!new HashSet<string>(a.shaderKeywords).SetEquals(b.shaderKeywords)) differs.Add("keywords");
            if (a.rawRenderQueue != b.rawRenderQueue) differs.Add("render queue");
            if (a.enableInstancing != b.enableInstancing) differs.Add("instancing");
            if (a.globalIlluminationFlags != b.globalIlluminationFlags) differs.Add("GI flags");
            if (a.GetTag("RenderType", false, "") != b.GetTag("RenderType", false, "")) differs.Add("RenderType");
            Shader shader = a.shader;
            int count = shader.GetPropertyCount();
            for (int i = 0; i < count; i++)
            {
                string name = shader.GetPropertyName(i);
                bool same;
                switch (shader.GetPropertyType(i))
                {
                    case ShaderPropertyType.Texture:
                        Texture ta = a.GetTexture(name), tb = b.GetTexture(name);
                        if (ta != tb)
                        {
                            differs.Add(name + " (" + (ta != null ? ta.name : "none") + " / " + (tb != null ? tb.name : "none") + ")");
                            continue;
                        }
                        same = a.GetTextureScale(name).Equals(b.GetTextureScale(name))
                               && a.GetTextureOffset(name).Equals(b.GetTextureOffset(name));
                        if (!same) { differs.Add(name + " (tiling)"); continue; }
                        break;
                    case ShaderPropertyType.Color:
                    case ShaderPropertyType.Vector:
                        same = a.GetVector(name).Equals(b.GetVector(name));
                        break;
                    default:
                        same = a.GetFloat(name).Equals(b.GetFloat(name));
                        break;
                }
                if (!same) differs.Add(name);
            }
            if (differs.Count == 0) return null;
            return string.Join(", ", differs.Take(5)) + (differs.Count > 5 ? " and " + (differs.Count - 5) + " more" : "");
        }
    }
}
