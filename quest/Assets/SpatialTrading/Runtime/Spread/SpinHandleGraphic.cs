using UnityEngine;
using UnityEngine.UI;

namespace SpatialTrading.Spread
{
    /// <summary>The spin handle mark: a 300 degree ring arc with a small arrowhead at its end.</summary>
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class SpinHandleGraphic : MaskableGraphic
    {
        /// <summary>Arc thickness in canvas units (one unit is one millimetre on the panel).</summary>
        public float Thickness = 4f;
        public float ArcDegrees = 300f;
        private const int Segments = 40;

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            var r = rectTransform.rect;
            if (r.width <= 0f || r.height <= 0f) return;
            var outer = Mathf.Min(r.width, r.height) * .5f;
            var thick = Mathf.Min(Thickness, outer * .5f);
            var inner = outer - thick;
            var mid = (outer + inner) * .5f;
            var c = r.center;
            // The arc starts at the top-right and runs clockwise as seen on the panel, leaving a gap at the top.
            var start = Mathf.Deg2Rad * 60f;
            var sweep = Mathf.Deg2Rad * ArcDegrees;
            for (var i = 0; i <= Segments; i++)
            {
                var a = start - sweep * i / Segments;
                var d = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                mesh.AddVert(c + d * outer, color, Vector2.zero);
                mesh.AddVert(c + d * inner, color, Vector2.zero);
            }
            for (var i = 0; i < Segments; i++)
            {
                var k = i * 2;
                mesh.AddTriangle(k, k + 2, k + 1);
                mesh.AddTriangle(k + 1, k + 2, k + 3);
            }
            // Arrowhead at the arc end, pointing along the direction of travel.
            var end = start - sweep;
            var radial = new Vector2(Mathf.Cos(end), Mathf.Sin(end));
            var tangent = new Vector2(Mathf.Sin(end), -Mathf.Cos(end));
            var half = thick * 1.6f;
            var baseCentre = c + radial * mid;
            var n = mesh.currentVertCount;
            mesh.AddVert(baseCentre + radial * half, color, Vector2.zero);
            mesh.AddVert(baseCentre - radial * half, color, Vector2.zero);
            mesh.AddVert(baseCentre + tangent * half * 1.4f, color, Vector2.zero);
            mesh.AddTriangle(n, n + 2, n + 1);
        }
    }
}
