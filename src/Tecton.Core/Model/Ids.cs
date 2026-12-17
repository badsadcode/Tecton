using System.Security.Cryptography;
using System.Text;

namespace Tecton.Model;

/// <summary>Node ids and asset ids.</summary>
public static class Ids
{
    /// <summary>Tecton's namespace for name-based (v5) asset ids. Fixed forever: changing it changes every exported asset's identity.</summary>
    public static readonly Guid Namespace = new("3c0f6e2a-9d41-5b7e-8a26-71e4c5d0b9a3");

    /// <summary>A short, readable, unique-enough node id: the kind's letter and 8 hex digits, e.g. "b_3f9a01c2".</summary>
    public static string New(string kind, Func<string, bool>? taken = null)
    {
        var prefix = kind switch { "building" => "b", "site" => "s", "group" => "g", "reference" => "r", "street" => "t", "terrain" => "e", "fence" => "f", _ => "n" };
        while (true)
        {
            var id = $"{prefix}_{RandomNumberGenerator.GetHexString(8, lowercase: true)}";
            if (taken == null || !taken(id)) return id;
        }
    }

    /// <summary>
    /// The exported asset id of a node: a UUID v5 of the project id and node id, so the same node exports with the same
    /// identity on any machine, from the GUI or the CLI, every time.
    /// </summary>
    public static Guid AssetId(Project p, Node n) => UuidV5(Namespace, $"{p.Id:D}/{n.Id}");

    /// <summary>A default seed for a new node: from its id, so it is stable and differs between nodes (31 bits, so it
    /// survives any tool that reads JSON numbers as doubles).</summary>
    public static ulong SeedFor(string nodeId) =>
        BitConverter.ToUInt32(SHA256.HashData(Encoding.UTF8.GetBytes(nodeId)), 0) & 0x7fffffffu;

    /// <summary>RFC 9562 name-based UUID (SHA-1).</summary>
    public static Guid UuidV5(Guid ns, string name)
    {
        var nsBytes = ns.ToByteArray(bigEndian: true);
        var hash = SHA1.HashData([.. nsBytes, .. Encoding.UTF8.GetBytes(name)]);
        var b = hash[..16];
        b[6] = (byte)((b[6] & 0x0F) | 0x50);
        b[8] = (byte)((b[8] & 0x3F) | 0x80);
        return new Guid(b, bigEndian: true);
    }
}
