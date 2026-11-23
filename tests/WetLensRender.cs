using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class WetLensRender : AsyncSceneTest
{
    private WetLens _lens;
    private CoastalSubmersion _water;
    private Survey _survey;
    private Camera3D _eye;
    private int _crossings;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new InvalidOperationException("Wet lens regression requires Forward+ graphics.");
        Root.Size = new Vector2I(800, 450);
        _survey = GD.Load<PackedScene>("res://survey/island_survey.tscn").Instantiate<Survey>();
        Root.AddChild(_survey);
        _survey.Display.Hide();
        _survey.ProcessMode = Node.ProcessModeEnum.Disabled;
        _eye = _survey.Rig.Camera;
        _eye.Fov = 72.0f;
        _eye.LookAtFromPosition(new Vector3(-15, 2.0f, 48), new Vector3(0, 16, 0));
        _water = _survey.Station.GetNode<CoastalSubmersion>("Submersion");
        _lens = _water.GetNode<WetLens>("WetLens");
        _water.SurfaceCrossed += (_, _) => _crossings++;
        _water._Process(0.016);
        await FreezeCoast();
        using var dry = await Frame();
        CheckCrossings();
        await CheckDrying(dry);
        CheckCameraCut();
        _survey.QueueFree();
        await ToSignal(_survey, Node.SignalName.TreeExited);
        await ToSignal(this, SceneTree.SignalName.ProcessFrame);
        GD.Print("Wet lens render, re-entry and camera-cut regression passed.");
        Quit();
    }

    private async Task FreezeCoast()
    {
        // Freeze the scenery below the lens so moving waves cannot count as refraction.
        using var image = await Frame();
        var plate = new TextureRect { Texture = ImageTexture.CreateFromImage(image), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize };
        _survey.GetNode<CanvasLayer>("PaintFinish").AddChild(plate);
        plate.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
    }

    private void CheckCrossings()
    {
        int before = _crossings;
        _eye.Position += Vector3.Down * 4;
        _water._Process(0.016);
        if (!_water.IsSubmerged || !_lens.Visible)
            throw new InvalidOperationException("Physical entry must start a plunge film.");
        _lens._Process(0.5);
        _water._Process(1.5);
        _eye.Position += Vector3.Up * 4;
        _water._Process(0.016);
        if (_water.IsSubmerged || !_lens.Visible || _crossings != before + 2)
            throw new InvalidOperationException("Physical surfacing must leave a fresh wet lens.");
    }

    private async Task CheckDrying(Image dry)
    {
        if (OS.GetCmdlineUserArgs().Contains("--sequence"))
            await CaptureFlow();
        _lens._Process(0.70);
        using var flowing = await Frame();
        _lens._Process(0.60);
        using var wet = await Frame();
        VerifyFlowAndSightline(dry, flowing, wet);
        await CheckDispersion(dry, wet);
        _lens._Process(3.35);
        using var fading = await Frame();
        _lens._Process(1.0);
        using var clear = await Frame();
        float held = Difference(wet, dry), late = Difference(fading, dry), clearError = Difference(clear, dry);
        GD.Print($"Lens mean RGB difference: held={held:F6}, fading={late:F6}, dry={clearError:F6}");
        if (!(held > 0.0002f && late > 0 && late < held && clearError < 0.00001f && !_lens.Visible))
            throw new InvalidOperationException("Retained drops must refract the scene, fade and fully clear.");
        if (OS.GetCmdlineUserArgs().Contains("--capture"))
            wet.SavePng("res://.godot/wet-lens-held.png");
    }

    private async Task CheckDispersion(Image dry, Image wet)
    {
        var material = (ShaderMaterial)_lens.GetNode<ColorRect>("Film").Material;
        float pixels = (float)material.GetShaderParameter("dispersion_pixels");
        material.SetShaderParameter("dispersion_pixels", 0.0f);
        using var achromatic = await Frame();
        material.SetShaderParameter("dispersion_pixels", pixels);
        float separation = Difference(achromatic, wet);
        if (!(separation > 0 && separation < 0.25f * Difference(wet, dry)))
            throw new InvalidOperationException("Water dispersion must be visible but weaker than refraction.");
    }

    private static void VerifyFlowAndSightline(Image dry, Image earlier, Image later)
    {
        var centre = new Rect2(0.38f, 0.37f, 0.24f, 0.26f);
        var edge = new Rect2(0.01f, 0.05f, 0.28f, 0.90f);
        float central = Difference(later, dry, centre), peripheral = Difference(later, dry, edge);
        float motion = Difference(earlier, later, edge);
        GD.Print($"Lens mean RGB difference: centre={central:F6}, periphery={peripheral:F6}, motion={motion:F6}");
        if (!(central < 0.25f * peripheral && motion > 0.0001f))
            throw new InvalidOperationException("Water must flow at the periphery while the centre remains legible.");
    }

    private async Task CaptureFlow()
    {
        const string folder = "res://.godot/wet-lens-frames";
        if (DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath(folder)) != Error.Ok)
            throw new InvalidOperationException("Cannot create lens preview directory.");
        const int framesPerSecond = 15;
        for (int frame = 0; frame <= framesPerSecond * 6; frame++)
        {
            using var image = await Frame();
            if (image.SavePng($"{folder}/{frame:D3}.png") != Error.Ok)
                throw new InvalidOperationException("Cannot save lens preview frame.");
            if (_lens.Visible)
                _lens._Process(1.0 / framesPerSecond);
        }
        // Restore a freshly surfaced lens for the timed assertions.
        CheckCrossings();
    }

    private void CheckCameraCut()
    {
        int before = _crossings;
        CheckCrossings();
        _eye.Position += Vector3.Down * 4;
        _water._Process(0.016);
        _lens._Process(0.5);
        if (!_water.IsSubmerged || _lens.Visible)
            throw new InvalidOperationException("Re-immersion must wash away the previous retained drops.");
        _survey.Rig.Frame(_survey.GetNode<ObservationPoint>("Viewpoints/Headland"));
        _water._Process(0.016);
        if (_water.IsSubmerged || _lens.Visible || _crossings != before + 3)
            throw new InvalidOperationException("A cut from the reef to land must restore dry optics silently.");
    }

    private async Task<Image> Frame()
    {
        for (int i = 0; i < 3; i++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        return Root.GetTexture().GetImage();
    }

    private static float Difference(Image current, Image dry, Rect2? region = null)
    {
        Rect2 area = region ?? new Rect2(0, 0, 1, 1);
        float sum = 0;
        int samples = 0;
        for (int y = (int)(area.Position.Y * dry.GetHeight()); y < area.End.Y * dry.GetHeight(); y += 2)
        for (int x = (int)(area.Position.X * dry.GetWidth()); x < area.End.X * dry.GetWidth(); x += 2)
        {
            var delta = current.GetPixel(x, y) - dry.GetPixel(x, y);
            sum += Mathf.Abs(delta.R) + Mathf.Abs(delta.G) + Mathf.Abs(delta.B);
            samples++;
        }
        return sum / (3 * samples);
    }
}
