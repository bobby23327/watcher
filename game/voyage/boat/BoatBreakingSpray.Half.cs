using Godot;
using System;

public partial class BoatBreakingSpray
{
    public enum SheetResolution { Full, Half }

    private const string CaptureShader = "res://game/voyage/boat/BoatBreakingSprayHalf.gdshader";
    private const float SheetRootV = 0.76f;
    private SheetResolution _resolution;
    private ShoreSprayEmitter _halfSheets;
    private ShaderMaterial _captureMaterial;
    private Mesh _upperGeometry, _rootGeometry;

    [Export]
    public SheetResolution Resolution
    {
        get => _resolution;
        set
        {
            if (!Enum.IsDefined(value)) throw new ArgumentOutOfRangeException(nameof(value));
            if (_resolution == value) return;
            _resolution = value;
            ApplySheetResolution();
        }
    }

    internal Viewport SheetCapture => _halfSheets?.View;

    private void ApplySheetResolution()
    {
        if (_sheets == null) return;
        if (_resolution == SheetResolution.Full)
        {
            _halfSheets?.SetEnabled(false);
            _sheets.RestoreFullGeometry();
        }
        else if (RenderingServer.GetRenderingDevice() != null)
        {
            PrepareHalfSheets();
            _sheets.Partition(_upperGeometry, _rootGeometry);
            _halfSheets.SetEnabled(true);
        }
    }

    private void PrepareHalfSheets()
    {
        if (_halfSheets != null) return;
        var shader = GD.Load<Shader>(CaptureShader)
            ?? throw new InvalidOperationException("The launch sheet capture shader must be imported.");
        _captureMaterial = CreateSheetMaterial(shader);
        _upperGeometry = CreateSheetMesh([SheetOutline[0], SheetOutline[1], SheetOutline[2],
            new(1f, SheetRootV), new(0f, SheetRootV), SheetOutline[7]], SheetRootV * 0.5f);
        _rootGeometry = CreateSheetMesh([new(0f, SheetRootV), new(1f, SheetRootV), SheetOutline[3],
            SheetOutline[4], SheetOutline[5], SheetOutline[6]], (SheetRootV + 1f) * 0.5f);
        _halfSheets = ShoreSprayHalfView.RegisterLaunch(_sheets.Instance, _captureMaterial);
    }

    private void PresentCapturedSheets(float time, Projection hullFromWorld)
    {
        if (_halfSheets?.Enabled != true || !_sheets.Active) return;
        _captureMaterial.SetShaderParameter("spray_clock", time);
        _captureMaterial.SetShaderParameter("launch_hull_from_world", hullFromWorld);
    }

    public override void _ExitTree()
    {
        _halfSheets?.Dispose();
        _halfSheets = null;
    }
}
