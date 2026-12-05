using Godot;
using System;
using System.Collections.Generic;

internal sealed class InstrumentAssetCache
{
    private readonly Dictionary<string, PackedScene> _scenes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AudioStream> _audio = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Material> _materials = new(StringComparer.Ordinal);
    private ShaderMaterial _beaconOpticMaterial;
    private ShaderMaterial _beaconHaloMaterial;

    internal PackedScene Scene(string path)
    {
        if (_scenes.TryGetValue(path, out var cached)) return cached;
        var loaded = GD.Load<PackedScene>(path)
            ?? throw new InvalidOperationException($"Missing climate instrument scene '{path}'.");
        _scenes.Add(path, loaded);
        return loaded;
    }

    internal AudioStream Sound(string path)
    {
        if (_audio.TryGetValue(path, out var cached)) return cached;
        var loaded = GD.Load<AudioStream>(path)
            ?? throw new InvalidOperationException($"Missing climate instrument audio '{path}'.");
        _audio.Add(path, loaded);
        return loaded;
    }

    internal Material SurfaceMaterial(string path)
    {
        if (_materials.TryGetValue(path, out var cached)) return cached;
        var loaded = GD.Load<Material>(path)
            ?? throw new InvalidOperationException($"Missing climate instrument material '{path}'.");
        _materials.Add(path, loaded);
        return loaded;
    }

    internal ShaderMaterial BeaconOpticMaterial(string shaderPath)
    {
        if (_beaconOpticMaterial != null) return _beaconOpticMaterial;
        var shader = GD.Load<Shader>(shaderPath)
            ?? throw new InvalidOperationException($"Missing climate instrument shader '{shaderPath}'.");
        _beaconOpticMaterial = new ShaderMaterial { Shader = shader };
        return _beaconOpticMaterial;
    }

    internal ShaderMaterial BeaconHaloMaterial(string shaderPath)
    {
        if (_beaconHaloMaterial != null) return _beaconHaloMaterial;
        var shader = GD.Load<Shader>(shaderPath)
            ?? throw new InvalidOperationException($"Missing climate instrument shader '{shaderPath}'.");
        _beaconHaloMaterial = new ShaderMaterial { Shader = shader, RenderPriority = 2 };
        return _beaconHaloMaterial;
    }

    internal void Clear()
    {
        _scenes.Clear();
        _audio.Clear();
        _materials.Clear();
        _beaconOpticMaterial = null;
        _beaconHaloMaterial = null;
    }
}

internal sealed partial class EvacuationClimateInstrument
{
    private const string PedestalPath = "res://world/island/window_facilities/bench_pedestal.tscn";
    private const string DialControlPath = "res://world/island/window_facilities/dial_hand_control.tscn";
    private const string WindRotorPath = "res://world/instruments/models/wind_rotor.glb";
    private const string HardwareMaterialPath = "res://game/voyage/boat/fitting_hardware.tres";
    private const string BathometerPath = "res://world/quarters/models/Bathometer.glb";
    private const string ValveReceiverPath = "res://world/quarters/models/ValveReceiver.glb";
    private const string HeadphonesPath = "res://world/quarters/models/HydrophoneHeadphones.glb";
    private const string HydrophoneWinchPath = "res://world/harbour/models/hydrophone_winch.gltf";
    private const string DataCanisterPath = "res://game/voyage/instruments/drift_canister.tscn";
    private const string BeaconOpticShaderPath = "res://game/voyage/buoys/buoy_optic.gdshader";
    private const string BeaconSignalShaderPath = "res://game/voyage/buoys/buoy_signal.gdshader";
    private static readonly Vector3 SpitBeaconMastOffset = new(0.42f, 0f, -0.34f);
    private const float SpitBeaconLensCenterY = 2.68f;
    private const float SpitBeaconLensHeight = 0.24f;
    private const float SpitBeaconLensRadius = 0.115f;
    private const float SpitBeaconHaloOpticRadius = 0.26f;
    private const float SpitBeaconHaloCandela = 0.80f;

    private void BuildVisuals(InstrumentAssetCache assets)
    {
        switch (_spec.Kind)
        {
            case ClimateInstrumentKind.WindShearAnemometer: BuildAnemometerPost(assets); break;
            case ClimateInstrumentKind.BarographConsole: BuildBarographConsole(assets); break;
            case ClimateInstrumentKind.CoastalHydrographWinch: BuildHydrographWinch(assets); break;
            default: throw new ArgumentOutOfRangeException(nameof(_spec.Kind), _spec.Kind, null);
        }
    }

    private void BuildAnemometerPost(InstrumentAssetCache assets)
    {
        MountPart(assets.Scene(PedestalPath), "Pedestal", new(0f, 1.28f, 0f), Vector3.Zero, new(1.15f, 1.28f, 1.15f));
        AddChild(new MeshInstance3D
        {
            Name = "AnemometerMast",
            Position = new(0f, 1.56f, -0.06f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Mesh = new CylinderMesh
            {
                TopRadius = 0.028f, BottomRadius = 0.036f, Height = 0.48f, RadialSegments = 12, Rings = 1,
                Material = assets.SurfaceMaterial(HardwareMaterialPath),
            },
        });
        _windRotor = MountPart(assets.Scene(WindRotorPath), "WindRotor", new(0f, 1.80f, -0.06f),
            Vector3.Zero, Vector3.One * 0.62f, stripCollisions: true);
        _dialControl = MountPart(assets.Scene(DialControlPath), "ExtractDial", new(0f, 1.28f, 0.002f),
            Vector3.Zero, Vector3.One) as HandControl;
        if (_dialControl != null) _dialControl.TravelDegrees = 110f;
        _canister = MountPart(assets.Scene(DataCanisterPath), "DataCanister", new(0.155f, 1.22f, 0.01f),
            new(-Mathf.Pi * 0.5f, 0f, 0f), Vector3.One * 1.05f);
    }

    private void BuildBarographConsole(InstrumentAssetCache assets)
    {
        MountPart(assets.Scene(BathometerPath), "Bathometer", new(-0.28f, 0f, -0.04f),
            new(0f, 0.12f, 0f), Vector3.One * 0.92f);
        MountPart(assets.Scene(ValveReceiverPath), "TelemetryReceiver", new(0.34f, 0f, -0.02f),
            new(0f, -0.14f, 0f), Vector3.One * 0.92f);
        MountPart(assets.Scene(HeadphonesPath), "Headphones", new(-0.62f, 0.16f, 0.10f),
            new(0.18f, 0.65f, 0f), Vector3.One * 0.85f);
        _canister = MountPart(assets.Scene(DataCanisterPath), "DataCanister", new(0.03f, 0.11f, 0.15f),
            new(-Mathf.Pi * 0.5f, 0.25f, 0f), Vector3.One * 1.05f);
    }

    private void BuildHydrographWinch(InstrumentAssetCache assets)
    {
        MountPart(assets.Scene(HydrophoneWinchPath), "HydrographWinch", new(0f, -0.02f, 0f),
            Vector3.Zero, Vector3.One * 0.68f);
        _canister = MountPart(assets.Scene(DataCanisterPath), "DataCanister", new(-0.50f, 0.62f, 0.50f),
            new(-Mathf.Pi * 0.5f, 0.2f, 0f), Vector3.One * 1.1f);
        BuildSpitBeaconMast(assets);
    }

    private void BuildSpitBeaconMast(InstrumentAssetCache assets)
    {
        Material steel = assets.SurfaceMaterial(HardwareMaterialPath);
        _beaconOpticMaterial = assets.BeaconOpticMaterial(BeaconOpticShaderPath);
        _beaconHaloMaterial = assets.BeaconHaloMaterial(BeaconSignalShaderPath);
        AddBeaconCylinder("BeaconMast", SpitBeaconMastOffset + Vector3.Up * 1.075f, 0.036f, 0.044f, 2.85f, 12, steel);
        AddBeaconCylinder("BeaconCollar", SpitBeaconMastOffset + Vector3.Up * 2.53f, 0.095f, 0.105f, 0.06f, 12, steel);
        _beaconOptic = AddBeaconCylinder("BeaconLens", SpitBeaconMastOffset + Vector3.Up * SpitBeaconLensCenterY,
            SpitBeaconLensRadius, SpitBeaconLensRadius, SpitBeaconLensHeight, 14, _beaconOpticMaterial);
        _beaconOptic.SetInstanceShaderParameter(OpticGeometry, new Vector4(SpitBeaconLensHeight * 0.5f, 6.0f, 0.37f, 0f));
        _beaconHalo = new MeshInstance3D
        {
            Name = "BeaconHalo",
            Position = SpitBeaconMastOffset + Vector3.Up * SpitBeaconLensCenterY,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            ExtraCullMargin = 4.0f,
            MaterialOverride = _beaconHaloMaterial,
            Mesh = new QuadMesh { Size = new(2f, 2f) },
            Visible = false,
        };
        _beaconHalo.SetInstanceShaderParameter(SingleOpticParams,
            new Vector4(SpitBeaconHaloOpticRadius, SpitBeaconHaloCandela, 0.37f, 0f));
        AddChild(_beaconHalo);
        AddBeaconCylinder("BeaconCap", SpitBeaconMastOffset + Vector3.Up * 2.828f, 0.132f, 0.132f, 0.055f, 12, steel);
    }

    private MeshInstance3D AddBeaconCylinder(string name, Vector3 position, float topRadius, float bottomRadius,
        float height, int radialSegments, Material material)
    {
        var part = new MeshInstance3D
        {
            Name = name,
            Position = position,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = material,
            Mesh = new CylinderMesh
            {
                TopRadius = topRadius, BottomRadius = bottomRadius, Height = height,
                RadialSegments = radialSegments, Rings = 1,
            },
        };
        AddChild(part);
        return part;
    }

    private void BuildIndicatorAndAudio(InstrumentAssetCache assets, ImmersionAudio audio)
    {
        _beacon = new OmniLight3D
        {
            Name = "StatusBeacon", Position = _spec.LightOffset, LightColor = ReadyLightColor,
            LightEnergy = 1.0f, OmniRange = 3.8f, ShadowEnabled = false, OmniAttenuation = 1.25f,
        };
        AddChild(_beacon);
        _extractSound = new AudioStreamPlayer3D
        {
            Name = "ExtractSound", Position = Vector3.Up * _spec.AimHeight,
            Stream = assets.Sound(_spec.ExtractAudioPath), UnitSize = 1.0f, MaxDistance = 12f,
            Bus = audio != null ? audio.NearBus : "Master",
        };
        AddChild(_extractSound);
    }

    private Node3D MountPart(PackedScene scene, string name, Vector3 position, Vector3 rotation, Vector3 scale,
        bool stripCollisions = false)
    {
        var part = scene.Instantiate<Node3D>();
        part.Name = name;
        part.Position = position;
        part.Rotation = rotation;
        part.Scale = scale;
        DisableShadows(part);
        if (stripCollisions) StripCollisions(part);
        AddChild(part);
        return part;
    }

    private static void DisableShadows(Node root)
    {
        if (root is GeometryInstance3D geometry) geometry.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        for (int i = 0; i < root.GetChildCount(); i++) DisableShadows(root.GetChild(i));
    }

    private static void StripCollisions(Node root)
    {
        for (int i = root.GetChildCount() - 1; i >= 0; i--)
        {
            var child = root.GetChild(i);
            if (child is CollisionObject3D) child.Free();
            else StripCollisions(child);
        }
    }
}
