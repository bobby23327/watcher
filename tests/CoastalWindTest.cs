using Godot;
using System;
using System.Threading.Tasks;

public partial class CoastalWindTest : AsyncSceneTest
{
    protected override async Task RunTest()
    {
        var fair = new AirConditions(350, 4, 0);
        var storm = new AirConditions(10, 18, 40);
        Require(fair.BlendTo(storm, 0.5f).Heading.IsEqualApprox(Vector2.Down), "Wind took the long arc across north.");
        var survey = GD.Load<PackedScene>("res://survey/island_survey.tscn").Instantiate<Survey>();
        Root.AddChild(survey);
        var weather = survey.Station.Ocean;
        await VerifyControls(survey, weather);
        VerifyOffshoreRise(survey.Display, weather);
        VerifyIsolation(weather);
        await VerifyLocalRibbonWind(weather);
        weather.SetWeather(WatchStation.SeaState.Squall);
        weather.SetConditions(fair);
        await ToSignal(this, SignalName.ProcessFrame);
        Require(weather.Conditions == fair, "An interrupted preset overwrote the manual edit.");
        survey.QueueFree();
        await ToSignal(this, SignalName.ProcessFrame);
        if (DisplayServer.GetName() != "headless")
        {
            await VerifyTowerFlow();
            await VerifyDraw();
        }
        GD.Print("Coastal wind checks passed.");
        Quit();
    }

    private void VerifyOffshoreRise(FieldDisplay hud, Weather weather)
    {
        var slider = hud.GetNode<HSlider>("%OffshoreRiseSlider");
        var number = hud.GetNode<SpinBox>("%OffshoreRise");
        Require(slider.Value == weather.OffshoreRiseMeters, "The sea control must open at the current rise.");
        DragSlider(slider, () => weather.OffshoreRiseMeters, Ocean.MaxOffshoreRiseM);
        const float rise = 23.5f;
        float RiseAt(Vector2 point)
        {
            number.Value = 0;
            float flat = weather.SampleHeight(point);
            number.Value = rise;
            return weather.SampleHeight(point) - flat;
        }
        Require(RiseAt(Vector2.Zero) == 0 && RiseAt(CoastalLayout.Horizontal(CoastalLayout.SatelliteOrigin)) == 0,
            "Both islands must sit at the bottom of the basin.");
        foreach (var axis in new[] { Vector2.Right, Vector2.Up, Vector2.Left, Vector2.Down, Vector2.One.Normalized() })
            Require(Mathf.Abs(RiseAt(axis * 250) - rise) < 0.001f, "Open water did not reach the selected rise.");
        var bank = new Vector2(-10, 35);
        float near = RiseAt(bank + Vector2.Down * 10);
        Require(near > 0.5f && near > 2 * RiseAt(bank + Vector2.Down * 5) && RiseAt(bank + Vector2.Down * 20) > 2 * near,
            "The beach must curve up visibly in the first ten metres.");
        hud.EmitSignal(FieldDisplay.SignalName.WeatherRequested, (int)WeatherPreset.DeadCalm);
        Require(slider.Value == rise && weather.OffshoreRiseMeters == rise, "A preset reset the offshore rise.");
    }

    private async Task VerifyControls(Survey survey, Weather weather)
    {
        var hud = survey.Display;
        hud.ToggleConditions();
        await ToSignal(this, SignalName.ProcessFrame);
        await ToSignal(this, SignalName.ProcessFrame);
        DragCompass(hud.GetNode<WindDirectionDial>("%WindDial"), weather);
        DragSlider(hud.GetNode<HSlider>("%WindSlider"), () => weather.Conditions.WindSpeed, 40);
        hud.GetNode<SpinBox>("%WindSpeed").Value = 16;
        var rain = weather.GetNode<GpuParticles3D>("Rain");
        Vector2 air = ((ShaderMaterial)weather.Wind.GetNode<GpuParticles3D>("Ribbons").ProcessMaterial)
            .GetShaderParameter("air_velocity").AsVector2();
        Require(!rain.Emitting && air.IsEqualApprox(Vector2.Right * 16), "Dry westerly wind did not blow east.");
        DragSlider(hud.GetNode<HSlider>("%RainSlider"), () => weather.Conditions.RainRate, 100);
        Require(rain.Emitting && weather.Conditions.Velocity.IsEqualApprox(air), "Rain changed the wind.");
        hud.GetNode<SpinBox>("%WindSpeed").Value = 0;
        Require(((ParticleProcessMaterial)rain.ProcessMaterial).Direction.IsEqualApprox(Vector3.Down)
            && rain.Emitting && !weather.Wind.GetNode<GpuParticles3D>("Ribbons").Visible, "Still-air rain failed.");
        hud.EmitSignal(FieldDisplay.SignalName.WeatherRequested, (int)WatchStation.SeaState.BlueHour);
        Require(weather.TargetConditions == weather.FairWeather.Read(), "Selecting the current preset did not restore its controls.");
        Require(hud.GetNode<HSlider>("%WindSlider").Value == weather.FairWeather.WindSpeed
            && hud.GetNode<HSlider>("%RainSlider").Value == weather.FairWeather.RainRate
            && hud.GetNode<SpinBox>("%WindFrom").Value == weather.FairWeather.WindFromDegrees,
            "Weather controls did not follow the restored preset.");
    }

    private void DragCompass(WindDirectionDial dial, Weather weather)
    {
        Vector2 center = dial.GetGlobalRect().GetCenter();
        float radius = Mathf.Min(dial.Size.X, dial.Size.Y) * 0.4f;
        PressAt(center + Vector2.Up * radius, true);
        Require(weather.Conditions.WindFromDegrees == 0, "The top of the dial must select a northerly.");
        MoveWhilePressed(center + Vector2.Right * radius);
        Require(weather.Conditions.WindFromDegrees == 90, "Clockwise drag did not select an easterly.");
        MoveWhilePressed(center);
        Require(weather.Conditions.WindFromDegrees == 90, "The compass hub changed the bearing.");
        MoveWhilePressed(center + Vector2.Left * radius);
        PressAt(center + Vector2.Left * radius, false);
        Require(weather.Conditions.WindFromDegrees == 270, "Dragging west did not select a westerly.");
    }

    private void DragSlider(HSlider slider, Func<float> read, float maximum)
    {
        var rect = slider.GetGlobalRect();
        var left = new Vector2(rect.Position.X + 1, rect.GetCenter().Y);
        var right = new Vector2(rect.End.X - 1, left.Y);
        PressAt(left, true);
        Require(read() == 0, $"{slider.Name} did not reach zero.");
        MoveWhilePressed(rect.GetCenter());
        Require(read() > 0 && read() < maximum, $"{slider.Name} must apply an intermediate value while dragging, got {read()}.");
        MoveWhilePressed(right);
        PressAt(right, false);
        Require(read() == maximum, $"{slider.Name} did not reach its maximum.");
    }

    private void PressAt(Vector2 position, bool pressed)
    {
        using var click = new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = pressed,
            ButtonMask = pressed ? MouseButtonMask.Left : 0, Position = position, GlobalPosition = position };
        Root.PushInput(click, true);
    }

    private void MoveWhilePressed(Vector2 position)
    {
        using var motion = new InputEventMouseMotion { ButtonMask = MouseButtonMask.Left,
            Position = position, GlobalPosition = position };
        Root.PushInput(motion, true);
    }

    private static void VerifyIsolation(Weather weather)
    {
        var pack = GD.Load<PackedScene>("res://world/weather/rain.tscn");
        var other = pack.Instantiate<GpuParticles3D>();
        var rain = weather.GetNode<GpuParticles3D>("Rain");
        Require(rain.ProcessMaterial != other.ProcessMaterial &&
            ((PrimitiveMesh)rain.DrawPass1).Material != ((PrimitiveMesh)other.DrawPass1).Material,
            "Two rain emitters share mutable wind or shelter controls.");
        other.Free();
    }

    private async Task VerifyDraw()
    {
        Root.Size = new Vector2I(640, 360);
        var wind = GD.Load<PackedScene>("res://world/weather/wind/wind_effects.tscn").Instantiate<WindEffects>();
        Root.AddChild(wind);
        var tower = new Marker3D();
        Root.AddChild(tower);
        var eye = new Camera3D();
        Root.AddChild(eye);
        eye.LookAtFromPosition(new Vector3(0, 9, 30), Vector3.Up * 8, Vector3.Up);
        wind.BindIsland(tower, tower, tower);
        var strokes = wind.GetNode<GpuParticles3D>("Ribbons");
        strokes.UseFixedSeed = true;
        strokes.Seed = 33491;
        wind.SetWind(Vector2.Right * 18);
        wind.GetNode<GpuParticles3D>("GrassAndFeathers").Hide();
        await DrawFrames(180);
        VerifyEmitter(wind, eye);
        wind.GetNode<GpuParticles3D>("WindHaze").Hide();
        await VerifyStrokePixels(wind);
        wind.QueueFree();
        tower.QueueFree();
        eye.QueueFree();
        await DrawFrames(2);
    }

    private static void VerifyEmitter(WindEffects wind, Camera3D eye)
    {
        var ribbons = wind.GetNode<GpuParticles3D>("Ribbons");
        var field = (ShaderMaterial)ribbons.ProcessMaterial;
        Require(ribbons.GlobalPosition.IsEqualApprox(eye.GlobalPosition), "Ribbon source must follow the observer.");
        var haze = wind.GetNode<GpuParticles3D>("WindHaze");
        Require(haze.Emitting && haze.GlobalPosition.IsEqualApprox(eye.GlobalPosition),
            "Gale haze must follow the same observer.");
        Require(ribbons.Amount + haze.Amount <= 48, "Wind ribbons exceeded the original GPU particle budget.");
        Require(field.GetShaderParameter("tower_base_radius").AsVector4().W >= wind.TowerRadius + 5,
            "Ribbons lost their standoff from the physical tower.");
    }

    private async Task VerifyLocalRibbonWind(Weather weather)
    {
        var observer = Root.GetCamera3D()?.GlobalPosition ?? weather.GlobalPosition;
        float cell = weather.Wind.HazeFarMeters / 2;
        var center = CoastalLayout.Horizontal(observer) + Vector2.Right * cell;
        var ribbons = weather.Wind.GetNode<GpuParticles3D>("Ribbons");
        var motion = (ShaderMaterial)ribbons.ProcessMaterial;
        weather.SetConditions(new AirConditions(270, 0, 0));
        using var gust = weather.AddInfluence(new WeatherInfluence(WeatherArea.Circle(center, 6, 2), 10,
            new HorizontalWind(270, 18), fadeInSeconds: 0, fadeOutSeconds: 0));
        await ToSignal(this, SignalName.ProcessFrame);
        var grid = motion.GetShaderParameter("ribbon_wind_grid").AsVector2Array();
        Require(ribbons.Emitting && grid.Length == 25 && grid[12].IsZeroApprox()
            && grid[13].IsEqualApprox(Vector2.Right * 18), "Ribbon wind grid lost a gust next to a still observer.");
        gust.Cancel();
        await ToSignal(this, SignalName.ProcessFrame);
        Require(!ribbons.Emitting && motion.GetShaderParameter("ribbon_wind_cell").AsSingle() == 0,
            "The ribbon wind grid survived the local event.");
    }

    private async Task VerifyStrokePixels(WindEffects wind)
    {
        using var painted = Root.GetTexture().GetImage();
        var brush = (ShaderMaterial)wind.GetNode<GpuParticles3D>("Ribbons").MaterialOverride;
        brush.SetShaderParameter("ribbon_eye", Vector3.One * 1000);
        await DrawFrames(4);
        using var outside = Root.GetTexture().GetImage();
        wind.Hide();
        await DrawFrames(4);
        using var blank = Root.GetTexture().GetImage();
        int strokes = CountChangedPixels(blank, painted);
        Require(strokes > 80, $"Expected visible screen-space brush strokes, found {strokes} pixels.");
        Require(CountChangedPixels(blank, outside) == 0, "Old ribbon trail pixels survived outside the observer's shell.");
        GD.Print($"Ribbon render changed {strokes} pixels at 640 × 360.");
    }

    private async Task VerifyTowerFlow()
    {
        var view = new SubViewport { Size = new Vector2I(8, 8), Disable3D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        Root.AddChild(view);
        using var shader = new Shader { Code = """
            shader_type canvas_item;
            #include "res://world/weather/wind/airflow.gdshaderinc"
            void fragment() {
                vec3 north = local_airflow(vec3(-7.0, 8.0, -7.0), 0.0);
                vec3 south = local_airflow(vec3(-7.0, 8.0, 7.0), 0.0);
                float radius = length(outside_tower(vec3(1.0, 8.0, 0.0)).xz);
                vec3 lee = vec3(22.0, 8.0, 6.0);
                float shedding = distance(local_airflow(lee, 0.0), local_airflow(lee, 2.0));
                COLOR = vec4(float(north.z < -4.0 && south.z > 4.0), float(radius > 9.99), float(shedding > 1.0), 1.0);
            }
            """ };
        using var probe = new ShaderMaterial { Shader = shader };
        probe.SetShaderParameter("tower_base_radius", new Vector4(0, 0, 0, 10));
        probe.SetShaderParameter("air_velocity", Vector2.Right * 18);
        view.AddChild(new ColorRect { Size = view.Size, Material = probe });
        await DrawFrames(3);
        using var image = view.GetTexture().GetImage();
        var result = image.GetPixel(4, 4);
        Require(result.R > 0.9 && result.G > 0.9 && result.B > 0.9, $"Tower split, clearance or shedding failed: {result}");
        view.QueueFree();
        await DrawFrames(2);
    }

    private static int CountChangedPixels(Image a, Image b)
    {
        int pixels = 0;
        for (int y = 0; y < a.GetHeight(); y++)
        for (int x = 0; x < a.GetWidth(); x++)
            if (Mathf.Abs(a.GetPixel(x, y).R - b.GetPixel(x, y).R) > 2f / 255f) pixels++;
        return pixels;
    }

    private async Task DrawFrames(int frames)
    {
        for (int frame = 0; frame < frames; frame++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }

    private static void Require(bool valid, string reason)
    {
        if (!valid) throw new InvalidOperationException(reason);
    }
}
