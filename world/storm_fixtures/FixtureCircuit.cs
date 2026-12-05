using Godot;
using System;
using System.Collections.Generic;
using Watcher.Domain.Stations;

internal sealed class FixtureCircuit : IDisposable
{
    private const float FlickerPeriodSeconds = 32f;
    private readonly List<(Light3D Lamp, float Energy, bool RespondsToLightning, TowerLightTier Tier)> _lights = new();
    private readonly List<(MeshInstance3D Mesh, int Slot, Material Original, BaseMaterial3D Lamp, float Energy, TowerLightTier Tier)> _bulbs = new();
    private readonly List<(MeshInstance3D Mesh, float Height)> _tips = new();
    private readonly NeedleMotion _needle;
    private readonly StationDetailModel _porchDetail;
    private float _age = 3, _gain, _charge, _renderedCharge, _flickerTime;
    private float _lightningPower = 1f, _flashGain = 1f, _voltage = 1f;
    private float _gridBasePower = 1f, _overloadJitter, _renderedGridPower = 1f, _renderedLampPower = 1f;
    private TowerWakeSample _wake = TowerWakeSample.Steady;
    private TowerWakeSample _renderedWake = TowerWakeSample.Steady;
    internal event Action<float> VoltageSagChanged;

    internal FixtureCircuit(WatchStation station)
    {
        var tower = station.GetNode<Node3D>("LighthouseSite/Lighthouse");
        var rooms = station.GetNode<Node3D>("LighthouseSite/Quarters");
        _needle = station.GetNode<NeedleMotion>("Instruments/CalibrationNeedle");
        AddTip(tower.GetNode<Node3D>("LanternRoom/CopperRoof"), 18.61f);
        AddTip(tower.GetNode<Node3D>("IronGallery"), 13.06f);
        AddLight(tower.GetNode<Light3D>("EntryPorch/PorchLamp"), TowerLightTier.PorchAndBase);
        AddLight(tower.GetNode<Light3D>("Shaft/StudyWindowLight"), TowerLightTier.WatchFloor);
        AddLight(rooms.GetNode<Light3D>("ServiceRoom/ServiceLampPool"), TowerLightTier.PorchAndBase);
        AddLight(rooms.GetNode<Light3D>("WatchRoom/ObservationDesk/LampPool"), TowerLightTier.WatchFloor);
        AddLight(rooms.GetNode<Light3D>("LanternControls/ReflectedGlassLight"), TowerLightTier.LanternDeck);
        AddLight(rooms.GetNode<Light3D>("ServiceRoom/AirlockAmbient"), TowerLightTier.PorchAndBase, respondsToLightning: false);
        AddLight(rooms.GetNode<Light3D>("WatchRoom/WatchRoomBounce"), TowerLightTier.WatchFloor, respondsToLightning: false);
        AddLight(rooms.GetNode<Light3D>("WatchRoom/HearthLight"), TowerLightTier.WatchFloor, respondsToLightning: false);
        AddBulbs(rooms.GetNode<Node3D>("ServiceRoom/InspectionLamp"), TowerLightTier.PorchAndBase);
        AddBulbs(rooms.GetNode<Node3D>("WatchRoom/ObservationDesk/DeskLamp"), TowerLightTier.WatchFloor);
        AddBulbs(rooms.GetNode<Node3D>("LanternControls/Bathometer"), TowerLightTier.LanternDeck);
        var porch = tower.GetNode<Node3D>("EntryPorch");
        AddBulbs(porch, TowerLightTier.PorchAndBase);
        _porchDetail = porch as StationDetailModel;
        if (_porchDetail != null) _porchDetail.ChildEnteredTree += RegisterPorchBulbs;
    }

    private void RegisterPorchBulbs(Node child)
    {
        if (child is Node3D model && child.Name == StationDetailModel.ModelName) AddBulbs(model, TowerLightTier.PorchAndBase);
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

    private void AddLight(Light3D light, TowerLightTier tier, bool respondsToLightning = true) =>
        _lights.Add((light, light.LightEnergy, respondsToLightning, tier));

    private void AddBulbs(Node3D root, TowerLightTier tier)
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
            _bulbs.Add((mesh, slot, mesh.GetSurfaceOverrideMaterial(slot), lamp, unsaggedEnergy, tier));
            lamp.EmissionEnergyMultiplier = unsaggedEnergy * _renderedLampPower * _renderedWake.LightGain(tier);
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
        _flashGain = flashGain;
        float hold = Mathf.Lerp(0.3f, 0.7f, _gain);
        float flutter = 0.07f * Mathf.Sin(83 * _age) + 0.06f * Mathf.Sin(127 * _age);
        _lightningPower = 1 - (0.87f + flutter) * _gain * (1 - Mathf.SmoothStep(hold * 0.55f, hold + 0.5f, _age));
        _flickerTime = (_flickerTime + seconds) % FlickerPeriodSeconds;
        PublishPower();
        float charge = forecast * (0.77f + 0.23f * Mathf.Sin(77 * _flickerTime));
        SetCharge(charge, flashGain);
    }

    internal static void ValidateGridPower(float basePower, float overloadJitter)
    {
        if (!float.IsFinite(basePower) || basePower is < 0f or > 1f)
            throw new ArgumentOutOfRangeException(nameof(basePower));
        if (!float.IsFinite(overloadJitter) || overloadJitter is < 0f or > 1f)
            throw new ArgumentOutOfRangeException(nameof(overloadJitter));
    }

    internal void SetGridPower(float basePower, float overloadJitter)
    {
        ValidateGridPower(basePower, overloadJitter);
        if (_gridBasePower == basePower && _overloadJitter == overloadJitter) return;
        (_gridBasePower, _overloadJitter) = (basePower, overloadJitter);
        PublishPower();
    }

    internal void SetWakeSample(TowerWakeSample sample)
    {
        if (_wake == sample) return;
        _wake = sample;
        PublishPower();
    }

    private float OverloadPower()
    {
        // Whole-Hz harmonics keep the pulse continuous at the flicker clock's wrap.
        float phase = _flickerTime * Mathf.Tau;
        const int MainHz = 17, BeatHz = 11, FlutterHz = 7;
        float pulse = 0.57f * Mathf.Cos(MainHz * phase) + 0.28f * Mathf.Cos(BeatHz * phase) +
            0.15f * Mathf.Cos(FlutterHz * phase);
        return 0.5f + 0.5f * pulse;
    }

    private void PublishPower()
    {
        float grid = _overloadJitter == 0f ? _gridBasePower : Mathf.Lerp(_gridBasePower, OverloadPower(), _overloadJitter);
        float visibleGrid = Mathf.Lerp(_gridBasePower, grid, _flashGain);
        float visibleLamps = visibleGrid * Mathf.Lerp(1f, _lightningPower, _flashGain);
        SetPower(grid * _lightningPower, visibleGrid, visibleLamps);
    }

    private void SetPower(float voltage, float gridPower, float lampPower)
    {
        bool gridChanged = _renderedGridPower != gridPower, lampsChanged = _renderedLampPower != lampPower;
        bool wakeChanged = _renderedWake != _wake;
        if (gridChanged || lampsChanged || wakeChanged)
        {
            (_renderedGridPower, _renderedLampPower, _renderedWake) = (gridPower, lampPower, _wake);
            foreach (var light in _lights)
            {
                if (wakeChanged || (light.RespondsToLightning ? lampsChanged : gridChanged))
                {
                    float tierGain = _wake.LightGain(light.Tier);
                    light.Lamp.LightEnergy = light.Energy * (light.RespondsToLightning ? lampPower : gridPower) * tierGain;
                }
            }
            if (lampsChanged || wakeChanged)
                foreach (var bulb in _bulbs)
                    bulb.Lamp.EmissionEnergyMultiplier = bulb.Energy * lampPower * _wake.LightGain(bulb.Tier);
        }
        if (_voltage == voltage) return;
        _voltage = voltage;
        VoltageSagChanged?.Invoke(Mathf.Clamp(1f - voltage, 0f, 1f));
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
        _wake = TowerWakeSample.Steady;
        SetPower(1f, 1f, 1f);
        SetCharge(0f, 1f);
        foreach (var bulb in _bulbs)
        {
            bulb.Mesh.SetSurfaceOverrideMaterial(bulb.Slot, bulb.Original);
            bulb.Lamp.Dispose();
        }
    }
}
