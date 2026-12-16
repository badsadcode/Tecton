using System.Numerics;
using BadBuilding.Model;

namespace BadBuilding.Interior;

// D46: abandonment inside. The exterior's decay (Generation/Decay) breaks the panes and holes the roof; here the rooms
// follow: an open ceiling under each hole with a heap of rubble below, rubble and loose boards on the floors.
public static partial class InteriorGenerator
{
    private sealed partial class Work
    {
        /// <summary>A ceiling, open where the roof fell in (top storey only): tiles of 0.5 m, those under a hole left out.</summary>
        private void Ceiling(float u0, float u1, float v0, float v1, float y, bool top)
        {
            var holes = top ? RoofHolesLocal() : [];
            if (holes.Count == 0 || !holes.Any(h => h.U + h.R > u0 && h.U - h.R < u1 && h.V + h.R > v0 && h.V - h.R < v1))
            {
                HQuad(CeilingRole, u0, u1, v0, v1, y, false);
                return;
            }
            const float tile = 0.5f;
            for (float a = u0; a < u1 - 1e-3f; a += tile)
            for (float b = v0; b < v1 - 1e-3f; b += tile)
            {
                float a1 = MathF.Min(a + tile, u1), b1 = MathF.Min(b + tile, v1), am = (a + a1) * 0.5f, bm = (b + b1) * 0.5f;
                if (holes.Any(h => (am - h.U) * (am - h.U) + (bm - h.V) * (bm - h.V) < h.R * h.R)) continue;
                HQuad(CeilingRole, a, a1, b, b1, y, false);
            }
        }

        private List<(float U, float V, float R)>? _holesLocal;

        /// <summary>The roof's holes in the frame (u, v, radius a little smaller than the roof's: the ceiling joists hold).</summary>
        private List<(float U, float V, float R)> RoofHolesLocal() => _holesLocal ??=
            s.RoofHoles.Select(h => { var (u, v) = _f.Local(new Vector2(h.Centre.X, h.Centre.Z)); return (u, v, h.Radius * 0.8f); })
                       .Where(h => h.u > _u0 && h.u < _u1 && h.v > _v0 && h.v < _v1).ToList();

        /// <summary>Rubble and loose boards on the floors (more with decay), and a heap under each roof hole.</summary>
        private void DecayInterior()
        {
            if (s.Decay <= 0) return;
            foreach (var r in _m.Rooms)
            {
                if (r.Kind == "stair" && _house) continue;
                var q = r.Rects[0];
                float area = (q.Max.X - q.Min.X) * (q.Max.Y - q.Min.Y);
                int n = (int)MathF.Round(area * s.Decay * 0.45f * (float)(0.5 + _decay.NextDouble()));
                if (TallFloor(r.Kind)) n = Math.Min(n, 250);   // (a hall can be thousands of square metres, D65)
                for (int i = 0; i < n; i++)
                {
                    float u = _decay.Range(q.Min.X + 0.3f, q.Max.X - 0.3f), v = _decay.Range(q.Min.Y + 0.3f, q.Max.Y - 0.3f);
                    if (_flight is { } fl && u > fl.U0 - 0.2f && u < fl.U1 + 0.2f && v > fl.V0 - 0.5f && v < fl.V1 + 0.5f) continue;
                    if (_decay.Chance(0.35)) Board(u, v, r.Floor);
                    else Lump(u, v, r.Floor, _decay.Range(0.15f, 0.45f));
                }
            }
            // a heap under each hole in the roof, on the top floor: broken tiles, plaster and timber
            int top = _m.Levels - 1;
            foreach (var (u, v, rad) in RoofHolesLocal())
            {
                if (_m.Rooms.FirstOrDefault(r => r.Storey == top && r.Rects.Any(q => u > q.Min.X && u < q.Max.X && v > q.Min.Y && v < q.Max.Y)) is not { } room) continue;
                if (_flight is { } fl && u > fl.U0 - 0.5f && u < fl.U1 + 0.5f && v > fl.V0 - 0.5f && v < fl.V1 + 0.5f) continue;
                for (int i = 0; i < 14; i++)
                {
                    float a = _decay.Range(0, MathF.Tau), d = rad * MathF.Sqrt((float)_decay.NextDouble()) * 0.8f;
                    float h = (1 - d / rad) * 0.5f + 0.1f;
                    Lump(u + MathF.Cos(a) * d, v + MathF.Sin(a) * d, room.Floor, _decay.Range(0.15f, 0.35f), h);
                }
                for (int i = 0; i < 3; i++) Board(u + _decay.Range(-rad, rad) * 0.5f, v + _decay.Range(-rad, rad) * 0.5f, room.Floor + 0.15f);
                // the heap is walked over, not through: a low box
                Box(true, v - rad * 0.5f, v + rad * 0.5f, u - rad * 0.5f, u + rad * 0.5f, room.Floor, room.Floor + 0.25f);
            }
            _m.Report.Metrics["decay"] = s.Decay;
        }

        /// <summary>A lump of rubble: a squat box turned at random.</summary>
        private void Lump(float u, float v, float floor, float size, float height = 0)
        {
            float h = height > 0 ? height : size * _decay.Range(0.4f, 0.9f);
            float a = _decay.Range(0, MathF.PI);
            var du = new Vector2(MathF.Cos(a), MathF.Sin(a)) * size * 0.5f;
            var dv = new Vector2(-du.Y, du.X) * _decay.Range(0.6f, 1.0f);
            Prism("rubble", new Vector2(u, v), du, dv, floor, floor + h);
        }

        /// <summary>A loose board lying on the floor.</summary>
        private void Board(float u, float v, float floor)
        {
            float a = _decay.Range(0, MathF.PI), len = _decay.Range(0.8f, 2.0f);
            var du = new Vector2(MathF.Cos(a), MathF.Sin(a)) * len * 0.5f;
            var dv = new Vector2(-du.Y, du.X) / len * 0.1f;
            Prism("boards_old", new Vector2(u, v), du, dv, floor, floor + 0.025f);
        }

        /// <summary>A box in the frame: centre (u, v), half axes <paramref name="du"/> and <paramref name="dv"/> (in the
        /// frame's u, v), from <paramref name="y0"/> to <paramref name="y1"/>.</summary>
        private void Prism(string role, Vector2 c, Vector2 du, Vector2 dv, float y0, float y1)
        {
            Vector3 P(Vector2 p, float y) => _f.P(p.X, y, p.Y);
            Vector2[] k = [c - du - dv, c + du - dv, c + du + dv, c - du + dv];
            var mesh = _m.Mesh;
            mesh.AddQuad(role, P(k[0], y1), P(k[1], y1), P(k[2], y1), P(k[3], y1), Vector3.UnitY);
            for (int i = 0; i < 4; i++)
            {
                var a = k[i]; var b = k[(i + 1) % 4];
                var mid = (a + b) * 0.5f - c;
                var n = _f.AxisU * mid.X + _f.AxisV * mid.Y;
                mesh.AddQuad(role, P(a, y0), P(b, y0), P(b, y1), P(a, y1), Vector3.Normalize(n));
            }
        }
    }
}
