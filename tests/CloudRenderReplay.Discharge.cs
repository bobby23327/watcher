using Godot;
using System;
using System.IO;
using System.Threading.Tasks;

public partial class CloudRenderReplay
{
    private async Task CaptureDischargeLayers()
    {
        var sky = _air.Clouds;
        ConfigureWeather(Shot.WallInterior);
        foreach (var (view, front) in new[] { ("Inside", 3.2f), ("Shelf", -0.65f) })
        {
            sky.SetShaderParameter("cloud_wall_front", new Vector4(0f, 1f, front, 1f));
            _camera.LookAtFromPosition(ShoreEye, ShoreEye + new Vector3(0.06f, 0.32f, -1f), Vector3.Up);
            _camera.ForceUpdateTransform();
            var left = new Vector3(-0.76f, 0.74f, -1.85f);
            var right = new Vector3(0.85f, 0.76f, -1.68f);
            sky.SetShaderParameter("lightning_radius_km", 1.65f);
            sky.SetShaderParameter("storm_flash_sources", new Vector4[] { new(right.X, right.Y, right.Z, 1.65f), default, default, default, default });
            sky.SetShaderParameter("storm_flash_energy", new float[] { 0.85f, 0f, 0f, 0f, 0f });
            await DischargeExposure(view + "-dark", left, false, false);
            await DischargeExposure(view + "-left", left, true, false);
            await DischargeExposure(view + "-deep", left + new Vector3(0.0f, 1.05f, -0.4f), true, false);
            await DischargeExposure(view + "-right", right, true, false);
            await DischargeExposure(view + "-secondary", left, false, true);
            await DischargeExposure(view + "-both", left, true, true);
        }
        await CaptureForegroundShower();
    }

    private async Task CaptureForegroundShower()
    {
        var sky = _air.Clouds;
        var source = new Vector3(-0.15f, 1.80f, -4.10f);
        sky.SetShaderParameter("cloud_wall_front", new Vector4(0f, 1f, -2.9f, 1f));
        sky.SetShaderParameter("lightning_radius_km", 2.1f);
        _camera.LookAtFromPosition(ShoreEye, ShoreEye + new Vector3(0f, 0.40f, -1f), Vector3.Up);
        _camera.ForceUpdateTransform();
        await DischargeExposure("Gap-dark", source, false, false);
        await DischargeExposure("Gap-lit", source, true, false);
        sky.SetShaderParameter("compact_cell", true);
        sky.SetShaderParameter("storm_cell", new Vector4(1.15f, -2.65f, 1f, 17f));
        await DischargeExposure("Foreground-dark", source, false, false);
        await DischargeExposure("Foreground-lit", source, true, false);
    }

    private async Task DischargeExposure(string label, Vector3 source, bool primary, bool secondary)
    {
        var sky = _air.Clouds;
        sky.SetShaderParameter("lightning_cloud_km", source);
        sky.SetShaderParameter("lightning", primary ? 0.85f : 0f);
        sky.SetShaderParameter("storm_flash_count", secondary ? 1 : 0);
        _clouds.Invalidate();
        await WaitFrames(ImageSettleFrames);
        using var frame = ReadLinearImage();
        using var preview = SdrReferenceCapture.EncodeFloatTarget(frame);
        preview.Resize(960, 540, Image.Interpolation.Lanczos);
        if (preview.SavePng(Path.Combine(_output, label + ".png")) != Error.Ok) throw new IOException(label);
        frame.Convert(Image.Format.Rgbaf);
        frame.Resize(480, 270, Image.Interpolation.Trilinear);
        File.WriteAllBytes(Path.Combine(_output, label + ".rgba32f"), frame.GetData());
    }
}
