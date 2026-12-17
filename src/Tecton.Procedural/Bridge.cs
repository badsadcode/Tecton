using System.Numerics;
using BB = BadBuilding;
using Tecton.Geometry;
using Tecton.Model;
using Tecton.Validation;

namespace Tecton.Procedural;

/// <summary>A generated building and what a person or agent wants to know about it.</summary>
public sealed record Generated(BuildingNode Node, BB.Model.Building Building)
{
    public string? Style => Building.Plan?.Style;
    public int? Levels => Building.Plan?.Levels.Value;
    public float? Height => Building.Plan?.Height.Value;
    public string? Roof => Building.Plan?.Roof.Value;
    public int Triangles => Building.TriangleCount;
    public bool Ok => !Building.Report.HasErrors && Building.Modules.Count > 0;

    /// <summary>The generator's findings, as Tecton issues on this node.</summary>
    public IEnumerable<Issue> Issues => Building.Report.Issues.Select(i => new Issue(
        i.Severity switch { BB.Validation.Severity.Error => Severity.Error, BB.Validation.Severity.Warn => Severity.Warning, _ => Severity.Info },
        i.Code, Node.Id, $"{Node.Name}: {i.Message}{(i.Fallback is { } f ? $" ({f})" : "")}"));
}

/// <summary>
/// Turns a Tecton building into a BadBuilding request and generates it (T2). The other buildings of the project are
/// its neighbours, in its own space, so two houses drawn wall to wall get a party wall without being told.
/// </summary>
public static class Bridge
{
    /// <summary>Neighbours further than this from the outline are not passed on (BadBuilding looks at most ~25 m out).</summary>
    public const float NeighbourRange = 40f;

    public static BB.Model.BuildingRequest ToRequest(Project p, BuildingNode b)
    {
        var f = b.Facts;
        var osm = b.Source.Osm;
        var toProject = p.ToProjectSpace(b);
        var toLocal = p.ToNodeSpace(b);
        var (min, max) = Bounds(b.Footprint.Outer.Select(toProject));
        var neighbours = new List<BB.Model.Ring>();
        foreach (var (n, _) in p.Walk())
        {
            if (n is not BuildingNode other || other == b || !Shown(p, other) || other.Footprint.Outer.Count < 3) continue;
            var world = other.Footprint.Outer.Select(p.ToProjectSpace(other)).ToList();
            var (omin, omax) = Bounds(world);
            if (omin.X > max.X + NeighbourRange || omax.X < min.X - NeighbourRange || omin.Y > max.Y + NeighbourRange || omax.Y < min.Y - NeighbourRange) continue;
            // Parts of the same OSM building say which heights they cover (BadBuilding D20): a podium doesn't blind the
            // tower above it. Separate buildings only say how tall they are.
            var samePart = b.Tags.GetValueOrDefault("osm:part_of") is { } owner && other.Tags.GetValueOrDefault("osm:part_of") == owner;
            var top = other.Facts.Height ?? (other.Facts.Levels is { } l ? (other.Facts.MinHeight ?? 0) + l * 3f : null);
            neighbours.Add(new BB.Model.Ring(world.Select(toLocal).ToList())
            {
                Top = samePart ? null : other.Facts.Height,
                PartMin = samePart && top != null ? other.Facts.MinHeight ?? 0 : null,
                PartTop = samePart ? top : null,
            });
        }

        // Streets nearby, in the building's own space: they decide which walls are street fronts (BadBuilding D4).
        var streets = new List<BB.Model.StreetLine>();
        foreach (var (n, _) in p.Walk())
        {
            if (n is not StreetNode st || st.Points.Count < 2 || !Shown(p, st)) continue;
            var pts = st.Points.Select(p.ToProjectSpace(st)).ToList();
            var (smin, smax) = Bounds(pts);
            if (smin.X > max.X + NeighbourRange || smax.X < min.X - NeighbourRange || smin.Y > max.Y + NeighbourRange || smax.Y < min.Y - NeighbourRange) continue;
            streets.Add(new BB.Model.StreetLine(pts.Select(toLocal).ToList(), st.HalfWidth));
        }

        // The ground under every outline corner, in the building's own height (BadBuilding D5: the ground floor sits on
        // the high side, the plinth reaches down to the low side). No terrain: flat, as always.
        var baseY = p.BaseHeight(b);
        var ground = new List<float>();
        var sample = p.GroundSampler();
        foreach (var q in b.Footprint.Outer.Select(toProject))
        {
            if (sample(q) is not { } g) { ground.Clear(); break; }
            ground.Add(MathF.Round(g - baseY, 3));
        }

        return new BB.Model.BuildingRequest
        {
            Id = osm != null ? $"osm:{osm.Type[0]}{osm.Id}" : $"tecton:{b.Id}",
            AssetId = Ids.AssetId(p, b),
            Seed = b.Generator.Seed,
            Outer = new BB.Model.Ring(b.Footprint.Outer),
            Holes = b.Footprint.Holes.Select(h => new BB.Model.Ring(h)).ToList(),
            Type = f.Type,
            Levels = f.Levels,
            Height = f.Height,
            MinHeight = f.MinHeight,
            Roof = f.Roof,
            RoofHeight = f.RoofHeight,
            StartYear = f.StartYear,
            Heritage = f.Heritage ?? false,
            Architecture = f.Architecture,
            Material = f.Material,
            HouseNumber = f.HouseNumber,
            Decay = f.Decay ?? 0f,
            Entrances = b.Entrances.Select(e => new BB.Model.Entrance(e.Position, e.Kind)).ToList(),
            Neighbours = neighbours,
            Streets = streets,
            Ground = ground,
            Shops = b.Shops?.ToList(),
            // Facts on an OSM building are mapped data unless the author changed them; until facts carry their own
            // source (roadmap), an OSM building's facts count as mapped, everything else as the author's request.
            FromOsm = b.Source.Origin == Origin.Osm,
            Style = b.Generator.Style,
            Preset = b.Generator.Preset,
            StageSeeds = new Dictionary<string, ulong>(b.Generator.StageSeeds),
        };
    }

    /// <summary>Generates one building. Never throws for a bad footprint: BadBuilding reports it instead.</summary>
    public static Generated Generate(Project p, BuildingNode b)
    {
        if (b.Generator.Engine != "badbuilding")
            throw new NotSupportedException($"{b.Name}: generator '{b.Generator.Engine}' is not available (only badbuilding)");
        if (b.Generator.Style is { } s && !StyleCatalog.Exists(s))
            throw new ArgumentException($"{b.Name}: unknown style '{s}' (styles: {string.Join(", ", StyleCatalog.All.Select(x => x.Name))})");
        return new Generated(b, BB.Generation.BuildingGenerator.Generate(ToRequest(p, b)));
    }

    /// <summary>A fence as BadBuilding's request (its D70): the line, the ground under each point.</summary>
    public static BB.Boundaries.BoundaryRequest ToRequest(Project p, FenceNode f)
    {
        var toProject = p.ToProjectSpace(f);
        var baseY = p.BaseHeight(f);
        var sample = p.GroundSampler();
        var ground = new List<float>();
        foreach (var q in f.Points.Select(toProject))
        {
            if (sample(q) is not { } g) { ground.Clear(); break; }
            ground.Add(MathF.Round(g - baseY, 3));
        }
        var osm = f.Source.Osm;
        return new BB.Boundaries.BoundaryRequest
        {
            Id = osm != null ? $"osm:{osm.Type[0]}{osm.Id}" : $"tecton:{f.Id}",
            AssetId = Ids.AssetId(p, f),
            Seed = f.Seed,
            Path = f.Points.ToList(),
            Closed = f.Closed,
            Style = f.Style,
            Height = f.Height,
            Ground = ground,
            Gates = f.Gates.Select(g => new BB.Boundaries.Gate(g.At, g.Width, g.Kind)).ToList(),
            Decay = f.Decay,
            FromOsm = f.Source.Origin == Origin.Osm,
        };
    }

    public static BB.Model.Building Generate(Project p, FenceNode f) => BB.Boundaries.BoundaryGenerator.Generate(ToRequest(p, f));

    /// <summary>Every visible fence in the project, or the fences under one node.</summary>
    public static IEnumerable<FenceNode> Fences(Project p, Node? under = null)
    {
        var scope = under == null ? p : new Project { Nodes = [under] };
        foreach (var (n, _) in scope.Walk())
            if (n is FenceNode f && Shown(p, f)) yield return f;
    }

    /// <summary>Every visible building in the project, or the buildings under one node.</summary>
    public static IEnumerable<BuildingNode> Buildings(Project p, Node? under = null)
    {
        var scope = under == null ? p : new Project { Nodes = [under] };
        foreach (var (n, _) in scope.Walk())
            if (n is BuildingNode b && Shown(p, b)) yield return b;
    }

    /// <summary>A node is shown when it and all its ancestors are visible.</summary>
    public static bool Shown(Project p, Node n)
    {
        for (Node? x = n; x != null; x = p.ParentOf(x.Id)) if (!x.Visible) return false;
        return true;
    }

    private static (Vector2 Min, Vector2 Max) Bounds(IEnumerable<Vector2> pts)
    {
        Vector2 min = new(float.MaxValue), max = new(float.MinValue);
        foreach (var q in pts) { min = Vector2.Min(min, q); max = Vector2.Max(max, q); }
        return (min, max);
    }
}
