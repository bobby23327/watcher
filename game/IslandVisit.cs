using Godot;
using System;
using System.Linq;

public partial class IslandVisit : Node3D
{
    internal const OilPaintProfile.Preset DefaultPaintPreset = OilPaintProfile.Preset.ProjectDefault;
    internal const string ReleasePaintProfilePath = "res://world/materials/oil_paint/release-default.cfg";
    internal const string UserPaintProfilePath = "user://oil-paint.cfg";
    private const int FullScreenTextureMipChain = -1;
    private const int VoyageScreenTextureMaxMipLevel = 1;
    private static readonly StringName SetScreenTextureMaxMipLevel = new("viewport_set_screen_texture_max_mip_level");
    private static readonly StringName SetTonemapShadowGrain = new("viewport_set_tonemap_shadow_grain");
    [Export] public Compositor BaseCompositor { get; set; }
    public WatchStation Station { get; private set; }
    public OilPaintProfile PaintProfile { get; } = new();
    internal string PaintProfilePath { get; set; } = UserPaintProfilePath;
    internal float ComparisonDivider { get; set; } = 0.5f;
    internal bool ComparingPaint { get; set; }
    internal OilPaintProfile.Preset? PaintPreset { get; set; }
    internal OilPaintEffect Paint { get; private set; }
    private ShaderMaterial _finish;
    private ColorRect _grain;
    private CanvasLayer _finishLayer;
    private WaterlineView _waterline;
    private Window _screenEffectsViewport;
    private bool _screenMipCapEnabled;
    private bool _shadowGrainFused;

    public override void _Ready()
    {
        InitializePaintProfile();
        Station = GetNode<WatchStation>("WatchStation");
        _grain = GetNode<ColorRect>("PaintFinish/ShadowGrain");
        _finish = _grain.Material as ShaderMaterial
            ?? throw new InvalidOperationException("The visit needs a color grading material.");
        ArgumentNullException.ThrowIfNull(BaseCompositor);
        BaseCompositor = Station.Ocean.WithClouds(BaseCompositor);
        Paint = BaseCompositor.CompositorEffects.OfType<OilPaintEffect>().Single();
        Station.Ocean.BindOffshorePaint(Paint);
        var observer = new StormObserver();
        AddChild(observer);
        observer.Bind(Station, Paint);
        ApplyPaint();
        ConfigureNativeScreenEffects();
    }

    private void ConfigureNativeScreenEffects()
    {
        if (GetViewport() is not Window viewport || RenderingServer.GetCurrentRenderingMethod() != "forward_plus" ||
            RenderingServer.GetCurrentRenderingDriverName() != "d3d12")
            return;

        var server = RenderingServer.Singleton;
        _screenEffectsViewport = viewport;
        _screenMipCapEnabled = server.HasMethod(SetScreenTextureMaxMipLevel);
        if (_screenMipCapEnabled)
            server.Call(SetScreenTextureMaxMipLevel, viewport.GetViewportRid(), VoyageScreenTextureMaxMipLevel);
        if (!server.HasMethod(SetTonemapShadowGrain)) return;

        _waterline = Station.GetNode<WaterlineView>("Submersion/WaterlineView");
        _finishLayer = GetNode<CanvasLayer>("PaintFinish");
        RenderingServer.FramePreDraw += UpdateShadowGrainPath;
    }

    private void UpdateShadowGrainPath()
    {
        var viewport = _screenEffectsViewport;
        bool fuse = _grain.Visible && (_finishLayer.Visible || _shadowGrainFused) && !_waterline.Visible && !ValueStudy &&
            viewport.UseHdr2D && !viewport.Disable3D && !viewport.TransparentBg && viewport.Scaling3DScale == 1f &&
            viewport.Msaa2D == Viewport.Msaa.Disabled && viewport.ScreenSpaceAA != Viewport.ScreenSpaceAAEnum.Smaa &&
            viewport.GetCamera3D() != null;
        if (fuse == _shadowGrainFused) return;

        RenderingServer.Singleton.Call(SetTonemapShadowGrain, viewport.GetViewportRid(), fuse);
        // The ablation toggles the item itself, so keep its visibility independent of the rendering path.
        _finishLayer.Visible = !fuse;
        _shadowGrainFused = fuse;
    }

    private void InitializePaintProfile()
    {
        string path = PaintProfilePath;
        var status = PaintProfile.LoadFrom(path);
        if (status == Error.FileNotFound || path == UserPaintProfilePath && status != Error.Ok)
        {
            if (status != Error.FileNotFound)
                GD.PushError($"Could not load oil paint profile '{path}': {status}. Using the default oil paint profile.");
            if (!OS.HasFeature("release"))
            {
                PaintProfile.ApplyPreset(DefaultPaintPreset);
                PaintPreset = DefaultPaintPreset;
                return;
            }
            path = ReleasePaintProfilePath;
            status = PaintProfile.LoadFrom(path);
        }
        if (status != Error.Ok)
            throw new InvalidOperationException($"Could not load oil paint profile '{path}': {status}.");
        PaintPreset = null;
    }

    internal void ApplyPaint() => Paint.Apply(PaintProfile, ComparingPaint ? ComparisonDivider : 0);
    internal bool ValueStudy => _finish.GetShaderParameter("value_study").AsBool();
    public void SetValueStudy(bool enabled) => _finish.SetShaderParameter("value_study", enabled);

    public override void _ExitTree()
    {
        if (_finishLayer != null)
        {
            RenderingServer.FramePreDraw -= UpdateShadowGrainPath;
            if (_shadowGrainFused)
            {
                RenderingServer.Singleton.Call(SetTonemapShadowGrain, _screenEffectsViewport.GetViewportRid(), false);
                _finishLayer.Show();
            }
        }
        if (_screenMipCapEnabled)
            RenderingServer.Singleton.Call(SetScreenTextureMaxMipLevel, _screenEffectsViewport.GetViewportRid(), FullScreenTextureMipChain);
        Paint?.ReleaseOnRenderThread();
    }
}
