using UnityEngine;

namespace RisingKit
{
    /// <summary>Tiny runtime helpers for placeholder visuals (lines, unlit materials).</summary>
    public static class RisingGfx
    {
        public static Material Unlit(Color color)
        {
            var shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null) shader = Shader.Find("Sprites/Default");
            var m = new Material(shader);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
            if (m.HasProperty("_Color")) m.SetColor("_Color", color);
            return m;
        }

        public static LineRenderer CreateLine(Transform parent, Color color, float width)
        {
            var go = new GameObject("Line");
            if (parent != null) go.transform.SetParent(parent, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = true;
            lr.positionCount = 2;
            lr.startWidth = lr.endWidth = width;
            lr.sharedMaterial = Unlit(color);
            lr.startColor = lr.endColor = color;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            return lr;
        }

        /// <summary>A short-lived glowing line (slash afterimage).</summary>
        public static void SlashFlash(Vector3 a, Vector3 b, Color color, float width, float life)
        {
            var lr = CreateLine(null, color, width);
            lr.SetPosition(0, a);
            lr.SetPosition(1, b);
            lr.gameObject.AddComponent<UnscaledLifetime>().life = life;
        }
    }
}
