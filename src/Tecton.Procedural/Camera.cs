using System.Numerics;

namespace Tecton.Procedural;

/// <summary>An orbit camera around a target point; perspective or orthographic. Project space: +Y up, +Z south.
/// Shared by the desktop viewport and <see cref="Renderer"/>, so a CLI picture matches what the app shows.</summary>
public sealed class Camera
{
    public Vector3 Target = new(0, 4, 0);
    /// <summary>Degrees about +Y from the south (0 looks north, from +Z).</summary>
    public float Yaw = 35;
    /// <summary>Degrees above the horizon.</summary>
    public float Pitch = 30;
    public float Distance = 90;
    public bool Orthographic;
    public const float Fov = 40f;
    /// <summary>The near plane when set (walking: walls are close); else it follows the distance.</summary>
    public float? Near;

    public Vector3 Eye
    {
        get
        {
            float y = Yaw * MathF.PI / 180, p = Pitch * MathF.PI / 180;
            return Target + Distance * new Vector3(MathF.Cos(p) * MathF.Sin(y), MathF.Sin(p), MathF.Cos(p) * MathF.Cos(y));
        }
    }

    public Matrix4x4 View
    {
        get
        {
            // Straight down: keep "up" on screen pointing north (-Z) turned by the yaw.
            var up = Pitch > 89.5f ? new Vector3(-MathF.Sin(Yaw * MathF.PI / 180), 0, -MathF.Cos(Yaw * MathF.PI / 180)) : Vector3.UnitY;
            return Matrix4x4.CreateLookAt(Eye, Target, up);
        }
    }

    public Matrix4x4 Projection(float aspect)
    {
        var near = Near ?? MathF.Max(0.1f, Distance * 0.01f);
        var far = Distance * 20 + 2000;
        if (!Orthographic) return Matrix4x4.CreatePerspectiveFieldOfView(Fov * MathF.PI / 180, aspect, near, far);
        var h = 2 * Distance * MathF.Tan(Fov * MathF.PI / 360);
        return Matrix4x4.CreateOrthographic(h * aspect, h, -far, far);
    }

    /// <summary>A ray from the eye through a point on screen (0..1 from the top left).</summary>
    public (Vector3 Origin, Vector3 Dir) Ray(float u, float v, float aspect)
    {
        Matrix4x4.Invert(View * Projection(aspect), out var inv);
        float x = u * 2 - 1, y = 1 - v * 2;
        var a = Vector4.Transform(new Vector4(x, y, -1, 1), inv);
        var b = Vector4.Transform(new Vector4(x, y, 1, 1), inv);
        var pa = new Vector3(a.X, a.Y, a.Z) / a.W;
        var pb = new Vector3(b.X, b.Y, b.Z) / b.W;
        return (pa, Vector3.Normalize(pb - pa));
    }

    public void Orbit(float dYaw, float dPitch)
    {
        Yaw = (Yaw + dYaw) % 360;
        Pitch = Math.Clamp(Pitch + dPitch, -5, 90);
    }

    /// <summary>Moves the target in the view plane by a screen fraction.</summary>
    public void Pan(float du, float dv, float aspect)
    {
        var h = 2 * Distance * MathF.Tan(Fov * MathF.PI / 360);
        var fwd = Vector3.Normalize(Target - Eye);
        var right = Vector3.Normalize(Vector3.Cross(fwd, Pitch > 89.5f ? -Vector3.UnitZ : Vector3.UnitY));
        if (Pitch > 89.5f) right = Vector3.Transform(Vector3.UnitX, Matrix4x4.CreateRotationY(Yaw * MathF.PI / 180));
        var up = Vector3.Normalize(Vector3.Cross(right, fwd));
        Target += (-du * h * aspect) * right + (dv * h) * up;
    }

    public void Zoom(float factor) => Distance = Math.Clamp(Distance * factor, 2, 5000);

    /// <summary>Looks at a box from the current direction, close enough to fill the view.</summary>
    public void Frame(Vector3 min, Vector3 max)
    {
        Target = (min + max) / 2;
        var r = MathF.Max(4, (max - min).Length() / 2);
        Distance = r / MathF.Sin(Fov * MathF.PI / 360) * 1.05f;
    }
}
