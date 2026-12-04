using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using Watcher.Domain.Bridges;

[Tool]
public partial class BridgeBakedDeck : Resource
{
    private const int Planks = BridgeJoinery.PlanksPerBay;
    private const int PointsPerShoreCord = 3;

    [Export] private float _width;
    [Export] private Vector3 _mainAnchor;
    [Export] private Vector3 _outerAnchor;
    [Export] private float[] _bayLengths = [];
    [Export] private int[] _wornBoards = [];
    [Export] private Vector3[] _boardRest = [];
    [Export] private Vector2[] _boardResponse = [];
    [Export] private Godot.Collections.Array<ArrayMesh> _meshes = [];
    [Export] private Godot.Collections.Array<Aabb> _bounds = [];
    [Export] private PackedScene _mainMooring;
    [Export] private PackedScene _outerMooring;
    [Export] private ArrayMesh _hitch;
    [Export] private Vector3[] _shoreCordPoints = [];
    [Export] private float[] _shoreCordRadii = [];

    internal int SectionCount => _meshes.Count;
    internal ArrayMesh Hitch => _hitch;

    internal static BridgeBakedDeck Bake(CoastalRopeBridge bridge, Vector3[] rest, BridgeMotion motion, BridgeCondition condition)
    {
        int bays = rest.Length - 1;
        var deck = new BridgeBakedDeck
        {
            _width = bridge.ClearWidth,
            _mainAnchor = bridge.MainAnchor,
            _outerAnchor = bridge.OuterAnchor,
            _bayLengths = new float[bays],
            _boardRest = new Vector3[bays * Planks],
            _boardResponse = new Vector2[bays * Planks],
        };
        using var joinery = new BridgeJoinery();
        var visuals = new BridgeDeckVisuals(rest, motion.Across);
        var worn = new List<int>();
        for (int bay = 0; bay < bays; bay++)
            deck.BakeBay(bridge, bay, rest[bay].DistanceTo(rest[bay + 1]), condition, joinery, visuals, worn);
        deck._wornBoards = worn.ToArray();
        foreach (var (mesh, bounds) in visuals.Bake(joinery))
        {
            deck._meshes.Add(mesh);
            deck._bounds.Add(bounds);
        }
        deck.BakeMoorings(joinery, motion);
        deck._hitch = joinery.MakeHitch();
        return deck;
    }

    private void BakeMoorings(BridgeJoinery joinery, BridgeMotion motion)
    {
        float length = motion.HorizontalLength / _bayLengths.Length;
        var cords = new List<BridgeRigVisuals.ShoreCord>();
        _mainMooring = BakeMooring(joinery, _mainAnchor, motion.Horizontal, motion.Across, length, "MainMooring", cords);
        _outerMooring = BakeMooring(joinery, _outerAnchor, -motion.Horizontal, motion.Across, length, "OuterMooring", cords);
        _shoreCordPoints = new Vector3[cords.Count * PointsPerShoreCord];
        _shoreCordRadii = new float[cords.Count];
        for (int i = 0; i < cords.Count; i++)
        {
            var cord = cords[i];
            int start = i * PointsPerShoreCord;
            (_shoreCordPoints[start], _shoreCordPoints[start + 1], _shoreCordPoints[start + 2]) = (cord.Start, cord.End, cord.Bow);
            _shoreCordRadii[i] = cord.Radius;
        }
    }

    private PackedScene BakeMooring(BridgeJoinery joinery, Vector3 anchor, Vector3 travel, Vector3 across, float length,
        string name, List<BridgeRigVisuals.ShoreCord> cords)
    {
        var mooring = joinery.BuildLanding(anchor, travel, across, _width, length, cords);
        mooring.Name = name;
        foreach (Node part in mooring.GetChildren()) part.Owner = mooring;
        var scene = new PackedScene();
        var result = scene.Pack(mooring);
        mooring.Free();
        if (result != Error.Ok) throw new InvalidDataException($"Cannot bake bridge mooring {name}: {result}.");
        return scene;
    }

    private void BakeBay(CoastalRopeBridge bridge, int bay, float length, BridgeCondition condition,
        BridgeJoinery joinery, BridgeDeckVisuals visuals, List<int> worn)
    {
        _bayLengths[bay] = length;
        var source = joinery.BuildBay(bridge, bay, length, _width, Suspended(bay), condition, visuals);
        for (int plank = 0; plank < Planks; plank++)
        {
            int index = BoardIndex(bay, plank);
            (_boardRest[index], _boardResponse[index]) = source.BoardSetup(plank);
            if (condition.IsWorn(new(bay, plank))) worn.Add(index);
        }
        source.Free();
    }

    internal void ValidateLayout(Vector3[] rest, CoastalRopeBridge bridge, BridgeCondition condition)
    {
        int bays = rest.Length - 1;
        const int sectionSize = BridgeDeckVisuals.BaysPerSection;
        int sections = (bays + sectionSize - 1) / sectionSize;
        if (_width != bridge.ClearWidth || _mainAnchor != bridge.MainAnchor || _outerAnchor != bridge.OuterAnchor ||
            _bayLengths.Length != bays || _boardRest.Length != bays * Planks ||
            _boardResponse.Length != bays * Planks || _meshes.Count != sections || _bounds.Count != sections)
            throw new InvalidDataException($"Baked bridge deck {ResourcePath} does not match its authored dimensions.");
        for (int bay = 0; bay < bays; bay++)
        {
            if (!Mathf.IsEqualApprox(_bayLengths[bay], rest[bay].DistanceTo(rest[bay + 1])))
                throw new InvalidDataException($"Baked bridge deck {ResourcePath} has an outdated span at bay {bay}.");
            ValidateBoards(bay, condition);
        }
        for (int section = 0; section < sections; section++)
            if (_meshes[section]?.GetSurfaceCount() != 2 || !_bounds[section].HasVolume())
                throw new InvalidDataException($"Baked bridge deck {ResourcePath} has invalid geometry at section {section}.");
        if (_mainMooring == null || _outerMooring == null || _hitch == null || _shoreCordRadii.Length == 0 ||
            _shoreCordPoints.Length != _shoreCordRadii.Length * PointsPerShoreCord)
            throw new InvalidDataException($"Baked bridge deck {ResourcePath} is missing its shore fittings.");
    }

    private void ValidateBoards(int bay, BridgeCondition condition)
    {
        for (int plank = 0; plank < Planks; plank++)
        {
            int index = BoardIndex(bay, plank);
            bool bakedWear = Array.BinarySearch(_wornBoards, index) >= 0;
            if (bakedWear != condition.IsWorn(new(bay, plank)))
                throw new InvalidDataException($"Baked bridge deck {ResourcePath} has outdated plank wear at {bay}/{plank}.");
            if (!_boardRest[index].IsFinite() || !_boardResponse[index].IsFinite())
                throw new InvalidDataException($"Baked bridge deck {ResourcePath} has invalid board data at {bay}/{plank}.");
        }
    }

    internal BridgeDeckBay InstantiateBay(CoastalRopeBridge bridge, int index)
    {
        var bay = new BridgeDeckBay { Name = $"DeckBay{index:D2}" };
        bay.Configure(bridge, _bayLengths[index], _width, Suspended(index));
        for (int plank = 0; plank < Planks; plank++)
        {
            int board = BoardIndex(index, plank);
            var response = _boardResponse[board];
            bay.AddBoard(plank, _boardRest[board], response.X, response.Y, null);
        }
        return bay;
    }

    internal (ArrayMesh Mesh, Aabb Bounds) ReadSection(int index) => (_meshes[index], _bounds[index]);

    internal StaticBody3D InstantiateMainMooring() => _mainMooring.Instantiate<StaticBody3D>();

    internal StaticBody3D InstantiateOuterMooring() => _outerMooring.Instantiate<StaticBody3D>();

    internal List<BridgeRigVisuals.ShoreCord> ReadShoreCords()
    {
        var cords = new List<BridgeRigVisuals.ShoreCord>(_shoreCordRadii.Length);
        for (int i = 0; i < _shoreCordRadii.Length; i++)
        {
            int point = i * PointsPerShoreCord;
            cords.Add(new(_shoreCordPoints[point], _shoreCordPoints[point + 1], _shoreCordPoints[point + 2], _shoreCordRadii[i]));
        }
        return cords;
    }

    private bool Suspended(int bay) => bay > 0 && bay < _bayLengths.Length - 1;

    private static int BoardIndex(int bay, int plank) => bay * Planks + plank;
}
