using Godot;
using System;
using System.Linq;

public partial class IslandVisit : Node3D
{
    internal const OilPaintProfile.Preset DefaultPaintPreset = OilPaintProfile.Preset.ProjectDefault;
    [Export] public Compositor BaseCompositor { get; set; }
    public WatchStation Station { get; private set; }
    public OilPaintProfile PaintProfile { get; } = new();
    internal string PaintProfilePath { get; set; } = "user://oil-paint.cfg";
    internal float ComparisonDivider { get; set; } = 0.5f;
    internal bool ComparingPaint { get; set; }
    internal OilPaintProfile.Preset? PaintPreset { get; set; }
    internal OilPaintEffect Paint { get; private set; }
    private ShaderMaterial _finish;

    public override void _Ready()
    {
        InitializePaintProfile();
        Station = GetNode<WatchStation>("WatchStation");
        _finish = GetNode<ColorRect>("PaintFinish/ShadowGrain").Material as ShaderMaterial
            ?? throw new InvalidOperationException("The visit needs a color grading material.");
        ArgumentNullException.ThrowIfNull(BaseCompositor);
        BaseCompositor = Station.Ocean.WithClouds(BaseCompositor);
        Paint = BaseCompositor.CompositorEffects.OfType<OilPaintEffect>().Single();
        Station.Ocean.BindOffshorePaint(Paint);
        var observer = new StormObserver();
        AddChild(observer);
        observer.Bind(Station, Paint);
        ApplyPaint();
    }

    private void InitializePaintProfile()
    {
        var status = PaintProfile.LoadFrom(PaintProfilePath);
        if (status == Error.FileNotFound)
        {
            PaintProfile.ApplyPreset(DefaultPaintPreset);
            PaintPreset = DefaultPaintPreset;
            return;
        }
        if (status != Error.Ok)
            throw new InvalidOperationException($"Could not load oil paint profile '{PaintProfilePath}': {status}.");
        PaintPreset = null;
    }

    internal void ApplyPaint() => Paint.Apply(PaintProfile, ComparingPaint ? ComparisonDivider : 0);
    internal bool ValueStudy => _finish.GetShaderParameter("value_study").AsBool();
    public void SetValueStudy(bool enabled) => _finish.SetShaderParameter("value_study", enabled);

    public override void _ExitTree() => Paint?.ReleaseOnRenderThread();
}
