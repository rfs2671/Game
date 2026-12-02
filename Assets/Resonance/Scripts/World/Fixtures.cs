using UnityEngine;

namespace Resonance
{
    /// <summary>Keeps a quad facing the player's eyes (lens flares, glows).</summary>
    public class Billboard : MonoBehaviour
    {
        static Transform cam;
        void LateUpdate()
        {
            if (cam == null) { var c = Camera.main; if (c == null) return; cam = c.transform; }
            transform.rotation = Quaternion.LookRotation(transform.position - cam.position, cam.up);
        }
    }

    /// <summary>
    /// Built light fixtures: housings, bezels, recessed lenses and lens flares instead of bare glowing boxes.
    /// Positions are in the parent's local space (an environment root).
    /// </summary>
    public static class Fixtures
    {
        static Material steel, steelDark, rubber;
        static Material Steel => steel != null ? steel : (steel = Mats.Lit(new Color(0.34f, 0.35f, 0.37f), Color.black, 0.6f));
        static Material SteelDark => steelDark != null ? steelDark : (steelDark = Mats.Lit(new Color(0.14f, 0.145f, 0.15f), Color.black, 0.45f));
        static Material Rubber => rubber != null ? rubber : (rubber = Mats.Lit(new Color(0.07f, 0.07f, 0.075f), Color.black, 0.2f));

        /// <summary>Camera-facing flare sprite. size in metres.</summary>
        public static GameObject Flare(string name, Transform parent, Vector3 localPos, Color c, float size)
        {
            var go = Build.Shape(name, Meshes.QuadMesh, Mats.Flare(c), parent, localPos, Vector3.one * size);
            go.AddComponent<Billboard>();
            return go;
        }

        /// <summary>
        /// Quarry floodlight mast: concrete footing, tapered steel mast with ladder rungs, a crossbar carrying three
        /// lamp heads (housing, bezel, recessed lens) aimed at `aimAt`, lens flares. Returns the lamp-bank centre
        /// (parent space) so the caller can hang a light shaft and a point light from it.
        /// </summary>
        public static Vector3 Floodlight(Transform parent, Vector3 foot, Vector3 aimAt, Color lampColor, float height = 10f)
        {
            var conc = Mats.Stone(Palette.Stone, Color.black, Surface.Concrete);
            Build.Box("FloodFooting", conc, parent, foot + new Vector3(0, 0.25f, 0), new Vector3(0.9f, 0.5f, 0.9f));
            // Mast in two tapered sections.
            Build.Shape("Mast", Meshes.Cylinder, Steel, parent, foot + new Vector3(0, height * 0.3f, 0), new Vector3(0.22f, height * 0.3f, 0.22f));
            Build.Shape("MastTop", Meshes.Cylinder, Steel, parent, foot + new Vector3(0, height * 0.8f, 0), new Vector3(0.15f, height * 0.2f, 0.15f));
            for (int i = 1; i < 12; i++)
                Build.Box("Rung", SteelDark, parent, foot + new Vector3(0, i * height / 12.5f, -0.14f), new Vector3(0.22f, 0.02f, 0.02f));

            Vector3 top = foot + new Vector3(0, height, 0);
            Vector3 dir = (aimAt - top).normalized;
            Vector3 flat = Vec.FlatNorm(dir);
            var face = Quaternion.LookRotation(dir, Vector3.up);
            var yaw = Quaternion.LookRotation(flat, Vector3.up);

            Build.Box("Crossbar", Steel, parent, top + Vector3.up * 0.05f, new Vector3(2.1f, 0.09f, 0.09f), false, yaw);
            Build.Box("Brace", SteelDark, parent, top - Vector3.up * 0.45f, new Vector3(1.2f, 0.05f, 0.05f), false, yaw * Quaternion.Euler(0, 0, 0));
            Vector3 right = yaw * Vector3.right;
            Color lens = lampColor * 1.6f;
            for (int k = -1; k <= 1; k++)
            {
                Vector3 c = top + right * (k * 0.72f) + Vector3.up * 0.32f;
                Build.Box("Yoke", SteelDark, parent, c - Vector3.up * 0.18f, new Vector3(0.05f, 0.32f, 0.05f), false, yaw);
                // Housing with a deeper back, a bezel ring, and the lens recessed into the front.
                Build.Box("LampHousing", SteelDark, parent, c - dir * 0.08f, new Vector3(0.56f, 0.42f, 0.26f), false, face);
                Build.Box("LampBack", Rubber, parent, c - dir * 0.24f, new Vector3(0.44f, 0.32f, 0.12f), false, face);
                Build.Box("Bezel", Steel, parent, c + dir * 0.055f, new Vector3(0.58f, 0.44f, 0.035f), false, face);
                Build.Box("Lens", Mats.Glow(lens), parent, c + dir * 0.06f, new Vector3(0.46f, 0.32f, 0.03f), false, face);
                for (int f = 0; f < 4; f++)   // cooling fins on top
                    Build.Box("Fin", SteelDark, parent, c - dir * 0.08f + Vector3.up * 0.22f + face * new Vector3((f - 1.5f) * 0.12f, 0, 0),
                        new Vector3(0.02f, 0.05f, 0.24f), false, face);
                Flare("LampFlare", parent, c + dir * 0.12f, lampColor * 0.9f, 1.6f);
            }
            return top + Vector3.up * 0.32f + dir * 0.15f;
        }

        /// <summary>Recessed fluorescent fitting: steel housing, end caps and a diffuser panel. Returns the diffuser
        /// renderer (the part that flickers) and outputs its flare.</summary>
        public static MeshRenderer Fluorescent(Transform parent, Vector3 localPos, Material diffuserOn, out MeshRenderer flare)
        {
            Build.Box("FluoHousing", SteelDark, parent, localPos + Vector3.up * 0.02f, new Vector3(1.5f, 0.07f, 0.3f));
            Build.Box("FluoCapL", Steel, parent, localPos + new Vector3(-0.73f, -0.01f, 0), new Vector3(0.04f, 0.06f, 0.28f));
            Build.Box("FluoCapR", Steel, parent, localPos + new Vector3(0.73f, -0.01f, 0), new Vector3(0.04f, 0.06f, 0.28f));
            Build.Box("FluoRailF", Steel, parent, localPos + new Vector3(0, -0.015f, 0.13f), new Vector3(1.42f, 0.03f, 0.02f));
            Build.Box("FluoRailB", Steel, parent, localPos + new Vector3(0, -0.015f, -0.13f), new Vector3(1.42f, 0.03f, 0.02f));
            var diffuser = Build.Box("Fluo", diffuserOn, parent, localPos + Vector3.down * 0.02f, new Vector3(1.38f, 0.015f, 0.22f));
            flare = Flare("FluoFlare", parent, localPos + Vector3.down * 0.08f, new Color(0.85f, 0.92f, 1f) * 0.35f, 1.1f).GetComponent<MeshRenderer>();
            return diffuser.GetComponent<MeshRenderer>();
        }

        /// <summary>Caged bulkhead lamp for tunnels: base plate, glass dome (the glowing part), wire cage bars, flare.
        /// Returns the glass renderer.</summary>
        public static MeshRenderer Bulkhead(Transform parent, Vector3 localPos, Material glassOn, Color flareColor, out MeshRenderer flare)
        {
            Build.Box("BulkPlate", SteelDark, parent, localPos + Vector3.up * 0.05f, new Vector3(0.34f, 0.03f, 0.16f));
            // Cylinder primitive: 2 units tall along local Y; turned onto its side it becomes a 0.28 m glass tube.
            var glass = Build.Shape("BulkGlass", Meshes.Cylinder, glassOn, parent, localPos, new Vector3(0.08f, 0.14f, 0.08f), Quaternion.Euler(0, 0, 90));
            for (int i = -2; i <= 2; i++)
                Build.Box("CageBar", Steel, parent, localPos + new Vector3(i * 0.06f, -0.01f, 0), new Vector3(0.008f, 0.012f, 0.14f));
            Build.Box("CageRail", Steel, parent, localPos + new Vector3(0, -0.012f, 0.07f), new Vector3(0.3f, 0.01f, 0.008f));
            Build.Box("CageRail", Steel, parent, localPos + new Vector3(0, -0.012f, -0.07f), new Vector3(0.3f, 0.01f, 0.008f));
            flare = Flare("BulkFlare", parent, localPos + Vector3.down * 0.06f, flareColor * 0.6f, 0.7f).GetComponent<MeshRenderer>();
            return glass.GetComponent<MeshRenderer>();
        }
    }
}
