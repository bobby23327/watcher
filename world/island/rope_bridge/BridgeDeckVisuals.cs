using Godot;
using System;
using System.Collections.Generic;
using MeshArrays = Godot.Collections.Array;

internal sealed class BridgeDeckVisuals
{
    internal const int BaysPerSection = 4;
    private readonly Section[] _sections;
    private readonly Vector3[] _rest;
    private readonly Vector3 _swayBounds;

    internal BridgeDeckVisuals(Vector3[] rest, Vector3 across)
    {
        _rest = rest;
        _swayBounds = across.Abs() * BridgeAerodynamics.MaxSway
            + Vector3.Up * (BridgeAerodynamics.MaxHeave + BridgeMotion.MaxDepression);
        int count = rest.Length - 1;
        _sections = new Section[(count + BaysPerSection - 1) / BaysPerSection];
        for (int i = 0; i < _sections.Length; i++)
        {
            int first = i * BaysPerSection;
            int bays = Math.Min(BaysPerSection, count - first);
            _sections[i] = new Section(first, bays, (rest[first] + rest[first + bays]) * 0.5f);
        }
    }

    internal void AddBoard(int bay, int plank, Vector3 rest, MeshArrays timber, MeshArrays lashings)
    {
        var section = _sections[bay / BaysPerSection];
        var center = (_rest[bay] + _rest[bay + 1]) * 0.5f;
        section.Append(bay, plank, timber, lashings, center - section.Origin, _swayBounds, rest.Length());
    }

    internal void Build(Node3D root, BridgeJoinery joinery, float width)
    {
        int index = 0;
        foreach (var (mesh, bounds) in Bake(joinery))
            AttachSection(root, index++, mesh, bounds, width);
    }

    internal IEnumerable<(ArrayMesh Mesh, Aabb Bounds)> Bake(BridgeJoinery joinery)
    {
        var wood = (ShaderMaterial)joinery.Wood.Duplicate();
        wood.SetShaderParameter("skinned_grain", true);
        foreach (var section in _sections) yield return section.Bake(wood, joinery.Fittings);
    }

    internal void AttachSection(Node3D root, int index, ArrayMesh mesh, Aabb bounds, float width) =>
        _sections[index].Attach(root, mesh, bounds, width);

    internal void Capture(BridgeDeckBay[] bays, bool reset)
    {
        foreach (var section in _sections) section.Capture(bays, reset);
        if (reset) Present(1f);
    }

    internal void Present(float fraction)
    {
        foreach (var section in _sections) section.Present(fraction);
    }

    private sealed class Section
    {
        private readonly int _firstBay;
        private Skeleton3D _skeleton;
        private readonly Transform3D[] _previous;
        private readonly Transform3D[] _current;
        private readonly Transform3D[] _presented;
        private BridgeDeckMesh _timber = new();
        private BridgeDeckMesh _lashings = new();
        private Aabb _bounds;
        internal Vector3 Origin { get; }

        internal Section(int first, int bays, Vector3 origin)
        {
            _firstBay = first;
            Origin = origin;
            int boards = bays * BridgeJoinery.PlanksPerBay;
            _previous = new Transform3D[boards];
            _current = new Transform3D[boards];
            _presented = new Transform3D[boards];
        }

        internal void Append(int bay, int plank, MeshArrays timber, MeshArrays lashings, Vector3 center,
            Vector3 swayBounds, float boardOffset)
        {
            int bone = (bay - _firstBay) * BridgeJoinery.PlanksPerBay + plank;
            var geometry = _timber.Append(timber, bone).Merge(_lashings.Append(lashings, bone));
            // A bay can bank and pitch as well as translate. Bound any rotation about its center.
            float reach = geometry.Position.Abs().Max(geometry.End.Abs()).Length() + boardOffset + BridgeDeckBay.MaximumBoardDrop;
            var extents = swayBounds + Vector3.One * reach;
            var bounds = new Aabb(center - extents, 2f * extents);
            _bounds = bone == 0 ? bounds : _bounds.Merge(bounds);
        }

        internal (ArrayMesh Mesh, Aabb Bounds) Bake(Material wood, Material fittings)
        {
            var mesh = new ArrayMesh();
            _timber.Commit(mesh, wood, keepGrain: true);
            _lashings.Commit(mesh, fittings, keepGrain: false);
            _timber = _lashings = null;
            return (mesh, _bounds);
        }

        internal void Attach(Node3D root, ArrayMesh mesh, Aabb bounds, float width)
        {
            _skeleton = new Skeleton3D { Name = $"DeckSection{_firstBay:D2}", Position = Origin };
            var skin = new Skin();
            for (int i = 0; i < _current.Length; i++)
            {
                _skeleton.AddBone($"Plank{i:D2}");
                skin.AddBind(i, Transform3D.Identity);
            }
            var deck = new MeshInstance3D
            {
                Name = "Deck", Mesh = mesh, Skeleton = "..", Skin = skin, CustomAabb = bounds
            };
            deck.SetInstanceShaderParameter("deck_half_width", width * 0.5f);
            _skeleton.AddChild(deck);
            root.AddChild(_skeleton);
        }

        internal void Capture(BridgeDeckBay[] bays, bool reset)
        {
            int planks = BridgeJoinery.PlanksPerBay;
            for (int first = 0; first < _current.Length; first += planks)
            {
                var bay = bays[_firstBay + first / planks];
                var frame = bay.Transform;
                for (int board = 0; board < planks; board++)
                {
                    int index = first + board;
                    var pose = frame * bay.BoardPose(board);
                    pose.Origin -= Origin;
                    _previous[index] = reset ? pose : _current[index];
                    _current[index] = pose;
                }
            }
        }

        internal void Present(float fraction)
        {
            for (int i = 0; i < _current.Length; i++)
            {
                var pose = _current[i];
                if (fraction < 1f && _previous[i] != pose) pose = _previous[i].InterpolateWith(pose, fraction);
                if (_presented[i] == pose) continue;
                _skeleton.SetBonePose(i, pose);
                _presented[i] = pose;
            }
        }
    }
}
