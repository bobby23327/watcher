using Godot;
using System;
using System.Collections.Generic;

internal sealed class FixtureCircuit : IDisposable
{
    private readonly List<(Light3D Lamp, float Energy)> _lights = new();
    private readonly List<(MeshInstance3D Mesh, int Slot, Material Original, BaseMaterial3D Lamp, float Energy)> _bulbs = new();
    private readonly List<(MeshInstance3D Mesh, float Height)> _tips = new();
    private readonly NeedleMotion _needle;
    private readonly StationDetailModel _porchDetail;
    private float _age = 3, _gain, _charge, _power = 1, _renderedPower = 1, _renderedCharge, _flickerTime;
    internal event Action<float> VoltageSagChanged;

    internal FixtureCircuit(WatchStation station)
    {
        var tower = station.GetNode<Node3D>("LighthouseSite/Lighthouse");
        var rooms = station.GetNode<Node3D>("LighthouseSite/Quarters");
        _needle = station.GetNode<NeedleMotion>("Instruments/CalibrationNeedle");
        AddTip(tower.GetNode<Node3D>("LanternRoom/CopperRoof"), 18.61f);
        AddTip(tower.GetNode<Node3D>("IronGallery"), 13.06f);
        AddLight(tower.GetNode<Light3D>("EntryPorch/PorchLamp"));
        AddLight(tower.GetNode<Light3D>("Shaft/StudyWindowLight"));
        AddLight(rooms.GetNode<Light3D>("ServiceRoom/ServiceLampPool"));
        AddLight(rooms.GetNode<Light3D>("WatchRoom/ObservationDesk/LampPool"));
        AddLight(rooms.GetNode<Light3D>("LanternControls/ReflectedGlassLight"));
        AddBulbs(rooms.GetNode<Node3D>("ServiceRoom/InspectionLamp"));
        AddBulbs(rooms.GetNode<Node3D>("WatchRoom/ObservationDesk/DeskLamp"));
        AddBulbs(rooms.GetNode<Node3D>("LanternControls/Bathometer"));
        var porch = tower.GetNode<Node3D>("EntryPorch");
        AddBulbs(porch);
        _porchDetail = porch as StationDetailModel;
        if (_porchDetail != null) _porchDetail.ChildEnteredTree += RegisterPorchBulbs;
    }

    private void RegisterPorchBulbs(Node child)
    {
        if (child is Node3D model && child.Name == StationDetailModel.ModelName) AddBulbs(model);
    }

    private static IEnumerable<MeshInstance3D> Meshes(Node3D root)
    {
        if (root is MeshInstance3D mesh) yield return mesh;
        foreach (var node in root.FindChildren("*", "MeshInstance3D", true, false)) yield return (MeshInstance3D)node;
    }

    private void AddTip(Node3D root, float height)
    {
        foreach (var mesh in Meshes(root)) _tips.Add((mesh, height));
    }

    private void AddLight(Light3D light) => _lights.Add((light, light.LightEnergy));

    private void AddBulbs(Node3D root)
    {
        foreach (var mesh in Meshes(root))
        for (int slot = 0; slot < mesh.Mesh.GetSurfaceCount(); slot++)
        {
            if (mesh.GetActiveMaterial(slot) is not BaseMaterial3D source) continue;
            bool dial = source.ResourceName is "barometer_face" or "geiger_face";
            if (!dial && !source.EmissionEnabled) continue;
            var lamp = (BaseMaterial3D)source.Duplicate();
            if (dial)
            {
                lamp.EmissionEnabled = true;
                lamp.Emission = new Color(0.56f, 0.37f, 0.17f);
                lamp.EmissionTexture = lamp.AlbedoTexture;
                lamp.EmissionEnergyMultiplier = 0.28f;
            }
            float unsaggedEnergy = lamp.EmissionEnergyMultiplier;
            _bulbs.Add((mesh, slot, mesh.GetSurfaceOverrideMaterial(slot), lamp, unsaggedEnergy));
            lamp.EmissionEnergyMultiplier = unsaggedEnergy * _renderedPower;
            mesh.SetSurfaceOverrideMaterial(slot, lamp);
        }
    }

    internal void Discharge(float distance)
    {
        if (distance >= 400) return;
        _gain = 1 - Mathf.SmoothStep(200, 400, distance);
        _age = 0;
    }

    internal void Advance(float seconds, float forecast, float flashGain)
    {
        _age += seconds;
        float hold = Mathf.Lerp(0.3f, 0.7f, _gain);
        float flutter = 0.07f * Mathf.Sin(83 * _age) + 0.06f * Mathf.Sin(127 * _age);
        float power = 1 - (0.87f + flutter) * _gain * (1 - Mathf.SmoothStep(hold * 0.55f, hold + 0.5f, _age));
        SetPower(power, flashGain);
        _flickerTime = (_flickerTime + seconds) % 32;
        float charge = forecast * (0.77f + 0.23f * Mathf.Sin(77 * _flickerTime));
        SetCharge(charge, flashGain);
    }

    private void SetPower(float power, float flashGain)
    {
        float visiblePower = Mathf.Lerp(1f, power, flashGain);
        if (_renderedPower != visiblePower)
        {
            _renderedPower = visiblePower;
            foreach (var light in _lights) light.Lamp.LightEnergy = light.Energy * visiblePower;
            foreach (var bulb in _bulbs) bulb.Lamp.EmissionEnergyMultiplier = bulb.Energy * visiblePower;
        }
        if (_power == power) return;
        _power = power;
        VoltageSagChanged?.Invoke(Mathf.Clamp(1f - power, 0f, 1f));
    }

    private void SetCharge(float charge, float flashGain)
    {
        if (_charge != charge)
        {
            _charge = charge;
            _needle.StormCharge = charge;
        }
        float visibleCharge = charge * flashGain;
        if (_renderedCharge == visibleCharge) return;
        _renderedCharge = visibleCharge;
        foreach (var tip in _tips) tip.Mesh.SetInstanceShaderParameter("corona_tip", new Vector2(visibleCharge, tip.Height));
    }

    public void Dispose()
    {
        if (_porchDetail != null) _porchDetail.ChildEnteredTree -= RegisterPorchBulbs;
        SetPower(1f, 1f);
        SetCharge(0f, 1f);
        foreach (var bulb in _bulbs)
        {
            bulb.Mesh.SetSurfaceOverrideMaterial(bulb.Slot, bulb.Original);
            bulb.Lamp.Dispose();
        }
    }
}
