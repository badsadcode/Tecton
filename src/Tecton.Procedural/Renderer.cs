using System.IO.Compression;
using System.Numerics;
using Tecton.Model;

namespace Tecton.Procedural;

/// <summary>What to render and from where.</summary>
public sealed record RenderOptions
{
    public int Width { get; init; } = 1600;
    public int Height { get; init; } = 900;
    /// <summary>Where catalogue furniture comes from (built-in and the user's when not given).</summary>
    public Catalogue.Catalogue? Catalogue { get; init; }
    /// <summary>Plan view from above, orthographic.</summary>
    public bool Top { get; init; }
    public float Yaw { get; init; } = 35;
    public float Pitch { get; init; } = 28;
    /// <summary>Frame this node (and what is under it) instead of everything.</summary>
    public string? Frame { get; init; }
    /// <summary>Cutaway: slice buildings that have interiors just above this storey's floor (0 = ground floor).</summary>
    public int? Cut { get; init; }
    /// <summary>Supersampling factor for smooth edges.</summary>
    public int Samples { get; init; } = 2;
}

/// <summary>
/// A small software renderer: the project as the desktop viewport shows it (same camera, same light, Everforest
/// colours), on any machine, without a GPU or a window. For <c>tecton render</c>, so scripts and AI agents can look
/// at what they built, and for the devlog.
/// </summary>
public static class Renderer
{
    private static readonly Vector3 Sky = Hex(0x2d353b), Ground = Hex(0x3b4642), GridMinor = Hex(0x435049), GridMajor = Hex(0x56635c), Road = Hex(0x5a5f5c);

    public static (byte[] Png, List<SceneMesh> Meshes) Render(Project p, RenderOptions o)
    {
        var meshes = Bridge.Buildings(p).Where(b => b.Footprint.Outer.Count >= 3).Select(b => Scene.Build(p, b, "", o.Catalogue))
            .Concat(Bridge.Fences(p).Where(f => f.Points.Count >= 2).Select(f => Scene.Build(p, f, ""))).ToList();
        var terrains = p.Walk().Select(e => e.Node).OfType<TerrainNode>().Where(p.IsShown).Select(t => Scene.Terrain(p, t)).ToList();
        int s = Math.Clamp(o.Samples, 1, 4), w = o.Width * s, h = o.Height * s;
        var aspect = (float)w / h;

        var cam = new Camera { Yaw = o.Yaw, Pitch = o.Top ? 90 : o.Pitch, Orthographic = o.Top };
        var framed = meshes.Where(m => m.Vertices.Length > 0);
        if (o.Frame != null && p.Find(o.Frame) is { } f)
        {
            var ids = new Project { Nodes = [f] }.Walk().Select(e => e.Node.Id).ToHashSet();
            framed = framed.Where(m => ids.Contains(m.NodeId));
        }
        var list = framed.ToList();
        if (list.Count > 0) cam.Frame(list.Select(m => m.Min).Aggregate(Vector3.Min), list.Select(m => m.Max).Aggregate(Vector3.Max));
        if (!o.Top) cam.Distance *= 0.85f;   // the viewport's frame leaves room for the panels; a picture can be tighter

        var vp = cam.View * cam.Projection(aspect);
        var color = new Vector3[w * h];
        var depth = new float[w * h];
        Array.Fill(depth, float.MaxValue);

        // The ground and its grid, by casting a ray per pixel to y = 0.
        Matrix4x4.Invert(vp, out var inv);
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            float nx = (x + 0.5f) / w * 2 - 1, ny = 1 - (y + 0.5f) / h * 2;
            var a = Vector4.Transform(new Vector4(nx, ny, -1, 1), inv);
            var b = Vector4.Transform(new Vector4(nx, ny, 1, 1), inv);
            var pa = new Vector3(a.X, a.Y, a.Z) / a.W; var pb = new Vector3(b.X, b.Y, b.Z) / b.W;
            var d = pb - pa;
            var i = y * w + x;
            if (MathF.Abs(d.Y) < 1e-9f || (0 - pa.Y) / d.Y < 0) { color[i] = Sky; continue; }
            var g = pa + d * ((0 - pa.Y) / d.Y);
            var dist = Vector3.Distance(g, cam.Eye);
            var px = dist / h * 2.2f * MathF.Max(0.5f, cam.Distance / MathF.Max(1, cam.Distance));   // about a pixel at this distance
            var step = cam.Distance < 60 ? 1f : cam.Distance < 300 ? 5f : 25f;
            static float Near(float v, float st) { var r = v / st - MathF.Round(v / st); return MathF.Abs(r) * st; }
            var lineW = MathF.Max(0.03f, px * 0.6f);
            var c = Ground;
            if (Near(g.X, step) < lineW || Near(g.Z, step) < lineW) c = GridMinor;
            if (Near(g.X, step * 10) < lineW * 1.3f || Near(g.Z, step * 10) < lineW * 1.3f) c = GridMajor;
            var fade = Math.Clamp(dist / (cam.Distance * 6), 0, 1);
            color[i] = Vector3.Lerp(c, Sky, fade);
            var clip = Vector4.Transform(new Vector4(g, 1), vp);
            depth[i] = clip.Z / clip.W + 1e-4f;
        }

        var sun = Vector3.Normalize(new Vector3(0.45f, 0.82f, 0.36f));

        // Terrain first, then the streets on it (a little above, so they win the depth test), then the buildings.
        foreach (var m in terrains) Shade(m.Vertices, cam, sun, vp, w, h, color, depth, float.MaxValue);
        var ground = p.GroundSampler();
        foreach (var (n, _) in p.Walk())
        {
            if (n is not StreetNode st || st.Points.Count < 2 || !Bridge.Shown(p, st)) continue;
            var pts = Scene.StreetLine(p, st, ground: ground);
            for (var i = 0; i + 1 < pts.Count; i++)
            {
                var d = new Vector2(pts[i + 1].X - pts[i].X, pts[i + 1].Z - pts[i].Z);
                if (d.LengthSquared() < 1e-6f) continue;
                var off = Vector2.Normalize(new Vector2(-d.Y, d.X)) * st.HalfWidth;
                var o3 = new Vector3(off.X, 0.05f, off.Y); var o3b = new Vector3(-off.X, 0.05f, -off.Y);
                Triangle(pts[i] + o3, pts[i] + o3b, pts[i + 1] + o3b, Road, vp, w, h, color, depth);
                Triangle(pts[i] + o3, pts[i + 1] + o3b, pts[i + 1] + o3, Road, vp, w, h, color, depth);
            }
        }
        foreach (var m in meshes)
        {
            var clip = o.Cut is { } storey && m.CutHeight(storey) is { } y ? y : float.MaxValue;
            Shade(m.Vertices, cam, sun, vp, w, h, color, depth, clip);
            Shade(DoorLeaf.AtRest(m.Leaves.Where(l => l.Front)), cam, sun, vp, w, h, color, depth, clip);   // front doors, shut
            if (clip < float.MaxValue)
            {
                Shade(m.Interior, cam, sun, vp, w, h, color, depth, clip);
                Shade(DoorLeaf.AtRest(m.Leaves.Where(l => !l.Front)), cam, sun, vp, w, h, color, depth, clip);   // doors inside, open
            }
        }

        // Down-sample and encode.
        var rgb = new byte[o.Width * o.Height * 3];
        for (var y = 0; y < o.Height; y++)
        for (var x = 0; x < o.Width; x++)
        {
            var acc = Vector3.Zero;
            for (var sy = 0; sy < s; sy++) for (var sx = 0; sx < s; sx++) acc += color[(y * s + sy) * w + x * s + sx];
            acc /= s * s;
            var k = (y * o.Width + x) * 3;
            rgb[k] = ToByte(acc.X); rgb[k + 1] = ToByte(acc.Y); rgb[k + 2] = ToByte(acc.Z);
        }
        return (Png(o.Width, o.Height, rgb), meshes);
    }

    private static void Shade(float[] v, Camera cam, Vector3 sun, Matrix4x4 vp, int w, int h, Vector3[] color, float[] depth, float clipY)
    {
        for (var t = 0; t + 26 < v.Length; t += 27)
        {
            var n = Vector3.Normalize(new Vector3(v[t + 3], v[t + 4], v[t + 5]));
            var p0 = new Vector3(v[t], v[t + 1], v[t + 2]); var p1 = new Vector3(v[t + 9], v[t + 10], v[t + 11]); var p2 = new Vector3(v[t + 18], v[t + 19], v[t + 20]);
            if (p0.Y > clipY && p1.Y > clipY && p2.Y > clipY) continue;   // cut away
            if (Vector3.Dot(n, cam.Orthographic ? Vector3.Normalize(cam.Eye - cam.Target) : cam.Eye - p0) <= 0) continue;   // back face
            var col = new Vector3(v[t + 6], v[t + 7], v[t + 8]);
            var ambient = Vector3.Lerp(new Vector3(0.30f, 0.31f, 0.27f), new Vector3(0.78f, 0.84f, 0.80f), n.Y * 0.5f + 0.5f) * 0.55f;
            var lit = col * (ambient + new Vector3(1f, 0.96f, 0.88f) * MathF.Max(Vector3.Dot(n, sun), 0) * 0.85f);
            lit = new Vector3(MathF.Pow(lit.X, 1 / 2.2f), MathF.Pow(lit.Y, 1 / 2.2f), MathF.Pow(lit.Z, 1 / 2.2f));
            Triangle(p0, p1, p2, lit, vp, w, h, color, depth, clipY);
        }
    }

    private static void Triangle(Vector3 a, Vector3 b, Vector3 c, Vector3 col, Matrix4x4 vp, int w, int h, Vector3[] color, float[] depth, float clipY = float.MaxValue)
    {
        var clipped = a.Y > clipY || b.Y > clipY || c.Y > clipY;
        Vector3? Screen(Vector3 p)
        {
            var q = Vector4.Transform(new Vector4(p, 1), vp);
            if (q.W <= 1e-4f) return null;
            return new Vector3((q.X / q.W * 0.5f + 0.5f) * w, (0.5f - q.Y / q.W * 0.5f) * h, q.Z / q.W);
        }
        if (Screen(a) is not { } s0 || Screen(b) is not { } s1 || Screen(c) is not { } s2) return;
        var area = (s1.X - s0.X) * (s2.Y - s0.Y) - (s2.X - s0.X) * (s1.Y - s0.Y);
        if (MathF.Abs(area) < 1e-8f) return;
        int minX = Math.Max(0, (int)MathF.Floor(MathF.Min(s0.X, MathF.Min(s1.X, s2.X)))), maxX = Math.Min(w - 1, (int)MathF.Ceiling(MathF.Max(s0.X, MathF.Max(s1.X, s2.X))));
        int minY = Math.Max(0, (int)MathF.Floor(MathF.Min(s0.Y, MathF.Min(s1.Y, s2.Y)))), maxY = Math.Min(h - 1, (int)MathF.Ceiling(MathF.Max(s0.Y, MathF.Max(s1.Y, s2.Y))));
        for (var y = minY; y <= maxY; y++)
        for (var x = minX; x <= maxX; x++)
        {
            float px = x + 0.5f, py = y + 0.5f;
            var w0 = ((s1.X - px) * (s2.Y - py) - (s2.X - px) * (s1.Y - py)) / area;
            var w1 = ((s2.X - px) * (s0.Y - py) - (s0.X - px) * (s2.Y - py)) / area;
            var w2 = 1 - w0 - w1;
            if (w0 < 0 || w1 < 0 || w2 < 0) continue;
            var z = w0 * s0.Z + w1 * s1.Z + w2 * s2.Z;
            // a triangle crossing the cut: drop the part above it (heights interpolated across the screen: close enough)
            if (clipped && w0 * a.Y + w1 * b.Y + w2 * c.Y > clipY) continue;
            var i = y * w + x;
            if (z >= depth[i]) continue;
            depth[i] = z;
            color[i] = col;
        }
    }

    private static Vector3 Hex(int rgb) => new(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f);
    private static byte ToByte(float v) => (byte)Math.Clamp((int)MathF.Round(v * 255), 0, 255);

    /// <summary>A minimal PNG writer: 8-bit RGB, one zlib-compressed IDAT.</summary>
    public static byte[] Png(int width, int height, byte[] rgb)
    {
        using var ms = new MemoryStream();
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var ihdr = new byte[13];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(ihdr, width);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), height);
        ihdr[8] = 8; ihdr[9] = 2;   // 8 bits, truecolour
        Chunk(ms, "IHDR", ihdr);
        using (var raw = new MemoryStream())
        {
            using (var z = new ZLibStream(raw, CompressionLevel.Optimal, leaveOpen: true))
                for (var y = 0; y < height; y++)
                {
                    z.WriteByte(0);
                    z.Write(rgb, y * width * 3, width * 3);
                }
            Chunk(ms, "IDAT", raw.ToArray());
        }
        Chunk(ms, "IEND", []);
        return ms.ToArray();
    }

    private static void Chunk(Stream s, string type, byte[] data)
    {
        Span<byte> len = stackalloc byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(len, data.Length);
        s.Write(len);
        var t = System.Text.Encoding.ASCII.GetBytes(type);
        s.Write(t);
        s.Write(data);
        var crc = Crc32(t, data);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(len, crc);
        s.Write(len);
    }

    private static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(n =>
    {
        var c = (uint)n;
        for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    private static uint Crc32(byte[] a, byte[] b)
    {
        var c = 0xFFFFFFFFu;
        foreach (var x in a) c = CrcTable[(c ^ x) & 0xFF] ^ (c >> 8);
        foreach (var x in b) c = CrcTable[(c ^ x) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFFu;
    }
}
