using Godot;
using System;
using System.Diagnostics;
using System.Threading.Tasks;

public partial class VoyageRouteReplay
{
    private static readonly string[] LaunchCostCandidates =
        ["sun-filter-medium", "shore-spray-half", "far-focus-on", "screen-reflections-off",
         "static-water-occlusion-off", "ambient-occlusion-off", "shadow-grain-off"];

    private void ValidateLaunchCostStudy()
    {
        if (!HasOption("cost-decisions")) return;
        if (!HasOption("native-1440") || !HasOption("squall") || !HasOption("audit") ||
            DisplayServer.GetName() == "headless" || HasOption("limit-60") || HasOption("without-paint") ||
            HasOption("cost-sweep") || HasOption("first-helm") || HasOption("probe") || HasOption("walk") ||
            HasOption("budget-10ms") || HasOption("cloud-wall") || HasOption("night") || HasOption("departure-only") ||
            HasOption("audio-probe") || HasOption("without-buoys"))
            throw new ArgumentException("Compare launch costs with squall native-1440 audit cost-decisions.");
    }

    private async Task RunLaunchCostPairs()
    {
        HoldLaunchCostView();
        await SampleLaunchCost("default_0");
        for (int i = 0; i < LaunchCostCandidates.Length; i++)
        {
            string candidate = LaunchCostCandidates[i];
            var toggle = CostCandidate(candidate);
            toggle(false);
            try
            {
                await SampleLaunchCost(candidate + "_1");
                await SampleLaunchCost(candidate + "_2");
            }
            finally { toggle(true); }
            await SampleLaunchCost($"default_{i + 1}");
        }
    }

    private void HoldLaunchCostView()
    {
        if (_game.Station.Clock.SetRateMultiplier(0d) != Error.Ok)
            throw new InvalidOperationException("Cannot hold the storm phase for the launch cost comparison.");
        var point = new Vector2(-4f, 54f) - Runtime.Origin;
        float height = _game.Station.SeaHeightAt(point);
        Runtime.SetPhysicsProcess(false);
        Boat.Freeze = true;
        Boat.Tie(new(point.X, height, point.Y), Mathf.Pi);
        _game.Player.TakeHelm(Boat.Seat, Mathf.Pi, -0.10f);
        _game.Player.SetPhysicsProcess(false);
    }

    private async Task SampleLaunchCost(string label)
    {
        var water = _game.Station.GetNode<CoastalSubmersion>("Submersion");
        var waterline = water.GetNode<CanvasLayer>("WaterlineView");
        for (int i = 0; i < ProbeWarmupFrames; i++) await NextFrame();
        StartSampling();
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < CostProbeFrames; i++)
        {
            await NextFrame();
            if (water.IsSubmerged || waterline.Visible)
                throw new InvalidOperationException("The fixed launch cost view entered the water.");
            RecordFrame();
        }
        PrintLeg(label, (float)Stopwatch.GetElapsedTime(start).TotalSeconds, "wall-seconds");
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = Root.GetTexture().GetImage();
        var path = ReplayOutputPath($"launch-cost-{label}.png");
        if (image.SavePng(path) != Error.Ok) throw new System.IO.IOException($"Cannot save {path}.");
    }

    private Action<bool> CostCandidate(string candidate)
    {
        var sea = _game.Station.Ocean.Sea;
        var surf = sea.GetNode<Surf>("Surf");
        var air = _game.Station.Ocean.Atmosphere;
        var dof = (CameraAttributesPractical)(_game.Player.Lens.Attributes ?? air.CameraAttributes);
        var quality = RenderQuality.Current(Root, surf, _game.Station.BeaconSignal);
        var water = (ShaderMaterial)sea.MaterialOverride;
        var grain = _game.GetNode<ColorRect>("PaintFinish/ShadowGrain");
        const string occluderCount = "sea_reflection_region_count";
        return candidate switch
        {
            "sun-filter-medium" => CompareCost(quality, quality with { SunShadows = RenderingServer.ShadowQuality.SoftMedium },
                setting => setting.Apply(Root, surf, _game.Station.BeaconSignal)),
            "shore-spray-half" => CompareCost(surf.Resolution, Surf.SprayResolution.Half, value => surf.Resolution = value),
            "far-focus-on" => CompareCost(dof.DofBlurFarEnabled, true, value => dof.DofBlurFarEnabled = value),
            "screen-reflections-off" => CompareCost(air.Environment.SsrEnabled, false, value => air.Environment.SsrEnabled = value),
            "static-water-occlusion-off" => CompareCost(water.GetShaderParameter(occluderCount).AsInt32(), 0,
                value => water.SetShaderParameter(occluderCount, value)),
            "ambient-occlusion-off" => CompareCost(air.Environment.SsaoEnabled, false, value => air.Environment.SsaoEnabled = value),
            "shadow-grain-off" => CompareCost(grain.Visible, false, value => grain.Visible = value),
            _ => throw new ArgumentException($"Unknown launch cost candidate {candidate}."),
        };
    }

    private static Action<bool> CompareCost<T>(T baseline, T variant, Action<T> set) =>
        useDefault => set(useDefault ? baseline : variant);
}
