using Godot;
using System;
using System.IO;
using System.Threading.Tasks;

public partial class BoatDeckFloodRender : AsyncSceneTest
{
    private const float ShelteredLevel = 0.65f;
    private const float DeepCrest = 2.85f;
    private const float CalmLevel = 0.02f;
    private const float Tick = 1f / 30f;
    private static readonly Vector3 Offshore = new(500f, 0f, 800f);
    private static readonly Vector3 Sole = new(0f, 0.40f, 2.56f);
    private readonly string _savePath = $"user://boat-flood-test-{Guid.NewGuid():N}.json";
    private Main _game;
    private Ocean _sea;
    private CoastalSubmersion _listener;
    private WaterlineView _view;
    private ImmersionAudio _audio;
    private Camera3D _overhead;
    private SurveyBoat Boat => _game.Voyage.Boat;
    private PatrolPlayer Player => _game.Player;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null) throw new InvalidOperationException("The deck flood test needs Forward+.");
        Prepare();
        try
        {
            await CheckDeckPixels();
            await CheckNaturalEyeCrossing();
            await CheckControlsBelowCrest();
            CheckPlayerWaterline();
        }
        finally
        {
            await ReleaseScene();
        }
        GD.Print("Boat deck flood render passed for connected sea, runoff, split and underwater views, audio and supported movement.");
        await ToSignal(this, SignalName.ProcessFrame);
        Quit();
    }

    private void Prepare()
    {
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        Root.HdrOutputRequested = false;
        Root.Size = new(800, 450);
        _game = GD.Load<PackedScene>("res://game/main.tscn").Instantiate<Main>();
        _game.SuspendOnFocusLoss = false;
        _game.VoyageSavePath = _savePath;
        Root.AddChild(_game);
        _game.Voyage.SetPhysicsProcess(false);
        var station = _game.Station;
        _sea = station.Ocean.Sea;
        _listener = station.GetNode<CoastalSubmersion>("Submersion");
        _view = _listener.GetNode<WaterlineView>("WaterlineView");
        _audio = station.GetNode<ImmersionAudio>("Soundscape/Immersion");
        station.Clock.SetHour(10f);
        station.Ocean.SetProcess(false);
        _sea.SetProcess(false);
        _sea.SetPatrolWaves(false, 0);
        _sea.ClearSpecialWaves();
        _sea.SetSeaState(Vector2.Down);
        Boat.Freeze = true;
        Boat.Place(Offshore, 0f, Vector2.Zero, BoatMooring.Free, Vector2.Zero, 0f);
        Player.PlaceVoyager(Boat.DeckExit.GlobalPosition, 0f, 0f, Vector3.Zero);
        _overhead = new Camera3D { Projection = Camera3D.ProjectionType.Orthogonal, Size = 9f };
        Root.AddChild(_overhead);
        _overhead.LookAtFromPosition(Offshore + Vector3.Up * 12f, Offshore, Vector3.Forward);
        _overhead.MakeCurrent();
        _game.Voyage.GetNode<CanvasLayer>("VoyagePrompts").Hide();
    }

    private async Task ReleaseScene()
    {
        Input.MouseMode = Input.MouseModeEnum.Visible;
        _listener.CameraRelocated(Player.Lens);
        _overhead.MakeCurrent();
        await ToSignal(this, SignalName.ProcessFrame);
        _game.QueueFree();
        await ToSignal(_game, Node.SignalName.TreeExited);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        _overhead.QueueFree();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        File.Delete(ProjectSettings.GlobalizePath(_savePath));
    }

    private async Task CheckDeckPixels()
    {
        SetSea(ShelteredLevel, 16);
        using var sheltered = await Capture("dry-above-deck");
        _sea.Hide();
        using var withoutSea = await Capture();
        _sea.Show();
        float beforeEntry = DeckDifference(sheltered, withoutSea);
        Require(beforeEntry < 0.025f, $"The sea leaked into the sheltered sole ({beforeEntry:F4}).");
        SetSea(DeepCrest, 19);
        using var crest = await Capture("connected-crest");
        float overtopped = DeckDifference(sheltered, crest);
        Require(overtopped > 0.09f, $"The rendered crest did not cover the deck ({overtopped:F4}).");
        SetSea(CalmLevel, 3);
        using var film = await Capture("runoff");
        SetSea(CalmLevel, 85);
        using var stain = await Capture();
        float draining = DeckDifference(film, stain);
        GD.Print($"Sole mean RGB changes, below rim {beforeEntry:F4}, overtopped {overtopped:F4}, film draining {draining:F4}.");
        Require(draining > 0.015f, "The rendered thin film did not recede into a wet mark.");
    }

    private async Task CheckNaturalEyeCrossing()
    {
        Player.TakeHelm(Boat.Seat, 0f, 0f);
        Player.Lens.MakeCurrent();
        SetSea(ShelteredLevel, 1);
        using (await Capture()) { }
        Require(!_listener.IsSubmerged && !_view.Visible, "A dry helm activated the water view.");
        var eye = Player.Lens.GetCameraTransform().Origin;
        float height = _sea.SampleRenderedHeight(new(eye.X, eye.Z));
        SetSea(_sea.TideLevel + eye.Y - height, 18);
        using (await Capture("split-helm")) { }
        var composite = (ShaderMaterial)_view.GetNode<ColorRect>("Split").Material;
        using var parameter = composite.GetShaderParameter("corner_depth_m");
        Vector4 corners = parameter.AsVector4();
        Require(_view.Visible && !_listener.IsSubmerged && corners[(int)corners.MinAxisIndex()] < 0f && corners[(int)corners.MaxAxisIndex()] > 0f,
            $"The real waterline did not split the helm view ({corners}).");
        SetSea(DeepCrest, 16);
        using (await Capture("underwater-helm")) { }
        _audio._Process(0.4);
        Require(Player.Piloting && _listener.IsSubmerged && _view.RendersFullResolution && _audio.WaterMix > 0.65f,
            "A flooded helm did not use the diving capture and immersion audio.");
        SetSea(CalmLevel, 1);
        using (await Capture("helm-emerged")) { }
        Require(!_listener.IsSubmerged && !_view.Visible && _listener.GetNode<WetLens>("WetLens").Visible,
            "The helm failed to emerge with the existing lens film.");
    }

    private async Task CheckControlsBelowCrest()
    {
        Player.PlaceVoyager(Boat.DeckExit.GlobalPosition, 0f, 0f, Vector3.Zero);
        SetSea(DeepCrest, 20);
        using (await Capture("standing-below-crest")) { }
        Require(!Player.Piloting && Player.CurrentMedium == SurveyWalker.Medium.Land && Player.IsOnFloor() && _listener.IsSubmerged,
            "Overtopping changed a supported deck walker to swimming.");
        Player.PlaceVoyager(Offshore + new Vector3(3f, DeepCrest - 1.40f, 2.6f), 0f, 0f, Vector3.Zero);
        using (await Capture()) { }
        Require(Player.CurrentMedium != SurveyWalker.Medium.Land, "Past the hull the player must be able to swim.");
    }

    private void SetSea(float level, int deckTicks)
    {
        _sea.SetTideLevel(level);
        _sea._Process(0);
        for (int tick = 0; tick < deckTicks; tick++) _game.Voyage._Process(Tick);
    }

    private void CheckPlayerWaterline()
    {
        var start = new Vector2(Offshore.X + 12f, Offshore.Z);
        _sea.CenterVoyageGridAt(start);
        _sea.SetSeaState(Vector2.Right);
        _sea.SetAirVelocity(Vector2.Right * AirConditions.GaleSpeed);
        foreach (float seconds in new[] { 31.375f, 32.5f })
        {
            _sea.RestoreVoyageWaveTime(seconds);
            for (int i = 0; i < 12; i++)
            {
                var xz = start + new Vector2(i * 0.27f, i * 0.13f);
                float height = _sea.SampleRenderedHeight(xz);
                var feet = new Vector3(xz.X, height - SurveyWalker.WaterlineAtChest, xz.Y);
                Player.PlaceVoyager(feet, 0f, 0f, Vector3.Zero);
                Require(Mathf.Abs(Player.WaterDepth - SurveyWalker.WaterlineAtChest) < 0.0001f,
                    $"Player feet missed the rendered wave at {xz}, {seconds} s.");
            }
            float eyeDepth = _listener.WaterlineHysteresis + 0.02f;
            Player.Lens.GlobalPosition = new Vector3(start.X, _sea.SampleRenderedHeight(start) - eyeDepth, start.Y);
            _listener._Process(Tick);
            Require(_listener.IsSubmerged && Mathf.Abs(_listener.DepthBelowSurface - eyeDepth) < 0.0001f,
                $"The lens missed the rendered wave at {start}, {seconds} s.");
        }
    }

    private float DeckDifference(Image a, Image b)
    {
        const int Radius = 13;
        var pixel = (Vector2I)_overhead.UnprojectPosition(Offshore + Sole).Round();
        float sum = 0;
        for (int y = pixel.Y - Radius; y <= pixel.Y + Radius; y++)
        for (int x = pixel.X - Radius; x <= pixel.X + Radius; x++)
        {
            Color p = a.GetPixel(x, y), q = b.GetPixel(x, y);
            sum += new Vector3(p.R - q.R, p.G - q.G, p.B - q.B).Length();
        }
        return sum / ((2 * Radius + 1) * (2 * Radius + 1));
    }

    private async Task<Image> Capture(string label = null)
    {
        for (int i = 0; i < 8; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var image = Root.GetTexture().GetImage();
        if (label != null && Array.IndexOf(OS.GetCmdlineUserArgs(), "--capture") >= 0
            && image.SavePng($"res://.godot/deck-flood-{label}.png") != Error.Ok)
            throw new IOException($"Cannot save the deck flood frame {label}.");
        // The next fixture step changes the scene and uploads water data, so run it in the scene loop.
        await ToSignal(this, SignalName.ProcessFrame);
        return image;
    }

    private static void Require(bool condition, string failure)
    {
        if (!condition) throw new InvalidOperationException(failure);
    }
}
