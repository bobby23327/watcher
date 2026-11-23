using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

[Tool]
public partial class CoastalDetails : Node3D
{
    private const float PollSeconds = 0.65f, ContactReach = 0.72f;
    private const uint GeneratorRevision = 1;
    private const string BakeFolder = "res://world/coastal_detail/baked";
    [Export] public int DetailSeed { get; set; } = 16417;
    [Export(PropertyHint.Range,"-3,3,0.05,suffix:m")] public float MeanTideHeight { get; set; }
    [ExportToolButton("Rebuild coastal details")] public Callable RebuildButton => Callable.From(Refresh);
    [ExportToolButton("Bake coastal details")] public Callable BakeButton => Callable.From(Bake);
    private readonly Dictionary<ulong,CoastPart> _parts = new();
    private CoastPalette _palette;
    private double _elapsed;
    public int RebuiltParts { get; private set; }

    public override void _Ready()
    {
        _palette=new();
        Refresh();
    }

    public override void _Process(double delta)
    {
        _elapsed+=delta;
        if (_elapsed<PollSeconds) return;
        _elapsed=0;
        Refresh();
    }

    public void Refresh()
    {
        if (!float.IsFinite(MeanTideHeight)) throw new ArgumentOutOfRangeException(nameof(MeanTideHeight));
        var inputs=DetailInput.Discover(this);
        foreach (var key in _parts.Keys.Where(k=>!inputs.ContainsKey(k)).ToArray()) Remove(key);
        foreach (var (key,input) in inputs)
        {
            if (_parts.TryGetValue(key,out var old) && old.Input==input && !old.GeometryChanged) continue;
            var next=new CoastPart(input);
            if (old!=null) Remove(key);
            _parts.Add(key,next);
        }
        foreach (var part in _parts.Values) UpdateOutput(part);
    }

    private void UpdateOutput(CoastPart part)
    {
        var grounds=Supports(part);
        string path=GetParent().GetPathTo(part.Input.Node).ToString();
        ulong key=DetailStamp.Text(path);
        ulong stamp=DetailStamp.Mix(part.ShapeStamp,(ulong)part.Input.Role);
        stamp=DetailStamp.Mix(DetailStamp.Mix(stamp,(uint)DetailSeed),GeneratorRevision);
        if (part.Input.Role==CoastRole.Piles) stamp=DetailStamp.Mix(stamp,BitConverter.SingleToUInt32Bits(MeanTideHeight));
        foreach (var ground in grounds) stamp=DetailStamp.Mix(stamp,ground.ShapeStamp);
        if (part.Output!=null && part.OutputStamp==stamp) return;
        var node=ReadBake(key,stamp) ?? part.Generate(grounds,_palette,unchecked((int)key^DetailSeed),MeanTideHeight);
        if (part.Output!=null) Discard(part.Output);
        node.Name=$"{part.Input.Role}_{key:x}";
        node.SetMeta("detail_source",path);
        node.SetMeta("detail_stamp",stamp.ToString("x16"));
        AddChild(node);
        part.Output=node;
        part.OutputStamp=stamp;
        RebuiltParts++;
    }

    private List<CoastPart> Supports(CoastPart host)
    {
        var result=new List<CoastPart>();
        if (host.Input.Role is CoastRole.Steel or CoastRole.Piles or CoastRole.Basalt) return result;
        var bounds=host.Input.Bounds.Grow(ContactReach);
        foreach (var part in _parts.Values)
        {
            if (host==part || !part.Input.SupportsContacts || !bounds.Intersects(part.Input.Bounds)) continue;
            result.Add(part);
        }
        result.Sort((a,b)=>a.ShapeStamp.CompareTo(b.ShapeStamp));
        return result;
    }

    private Node3D ReadBake(ulong key,ulong stamp)
    {
        string path=$"{BakeFolder}/{key:x}.scn";
        if (!ResourceLoader.Exists(path)) return null;
        var packed=GD.Load<PackedScene>(path) ?? throw new InvalidOperationException($"Unreadable coastal bake {path}.");
        var state=packed.GetState();
        for (int i=0;i<state.GetNodePropertyCount(0);i++)
        {
            if (state.GetNodePropertyName(0,i)!="metadata/detail_stamp") continue;
            if (state.GetNodePropertyValue(0,i).AsString()!=stamp.ToString("x16")) return null;
            var output=packed.Instantiate<Node3D>();
            foreach (GeometryInstance3D batch in output.GetChildren()) BindMaterial(batch);
            return output;
        }
        throw new InvalidOperationException($"Missing coastal detail fingerprint in {path}.");
    }

    private void BindMaterial(GeometryInstance3D batch)
    {
        string layer=batch.Name.ToString().Split('_')[0];
        batch.MaterialOverride=Enum.TryParse<DetailLayer>(layer,out var kind) ? _palette.For(kind) : _palette.Sculpted;
    }

    public void Bake()
    {
        Refresh();
        string directory=ProjectSettings.GlobalizePath(BakeFolder);
        System.IO.Directory.CreateDirectory(directory);
        foreach (var part in _parts.Values)
        {
            var root=part.Output;
            string key=root.Name.ToString().Split('_')[1];
            foreach (var child in root.GetChildren()) child.Owner=root;
            var scene=new PackedScene();
            var status=scene.Pack(root);
            if (status==Error.Ok) status=ResourceSaver.Save(scene,$"{BakeFolder}/{key}.scn",ResourceSaver.SaverFlags.Compress);
            if (status!=Error.Ok) throw new InvalidOperationException($"Cannot bake {root.Name}: {status}.");
        }
    }

    public void SetWeather(int state)
    {
        if (!Enum.IsDefined(typeof(WatchStation.SeaState),state)) throw new ArgumentOutOfRangeException(nameof(state));
        _palette.Weather((WatchStation.SeaState)state);
    }

    private static void Discard(Node node)
    {
        node.GetParent().RemoveChild(node);
        node.QueueFree();
    }

    private void Remove(ulong key)
    {
        var part=_parts[key];
        part.Unsubscribe();
        if (part.Output!=null) Discard(part.Output);
        _parts.Remove(key);
    }

    public override void _ExitTree()
    {
        foreach (var part in _parts.Values) part.Unsubscribe();
        _parts.Clear();
    }
}
