namespace BadBuilding.Interior;

// D59: a ground floor set back behind columns (socialist realism's arcade, brutalism's pilotis). The floors above run
// out to the facade; the ground floor's walls stand behind the colonnade, so it is planned and built in its own,
// smaller outline (AuthoredStorey.Box). The staircase is measured from the section's front on every storey (_sv0),
// its landing reaching back to a door behind the columns.
public static partial class InteriorGenerator
{
    private sealed partial class Work
    {
        private (float VF, float Depth, float UMin, float UMax)? _sectionBox;

        /// <summary>How far the ground floor stands back on each side of the section (<see cref="_inset"/>), from the
        /// shell's set-backs that lie along its walls.</summary>
        private void GroundInsets()
        {
            Array.Clear(_inset);
            foreach (var sb in s.SetBacks)
            {
                var (ua, va) = _f.Local(sb.A); var (ub, vb) = _f.Local(sb.B);
                if (MathF.Abs(va - vb) < 0.2f)
                {
                    float v = (va + vb) * 0.5f;
                    if (MathF.Min(MathF.Max(ua, ub), _uMax) - MathF.Max(MathF.Min(ua, ub), _uMin) < 1f) continue;
                    if (MathF.Abs(v - _vF) < 0.7f) _inset[0] = MathF.Max(_inset[0], sb.Depth);
                    else if (MathF.Abs(v - _depth) < 0.7f) _inset[1] = MathF.Max(_inset[1], sb.Depth);
                }
                else if (MathF.Abs(ua - ub) < 0.2f)
                {
                    float u = (ua + ub) * 0.5f;
                    if (MathF.Min(MathF.Max(va, vb), _depth) - MathF.Max(MathF.Min(va, vb), _vF) < 1f) continue;
                    if (MathF.Abs(u - _uMin) < 0.7f) _inset[2] = MathF.Max(_inset[2], sb.Depth);
                    else if (MathF.Abs(u - _uMax) < 0.7f) _inset[3] = MathF.Max(_inset[3], sb.Depth);
                }
            }
        }

        /// <summary>The section's insets from a storey's own outline (an authored or generated plan's ground floor).</summary>
        private void InsetsFrom(PlanRect? storeyBox)
        {
            Array.Clear(_inset);
            if (storeyBox == null) return;
            _inset[0] = storeyBox.V0 - _vF; _inset[1] = _depth - storeyBox.V1; _inset[2] = storeyBox.U0 - _uMin; _inset[3] = _uMax - storeyBox.U1;
        }

        /// <summary>Plans or builds in the ground floor's own outline (<paramref name="box"/>, the section's frame), or
        /// back in the section's (null). The staircase keeps the section's front (<see cref="_sv0"/>).</summary>
        private void Ground(PlanRect? box)
        {
            if (box != null)
            {
                _sectionBox ??= (_vF, _depth, _uMin, _uMax);
                (_vF, _depth, _uMin, _uMax) = (box.V0, box.V1, box.U0, box.U1);
            }
            else if (_sectionBox is { } sb)
            {
                (_vF, _depth, _uMin, _uMax) = sb;
                _sectionBox = null;
            }
            _u0 = _uMin + OuterT; _u1 = _uMax - OuterT; _v0 = _vF + OuterT; _v1 = _depth - OuterT;
        }

        /// <summary>The ground floor's outline the insets give.</summary>
        private PlanRect GroundBox() => new(_uMin + _inset[2], _vF + _inset[0], _uMax - _inset[3], _depth - _inset[1]);
    }
}
