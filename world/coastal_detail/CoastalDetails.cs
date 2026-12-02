using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

[Tool]
public partial class CoastalDetails : Node3D
{
    private const float PollSeconds = 0.65f, ContactReach = 0.72f;
    private const uint GeneratorRevision = 4;
    private const uint RegionalClearanceRevision = 1;
    private const string BakeFolder = "res://world/coastal_detail/baked";
    [Export] public int DetailSeed { get; set; } = 16417;
    [Export(PropertyHint.Range, "-3,3,0.05,suffix:m")] public float MeanTideHeight { get; set; }
    [ExportToolButton("Rebuild coastal details")] public Callable RebuildButton => Callable.From(Rebuild);
    [ExportToolButton("Bake coastal details")] public Callable BakeButton => Callable.From(Bake);
    private readonly Dictionary<ulong, CoastPart> _parts = new();
    private CoastPalette _palette;
    private double _elapsed;
    private bool _pending;
    private int? _previousSeed;
    private float? _previousTide;
    public int RebuiltParts { get; private set; }
    public int LoadedBakes { get; private set; }

    public override void _EnterTree()
    {
        foreach (var part in _parts.Values) part.Resume();
        RequestReady();
    }

    public override void _Ready()
    {
        _palette ??= new();
        if (GetParent() is not WatchStation { StreamsRegions: true }) Refresh();
    }

    public override void _Process(double delta)
    {
        if (!IsVisibleInTree() || GetParent() is WatchStation { CanStreamDistantVoyage: false }) return;
        _elapsed += delta;
        if (_elapsed < PollSeconds) return;
        _elapsed = 0;
        Refresh();
        if (GetParent() is WatchStation { Ocean.Sea: { } sea } station)
        {
            var jetty = station.Coast.OvertoppingJetty.GlobalPosition;
            var water = sea.SampleWadingColumn(SiteLayout.Horizontal(sea.ToLocal(jetty)));
            _palette.Sculpted.SetShaderParameter("pile_water_y", sea.ToGlobal(Vector3.Up * water.Surface).Y);
            _palette.Sculpted.SetShaderParameter("pile_flow", water.Velocity);
        }
    }

    public void Refresh() => Synchronize(false);

    public void Rebuild() => Synchronize(true);

    private void Synchronize(bool regenerate)
    {
        if (!float.IsFinite(MeanTideHeight)) throw new ArgumentOutOfRangeException(nameof(MeanTideHeight));
        var inputs = DetailInput.Discover(this);
        var removed = _parts.Keys.Where(k => !inputs.ContainsKey(k)).ToArray();
        bool changed = removed.Length > 0 || DetailSeed != _previousSeed || MeanTideHeight != _previousTide;
        foreach (var key in removed) Remove(key);
        foreach (var (key, input) in inputs)
        {
            if (_parts.TryGetValue(key, out var old) && old.Input == input && !old.GeometryChanged) continue;
            changed = true;
            var next = new CoastPart(input);
            if (old != null) Remove(key);
            _parts.Add(key, next);
        }
        _pending |= changed || regenerate;
        if (!_pending) return;
        foreach (var part in _parts.Values) UpdateOutput(part, regenerate);
        _pending = false;
        _previousSeed = DetailSeed;
        _previousTide = MeanTideHeight;
    }

    private void UpdateOutput(CoastPart part, bool regenerate)
    {
        var grounds = Supports(part);
        string path = part.Input.SitePath;
        ulong key = DetailStamp.Text(path);
        ulong stamp = DetailStamp.Mix(part.ShapeStamp, (ulong)part.Input.Role);
        stamp = DetailStamp.Mix(DetailStamp.Mix(stamp, (uint)DetailSeed), GeneratorRevision);
        bool clearRegions = GetParent() is WatchStation && part.Input.Role is not (CoastRole.Steel or CoastRole.Piles);
        if (clearRegions) stamp = DetailStamp.Mix(stamp, RegionalClearanceRevision);
        if (part.Input.Role == CoastRole.Piles) stamp = DetailStamp.Mix(stamp, BitConverter.SingleToUInt32Bits(MeanTideHeight));
        var contactRegion = part.Input.Bounds.Grow(ContactReach);
        foreach (var ground in grounds)
            if (ground.Caps.RegionStamp(contactRegion) is ulong support)
                stamp = DetailStamp.Mix(stamp, support);
        if (!regenerate && part.Output != null && part.OutputStamp == stamp) return;
        var node = !regenerate && TryReadBake(key, stamp, out var baked) ? baked
            : part.Generate(grounds, _palette, unchecked((int)key ^ DetailSeed), MeanTideHeight,
                clearRegions ? InRegionalClearance : null);
        if (part.Output != null) Discard(part.Output);
        node.Name = $"{part.Input.Role}_{key:x}";
        node.SetMeta("detail_source", path);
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
        var bounds = host.Input.Bounds.Grow(ContactReach);
        foreach (var part in _parts.Values)
        {
            if (host == part || !part.Input.SupportsContacts || !bounds.Intersects(part.Input.Bounds)) continue;
            result.Add(part);
        }
        result.Sort((a, b) => a.ShapeStamp.CompareTo(b.ShapeStamp));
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
        foreach (var part in _parts.Values)
        {
            var root = part.Output;
            string key = root.Name.ToString().Split('_')[1];
            string path = $"{BakeFolder}/{key}.scn";
            if (root.GetChildCount() == 0)
            {
                System.IO.File.Delete(ProjectSettings.GlobalizePath(path));
                continue;
            }
            if (root.SceneFilePath == path) continue;
            foreach (var child in root.GetChildren()) child.Owner = root;
            var scene = new PackedScene();
            var status = scene.Pack(root);
            if (status == Error.Ok) status = ResourceSaver.Save(scene, path, ResourceSaver.SaverFlags.Compress);
            if (status != Error.Ok) throw new InvalidOperationException($"Cannot bake {root.Name}: {status}.");
        }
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

    private void Remove(ulong key)
    {
        var part = _parts[key];
        part.Unsubscribe();
        if (part.Output != null) Discard(part.Output);
        _parts.Remove(key);
    }

    public override void _ExitTree()
    {
        foreach (var part in _parts.Values) part.Unsubscribe();
    }
}
