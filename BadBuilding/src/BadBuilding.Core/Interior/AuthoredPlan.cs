using System.Text.Json;
using System.Text.Json.Serialization;

namespace BadBuilding.Interior;

/// <summary>
/// A floor plan someone can draw (D48): plain, serialisable data an authoring tool (Tecton) keeps in its own files,
/// edits and hands back to <see cref="InteriorGenerator.Generate(Shell, AuthoredPlan, out string)"/>, which builds the
/// whole interior from it (walls, door openings, the outer walls with the facade's windows, floors, ceilings, stairs,
/// physics, markers, decay, furniture). Every coordinate is in the interior's frame (<see cref="Frame"/>): u along the
/// entrance wall, v into the building from it, metres, like <see cref="Room.Rects"/>.
/// <para>
/// Get one from a generated interior with <see cref="InteriorModel.ToAuthoredPlan"/> (or <see
/// cref="InteriorGenerator.Plan"/>) and edit it: move walls (room rectangles), merge or split rooms, change kinds, add
/// or move doorways, move a staircase. Building a plan checks it first (<see cref="InteriorGenerator.Check"/>): a broken
/// plan fails with its reasons, never builds broken geometry.
/// </para>
/// </summary>
public sealed class AuthoredPlan
{
    /// <summary>The format's version (1).</summary>
    public int Version { get; set; } = 1;
    /// <summary>The building it was made for (<see cref="Shell.Id"/>).</summary>
    public string Building { get; set; } = "";
    /// <summary>"block" (staircases with flats either side, D33), "house" (a hall and a straight flight, D45) or
    /// "kamienica" (a tenement: staircase, enfilade flats, shops on the ground floor, D48), "office" (D60), "civic" (D61)
    /// or "shop" (a free-standing shop, which may have a way in at the back too, D64) or
    /// "industrial" (a hall with the staff's rooms built into it, D65) or "worship" (a church or a
    /// mosque, D66) or "outbuilding" (a barn, a garage or a row of them: a room behind its doors, D67). It decides which stairs a
    /// plan may have and how the facade's doors are read.</summary>
    public string Archetype { get; set; } = "";
    /// <summary>The frame: its origin (x, z) and u axis (x, z, unit length) in building space; v is u turned a right
    /// angle into the building.</summary>
    public PlanFrame Frame { get; set; } = new();
    /// <summary>Storeys with rooms (may be fewer than the shell's, e.g. a house whose stairs don't fit).</summary>
    public int Levels { get; set; }
    /// <summary>The rectangles the interior fills: one for a house, one per straight run of a stepped slab.</summary>
    public List<AuthoredSection> Sections { get; set; } = [];

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    /// <summary>The plan as JSON (camelCase; floats written so they read back exactly).</summary>
    public string ToJson(bool indented = false) =>
        JsonSerializer.Serialize(this, indented ? new JsonSerializerOptions(Json) { WriteIndented = true } : Json);

    /// <summary>A plan read from <see cref="ToJson"/>'s JSON.</summary>
    public static AuthoredPlan FromJson(string json) =>
        JsonSerializer.Deserialize<AuthoredPlan>(json, Json) ?? throw new JsonException("empty plan");

    /// <summary>A deep copy.</summary>
    public AuthoredPlan Clone() => FromJson(ToJson());
}

/// <summary>The interior's frame in building space (D33).</summary>
public sealed class PlanFrame
{
    public float OriginX { get; set; }
    public float OriginZ { get; set; }
    public float UX { get; set; } = 1;
    public float UZ { get; set; }
}

/// <summary>A rectangle in the frame: u from <see cref="U0"/> to <see cref="U1"/>, v from <see cref="V0"/> to
/// <see cref="V1"/>.</summary>
public sealed class PlanRect
{
    public float U0 { get; set; }
    public float V0 { get; set; }
    public float U1 { get; set; }
    public float V1 { get; set; }

    public PlanRect() { }
    public PlanRect(float u0, float v0, float u1, float v1) { U0 = u0; V0 = v0; U1 = u1; V1 = v1; }
}

/// <summary>
/// One rectangle of the building the interior fills (D33). <see cref="Box"/> is the outer walls' facade lines; the
/// rooms stand inside them, 0.3 m in (the outer wall's thickness). Its staircases, the entrances into it and its rooms
/// and doorways storey by storey.
/// </summary>
public sealed class AuthoredSection
{
    public PlanRect Box { get; set; } = new();
    /// <summary>
    /// Which of the box's walls is the section's front (D53): 0 its V0 wall (the plan's own front, the default), 1 its
    /// U1 wall, 2 its V1 wall, 3 its U0 wall. A courtyard tenement's wings face the yard: their staircases start at
    /// that wall and climb away from it. The section has its own frame, the plan's turned that many quarters about
    /// the same origin (<see cref="ToLocal(float, float)"/>); its rooms and doorways stay in the plan's frame like
    /// every other section's, only a dogleg's <see cref="AuthoredStair.U"/> is read along the turned front.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Turn { get; set; }
    public List<AuthoredEntrance> Entrances { get; set; } = [];
    public List<AuthoredStair> Stairs { get; set; } = [];
    public List<AuthoredStorey> Storeys { get; set; } = [];

    /// <summary>A point of the plan's frame in the section's own (D53): u along its front, v in from it.</summary>
    public (float U, float V) ToLocal(float u, float v) => (Turn & 3) switch { 1 => (v, -u), 2 => (-u, -v), 3 => (-v, u), _ => (u, v) };

    /// <summary>A point of the section's own frame in the plan's (D53).</summary>
    public (float U, float V) ToPlan(float u, float v) => (Turn & 3) switch { 1 => (-v, u), 2 => (-u, -v), 3 => (v, -u), _ => (u, v) };

    /// <summary>A rectangle of the plan's frame in the section's own (quarter turns keep it a rectangle).</summary>
    public PlanRect ToLocal(PlanRect r) => Rect(ToLocal(r.U0, r.V0), ToLocal(r.U1, r.V1));

    /// <summary>A rectangle of the section's own frame in the plan's.</summary>
    public PlanRect ToPlan(PlanRect r) => Rect(ToPlan(r.U0, r.V0), ToPlan(r.U1, r.V1));

    /// <summary>A dogleg's <see cref="AuthoredStair.U"/> as a u of the section's own frame, and back: the plan's u for a
    /// section turned 0 or 2, its v for 1 or 3, negated for 2 and 3.</summary>
    public float LocalAlong(float u) => (Turn & 3) < 2 ? u : -u;
    public float PlanAlong(float u) => (Turn & 3) < 2 ? u : -u;

    /// <summary>The section's own axes in the plan's frame: along its front, and in from it.</summary>
    public (float U, float V) AlongAxis => ToPlan(1, 0);
    public (float U, float V) InAxis => ToPlan(0, 1);

    /// <summary>A dogleg staircase's room (the core) in the plan's frame.</summary>
    public PlanRect Core(AuthoredStair st)
    {
        var lb = ToLocal(Box);
        float u = LocalAlong(st.U), v0 = lb.V0 + 0.3f;
        return ToPlan(new PlanRect(u - st.HalfWidth, v0, u + st.HalfWidth, v0 + st.Landing + st.Run + st.HalfLanding));
    }

    private static PlanRect Rect((float U, float V) a, (float U, float V) b) =>
        new(MathF.Min(a.U, b.U), MathF.Min(a.V, b.V), MathF.Max(a.U, b.U), MathF.Max(a.V, b.V));
}

/// <summary>A door of the exterior used as a way in: its id (a shell entrance or shop door, <see
/// cref="EntranceDoor.Id"/>) and the ground-storey room it opens into. Doors no plan uses stay shut (D11).</summary>
public sealed class AuthoredEntrance
{
    public string Door { get; set; } = "";
    public string Room { get; set; } = "";
}

/// <summary>
/// A staircase. <b>dogleg</b> (blocks and tenements, D33): a core <see cref="HalfWidth"/> either side of <see
/// cref="U"/>, from the section's front wall back by <see cref="Landing"/> + <see cref="Run"/> + <see
/// cref="HalfLanding"/>, repeated on every storey, in a room of kind "stair" with exactly that rectangle on every
/// storey. <b>straight</b> (houses, D45): a flight on <see cref="Flight"/> with <see cref="Steps"/> steps up the v
/// axis (down it when <see cref="Reverse"/>, D50), its closed side against the wall at <see cref="Flight"/>.U0 when
/// <see cref="WallAtU0"/>, open over a well on the storeys above.
/// </summary>
public sealed class AuthoredStair
{
    public string Kind { get; set; } = "dogleg";
    public float U { get; set; }
    public float HalfWidth { get; set; }
    public float Landing { get; set; }
    public float Run { get; set; }
    public float HalfLanding { get; set; }
    public PlanRect? Flight { get; set; }
    public int Steps { get; set; }
    public bool WallAtU0 { get; set; }
    /// <summary>A straight flight that climbs the other way (D50): its foot at <see cref="Flight"/>.V1, its top at V0
    /// (U1 and U0 for a flight along u).</summary>
    public bool Reverse { get; set; }
    /// <summary>A straight flight turned a quarter (D51): it climbs along u instead of v; <see cref="WallAtU0"/> then
    /// means its closed side is against the wall at its V0 side (else V1).</summary>
    public bool AlongU { get; set; }
}

/// <summary>One storey's rooms and doorways.</summary>
public sealed class AuthoredStorey
{
    public int Storey { get; set; }
    /// <summary>The storey's own outer walls where they differ from its section's box (D59): a ground floor set back
    /// behind columns. Null: the section's box. In the plan's frame, inside the box; the staircases keep the box's
    /// front (their landing reaches back to this storey's front wall).</summary>
    public PlanRect? Box { get; set; }
    public List<AuthoredRoom> Rooms { get; set; } = [];
    public List<AuthoredDoor> Doors { get; set; } = [];
}

/// <summary>A room: a stable id, its kind (living, bedroom, kitchen, bathroom, hall, storage, stair, shop, backroom;
/// furnished by kind), the flat it belongs to (null: shared, like a staircase) and its rectangles.</summary>
public sealed class AuthoredRoom
{
    public string Id { get; set; } = "";
    public string Kind { get; set; } = "";
    public string? Flat { get; set; }
    public List<PlanRect> Rects { get; set; } = [];
}

/// <summary>
/// A doorway between rooms <see cref="From"/> and <see cref="To"/> (one on each side of the wall). The wall line: v =
/// <see cref="Line"/> when <see cref="AlongU"/> (a wall running along u), else u = <see cref="Line"/>; <see cref="At"/>
/// is the doorway's middle along that line. Game scale (D11): at least 1.1 m wide and 2.2 m high. <see cref="Leaf"/>:
/// a door leaf stands open in it (else an open doorway).
/// </summary>
public sealed class AuthoredDoor
{
    public string From { get; set; } = "";
    public string To { get; set; } = "";
    public bool AlongU { get; set; }
    public float Line { get; set; }
    public float At { get; set; }
    public float Width { get; set; } = InteriorGenerator.DoorWidth;
    public float Height { get; set; } = InteriorGenerator.DoorHeight;
    public bool Leaf { get; set; } = true;
}
