using Tecton.Model;
using Tecton.Operations;

namespace Tecton.Geo;

public sealed record OsmRefreshReport(int Checked, int Updated, List<string> Changes, List<string> Conflicts, List<string> Missing, List<string> NewInOsm);

/// <summary>
/// Brings OSM-made buildings up to date with newer OSM data without losing anyone's work (concept §10, T17):
/// <list type="bullet">
/// <item>a fact the author never changed (it still equals what the old tags said) follows the new tags;</item>
/// <item>a fact the author changed stays; if OSM changed it too, that's reported as a conflict;</item>
/// <item>the outline is replaced only if nobody edited it (its fingerprint, OsmImport.Fingerprint, is unchanged);
/// an edited outline that OSM also moved is a conflict, and the author's version stays;</item>
/// <item>buildings gone from OSM are reported, never deleted; new ones are reported (and imported on request).</item>
/// </list>
/// The whole refresh is one operation: one undo takes it all back.
/// </summary>
public static class OsmRefresh
{
    public static (IOperation Op, OsmRefreshReport Report) Refresh(Project p, OsmData d, bool addNew = false)
    {
        if (p.Geo?.Projection == null || p.Geo.Latitude == null) throw new OperationException("the project has no geographic placement: import from OpenStreetMap first");
        var plan = OsmImport.ToPlan(p.Geo);
        var toGeo = OsmImport.ToGeo(p.Geo);
        GeoBox? bounds = d.Bounds is { } b ? new GeoBox(b.MinLat, b.MinLon, b.MaxLat, b.MaxLon) : null;
        var ops = new List<IOperation>();
        var changes = new List<string>(); var conflicts = new List<string>(); var missing = new List<string>();
        // every OSM feature already in the project: buildings, but also outlines whose parts became a group
        var known = p.Walk().Select(e => e.Node.Source.Osm).OfType<OsmRef>().Select(o => OsmImport.Key(o.Type, o.Id)).ToHashSet();
        var updated = 0; var checkedCount = 0;

        foreach (var (node, parent) in p.Walk().ToList())
        {
            if (node is not BuildingNode bn || bn.Source.Osm is not { } osm || node.Locked) continue;
            var key = OsmImport.Key(osm.Type, osm.Id);
            var feature = Feature(d, osm, plan);
            if (feature == null)
            {
                var c = p.ToProjectSpace(bn)(System.Numerics.Vector2.Zero);
                var (lat, lon) = toGeo(c);
                if (bounds?.Contains(lat, lon) == true) missing.Add($"{bn.Name} ({key}) is no longer in OpenStreetMap: kept");
                continue;
            }
            checkedCount++;
            var before = changes.Count + conflicts.Count;
            var nodeOps = new List<IOperation>();

            // facts
            var oldFacts = OsmFacts.FromTags(osm.Tags);
            var newFacts = OsmFacts.FromTags(feature.Tags);
            foreach (var k in OsmFacts.Keys)
            {
                if (oldFacts[k] == newFacts[k]) continue;
                var current = Properties.Find(k)!.Get(bn);
                if (current == oldFacts[k])
                {
                    nodeOps.Add(new SetProperty(bn.Id, k, newFacts[k]));
                    changes.Add($"{bn.Name}: {k} {oldFacts[k] ?? "(none)"} → {newFacts[k] ?? "(none)"}");
                }
                else conflicts.Add($"{bn.Name}: OpenStreetMap now says {k} = {newFacts[k] ?? "(none)"}, Tecton has {current ?? "(auto)"}: kept Tecton's");
            }

            // outline: what an import of the new data would write, in this building's parent space
            var toParent = parent == null ? (Func<System.Numerics.Vector2, System.Numerics.Vector2>)(v => v) : p.ToNodeSpace(parent);
            var fresh = OsmImport.MakeBuilding(feature, bn.Id, toParent, d, plan);
            var newPrint = fresh.Source.Osm!.Geometry!;
            if (newPrint != osm.Geometry)
            {
                if (OsmImport.Fingerprint(bn) == osm.Geometry)
                {
                    nodeOps.Add(new SetProperty(bn.Id, "position", Properties.Find("position")!.Get(fresh)));
                    nodeOps.Add(new SetProperty(bn.Id, "footprint", Properties.Find("footprint")!.Get(fresh)));
                    nodeOps.Add(new SetProperty(bn.Id, "holes", Properties.Find("holes")!.Get(fresh)));
                    changes.Add($"{bn.Name}: outline updated");
                }
                else conflicts.Add($"{bn.Name}: the outline changed in OpenStreetMap and in Tecton: kept Tecton's");
            }

            if (changes.Count + conflicts.Count == before) continue;
            var newRef = new OsmRef { Type = osm.Type, Id = osm.Id, Version = fresh.Source.Osm.Version, Geometry = newPrint, Tags = fresh.Source.Osm.Tags };
            // a kept (edited) outline keeps its old fingerprint: the edit stays an edit
            if (OsmImport.Fingerprint(bn) != osm.Geometry && newPrint != osm.Geometry) newRef.Geometry = osm.Geometry;
            nodeOps.Add(new SetOsmRef(bn.Id, newRef));
            ops.AddRange(nodeOps);
            if (nodeOps.Count > 1) updated++;
        }

        // new in OSM
        var newIn = new List<string>();
        var area = bounds;
        foreach (var w in d.Ways.Values.Where(w => OsmImport.Kind(w.Tags) != null && w.Closed))
        {
            var key = OsmImport.Key("way", w.Id);
            if (known.Contains(key)) continue;
            var nodes = d.NodesOf(w);
            if (nodes.Count != w.Nodes.Count) continue;
            // the same test as an import: the outline's centroid inside the area
            var (lat, lon) = toGeo(OsmImport.Centroid(nodes.Select(n => plan(n.Lat, n.Lon)).ToList()));
            if (area?.Contains(lat, lon) != false) newIn.Add($"{OsmFacts.Name(w.Tags, key)} ({key})");
        }
        if (addNew && newIn.Count > 0)
        {
            var site = p.Walk().Select(e => e.Node).OfType<SiteNode>().FirstOrDefault(s => s.Source.Origin == Origin.Osm);
            var (importOp, _) = OsmImport.Import(p, d, new OsmImportOptions { IntoSite = site?.Id, Streets = site == null, Skip = known, Area = area });
            ops.Add(importOp);
        }
        return (new Batch("refresh from OpenStreetMap", ops), new OsmRefreshReport(checkedCount, updated, changes, conflicts, missing, newIn));
    }

    private static OsmImport.Feature? Feature(OsmData d, OsmRef osm, Func<double, double, System.Numerics.Vector2> plan)
    {
        if (osm.Type == "way" && d.Ways.TryGetValue(osm.Id, out var w) && OsmImport.Kind(w.Tags) is { } kind && w.Closed)
        {
            var ring = d.NodesOf(w);
            if (ring.Count != w.Nodes.Count) return null;
            var pts = ring.Select(n => plan(n.Lat, n.Lon)).ToList();
            pts.RemoveAt(pts.Count - 1);
            return new OsmImport.Feature("way", w.Id, kind, w.Tags, w.Version, [pts], [], w.Nodes);
        }
        if (osm.Type == "relation" && d.Relations.TryGetValue(osm.Id, out var r) && OsmImport.Kind(r.Tags) is { } rk)
        {
            var outers = OsmImport.Assemble(d, r.Members.Where(m => m.Type == "way" && m.Role is "outer" or "").Select(m => d.Ways.GetValueOrDefault(m.Ref)).OfType<OsmWay>(), plan);
            var inners = OsmImport.Assemble(d, r.Members.Where(m => m.Type == "way" && m.Role == "inner").Select(m => d.Ways.GetValueOrDefault(m.Ref)).OfType<OsmWay>(), plan);
            return outers.Count == 0 ? null : new OsmImport.Feature("relation", r.Id, rk, r.Tags, r.Version, [outers[0]], inners, []);
        }
        return null;
    }
}
