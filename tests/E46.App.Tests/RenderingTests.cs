using System.Globalization;
using System.Numerics;
using System.Text;
using E46.App.Controls;
using E46.App.Rendering;
using E46.App.Services;
using E46.Simulator;

namespace E46.App.Tests;

/// <summary>3D-Modell, Software-Renderer, Import (.obj/.glb) und Kombiinstrument – ohne Fenster.</summary>
public sealed class RenderingTests
{
    [Fact]
    public void Eingebautes_Modell_hat_Leuchten_vier_drehbare_Raeder_und_E46_Masse()
    {
        var car = E46CoupeModel.Instance;
        var (min, max) = car.Bounds();

        Assert.InRange(max.Z - min.Z, 4.40f, 4.55f);
        Assert.InRange(max.X - min.X, 1.70f, 1.82f);
        Assert.InRange(max.Y, 1.33f, 1.42f);
        Assert.InRange(min.Y, -0.01f, 0.02f);
        Assert.True(car.TriangleCount > 15_000, $"{car.TriangleCount} Dreiecke");
        Assert.Equal([0, 1, 2, 3], car.Parts.Where(p => p.Wheel >= 0).Select(p => p.Wheel).Distinct().Order());
        foreach (var kind in new[] { LampKind.AngelEye, LampKind.LowBeam, LampKind.IndicatorLeft, LampKind.IndicatorRight, LampKind.Tail, LampKind.Brake })
        {
            Assert.Contains(car.Parts, p => p.Lamp == kind);
            Assert.Contains(car.Lamps, l => l.Kind == kind);
        }
    }

    [Fact]
    public void Paralleles_Rendern_liefert_dasselbe_Bild_wie_einfaedig_und_laesst_sich_abbrechen()
    {
        var car = E46CoupeModel.Instance;
        foreach (var scene in new[] { CarScene.Showroom, CarScene.Road, CarScene.Dyno })
        {
            var frame = new RenderFrame(car, scene, CarLights.Driving with { IndicatorRight = true }, OrbitCamera.Default(scene), 12, 30, 1, 1, 2, 0.5f, 0.5f);
            var single = new SoftwareRenderer { MaxThreads = 1 };
            var parallel = new SoftwareRenderer { MaxThreads = 8 };
            single.Render(frame, 480, 260);
            parallel.Render(frame, 480, 260);
            Assert.Equal(single.TrianglesDrawn, parallel.TrianglesDrawn);
            Assert.Equal(single.Pixels, parallel.Pixels);
        }

        // Abbruch (z. B. Standbild, wenn die Maus wieder bewegt wird).
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        var renderer = new SoftwareRenderer();
        Assert.False(renderer.TryRender(new RenderFrame(car, CarScene.Showroom, default, OrbitCamera.Default(CarScene.Showroom), 0, 0, 0, 0, 0, 0, 0), 320, 160, cancel.Token));
        Assert.True(renderer.TryRender(new RenderFrame(car, CarScene.Showroom, default, OrbitCamera.Default(CarScene.Showroom), 0, 0, 0, 0, 0, 0, 0), 320, 160, TestContext.Current.CancellationToken));
        Assert.True(renderer.LastRenderMilliseconds > 0);
    }

    [Fact]
    public void Licht_an_macht_das_Bild_heller_und_Raeder_drehen_mit()
    {
        var car = E46CoupeModel.Instance;
        var renderer = new SoftwareRenderer();

        double Brightness(CarLights lights, CarScene scene)
        {
            renderer.Render(new RenderFrame(car, scene, lights, OrbitCamera.Default(scene), 0, 0, 0, 0, 0, 0, 0), 320, 160);
            Assert.True(renderer.TrianglesDrawn > 1000);
            return renderer.Pixels.Average(p => ((p >> 16) & 0xFF) + ((p >> 8) & 0xFF) + (p & 0xFF));
        }

        foreach (var scene in new[] { CarScene.Showroom, CarScene.Road, CarScene.Dyno })
        {
            var dark = Brightness(default, scene);
            var lit = Brightness(CarLights.Driving with { IndicatorLeft = true, Brake = true }, scene);
            Assert.True(lit > dark * 1.02, $"{scene}: {dark:0.0} → {lit:0.0}");
        }

        // Heck von hinten: Bremslicht färbt Pixel rot.
        var rear = OrbitCamera.Default(CarScene.Showroom);
        rear.Yaw = MathF.PI;
        int RedPixels(CarLights lights)
        {
            renderer.Render(new RenderFrame(car, CarScene.Showroom, lights, rear, 0, 0, 0, 0, 0, 0, 0), 320, 160);
            return renderer.Pixels.Count(p => ((p >> 16) & 0xFF) > 200 && ((p >> 8) & 0xFF) < 110);
        }

        Assert.True(RedPixels(new CarLights() with { Brake = true }) > RedPixels(default) + 20);
    }

    [Fact]
    public void Obj_Import_erkennt_Leuchten_und_Raeder_und_bringt_das_Modell_auf_Fahrzeuggroesse()
    {
        var dir = TempDir();
        var path = Path.Combine(dir, "auto.obj");
        var obj = new StringBuilder();
        obj.AppendLine("mtllib auto.mtl");
        var v = 0;

        // Modell in Zentimetern, Z oben, Länge in Y (typischer Export aus CAD).
        void Box(string group, string material, float x, float y, float z, float hx, float hy, float hz)
        {
            obj.AppendLine(CultureInfo.InvariantCulture, $"g {group}");
            obj.AppendLine(CultureInfo.InvariantCulture, $"usemtl {material}");
            for (var i = 0; i < 8; i++)
            {
                obj.AppendLine(CultureInfo.InvariantCulture, $"v {x + ((i & 1) == 0 ? -hx : hx)} {y + ((i & 2) == 0 ? -hy : hy)} {z + ((i & 4) == 0 ? -hz : hz)}");
            }

            int[][] faces = [[1, 3, 4, 2], [5, 6, 8, 7], [1, 2, 6, 5], [3, 7, 8, 4], [1, 5, 7, 3], [2, 4, 8, 6]];
            foreach (var f in faces)
            {
                obj.AppendLine(CultureInfo.InvariantCulture, $"f {v + f[0]} {v + f[1]} {v + f[2]} {v + f[3]}");
            }

            v += 8;
        }

        Box("Body", "paint", 0, 0, 70, 88, 224, 45);
        Box("Headlight_L", "lamp", 60, 222, 80, 15, 4, 6);
        Box("Headlight_R", "lamp", -60, 222, 80, 15, 4, 6);
        Box("TailLight", "red", 0, -224, 85, 70, 3, 5);
        foreach (var (x, y) in new[] { (74f, 137f), (-74f, 137f), (74f, -135f), (-74f, -135f) })
        {
            Box($"Wheel_{(y > 0 ? "F" : "R")}{(x > 0 ? "L" : "R")}", "tire", x, y, 32, 11, 32, 32);
        }

        File.WriteAllText(path, obj.ToString());
        File.WriteAllText(Path.Combine(dir, "auto.mtl"), "newmtl paint\nKd 0.8 0.1 0.1\nnewmtl lamp\nKd 0.9 0.9 0.9\nnewmtl red\nKd 0.7 0 0\nnewmtl tire\nKd 0.05 0.05 0.05\n");

        var model = ModelImporter.Load(path);
        var (min, max) = model.Bounds();

        Assert.False(model.IsBuiltIn);
        Assert.InRange(max.Z - min.Z, 4.45f, 4.53f);
        Assert.InRange(min.Y, -0.001f, 0.001f);
        Assert.True(max.Y < max.Z - min.Z, "Modell steht aufrecht (Z oben wurde erkannt)");
        Assert.Equal(4, model.Parts.Count(p => p.Wheel >= 0));
        Assert.Contains(model.Parts, p => p.Lamp == LampKind.LowBeam);
        Assert.Contains(model.Parts, p => p.Lamp == LampKind.Tail);
        Assert.Contains(model.Lamps, l => l.Kind == LampKind.LowBeam && l.Position.Z > 2);
        var body = model.Parts.Single(p => p.Name.StartsWith("Body", StringComparison.Ordinal));
        Assert.InRange(body.Color.X, 0.5f, 1f);

        // Ein Bild davon rendern (Import ist sofort nutzbar).
        var renderer = new SoftwareRenderer();
        renderer.Render(new RenderFrame(model, CarScene.Road, CarLights.Driving, OrbitCamera.Default(CarScene.Road), 10, 5, 1, 1, 0, 0, 0.5f), 200, 100);
        Assert.True(renderer.TrianglesDrawn > 0);
    }

    [Fact]
    public void Blinker_sitzen_auf_ihrer_Fahrzeugseite_an_der_Ecke_und_nicht_im_Scheinwerfer()
    {
        var car = E46CoupeModel.Instance;
        foreach (var (kind, name, side) in new[] { (LampKind.IndicatorLeft, "Blinker vorn links", 1f), (LampKind.IndicatorRight, "Blinker vorn rechts", -1f) })
        {
            // Links = +x: alle Gläser und Leuchtpunkte einer Seite liegen vollständig auf dieser Seite.
            Assert.All(car.Parts.Where(p => p.Lamp == kind), p => Assert.All(p.Positions, v => Assert.True(v.X * side > 0.5f, $"{p.Name}: {v}")));
            Assert.All(car.Lamps.Where(l => l.Kind == kind), l => Assert.True(l.Position.X * side > 0.5f, $"{l.Kind}: {l.Position}"));

            // Vorn: eigenes Glas an der Ecke, mit Abstand zum Abblendlicht und um die Ecke gezogen.
            var (min, max) = car.Parts.Single(p => p.Name == name).Bounds();
            var inner = MathF.Min(MathF.Abs(min.X), MathF.Abs(max.X));
            Assert.True(inner > 0.715f, $"{name} beginnt bei {inner:0.000} m (Abblendlicht endet bei 0,705 m)");
            var housing = car.Parts.Single(p => p.Name == "Scheinwerfer-Glas").Positions.Where(v => v.X * side > 0).Max(v => MathF.Abs(v.X));
            Assert.True(housing < inner, $"Das Scheinwerferglas reicht mit {housing:0.000} m über {name} ({inner:0.000} m)");
            Assert.True(max.Z - min.Z > 0.15f, $"{name} ist nur {max.Z - min.Z:0.000} m um die Ecke gezogen");
            Assert.True(max.Y - min.Y > 0.05f, $"{name} ist nur {max.Y - min.Y:0.000} m hoch");
        }

        // Der Leuchtpunkt sitzt auf dem Glas und schwebt nicht neben der Karosserie.
        foreach (var lamp in car.Lamps)
        {
            var distance = car.Parts.Where(p => p.Lamp != LampKind.None).SelectMany(p => p.Positions).Min(v => Vector3.Distance(v, lamp.Position));
            Assert.True(distance < 0.03f, $"{lamp.Kind} bei {lamp.Position}: {distance * 100:0.0} cm neben dem Glas");
        }

        // Heckleuchten bleiben am Heck (keine Fetzen auf der Seitenwand).
        foreach (var part in car.Parts.Where(p => p.Name is "Heckleuchten-Gehäuse" or "Bremslicht" or "Schlusslicht" or "Blinker hinten links" or "Blinker hinten rechts"))
        {
            Assert.True(part.Bounds().Max.Z < -1.85f, $"{part.Name} reicht bis z = {part.Bounds().Max.Z:0.00}");
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Blinker_leuchtet_im_Bild_nur_auf_der_geschalteten_Seite(bool left)
    {
        // Von vorn: die linke Fahrzeugseite ist im Bild rechts.
        const int W = 480;
        const int H = 260;
        var camera = new OrbitCamera { Yaw = 0, Pitch = 0.05f, Distance = 5.4f, Target = new Vector3(0, 0.62f, 0) };
        var renderer = new SoftwareRenderer();
        int[] Render(CarLights lights)
        {
            renderer.Render(new RenderFrame(E46CoupeModel.Instance, CarScene.Showroom, lights, camera, 0, 0, 0, 0, 0, 0, 0), W, H);
            return [.. renderer.Pixels];
        }

        var off = Render(default);
        var on = Render(new CarLights() with { IndicatorLeft = left, IndicatorRight = !left });
        double own = 0, other = 0;
        for (var i = 0; i < on.Length; i++)
        {
            var gain = ((on[i] >> 16) & 0xFF) - ((off[i] >> 16) & 0xFF);
            if ((i % W > W / 2) == left)
            {
                own += Math.Max(0, gain);
            }
            else
            {
                other += Math.Max(0, gain);
            }
        }

        Assert.True(own > 5000, $"geschaltete Seite: {own}");
        Assert.True(other < own * 0.05, $"andere Seite: {other} von {own}");
    }

    [Fact]
    public void Obj_Import_teilt_ein_Blinkerteil_fuer_beide_Seiten_in_links_und_rechts()
    {
        var path = Path.Combine(TempDir(), "blinker.obj");
        var obj = new StringBuilder();
        var v = 0;
        void Box(float x, float y, float z, float hx, float hy, float hz)
        {
            for (var i = 0; i < 8; i++)
            {
                obj.AppendLine(CultureInfo.InvariantCulture, $"v {x + ((i & 1) == 0 ? -hx : hx)} {y + ((i & 2) == 0 ? -hy : hy)} {z + ((i & 4) == 0 ? -hz : hz)}");
            }

            int[][] faces = [[1, 3, 4, 2], [5, 6, 8, 7], [1, 2, 6, 5], [3, 7, 8, 4], [1, 5, 7, 3], [2, 4, 8, 6]];
            foreach (var f in faces)
            {
                obj.AppendLine(CultureInfo.InvariantCulture, $"f {v + f[0]} {v + f[1]} {v + f[2]} {v + f[3]}");
            }

            v += 8;
        }

        obj.AppendLine("g Body");
        Box(0, 0.7f, 0, 0.88f, 0.45f, 2.24f);
        obj.AppendLine("g Indicators_front");
        Box(0.75f, 0.7f, 2.2f, 0.05f, 0.05f, 0.05f);
        Box(-0.75f, 0.7f, 2.2f, 0.05f, 0.05f, 0.05f);
        File.WriteAllText(path, obj.ToString());

        var model = ModelImporter.Load(path);

        var left = Assert.Single(model.Parts, p => p.Lamp == LampKind.IndicatorLeft);
        var right = Assert.Single(model.Parts, p => p.Lamp == LampKind.IndicatorRight);
        Assert.Equal(12, left.Indices.Length / 3);
        Assert.Equal(12, right.Indices.Length / 3);
        Assert.All(left.Positions, p => Assert.True(p.X > 0));
        Assert.All(right.Positions, p => Assert.True(p.X < 0));
        Assert.True(Assert.Single(model.Lamps, l => l.Kind == LampKind.IndicatorLeft).Position.X > 0.5f);
        Assert.True(Assert.Single(model.Lamps, l => l.Kind == LampKind.IndicatorRight).Position.X < -0.5f);
    }

    [Fact]
    public void Glb_Import_liest_Knoten_Materialien_und_lehnt_kaputte_Dateien_ab()
    {
        var dir = TempDir();
        var path = Path.Combine(dir, "coupe.glb");
        (Vector3[], int[]) Quad(float x, float y, float z, float w, float h) =>
            ([new(x - w, y - h, z), new(x + w, y - h, z), new(x + w, y + h, z), new(x - w, y + h, z)], [0, 1, 2, 0, 2, 3]);

        var (bodyP, bodyI) = Quad(0, 0.7f, 0, 2.2f, 0.6f);
        var (lampP, lampI) = Quad(0.6f, 0.8f, 0.01f, 0.15f, 0.05f);
        File.WriteAllBytes(path, ModelImporter.WriteGlb(
        [
            ("karosserie", bodyP.Select(p => new Vector3(p.Z, p.Y, p.X)).ToArray(), bodyI, new Vector3(0.1f, 0.2f, 0.5f)),
            ("blinker_links", lampP.Select(p => new Vector3(p.Z + 0.02f, p.Y, p.X)).ToArray(), lampI, new Vector3(1f, 0.6f, 0.1f)),
        ]));

        var model = ModelImporter.Load(path);
        Assert.Equal(2, model.Parts.Count);
        Assert.InRange(model.Bounds().Max.Z - model.Bounds().Min.Z, 4.45f, 4.53f);
        Assert.Contains(model.Parts, p => p.Lamp is LampKind.IndicatorLeft or LampKind.IndicatorRight);

        var broken = Path.Combine(dir, "kaputt.glb");
        File.WriteAllBytes(broken, Encoding.ASCII.GetBytes("kein glTF"));
        Assert.Throws<InvalidDataException>(() => ModelImporter.Load(broken));
        var text = Path.Combine(dir, "modell.fbx");
        File.WriteAllText(text, "x");
        Assert.Throws<InvalidDataException>(() => ModelImporter.Load(text));
    }

    [Fact]
    public async Task Modellbibliothek_kopiert_Import_in_Dokumente_und_merkt_sich_die_Wahl()
    {
        AppFolders.RootOverride = TempDir();
        var source = TempDir();
        var path = Path.Combine(source, "wagen.glb");
        File.WriteAllBytes(path, ModelImporter.WriteGlb(
        [
            ("body", [new(-0.9f, 0, -2.2f), new(0.9f, 0, -2.2f), new(0.9f, 1.3f, 2.2f), new(-0.9f, 1.3f, 2.2f)], [0, 1, 2, 0, 2, 3], new Vector3(0.5f)),
        ]));

        var library = new CarModelLibrary();
        Assert.True(library.IsBuiltIn);
        Assert.True(await library.ImportAsync(path), library.Error);
        Assert.False(library.IsBuiltIn);
        Assert.True(File.Exists(Path.Combine(CarModelLibrary.Folder, "wagen.glb")));
        Assert.Contains("wagen.glb", library.Description, StringComparison.Ordinal);

        // Nach einem Neustart (neue Bibliothek) ist das importierte Modell wieder da.
        var again = new CarModelLibrary();
        await again.LoadSavedAsync();
        Assert.Equal("wagen.glb", again.FileName);

        again.UseBuiltIn();
        Assert.True(again.IsBuiltIn);
        var third = new CarModelLibrary();
        await third.LoadSavedAsync();
        Assert.True(third.IsBuiltIn);

        Assert.False(await third.ImportAsync(Path.Combine(source, "fehlt.obj")));
        Assert.NotNull(third.Error);
        Assert.True(third.IsBuiltIn);
    }

    [Fact]
    public void Benutzerdaten_aus_dem_alten_Ordner_werden_uebernommen_ohne_etwas_zu_ueberschreiben()
    {
        var docs = TempDir();
        var legacy = Path.Combine(docs, Branding.LegacyDataFolderName);
        Directory.CreateDirectory(Path.Combine(legacy, AppFolders.CodingBackups));
        File.WriteAllText(Path.Combine(legacy, AppFolders.CodingBackups, "codierung_alt.json"), "{}");
        var root = Path.Combine(docs, Branding.DataFolderName);

        AppFolders.ResetMigration();
        AppFolders.MigrateOnce(legacy, root);
        Assert.True(File.Exists(Path.Combine(root, AppFolders.CodingBackups, "codierung_alt.json")));
        Assert.NotNull(AppFolders.MigrationNote);

        // Zweiter Fall: neuer Ordner existiert schon → nur fehlende Dateien kopieren.
        var docs2 = TempDir();
        var legacy2 = Path.Combine(docs2, Branding.LegacyDataFolderName);
        var root2 = Path.Combine(docs2, Branding.DataFolderName);
        Directory.CreateDirectory(Path.Combine(legacy2, AppFolders.Settings));
        Directory.CreateDirectory(Path.Combine(root2, AppFolders.Settings));
        File.WriteAllText(Path.Combine(legacy2, AppFolders.Settings, "tacho.json"), "alt");
        File.WriteAllText(Path.Combine(legacy2, AppFolders.Settings, "nur-alt.json"), "alt");
        File.WriteAllText(Path.Combine(root2, AppFolders.Settings, "tacho.json"), "neu");
        AppFolders.ResetMigration();
        AppFolders.MigrateOnce(legacy2, root2);
        Assert.Equal("neu", File.ReadAllText(Path.Combine(root2, AppFolders.Settings, "tacho.json")));
        Assert.Equal("alt", File.ReadAllText(Path.Combine(root2, AppFolders.Settings, "nur-alt.json")));
        Assert.True(File.Exists(Path.Combine(legacy2, AppFolders.Settings, "tacho.json")), "Alter Ordner bleibt unangetastet");
        AppFolders.ResetMigration();
    }

    [Fact]
    public void Kombi_Vorwarnfeld_ist_kalt_frueher_und_Verbrauchsnadel_steht_im_Stand_am_Anschlag()
    {
        Assert.Equal(6000, ClusterPreview.TachMaxRpm);
        Assert.Equal(4500, ClusterPreview.WarnStartRpm(90));
        Assert.Equal(3000, ClusterPreview.WarnStartRpm(10));
        Assert.InRange(ClusterPreview.WarnStartRpm(50), 3500, 4000);
        Assert.Equal(240, ClusterPreview.SpeedMax);

        Assert.Equal(0, ClusterPreview.ConsumptionReading(new BodySnapshot { Ignition = true }));
        Assert.Equal(30, ClusterPreview.ConsumptionReading(new BodySnapshot { Ignition = true, EngineRunning = true, FuelRateLph = 0.8 }));
        Assert.InRange(ClusterPreview.ConsumptionReading(new BodySnapshot { Ignition = true, EngineRunning = true, SpeedKmh = 100, FuelRateLph = 5.5 }), 5.4, 5.6);
    }

    private static string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "e46-app-tests", "render", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }
}
