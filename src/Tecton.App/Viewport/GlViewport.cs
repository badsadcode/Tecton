using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Avalonia.Threading;
using Silk.NET.OpenGL;
using Tecton.Procedural;

namespace Tecton.App.Viewport;

/// <summary>A line to draw over the scene (grid, outlines, the footprint being drawn), in project space.</summary>
public readonly record struct Line(Vector3 A, Vector3 B, Vector3 Color);

/// <summary>A reference picture on the ground: its pixels (RGBA, top row first) and its four corners in project space
/// (top left, top right, bottom right, bottom left).</summary>
public sealed record RefImage(string Key, int Width, int Height, byte[] Rgba, Vector3[] Corners, float Opacity);

/// <summary>
/// The OpenGL renderer: building meshes with simple sun-and-sky lighting, the grid, and overlay lines. It knows
/// nothing about projects; <see cref="ViewportControl"/> feeds it meshes and lines. Runs on desktop GL 3.3 and on
/// GLES 3.0 (ANGLE on Windows) with the same shaders.
/// </summary>
public sealed class GlViewport : OpenGlControlBase
{
    private GL? _gl;
    private uint _litProgram, _lineProgram, _lineVao, _lineVbo, _texProgram, _texVao, _texVbo;
    private readonly Dictionary<string, uint> _textures = [];
    private RefImage[] _refs = [];
    private readonly Dictionary<string, (uint Vao, uint Vbo, int Count, string Key)> _gpu = [];
    private readonly object _sync = new();
    private Dictionary<string, SceneMesh> _meshes = [];
    private Line[] _lines = [];
    private HashSet<string> _highlight = [];
    public Camera Camera { get; } = new();
    public string? GlInfo { get; private set; }

    public void SetMeshes(IEnumerable<SceneMesh> meshes)
    {
        lock (_sync) _meshes = meshes.ToDictionary(m => m.NodeId);
        RequestNextFrameRendering();
    }

    public void SetReferences(IEnumerable<RefImage> refs) { lock (_sync) _refs = refs.ToArray(); RequestNextFrameRendering(); }
    public void SetLines(Line[] lines) { lock (_sync) _lines = lines; RequestNextFrameRendering(); }
    private int? _cut;
    /// <summary>Cutaway: slice buildings with interiors just above this storey's floor and show what's inside; null: off.</summary>
    public void SetCutaway(int? storey) { lock (_sync) _cut = storey; RequestNextFrameRendering(); }
    public void SetHighlight(IEnumerable<string> ids) { lock (_sync) _highlight = [.. ids]; RequestNextFrameRendering(); }
    public void Redraw() => RequestNextFrameRendering();

    /// <summary>Walking (T28): every interior shows, whole, and nothing is highlighted.</summary>
    public bool Walking { get; set; }

    /// <summary>Walking without terrain: a plain ground at this height under everything (and a sky above).</summary>
    public float? WalkGround { get; set; }

    /// <summary>The angle a door leaf stands at now (T30); null: every leaf at its default.</summary>
    public Func<DoorLeaf, float>? LeafAngle { get; set; }
    private uint _leafVao, _leafVbo;

    private string Header => GlVersion.Type == GlProfileType.OpenGLES ? "#version 300 es\nprecision highp float;\n" : "#version 330 core\n";

    protected override void OnOpenGlInit(GlInterface gi)
    {
        _gl = GL.GetApi(gi.GetProcAddress);
        GlInfo = $"{_gl.GetStringS(StringName.Renderer)} ({GlVersion.Type} {GlVersion.Major}.{GlVersion.Minor})";
        System.Diagnostics.Trace.WriteLine($"Tecton viewport: {GlInfo}");
        try { InitPrograms(); }
        catch (Exception e)
        {
            Error = e.Message;
            System.Diagnostics.Trace.WriteLine($"Tecton viewport failed: {e}");
        }
    }

    /// <summary>Why the viewport can't draw, if it can't.</summary>
    public string? Error { get; private set; }

    private void InitPrograms()
    {

        _litProgram = Program(
            """
            layout(location = 0) in vec3 aPos;
            layout(location = 1) in vec3 aNrm;
            layout(location = 2) in vec3 aCol;
            uniform mat4 uViewProj;
            out vec3 vNrm; out vec3 vCol; out vec3 vPos;
            void main() { vNrm = aNrm; vCol = aCol; vPos = aPos; gl_Position = uViewProj * vec4(aPos, 1.0); }
            """,
            """
            in vec3 vNrm; in vec3 vCol; in vec3 vPos;
            uniform float uHighlight; uniform vec3 uEye; uniform float uClipY;
            out vec4 oColor;
            void main() {
                if (vPos.y > uClipY) discard;   // cutaway: everything above the cut is gone
                vec3 n = normalize(vNrm);
                vec3 sun = normalize(vec3(0.45, 0.82, 0.36));
                vec3 sky = vec3(0.78, 0.84, 0.80), ground = vec3(0.30, 0.31, 0.27);
                vec3 ambient = mix(ground, sky, n.y * 0.5 + 0.5) * 0.55;
                vec3 c = vCol * (ambient + vec3(1.0, 0.96, 0.88) * max(dot(n, sun), 0.0) * 0.85);
                if (uHighlight > 0.5) {
                    float rim = pow(1.0 - abs(dot(n, normalize(uEye - vPos))), 2.0);
                    c = mix(c, vec3(0.65, 0.75, 0.50), 0.18) + vec3(0.65, 0.75, 0.50) * rim * 0.35;
                }
                oColor = vec4(pow(c, vec3(1.0 / 2.2)), 1.0);
            }
            """);
        _lineProgram = Program(
            """
            layout(location = 0) in vec3 aPos;
            layout(location = 1) in vec3 aCol;
            uniform mat4 uViewProj;
            out vec3 vCol;
            void main() { vCol = aCol; gl_Position = uViewProj * vec4(aPos, 1.0); }
            """,
            """
            in vec3 vCol;
            out vec4 oColor;
            void main() { oColor = vec4(vCol, 1.0); }
            """);
        _lineVao = _gl.GenVertexArray();
        _lineVbo = _gl.GenBuffer();
        _leafVao = _gl.GenVertexArray();
        _leafVbo = _gl.GenBuffer();
        _texProgram = Program(
            """
            layout(location = 0) in vec3 aPos;
            layout(location = 1) in vec2 aUv;
            uniform mat4 uViewProj;
            out vec2 vUv;
            void main() { vUv = aUv; gl_Position = uViewProj * vec4(aPos, 1.0); }
            """,
            """
            in vec2 vUv;
            uniform sampler2D uTex; uniform float uOpacity;
            out vec4 oColor;
            void main() { vec4 c = texture(uTex, vUv); oColor = vec4(c.rgb, c.a * uOpacity); }
            """);
        _texVao = _gl.GenVertexArray();
        _texVbo = _gl.GenBuffer();
    }

    private uint Program(string vs, string fs)
    {
        var gl = _gl!;
        uint Shader(ShaderType t, string src)
        {
            var s = gl.CreateShader(t);
            gl.ShaderSource(s, Header + src);
            gl.CompileShader(s);
            gl.GetShader(s, ShaderParameterName.CompileStatus, out var ok);
            if (ok == 0) throw new InvalidOperationException($"{t}: {gl.GetShaderInfoLog(s)}");
            return s;
        }
        var p = gl.CreateProgram();
        uint v = Shader(ShaderType.VertexShader, vs), f = Shader(ShaderType.FragmentShader, fs);
        gl.AttachShader(p, v); gl.AttachShader(p, f);
        gl.LinkProgram(p);
        gl.GetProgram(p, ProgramPropertyARB.LinkStatus, out var linked);
        if (linked == 0) throw new InvalidOperationException(gl.GetProgramInfoLog(p));
        gl.DeleteShader(v); gl.DeleteShader(f);
        return p;
    }

    protected override void OnOpenGlDeinit(GlInterface gi)
    {
        if (_gl == null) return;
        foreach (var (vao, vbo, _, _) in _gpu.Values) { _gl.DeleteVertexArray(vao); _gl.DeleteBuffer(vbo); }
        _gpu.Clear();
        _gl.DeleteProgram(_litProgram); _gl.DeleteProgram(_lineProgram);
        _gl.DeleteVertexArray(_lineVao); _gl.DeleteBuffer(_lineVbo);
        _gl.DeleteVertexArray(_leafVao); _gl.DeleteBuffer(_leafVbo);
        _gl.DeleteProgram(_texProgram); _gl.DeleteVertexArray(_texVao); _gl.DeleteBuffer(_texVbo);
        foreach (var t in _textures.Values) _gl.DeleteTexture(t);
        _textures.Clear();
        _gl = null;
    }

    protected override unsafe void OnOpenGlRender(GlInterface gi, int fb)
    {
        var gl = _gl;
        if (gl == null || Error != null) return;
        var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        int w = Math.Max(1, (int)(Bounds.Width * scale)), h = Math.Max(1, (int)(Bounds.Height * scale));
        gl.BindFramebuffer(FramebufferTarget.Framebuffer, (uint)fb);
        gl.Viewport(0, 0, (uint)w, (uint)h);
        if (Walking) gl.ClearColor(0.62f, 0.72f, 0.78f, 1);   // a pale sky
        else gl.ClearColor(0.176f, 0.208f, 0.231f, 1);   // Everforest bg0 #2d353b
        gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
        gl.Enable(EnableCap.DepthTest);
        gl.DepthFunc(DepthFunction.Lequal);
        gl.Enable(EnableCap.CullFace);   // BadBuilding winds faces counter-clockwise; culling stops roofs fighting their soffits
        gl.CullFace(TriangleFace.Back);
        gl.FrontFace(FrontFaceDirection.Ccw);

        Dictionary<string, SceneMesh> meshes; Line[] lines; HashSet<string> highlight; RefImage[] refs;
        lock (_sync) { meshes = _meshes; lines = _lines; highlight = _highlight; refs = _refs; }

        int? cut;
        lock (_sync) cut = _cut;

        // Upload new or changed meshes (a building's interior as "<id>#in"), drop removed ones.
        var wanted = meshes.Values.SelectMany(m => m.Interior.Length > 0 ? new[] { m.NodeId, m.NodeId + "#in" } : [m.NodeId]).ToHashSet();
        foreach (var id in _gpu.Keys.Where(k => !wanted.Contains(k)).ToList()) Free(id);
        void Upload(string id, string key, float[] v)
        {
            if (_gpu.TryGetValue(id, out var g) && g.Key == key) return;
            if (_gpu.ContainsKey(id)) Free(id);
            var vao = gl.GenVertexArray(); var vbo = gl.GenBuffer();
            gl.BindVertexArray(vao);
            gl.BindBuffer(BufferTargetARB.ArrayBuffer, vbo);
            fixed (float* d = v) gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(v.Length * 4), d, BufferUsageARB.StaticDraw);
            for (uint i = 0; i < 3; i++)
            {
                gl.EnableVertexAttribArray(i);
                gl.VertexAttribPointer(i, 3, VertexAttribPointerType.Float, false, 36, (void*)(i * 12));
            }
            _gpu[id] = (vao, vbo, v.Length / 9, key);
        }
        foreach (var m in meshes.Values)
        {
            Upload(m.NodeId, m.Key, m.Vertices);
            if (m.Interior.Length > 0) Upload(m.NodeId + "#in", m.Key, m.Interior);
        }

        var vp = Camera.View * Camera.Projection((float)w / h);
        DrawReferences(gl, refs, vp);
        gl.UseProgram(_litProgram);
        Uniform(_litProgram, "uViewProj", vp);
        var eye = Camera.Eye;
        gl.Uniform3(gl.GetUniformLocation(_litProgram, "uEye"), eye.X, eye.Y, eye.Z);
        var hl = gl.GetUniformLocation(_litProgram, "uHighlight");
        var clip = gl.GetUniformLocation(_litProgram, "uClipY");
        foreach (var (id, g) in _gpu)
        {
            var inside = id.EndsWith("#in", StringComparison.Ordinal);
            var owner = inside ? id[..^3] : id;
            var cutAt = cut is { } c && meshes.TryGetValue(owner, out var sm) ? sm.CutHeight(c) : null;
            if (inside && cutAt == null && !Walking) continue;   // interiors only show in a cutaway, or walking
            gl.Uniform1(hl, highlight.Contains(owner) && !inside && !Walking ? 1f : 0f);
            gl.Uniform1(clip, cutAt ?? 1e9f);
            gl.BindVertexArray(g.Vao);
            gl.DrawArrays(PrimitiveType.Triangles, 0, (uint)g.Count);
        }

        // walking without terrain: a ground to stand on, a kilometre each way (grass, a touch darker far off is the fog's job)
        if (Walking && WalkGround is { } gy)
        {
            var e2 = Camera.Eye;
            float x0 = e2.X - 1000, x1 = e2.X + 1000, z0 = e2.Z - 1000, z1 = e2.Z + 1000, y = gy - 0.02f;
            float[] q = [x0, y, z0, 0, 1, 0, 0.36f, 0.42f, 0.29f, x0, y, z1, 0, 1, 0, 0.36f, 0.42f, 0.29f, x1, y, z1, 0, 1, 0, 0.36f, 0.42f, 0.29f,
                         x0, y, z0, 0, 1, 0, 0.36f, 0.42f, 0.29f, x1, y, z1, 0, 1, 0, 0.36f, 0.42f, 0.29f, x1, y, z0, 0, 1, 0, 0.36f, 0.42f, 0.29f];
            gl.BindVertexArray(_leafVao);
            gl.BindBuffer(BufferTargetARB.ArrayBuffer, _leafVbo);
            fixed (float* d = q) gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(q.Length * 4), d, BufferUsageARB.StreamDraw);
            for (uint i = 0; i < 3; i++)
            {
                gl.EnableVertexAttribArray(i);
                gl.VertexAttribPointer(i, 3, VertexAttribPointerType.Float, false, 36, (void*)(i * 12));
            }
            gl.Uniform1(hl, 0f);
            gl.Uniform1(clip, 1e9f);
            gl.Disable(EnableCap.CullFace);
            gl.DrawArrays(PrimitiveType.Triangles, 0, 6);
            gl.Enable(EnableCap.CullFace);
        }

        // door leaves (T30), at the angle they stand at now: front doors with the outside, the rest with the inside
        var angle = LeafAngle;
        foreach (var m in meshes.Values)
        {
            if (m.Leaves.Count == 0) continue;
            var cutAt = cut is { } c2 ? m.CutHeight(c2) : null;
            var shown = m.Leaves.Where(l => l.Front || cutAt != null || Walking).ToList();
            if (shown.Count == 0) continue;
            var data = new List<float>(shown.Count * 324);
            foreach (var l in shown) l.Append(data, angle?.Invoke(l) ?? l.Default);
            var arr = data.ToArray();
            gl.BindVertexArray(_leafVao);
            gl.BindBuffer(BufferTargetARB.ArrayBuffer, _leafVbo);
            fixed (float* d = arr) gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(arr.Length * 4), d, BufferUsageARB.StreamDraw);
            for (uint i = 0; i < 3; i++)
            {
                gl.EnableVertexAttribArray(i);
                gl.VertexAttribPointer(i, 3, VertexAttribPointerType.Float, false, 36, (void*)(i * 12));
            }
            gl.Uniform1(hl, highlight.Contains(m.NodeId) && !Walking ? 1f : 0f);
            gl.Uniform1(clip, cutAt ?? 1e9f);
            gl.DrawArrays(PrimitiveType.Triangles, 0, (uint)(arr.Length / 9));
        }

        if (lines.Length > 0)
        {
            var data = new float[lines.Length * 12];
            for (var i = 0; i < lines.Length; i++)
            {
                var l = lines[i];
                var o = i * 12;
                data[o] = l.A.X; data[o + 1] = l.A.Y; data[o + 2] = l.A.Z; data[o + 3] = l.Color.X; data[o + 4] = l.Color.Y; data[o + 5] = l.Color.Z;
                data[o + 6] = l.B.X; data[o + 7] = l.B.Y; data[o + 8] = l.B.Z; data[o + 9] = l.Color.X; data[o + 10] = l.Color.Y; data[o + 11] = l.Color.Z;
            }
            gl.UseProgram(_lineProgram);
            Uniform(_lineProgram, "uViewProj", vp);
            gl.BindVertexArray(_lineVao);
            gl.BindBuffer(BufferTargetARB.ArrayBuffer, _lineVbo);
            fixed (float* d = data) gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(data.Length * 4), d, BufferUsageARB.StreamDraw);
            gl.EnableVertexAttribArray(0);
            gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, 24, (void*)0);
            gl.EnableVertexAttribArray(1);
            gl.VertexAttribPointer(1, 3, VertexAttribPointerType.Float, false, 24, (void*)12);
            gl.DrawArrays(PrimitiveType.Lines, 0, (uint)(lines.Length * 2));
        }
        gl.BindVertexArray(0);
    }

    /// <summary>Reference pictures lie on the ground under everything: blended, and not writing depth, so buildings and
    /// lines always draw over them.</summary>
    private unsafe void DrawReferences(GL gl, RefImage[] refs, Matrix4x4 vp)
    {
        foreach (var key in _textures.Keys.Where(k => refs.All(r => r.Key != k)).ToList()) { gl.DeleteTexture(_textures[key]); _textures.Remove(key); }
        if (refs.Length == 0) return;
        gl.UseProgram(_texProgram);
        Uniform(_texProgram, "uViewProj", vp);
        gl.Enable(EnableCap.Blend);
        gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
        gl.DepthMask(false);
        gl.Disable(EnableCap.CullFace);
        gl.BindVertexArray(_texVao);
        gl.BindBuffer(BufferTargetARB.ArrayBuffer, _texVbo);
        gl.ActiveTexture(TextureUnit.Texture0);
        gl.Uniform1(gl.GetUniformLocation(_texProgram, "uTex"), 0);
        foreach (var r in refs)
        {
            if (!_textures.TryGetValue(r.Key, out var tex))
            {
                tex = gl.GenTexture();
                gl.BindTexture(TextureTarget.Texture2D, tex);
                fixed (byte* px = r.Rgba)
                    gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.Rgba, (uint)r.Width, (uint)r.Height, 0, PixelFormat.Rgba, PixelType.UnsignedByte, px);
                gl.GenerateMipmap(TextureTarget.Texture2D);
                gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.LinearMipmapLinear);
                gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
                gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
                gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
                _textures[r.Key] = tex;
            }
            gl.BindTexture(TextureTarget.Texture2D, tex);
            var c = r.Corners;
            float[] quad =
            [
                c[0].X, c[0].Y, c[0].Z, 0, 0,  c[1].X, c[1].Y, c[1].Z, 1, 0,  c[2].X, c[2].Y, c[2].Z, 1, 1,
                c[0].X, c[0].Y, c[0].Z, 0, 0,  c[2].X, c[2].Y, c[2].Z, 1, 1,  c[3].X, c[3].Y, c[3].Z, 0, 1,
            ];
            fixed (float* d = quad) gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(quad.Length * 4), d, BufferUsageARB.StreamDraw);
            gl.EnableVertexAttribArray(0);
            gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, 20, (void*)0);
            gl.EnableVertexAttribArray(1);
            gl.VertexAttribPointer(1, 2, VertexAttribPointerType.Float, false, 20, (void*)12);
            gl.Uniform1(gl.GetUniformLocation(_texProgram, "uOpacity"), r.Opacity);
            gl.DrawArrays(PrimitiveType.Triangles, 0, 6);
        }
        gl.DepthMask(true);
        gl.Disable(EnableCap.Blend);
        gl.Enable(EnableCap.CullFace);
    }

    private void Free(string id)
    {
        var g = _gpu[id];
        _gl!.DeleteVertexArray(g.Vao); _gl.DeleteBuffer(g.Vbo);
        _gpu.Remove(id);
    }

    private unsafe void Uniform(uint program, string name, Matrix4x4 m)
    {
        // System.Numerics is row-major with row vectors; GLSL wants column vectors: the same memory, no transpose.
        _gl!.UniformMatrix4(_gl.GetUniformLocation(program, name), 1, false, (float*)&m);
    }
}
