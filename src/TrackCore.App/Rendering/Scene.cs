using System.Numerics;
using TrackCore.Simulator;

namespace TrackCore.App.Rendering;

/// <summary>Umgebung der 3D-Ansicht.</summary>
public enum CarScene
{
    /// <summary>Studio mit dunklem Boden (Codier-Vorschau).</summary>
    Showroom,

    /// <summary>Landstraße in der Abenddämmerung, Straße bewegt sich.</summary>
    Road,

    /// <summary>Rollenprüfstand in der Werkstatt, Hinterräder auf den Rollen.</summary>
    Dyno,
}

/// <summary>Welche Leuchten gerade an sind.</summary>
public readonly record struct CarLights(
    bool AngelEyes,
    bool LowBeamLeft,
    bool LowBeamRight,
    bool HighBeam,
    bool IndicatorLeft,
    bool IndicatorRight,
    bool Tail,
    bool Brake,
    bool Fog,
    bool Reverse,
    bool Plate = false)
{
    /// <summary>Fahrlicht (Abblendlicht, Standlichtringe, Schlusslicht).</summary>
    public static CarLights Driving { get; } = new(true, true, true, false, false, false, true, false, false, false, true);

    public static CarLights FromSnapshot(BodySnapshot s)
    {
        ArgumentNullException.ThrowIfNull(s);
        // US-Tagfahrlicht: nur Abblendlicht (und Ringe), Schlusslicht bleibt aus.
        var parking = s.ParkingLights || ((s.LowBeamLeft || s.LowBeamRight) && !s.DaytimeLights);
        return new CarLights(
            parking || s.DaytimeLights,
            s.LowBeamLeft || s.DaytimeLights,
            s.LowBeamRight || s.DaytimeLights,
            false,
            s.IndicatorLeft,
            s.IndicatorRight,
            s.TailLights,
            s.BrakeLights,
            s.FogLights,
            s.ReverseLight,
            s.PlateLight);
    }

    public bool IsOn(LampKind kind, float x) => kind switch
    {
        LampKind.AngelEye => AngelEyes,
        LampKind.LowBeam => x > 0.001f ? LowBeamLeft : x < -0.001f ? LowBeamRight : LowBeamLeft || LowBeamRight,
        LampKind.HighBeam => HighBeam,
        LampKind.IndicatorLeft => IndicatorLeft,
        LampKind.IndicatorRight => IndicatorRight,
        LampKind.Tail => Tail,
        LampKind.Brake => Brake,
        LampKind.Fog => Fog,
        LampKind.Reverse => Reverse,
        LampKind.Plate => Plate,
        _ => false,
    };

    /// <summary>Leuchtstärke einer Leuchte (Bremslicht leuchtet als Schlusslicht schwach mit).</summary>
    public float Level(LampKind kind, float x) => kind == LampKind.Brake
        ? Brake ? 1f : Tail ? 0.38f : 0f
        : IsOn(kind, x) ? 1f : 0f;
}

/// <summary>Kamera, die um einen Zielpunkt kreist.</summary>
public sealed class OrbitCamera
{
    public float Yaw { get; set; }

    public float Pitch { get; set; }

    public float Distance { get; set; }

    public Vector3 Target { get; set; }

    public float FieldOfView { get; set; } = 34 * MathF.PI / 180;

    public Vector3 Position => Target + (Distance * new Vector3(
        MathF.Cos(Pitch) * MathF.Sin(Yaw),
        MathF.Sin(Pitch),
        MathF.Cos(Pitch) * MathF.Cos(Yaw)));

    public static OrbitCamera Default(CarScene scene) => scene switch
    {
        CarScene.Road => new OrbitCamera { Yaw = 2.55f, Pitch = 0.17f, Distance = 7.6f, Target = new Vector3(0, 0.72f, -0.2f) },
        CarScene.Dyno => new OrbitCamera { Yaw = 2.2f, Pitch = 0.24f, Distance = 7.4f, Target = new Vector3(0, 0.62f, -0.2f) },
        _ => new OrbitCamera { Yaw = 0.62f, Pitch = 0.19f, Distance = 7.2f, Target = new Vector3(0, 0.62f, 0.1f) },
    };

    public OrbitCamera Clone() => new() { Yaw = Yaw, Pitch = Pitch, Distance = Distance, Target = Target, FieldOfView = FieldOfView };

    public void Orbit(float dx, float dy)
    {
        Yaw -= dx * 0.008f;
        Pitch = Math.Clamp(Pitch + (dy * 0.006f), -0.05f, 1.45f);
    }

    public void Zoom(float steps) => Distance = Math.Clamp(Distance * MathF.Pow(0.88f, steps), 2.6f, 26f);

    public void Pan(float dx, float dy)
    {
        var forward = Vector3.Normalize(Target - Position);
        var right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitY));
        var up = Vector3.Cross(right, forward);
        var scale = Distance * 0.0016f;
        var target = Target - (right * dx * scale) + (up * dy * scale);
        Target = new Vector3(Math.Clamp(target.X, -4, 4), Math.Clamp(target.Y, -0.5f, 3), Math.Clamp(target.Z, -5, 5));
    }
}

/// <summary>Alles, was ein Bild braucht (wird je Bild kopiert, damit im Hintergrund gerendert werden kann).</summary>
public sealed record RenderFrame(
    Model3D Car,
    CarScene Scene,
    CarLights Lights,
    OrbitCamera Camera,
    float SpeedMps,
    float Distance,
    float FrontWheelAngle,
    float RearWheelAngle,
    float RollerAngle,
    float Time,
    float Load);
