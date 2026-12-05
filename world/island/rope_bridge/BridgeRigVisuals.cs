using Godot;
using System;
using Watcher.Domain.Bridges;
using System.Collections.Generic;

internal sealed class BridgeRigVisuals
{
    internal enum Cord { Carrier, Hand, Lower, Hanger, Diagonal, FreeEnd, Fray, Shore }
    internal readonly record struct ShoreCord(Vector3 Start, Vector3 End, Vector3 Bow, float Radius);
    private const float NearRange = 30f;
    private const float FarRange = 80f;
    private const int FrayStrands = 5;
    private static readonly StringName Airflow = "bridge_airflow";
    private static readonly StringName Phase = "bridge_phase";
    private static readonly StringName StateUniform = "bridge_state";
    private static readonly StringName OriginUniform = "bridge_origin";
    private static readonly StringName RunUniform = "bridge_run";
    private static readonly StringName SideUniform = "bridge_side";
    private static readonly StringName BaysUniform = "bridge_bays";
    private static readonly StringName WidthUniform = "bridge_width";
    private static readonly StringName FittingsUniform = "bridge_fittings";
    private static readonly StringName ShoreUniform = "shore_cords";
    private static readonly StringName RopeDetail = "rope_detail";
    private static readonly StringName RibbonDetail = "ribbon_detail";
    private static readonly Shader Hemp = GD.Load<Shader>("res://world/island/rope_bridge/hemp.gdshader");
    private static readonly Shader Hitch = GD.Load<Shader>("res://world/island/rope_bridge/bridge_hitch.gdshader");
    private static readonly Shader Ribbon = GD.Load<Shader>("res://world/island/rope_bridge/bridge_ribbon.gdshader");
    private readonly List<ShaderMaterial> _windMaterials = new();
    private readonly Node3D _root;
    private readonly DeformationTexture _state;
    private readonly Vector3 _start;
    private readonly Vector3 _run;
    private readonly Vector3 _across;
    private readonly int _bays;
    private readonly float _width;
    private readonly Aabb _bounds;
    private float _lastPhase;
    private DeformationTexture _shoreCords;

    internal Vector3 Origin { get; }

    internal BridgeRigVisuals(Node3D root, DeformationTexture state, Vector3[] rest, Vector3 across, float width)
    {
        _root = root;
        _state = state;
        _start = rest[0];
        _run = rest[^1] - _start;
        _across = across;
        _bays = rest.Length - 1;
        _width = width;
        Origin = _start + _run * 0.5f;
        Aabb bounds = new(rest[0] - Origin, Vector3.Zero);
        foreach (var point in rest) bounds = bounds.Expand(point - Origin);
        const float windAndRigClearance = 2.8f;
        _bounds = bounds.Grow(width * 0.5f + windAndRigClearance);
    }

    internal IEnumerable<Action> Build(BridgeCondition condition, ArrayMesh hitch, List<ShoreCord> shore)
    {
        var deck = BindCords(condition);
        BindShoreCords(deck, shore);
        var near = new List<Color>(deck);
        BindTails(near, condition.Breaks.Count, Cord.Fray, FrayStrands);
        var cables = deck.FindAll(binding => (Cord)binding.B == Cord.Carrier);
        yield return () => Batch("RigNear", Tube(10, 6), Material(Hemp, RopeDetail, true), near, 0f, NearRange);
        yield return () => Batch("RigMiddle", Tube(5, 2), Material(Hemp, RopeDetail, false), deck, NearRange, FarRange);
        yield return () => Batch("MainCablesFar", Tube(4, 1), Material(Hemp, RopeDetail, false), cables, FarRange, 0f);
        yield return () => Batch("CloveHitches", hitch, Material(Hitch), BindHitches(), 0f, NearRange);
        var strips = BindRibbons(condition);
        yield return () => Batch("CanvasNear", Strip(20), Material(Ribbon, RibbonDetail, true), strips, 0f, NearRange);
        yield return () => Batch("CanvasMiddle", Strip(7), Material(Ribbon, RibbonDetail, false), strips, NearRange, FarRange);
    }

    private void BindShoreCords(List<Color> bindings, List<ShoreCord> shore)
    {
        _shoreCords = new DeformationTexture(shore.Count, 3);
        for (int i = 0; i < shore.Count; i++)
        {
            var cord = shore[i];
            _shoreCords.Write(i, 0, cord.Start - Origin);
            _shoreCords.Write(i, 1, cord.End - Origin);
            _shoreCords.Write(i, 2, cord.Bow, cord.Radius);
            bindings.Add(new Color(i, 0f, (float)Cord.Shore));
        }
        _shoreCords.Upload();
    }

    private List<Color> BindCords(BridgeCondition condition)
    {
        var cords = new List<Color>();
        for (int bay = 0; bay < _bays; bay++)
            for (int side = 0; side < 2; side++) BindSpan(cords, bay, side, condition.TryGetBreak(new(bay, (HandrailSide)side), out _));
        BindTails(cords, condition.Breaks.Count, Cord.FreeEnd, BridgeFreeEnd.Nodes - 1);
        return cords;
    }

    private static void BindTails(List<Color> bindings, int breaks, Cord kind, int segments)
    {
        for (int index = 0; index < breaks; index++)
        for (int end = 0; end < 2; end++)
        for (int i = 0; i < segments; i++) bindings.Add(new Color(index, end, (float)kind, i));
    }

    private static void BindSpan(List<Color> cords, int bay, int side, bool torn)
    {
        cords.Add(new Color(bay, side, (float)Cord.Carrier));
        cords.Add(new Color(bay, side, (float)Cord.Hanger));
        if (torn) return;
        cords.Add(new Color(bay, side, (float)Cord.Hand));
        if (bay % 3 != 1) cords.Add(new Color(bay, side, (float)Cord.Lower));
        if (bay % 2 == side) cords.Add(new Color(bay, side, (float)Cord.Diagonal));
    }

    private List<Color> BindHitches()
    {
        var hitches = new List<Color>(_bays * 2);
        for (int bay = 0; bay < _bays; bay++)
            for (int side = -1; side <= 1; side += 2) hitches.Add(new Color(bay, side, 0f));
        return hitches;
    }

    private List<Color> BindRibbons(BridgeCondition condition)
    {
        var strips = new List<Color>();
        const float junctionHeightOffset = 0.015f;
        float edge = _width * 0.5f + BridgeRopes.HandrailOutset + junctionHeightOffset;
        strips.Add(new Color(0f, -edge, 0.68f, 0.18f));
        strips.Add(new Color(1f, edge, 0.74f, 0.34f));
        foreach (var span in condition.Breaks)
        {
            float offset = span.Side == HandrailSide.Right ? edge : -edge;
            strips.Add(new Color((float)span.Bay / _bays, offset, 0.46f, 0.65f));
            strips.Add(new Color((float)(span.Bay + 1) / _bays, offset, 0.54f, 0.48f));
        }
        strips.Add(new Color((float)(_bays / 3) / _bays, -edge, 0.44f, 0.30f));
        strips.Add(new Color((float)(_bays * 3 / 4) / _bays, -edge, 0.64f, 0.88f));
        return strips;
    }

    private ShaderMaterial Material(Shader shader, StringName detail = null, bool close = false)
    {
        var material = new ShaderMaterial { Shader = shader };
        material.SetShaderParameter(StateUniform, _state.Texture);
        material.SetShaderParameter(OriginUniform, _start - Origin);
        material.SetShaderParameter(RunUniform, _run);
        material.SetShaderParameter(SideUniform, _across);
        material.SetShaderParameter(BaysUniform, _bays);
        material.SetShaderParameter(WidthUniform, _width);
        material.SetShaderParameter(FittingsUniform, new Vector4(BridgeJoinery.DeckRopeOffset,
            BridgeRopes.CarrierDepth, BridgeRopes.HandrailOutset, BridgeRopes.HandHeight));
        if (detail != null) material.SetShaderParameter(detail, close);
        if (shader == Hemp) material.SetShaderParameter(ShoreUniform, _shoreCords.Texture);
        if (shader == Ribbon || shader == Hemp) _windMaterials.Add(material);
        return material;
    }

    internal void Wind(Vector3 velocity, float phase)
    {
        if (phase == _lastPhase) return;
        _lastPhase = phase;
        foreach (var material in _windMaterials)
        {
            material.SetShaderParameter(Airflow, velocity);
            material.SetShaderParameter(Phase, phase);
        }
    }

    private void Batch(string name, Mesh mesh, Material material, List<Color> bindings, float begin, float end)
    {
        var batch = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true,
            Mesh = mesh, InstanceCount = bindings.Count, CustomAabb = _bounds
        };
        for (int i = 0; i < bindings.Count; i++)
        {
            batch.SetInstanceTransform(i, Transform3D.Identity);
            batch.SetInstanceCustomData(i, bindings[i]);
        }
        _root.AddChild(new MultiMeshInstance3D
        {
            Name = name, Position = Origin, Multimesh = batch, MaterialOverride = material,
            VisibilityRangeBegin = begin, VisibilityRangeEnd = end
        });
    }

    private static CylinderMesh Tube(int sides, int subdivisions) => new()
    {
        TopRadius = 1f, BottomRadius = 1f, Height = 1f, RadialSegments = sides, Rings = subdivisions,
        CapTop = false, CapBottom = false
    };

    private static PlaneMesh Strip(int divisions) => new()
    {
        Size = Vector2.One, Orientation = PlaneMesh.OrientationEnum.Z, SubdivideDepth = divisions
    };
}
