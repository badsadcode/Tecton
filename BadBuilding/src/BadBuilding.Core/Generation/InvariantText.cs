using System.Globalization;

namespace BadBuilding.Generation;

/// <summary>
/// Numbers in text written the same on every PC (D63). $"{x:0.0}" follows the thread's culture: "12.8" in English,
/// "12,8" in Polish, and some cultures have a minus sign of their own. The generator writes numbers into messages and
/// module ids, so its public entry points work inside this scope, which puts the caller's culture back after:
/// <c>using var _ = new InvariantText();</c>
/// </summary>
internal readonly ref struct InvariantText
{
    private readonly CultureInfo _before;

    public InvariantText()
    {
        _before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
    }

    public void Dispose() => CultureInfo.CurrentCulture = _before;
}
