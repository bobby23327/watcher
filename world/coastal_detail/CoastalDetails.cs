using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

[Tool]
public partial class CoastalDetails : Node3D
{
    private const float PileWaterInterval = 0.65f, ContactReach = 0.72f;
    private const uint GeneratorRevision = 4;
    private const uint RegionalClearanceRevision = 1;
    private const string BakeFolder = "res://world/coastal_detail/baked";
    [Export] public int DetailSeed { get; set; } = 16417;
    [Export(PropertyHint.Range, "-3,3,0.05,suffix:m")] public float MeanTideHeight { get; set; }
    [ExportToolButton("Rebuild coastal details")] public Callable RebuildButton => Callable.From(Rebuild);
    [ExportToolButton("Bake coastal details")] public Callable BakeButton => Callable.From(Bake);
    private readonly Dictionary<ulong, CoastPart> _parts = new();
    private readonly Dictionary<ulong, DetailSource> _sources = new();
    private readonly HashSet<ulong> _dirtySources = new();
    private readonly HashSet<ulong> _removedSources = new();
    private CoastPalette _palette;
    private CoastalBakeIndex _bakeIndex;
    private double _elapsed;
    private int? _previousSeed;
    private float? _previousTide;
    public int RebuiltParts { get; private set; }
    public int LoadedBakes { get; private set; }

    public override void _Ready()
    {
        _palette ??= new();
        _bakeIndex ??= new();
        GetTree().NodeAdded += OnNodeAdded;
        GetTree().NodeRemoved += OnNodeRemoved;
        SetNotifyTransform(true);
        DiscoverSources();
        if (GetParent() is not WatchStation { StreamsRegions: true }) Synchronize(false);
    }

    public override void _Process(double delta)
    {
        if (!IsVisibleInTree() || GetParent() is WatchStation { CanStreamDistantVoyage: false }) return;
        if (_dirtySources.Count > 0 || _removedSources.Count > 0 || DetailSeed != _previousSeed || MeanTideHeight != _previousTide)
            Synchronize(false);
        _elapsed += delta;
        if (_elapsed < PileWaterInterval) return;
        _elapsed = 0;
        // MeshInstance3D does not signal replacement of its Mesh property. Its current resource signals content edits.
        foreach (var source in _sources.Values) source.CheckMesh();
        if (GetParent() is WatchStation { Ocean.Sea: { } sea } station)
        {
            var jetty = station.Coast.OvertoppingJetty.GlobalPosition;
            var water = sea.SampleWadingColumn(SiteLayout.Horizontal(sea.ToLocal(jetty)));
            _palette.Sculpted.SetShaderParameter("pile_water_y", sea.ToGlobal(Vector3.Up * water.Surface).Y);
            _palette.Sculpted.SetShaderParameter("pile_flow", water.Velocity);
        }
    }

    public override void _Notification(int what)
    {
        if (what != NotificationTransformChanged) return;
        foreach (var source in _sources.Values) Invalidate(source);
    }

    public void Refresh()
    {
        DiscoverSources();
        Synchronize(false);
    }

    public void Rebuild()
    {
        DiscoverSources();
        Synchronize(true);
    }

    private void DiscoverSources()
    {
        var found = DetailBinding.Discover(this);
        foreach (var id in _sources.Keys.Where(id => !found.ContainsKey(id)).ToArray()) Untrack(id);
        foreach (var (id, binding) in found)
        {
            if (_sources.TryGetValue(id, out var source) && source.Binding != binding) Untrack(id);
            if (!_sources.ContainsKey(id)) Track(id, binding);
            source = _sources[id];
            source.CheckMesh();
            Invalidate(source);
        }
    }

    private void OnNodeAdded(Node node)
    {
        if (node is not MeshInstance3D mesh || !GetParent().IsAncestorOf(mesh) || IsAncestorOf(mesh)) return;
        if (DetailBinding.ForAddedMesh(mesh, GetParent()) is { } binding) Track(mesh.GetInstanceId(), binding);
    }

    private void OnNodeRemoved(Node node)
    {
        if (node is MeshInstance3D) Untrack(node.GetInstanceId());
    }

    private void Track(ulong id, DetailBinding binding)
    {
        if (_sources.ContainsKey(id)) return;
        var source = new DetailSource();
        _sources.Add(id, source);
        source.Invalidated += Invalidate;
        source.Track(binding);
        Invalidate(source);
        Callable.From(() => AttachSource(id, source)).CallDeferred();
    }

    private void AttachSource(ulong id, DetailSource source)
    {
        if (_sources.TryGetValue(id, out var live) && live == source)
            source.Binding.Node.AddChild(source, @internal: InternalMode.Back);
    }

    private void Invalidate(DetailSource source) => _dirtySources.Add(source.SourceId);

    private void Untrack(ulong id)
    {
        if (!_sources.Remove(id, out var source)) return;
        source.Invalidated -= Invalidate;
        source.StopTracking();
        _removedSources.Add(id);
    }

    private void Synchronize(bool regenerate)
    {
        if (!float.IsFinite(MeanTideHeight)) throw new ArgumentOutOfRangeException(nameof(MeanTideHeight));
        bool changed = DetailSeed != _previousSeed || MeanTideHeight != _previousTide;
        foreach (var id in _removedSources) changed |= Remove(id);
        _removedSources.Clear();
        if (_dirtySources.Count > 0) changed |= RefreshInputs();
        if (!changed && !regenerate) return;
        _bakeIndex.BeginUpdate();
        foreach (var part in _parts.Values) UpdateOutput(part, regenerate);
        _previousSeed = DetailSeed;
        _previousTide = MeanTideHeight;
    }

    private bool RefreshInputs()
    {
        var inverse = GlobalTransform.AffineInverse();
        bool changed = false;
        foreach (var id in _dirtySources)
        {
            if (!_sources.TryGetValue(id, out var source)) continue;
            source.CheckMesh();
            var input = source.Binding.Read(GetParent(), inverse, source.Mesh);
            if (input == null) changed |= Remove(id);
            else if (!_parts.TryGetValue(id, out var old) || old.Input != input || source.GeometryChanged)
            {
                if (!source.GeometryChanged && old?.MoveSteel(input.Value) == true) continue;
                Remove(id);
                _parts.Add(id, new(input.Value, source.MeshModified));
                changed = true;
            }
            source.GeometryChanged = false;
        }
        _dirtySources.Clear();
        return changed;
    }

    private void UpdateOutput(CoastPart part, bool regenerate)
    {
        var grounds = Supports(part);
        ulong key = DetailStamp.Text(part.Input.SitePath);
        bool clearRegions = ClearsRegions(part);
        if (grounds.Count == 0 && part.Input.RequiresContactSupport)
        {
            ulong emptyStamp = IncludeSettings(DetailStamp.Offset, part.Input.Role, clearRegions);
            if (regenerate || part.Output == null || part.OutputStamp != emptyStamp)
                AttachOutput(part, new Node3D(), key, emptyStamp);
            return;
        }
        if (!regenerate && TryUseIndexedBake(part, grounds, key, clearRegions)) return;

        ulong stamp = OutputFingerprint(part, grounds, clearRegions);
        if (!regenerate && part.Output != null && part.OutputStamp == stamp) return;
        var node = !regenerate && TryReadBake(key, stamp, out var baked) ? baked
            : part.Generate(grounds, _palette, unchecked((int)key ^ DetailSeed), MeanTideHeight,
                clearRegions ? InRegionalClearance : null);
        AttachOutput(part, node, key, stamp);
    }

    private bool ClearsRegions(CoastPart part) => GetParent() is WatchStation && part.Input.Role is not (CoastRole.Steel or CoastRole.Piles);

    private ulong IncludeSettings(ulong stamp, CoastRole role, bool clearRegions)
    {
        stamp = DetailStamp.Mix(stamp, (ulong)role);
        stamp = DetailStamp.Mix(DetailStamp.Mix(stamp, (uint)DetailSeed), GeneratorRevision);
        if (clearRegions) stamp = DetailStamp.Mix(stamp, RegionalClearanceRevision);
        return role == CoastRole.Piles ? DetailStamp.Mix(stamp, BitConverter.SingleToUInt32Bits(MeanTideHeight)) : stamp;
    }

    private ulong OutputFingerprint(CoastPart part, List<CoastPart> grounds, bool clearRegions)
    {
        ulong stamp = IncludeSettings(part.ShapeStamp, part.Input.Role, clearRegions);
        var contactRegion = part.Bounds.Grow(ContactReach);
        grounds.Sort((a, b) => a.ShapeStamp.CompareTo(b.ShapeStamp));
        foreach (var ground in grounds)
            if (ground.Caps.RegionStamp(contactRegion) is ulong support)
                stamp = DetailStamp.Mix(stamp, support);
        return stamp;
    }

    private bool TryUseIndexedBake(CoastPart part, List<CoastPart> grounds, ulong key, bool clearRegions)
    {
        ulong settings = IncludeSettings(DetailStamp.Offset, part.Input.Role, clearRegions);
        if (_bakeIndex.Fingerprint(part, grounds, settings) is not ulong inputs || !_bakeIndex.TryGetStamp(key, inputs, out var stamp)) return false;
        if (part.Output != null && part.OutputStamp == stamp) return true;
        if (!TryReadBake(key, stamp, out var node)) return false;
        AttachOutput(part, node, key, stamp);
        return true;
    }

    private void AttachOutput(CoastPart part, Node3D node, ulong key, ulong stamp)
    {
        if (part.Output != null) Discard(part.Output);
        node.Name = $"{part.Input.Role}_{key:x}";
        node.SetMeta("detail_source", part.Input.SitePath);
        node.SetMeta("detail_stamp", stamp.ToString("x16"));
        if (part.Input.Role == CoastRole.Steel) node.Transform = part.Input.Pose;
        AddChild(node);
        part.Output = node;
        part.OutputStamp = stamp;
        RebuiltParts++;
    }

    private bool InRegionalClearance(Vector3 point) => IslandRegions.ReservedGround(SiteLayout.Horizontal(Transform * point));

    private List<CoastPart> Supports(CoastPart host)
    {
        var result = new List<CoastPart>();
        if (host.Input.Role is CoastRole.Steel or CoastRole.Piles or CoastRole.Basalt) return result;
        var bounds = host.Bounds.Grow(ContactReach);
        foreach (var part in _parts.Values)
        {
            if (host == part || !part.Input.SupportsContacts || !bounds.Intersects(part.Bounds)) continue;
            result.Add(part);
        }
        return result;
    }

    private bool TryReadBake(ulong key, ulong stamp, out Node3D output)
    {
        output = null;
        string path = $"{BakeFolder}/{key:x}.scn";
        if (!ResourceLoader.Exists(path)) return false;
        var packed = GD.Load<PackedScene>(path) ?? throw new InvalidOperationException($"Unreadable coastal bake {path}.");
        var state = packed.GetState();
        for (int i = 0; i < state.GetNodePropertyCount(0); i++)
        {
            if (state.GetNodePropertyName(0, i) != "metadata/detail_stamp") continue;
            if (state.GetNodePropertyValue(0, i).AsString() != stamp.ToString("x16")) return false;
            output = packed.Instantiate<Node3D>();
            LoadedBakes++;
            foreach (GeometryInstance3D batch in output.GetChildren()) BindMaterial(batch);
            return true;
        }
        throw new InvalidOperationException($"Missing coastal detail fingerprint in {path}.");
    }

    private void BindMaterial(GeometryInstance3D batch)
    {
        string layer = batch.Name.ToString().Split('_')[0];
        batch.MaterialOverride = Enum.TryParse<DetailLayer>(layer, out var kind) ? _palette.For(kind) : _palette.Sculpted;
    }

    public void Bake()
    {
        if (DisplayServer.GetName() == "headless") throw new InvalidOperationException("Baking instance buffers requires a rendering device.");
        Refresh();
        string directory = ProjectSettings.GlobalizePath(BakeFolder);
        System.IO.Directory.CreateDirectory(directory);
        _bakeIndex.BeginUpdate();
        foreach (var part in _parts.Values)
        {
            ulong key = DetailStamp.Text(part.Input.SitePath);
            if (!SavePart(part.Output, $"{BakeFolder}/{key:x}.scn")) continue;
            ulong settings = IncludeSettings(DetailStamp.Offset, part.Input.Role, ClearsRegions(part));
            if (_bakeIndex.Fingerprint(part, Supports(part), settings) is ulong inputs)
                _bakeIndex.Record(key, inputs, part.OutputStamp);
        }
        _bakeIndex.Save();
    }

    private static bool SavePart(Node3D root, string path)
    {
        if (root.GetChildCount() == 0)
        {
            System.IO.File.Delete(ProjectSettings.GlobalizePath(path));
            return false;
        }
        if (root.SceneFilePath == path) return true;
        foreach (var child in root.GetChildren()) child.Owner = root;
        var scene = new PackedScene();
        var status = scene.Pack(root);
        if (status == Error.Ok) status = ResourceSaver.Save(scene, path, ResourceSaver.SaverFlags.Compress);
        if (status != Error.Ok) throw new InvalidOperationException($"Cannot bake {root.Name}: {status}.");
        return true;
    }

    public void SetWeather(WatchStation.SeaState state)
    {
        if (!Enum.IsDefined(state)) throw new ArgumentOutOfRangeException(nameof(state));
        _palette.Weather(state);
    }

    private static void Discard(Node node)
    {
        node.GetParent().RemoveChild(node);
        node.QueueFree();
    }

    private bool Remove(ulong key)
    {
        if (!_parts.Remove(key, out var part)) return false;
        if (part.Output != null) Discard(part.Output);
        return true;
    }

    public override void _ExitTree()
    {
        GetTree().NodeAdded -= OnNodeAdded;
        GetTree().NodeRemoved -= OnNodeRemoved;
        foreach (var id in _sources.Keys.ToArray()) Untrack(id);
        _dirtySources.Clear();
        foreach (var id in _parts.Keys) _removedSources.Add(id);
        RequestReady();
    }
}
