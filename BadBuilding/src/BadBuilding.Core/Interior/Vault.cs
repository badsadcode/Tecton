using System.Numerics;
using BadBuilding.Generation;

namespace BadBuilding.Interior;

/// <summary>The room under a church's roof (D69): the nave's ridge line from its west end (<paramref name="West"/>) to its
/// east end, half the width the roof spans, how far the ridge stands over the eaves, how much of the west end the tower
/// takes, and the vault that suits the church ("pointed", "barrel", "boards").</summary>
public sealed record RoofSpace(Vector2 West, Vector2 East, float HalfW, float Rise, float Tower, string Kind);

// D69: a church's nave is vaulted up into its roof: a pointed vault in a gothic one, a barrel in a baroque one or a
// chapel, sloping boards in a wooden one, on ribs from pillar to pillar. Modern churches keep their flat ceiling, and so
// does the part of any under the tower.
public static partial class InteriorGenerator
{
    private sealed partial class Work
    {
        /// <summary>Where the nave is vaulted: the region in the section's frame, its springing line, and the height over
        /// that at the crown.</summary>
        private (float V0, float V1, float Spring, float Crown)? _vault;

        private const int VaultSteps = 7;   // a side

        /// <summary>The vault's shape: its height, 0 at the wall (t 0) to 1 at the crown (t 1).</summary>
        private static float VaultCurve(string kind, float t) => kind switch
        {
            "pointed" => MathF.Sqrt(MathF.Max(0, 4f - (2f - t) * (2f - t))) / MathF.Sqrt(3f),   // two arcs, each from the other's springing
            "boards" => MathF.Min(1f, t / 0.55f),
            _ => MathF.Sqrt(MathF.Max(0, 1f - (1f - t) * (1f - t))),
        };

        private float VaultAt(float u)
        {
            float half = (_u1 - _u0) * 0.5f, t = Math.Clamp(1f - MathF.Abs(u - (_u0 + _u1) * 0.5f) / half, 0f, 1f);
            return _vault!.Value.Spring + _vault.Value.Crown * VaultCurve(s.Roof!.Kind, t);
        }

        /// <summary>The vault that fits under the roof, or none: springing a metre under the eaves (over the windows), as
        /// high as suits its width and clear of the roof's slopes all the way across.</summary>
        private void PlanVault()
        {
            _vault = null;
            if (!FreeWorship || s.Roof is not { } roof || s.RoofHoles.Count > 0) return;
            var (wu, wv) = _f.Local(roof.West); var (eu, ev) = _f.Local(roof.East);
            float mid = (_u0 + _u1) * 0.5f, half = (_u1 - _u0) * 0.5f;
            // (the roof along this church, over its middle)
            if (MathF.Abs(wu - eu) > 0.4f || MathF.Abs((wu + eu) * 0.5f - mid) > 0.6f || ev - wv < 4f) return;
            float v0 = MathF.Max(_v0, wv + roof.Tower + 0.3f), v1 = MathF.Min(_v1, ev - 0.3f), c = C(0);
            if (v1 - v0 < 3f) return;
            float drop = Math.Clamp(s.StoreyHeight * 0.1f, 0.3f, 1.0f);
            float crown = half * (roof.Kind switch { "pointed" => 1.25f, "boards" => 0.6f, _ => 0.85f });
            bool Fits(float h)
            {
                for (int k = 0; k <= 20; k++)
                {
                    float t = k / 20f, off = half * (1f - t) + MathF.Abs((wu + eu) * 0.5f - mid);
                    float under = c + roof.Rise * MathF.Max(0, 1f - off / roof.HalfW) - 0.35f;
                    if (c - drop + h * VaultCurve(roof.Kind, t) > MathF.Max(under, c - 0.02f)) return false;
                }
                return true;
            }
            while (crown > drop + 0.6f && !Fits(crown)) crown -= 0.1f;
            if (crown <= drop + 0.6f) return;
            _vault = (v0, v1, c - drop, crown);
        }

        /// <summary>The part of the flat ceiling the vault takes the place of.</summary>
        private (float U0, float U1, float V0, float V1)? VaultOver() => _vault is { } v ? (_u0, _u1, v.V0, v.V1) : null;

        /// <summary>The vault: its surface, its ends closed up to it, and its ribs.</summary>
        private void BuildVault(float c)
        {
            if (_vault is not { } v) return;
            bool boards = s.Roof!.Kind == "boards";
            _m.Materials.TryAdd("vault", Kit.Mat("vault", boards ? "7a5a3c" : "e6dfcf", 0.95f));
            _m.Materials.TryAdd("vault_rib", Kit.Mat("vault_rib", boards ? "4a3626" : "cdbfa4", 0.85f));
            var us = new List<float>();
            float mid = (_u0 + _u1) * 0.5f, half = (_u1 - _u0) * 0.5f;
            // (closer together near the walls, where the curve is steepest)
            for (int k = 0; k <= VaultSteps; k++) us.Add(_u0 + half * (1f - MathF.Cos(k * MathF.PI * 0.5f / VaultSteps)));
            for (int k = VaultSteps - 1; k >= 0; k--) us.Add(2 * mid - us[k]);

            void Strip(string role, float a, float b, float drop)
            {
                for (int k = 0; k + 1 < us.Count; k++)
                {
                    var p0 = _f.P(us[k], VaultAt(us[k]) - drop, a); var p1 = _f.P(us[k + 1], VaultAt(us[k + 1]) - drop, a);
                    var q0 = _f.P(us[k], VaultAt(us[k]) - drop, b); var q1 = _f.P(us[k + 1], VaultAt(us[k + 1]) - drop, b);
                    var n = Vector3.Normalize(Vector3.Cross(p1 - p0, q0 - p0));
                    _m.Mesh.AddQuad(role, p0, p1, q1, q0, n.Y > 0 ? -n : n);
                }
            }
            Strip("vault", v.V0, v.V1, 0);
            // the ends: over the flat ceiling's height the wall goes on up to the vault; under it, the vault's haunch is
            // closed toward the part with a flat ceiling
            foreach (var (at, inward) in new[] { (v.V0, 1f), (v.V1, -1f) })
                for (int k = 0; k + 1 < us.Count; k++)
                {
                    float y0 = VaultAt(us[k]), y1 = VaultAt(us[k + 1]);
                    if (y0 > c || y1 > c)
                        _m.Mesh.AddQuad("vault", _f.P(us[k], MathF.Min(c, y0), at), _f.P(us[k + 1], MathF.Min(c, y1), at), _f.P(us[k + 1], y1, at), _f.P(us[k], y0, at), _f.AxisV * inward);
                    if (y0 < c || y1 < c)
                        _m.Mesh.AddQuad("vault", _f.P(us[k], MathF.Min(c, y0), at), _f.P(us[k + 1], MathF.Min(c, y1), at), _f.P(us[k + 1], c, at), _f.P(us[k], c, at), -_f.AxisV * inward);
                }
            // the ribs, over the pillars where there are some
            const float hw = 0.16f, deep = 0.14f;
            foreach (float at in Ribs())
            {
                if (at - hw < v.V0 || at + hw > v.V1) continue;
                Strip("vault_rib", at - hw, at + hw, deep);
                foreach (float side in new[] { -1f, 1f })
                    for (int k = 0; k + 1 < us.Count; k++)
                        _m.Mesh.AddQuad("vault_rib", _f.P(us[k], VaultAt(us[k]) - deep, at + side * hw), _f.P(us[k + 1], VaultAt(us[k + 1]) - deep, at + side * hw),
                            _f.P(us[k + 1], VaultAt(us[k + 1]), at + side * hw), _f.P(us[k], VaultAt(us[k]), at + side * hw), _f.AxisV * side);
            }
        }

        /// <summary>The nave's bays: where its pillars stand, or would.</summary>
        private IEnumerable<float> Ribs()
        {
            if (_rooms.FirstOrDefault(r => r.Kind == "nave") is not { } nave) yield break;
            var body = nave.Rects[0];
            float run = body.Max.Y - body.Min.Y;
            int n = Math.Max(2, (int)MathF.Round(run / 5f));
            for (int k = 1; k < n; k++) yield return body.Min.Y + run * k / n;
        }
    }
}
