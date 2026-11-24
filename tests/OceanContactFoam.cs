using Godot;
using System;
using System.Threading.Tasks;

public partial class OceanContactFoam : AsyncSceneTest
{
    private const float PileRadius = 0.15f;
    private const float MinimumFoamSignal = 0.18f;
    private const int MinContactPixels = 8;
    private static readonly Vector2I FrameSize = new(512, 320);
    private readonly Node3D _piles = new();
    private readonly Camera3D _camera = new();
    private readonly MeshInstance3D _water = new();

    // Green marks water whose visible opaque surface is too far away to support any contact foam.
    private const string ProbeShader = """
        shader_type spatial;
        render_mode unshaded, cull_disabled, fog_disabled;
        #include "res://world/weather/contact_foam.gdshaderinc"
        varying vec3 world_position;
        void vertex() {
            world_position = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
        }
        void fragment() {
            WaterContact contact = sample_water_contact(SCREEN_UV, VERTEX, world_position,
                    vec3(0, 1, 0), INV_PROJECTION_MATRIX, VIEW_MATRIX);
            vec2 foam = contact_foam_weights(contact, world_position.xz, vec2(0.0), 2.0, 0.75, 0.55, 0.65, 0.60);
            ALBEDO = vec3(foam.x, step(1.0, contact.water_path_m), 0.0);
            ALPHA = 1.0;
        }
        """;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new InvalidOperationException("The contact foam regression requires a graphics device.");

        Root.Size = FrameSize;
        Root.Msaa3D = Viewport.Msaa.Disabled;
        Root.AddChild(_piles);
        Root.AddChild(_water);
        Root.AddChild(_camera);
        _water.Mesh = new PlaneMesh { Size = new Vector2(80, 80) };
        _water.MaterialOverride = new ShaderMaterial { Shader = new Shader { Code = ProbeShader } };
        _camera.Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = Colors.Black };
        AddPile(new Vector3(-0.85f, 0, 0.30f));
        AddPile(new Vector3(0.05f, 0, -0.60f));
        AddPile(new Vector3(0.85f, 0, 0.45f));
        await CheckView(new Vector3(2.5f, 3.8f, 4.4f), 0.0f);
        await CheckView(new Vector3(-1.6f, 5.2f, 2.4f), 0.35f);
        _piles.Hide();
        await CheckView(new Vector3(2.5f, 3.8f, 4.4f), 0.0f);
        GD.Print("Jetty contact foam regression passed.");
        Quit();
    }

    private void AddPile(Vector3 position)
    {
        _piles.AddChild(new MeshInstance3D
        {
            Position = position,
            Mesh = new CylinderMesh { TopRadius = PileRadius, BottomRadius = PileRadius, Height = 3.6f },
            MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = Colors.Black }
        });
    }

    private async Task CheckView(Vector3 eye, float tide)
    {
        _water.Position = Vector3.Up * tide;
        _camera.LookAtFromPosition(eye, _water.Position);
        for (int frame = 0; frame < 4; frame++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = Root.GetTexture().GetImage();
        int contact = 0, detached = 0;
        for (int y = 0; y < image.GetHeight(); y++)
        for (int x = 0; x < image.GetWidth(); x++)
        {
            var pixel = image.GetPixel(x, y);
            if (pixel.R <= MinimumFoamSignal) continue;
            if (pixel.G > 0.5f) detached++;
            else contact++;
        }
        GD.Print($"Tide={tide}, piles={_piles.Visible}, contact={contact}, detached={detached}");
        if (detached != 0 || (_piles.Visible ? contact < MinContactPixels : contact != 0))
            throw new InvalidOperationException("Foam must stay at the visible pile waterline.");
    }
}
