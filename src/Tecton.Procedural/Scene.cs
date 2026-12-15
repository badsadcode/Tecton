using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Tecton.Model;
using BB = BadBuilding;

namespace Tecton.Procedural;

/// <summary>One building ready to draw (by the desktop viewport or the CLI's renderer): triangles in project space with a colour per vertex, and what came out.</summary>
public sealed class SceneMesh
{
    public required string NodeId { get; init; }
    public required string Key { get; init; }
    /// <summary>Interleaved position (3), normal (3), colour (3): 9 floats per vertex, triangles in order.</summary>
    public required float[] Vertices { get; init; }
    public Vector3 Min { get; init; }
    public Vector3 Max { get; init; }
    public string Summary { get; init; } = "";
    public bool Ok { get; init; }
    public List<Tecton.Validation.Issue> Issues { get; init; } = [];
    public int TriangleCount => Vertices.Length / 27;
}

/// <summary>
/// Turns generated buildings into flat triangle lists in project space. <see cref="Key"/> captures everything that
/// decides a building's shape, so a viewer can cache meshes and regenerate only what changed.
/// </summary>
public static class Scene
{
    /// <summary>What decides a building's geometry: its own JSON, where it is, and its neighbours' outlines.</summary>
    public static string Key(Project p, BuildingNode b)
    {
        var req = Bridge.ToRequest(p, b);
        var sb = new StringBuilder();
        sb.Append(System.Text.Json.JsonSerializer.Serialize<Node>(b, Serialization.ProjectFile.Options));
        sb.Append('|').Append(p.BaseHeight(b)).Append('|').Append(p.TotalRotation(b)).Append('|').Append(p.ToProjectSpace(b)(Vector2.Zero));
        foreach (var n in req.Neighbours) { sb.Append('|'); foreach (var q in n.Points) sb.Append(q.X).Append(',').Append(q.Y).Append(';'); }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }

    public static SceneMesh Build(Project p, BuildingNode b, string key)
    {
        Generated g;
        try { g = Bridge.Generate(p, b); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException)
        {
            return new SceneMesh { NodeId = b.Id, Key = key, Vertices = [], Summary = e.Message, Ok = false,
                Issues = [new(Tecton.Validation.Severity.Error, "generate.refused", b.Id, e.Message)] };
        }

        var toProject = p.ToProjectSpace(b);
        var origin = toProject(Vector2.Zero);
        var yaw = p.TotalRotation(b) * MathF.PI / 180f;
        var baseY = p.BaseHeight(b);
        // Building space -> project space: the same turn and move as the plan transform, plus the height.
        var m = Matrix4x4.CreateRotationY(yaw) * Matrix4x4.CreateTranslation(origin.X, baseY, origin.Y);
        var verts = new List<float>();
        Vector3 min = new(float.MaxValue), max = new(float.MinValue);
        foreach (var module in g.Building.Modules)
        {
            if ((module.Lods & 1) == 0) continue;   // LOD0 only: the bare mass (collision, LOD2) is not drawn
            var mesh = module.Mesh;
            foreach (var (role, idx) in mesh.Groups)
            {
                var color = g.Building.Materials.TryGetValue(role, out var mat) ? mat.Color : new Vector3(0.6f);
                if (g.Building.Materials.TryGetValue(role, out var gm) && gm.Alpha < 0.99f) color = Vector3.Lerp(color, new Vector3(0.55f, 0.65f, 0.7f), 0.5f);
                foreach (var i in idx)
                {
                    var pos = Vector3.Transform(mesh.Positions[i], m);
                    var nrm = Vector3.Normalize(Vector3.TransformNormal(mesh.Normals[i], m));
                    verts.Add(pos.X); verts.Add(pos.Y); verts.Add(pos.Z);
                    verts.Add(nrm.X); verts.Add(nrm.Y); verts.Add(nrm.Z);
                    verts.Add(color.X); verts.Add(color.Y); verts.Add(color.Z);
                    min = Vector3.Min(min, pos); max = Vector3.Max(max, pos);
                }
            }
        }
        return new SceneMesh
        {
            NodeId = b.Id, Key = key, Vertices = verts.ToArray(), Min = min, Max = max, Ok = g.Ok,
            Summary = g.Ok ? $"{g.Style}, {g.Levels} storeys, {g.Height:0.#} m, {g.Roof} roof, {g.Triangles:N0} triangles" : "could not be generated",
            Issues = g.Issues.ToList(),
        };
    }
}
