using System;
using System.IO;
using UnityEngine;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// The atlas manifest: the size classes with the pieces of each channel, the pieces with their slices and the
    /// metres a tile covers, and the rows of the table. A world's own generator writes the file.
    /// </summary>
    internal static class WorldAtlasManifest
    {
        /// <summary>A size class. The albedo array holds every piece of it; the other arrays the pieces that have the channel.</summary>
        [Serializable]
        internal class ClassDef
        {
            public string name;
            public int size;
            public string[] pieces;
            public string[] metallic;
            public string[] normal;
            public string[] emission;
        }

        [Serializable]
        internal class PieceDef
        {
            public string id;
            public string cls;
            public int slice;
            public int metalSlice;
            public int normalSlice;
            public int emissionSlice;
            public float tileX;
            public float tileY;
        }

        [Serializable]
        internal class NamedFloat
        {
            public string name;
            public float value;
        }

        /// <summary>
        /// A row. "shader" is its kind, "wet" the wet layer it takes. "greybox" lists the materials its own material
        /// replaces in the scene, "props" the model slots that become the row on an atlas mesh. "occlusion": the
        /// metal-gloss slice's green is occlusion. "cutout" and "two_sided": drawn by the cut-out atlas materials.
        /// "emission": sRGB, as a material stores an HDR colour. "pull": the decal pull of a picture that lies on a
        /// surface. "rect": the part's rectangle on its slice, x, y, width, height in uv.
        /// </summary>
        [Serializable]
        internal class RowDef
        {
            public string id;
            public int row;
            public string piece;
            public string shader;
            public string wet;
            public float[] tint;
            public float metallic;
            public float smoothness;
            public string[] greybox;
            public string[] props;
            public string mask;
            public NamedFloat[] floats;
            public bool occlusion;
            public bool cutout;
            public bool two_sided;
            public float[] emission;
            public float pull;
            public float[] rect;

            /// <summary>0 the opaque atlas material, 1 cut-out, 2 cut-out seen from both sides.</summary>
            public int Kind => two_sided ? 2 : cutout ? 1 : 0;
            public bool HasPiece => !string.IsNullOrEmpty(piece);
            public bool HasSlots => props != null && props.Length > 0;
            public bool Emits => emission != null && emission.Length == 3 && Mathf.Max(emission[0], Mathf.Max(emission[1], emission[2])) > 0f;
        }

        [Serializable]
        internal class Spec
        {
            public int version;
            public ClassDef[] classes;
            public PieceDef[] pieces;
            public RowDef[] rows;
        }

        /// <summary>A mask that lies top down over an area of the world, for the rows it names.</summary>
        [Serializable]
        internal class AreaMask
        {
            public string file;
            public float x0;
            public float z0;
            public float width;
            public float depth;
            public string[] rows;
        }

        public static readonly string[] Channels = { "Albedo", "Metallic", "Normal", "Emission" };

        public static string[] Of(ClassDef c, string channel)
        {
            string[] list = channel == "Albedo" ? c.pieces : channel == "Metallic" ? c.metallic : channel == "Normal" ? c.normal : c.emission;
            return list ?? new string[0];
        }

        public static string PieceFile(WorldAtlasSettings settings, string id, string channel) =>
            settings.piecesFolder + "/" + id + "_" + (channel == "Metallic" ? "MS" : channel) + ".png";

        public static Spec Load(WorldAtlasSettings settings, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(settings.manifestPath) || !File.Exists(settings.manifestPath))
            {
                error = "The atlas settings name no manifest that exists: '" + settings.manifestPath + "'";
                return null;
            }
            Spec spec;
            try { spec = JsonUtility.FromJson<Spec>(File.ReadAllText(settings.manifestPath)); }
            catch (Exception e) { error = settings.manifestPath + " is no manifest: " + e.Message; return null; }
            if (spec == null || spec.classes == null || spec.pieces == null || spec.rows == null || spec.rows.Length == 0)
            {
                error = settings.manifestPath + " has no classes, pieces or rows";
                return null;
            }
            foreach (ClassDef c in spec.classes)
                if (c.name != "A" && c.name != "B" && c.name != "C")
                {
                    error = "Class '" + c.name + "': the atlas shader reads the classes A, B and C";
                    return null;
                }
            foreach (RowDef r in spec.rows)
            {
                if (r.row < 0 || r.row > 255) { error = "Row " + r.id + " has the index " + r.row + ": a mesh carries it in a byte"; return null; }
                if (r.tint == null || r.tint.Length < 3) { error = "Row " + r.id + " has no tint of three numbers"; return null; }
            }
            return spec;
        }

        public static AreaMask LoadAreaMask(WorldAtlasSettings settings)
        {
            if (string.IsNullOrEmpty(settings.areaMaskPath) || !File.Exists(settings.areaMaskPath)) return null;
            return JsonUtility.FromJson<AreaMask>(File.ReadAllText(settings.areaMaskPath));
        }
    }
}
