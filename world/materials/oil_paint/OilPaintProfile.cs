using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

[GlobalClass]
public partial class OilPaintProfile : RefCounted
{
    public enum Group
    {
        Stroke,
        Pigment,
        Surface,
        Depth,
        Mix,
    }

    public readonly record struct Dial(Group Group, string Label, Vector3 Range, float Default);

    public enum Preset
    {
        Everyday,
        Bristle,
        Knife,
        Landscape,
        PaintedForm,
        ProjectDefault,
    }

    public enum Algorithm
    {
        Directional,
        Kuwahara,
        SurfacePigment,
    }

    internal const int BrushReferenceHeight = 1080;
    internal const int MaximumBrushRadius = 48;
    internal const string SpatialFinishDial = "spatial_finish";
    private const string ContourFollowDial = "follow";
    private const string DepthBrushKey = "depth_brush";

    // Insertion order matches the scalar push-constant layout in oil_paint.glsl.
    public static readonly Dictionary<string, Dial> Dials = new()
    {
        ["strength"] = new Dial(Group.Mix, "总强度", new Vector3(0, 1, 0.01f), 0.44f),
        ["radius"] = new Dial(Group.Stroke, "笔触半径 · 1080p px", new Vector3(0, MaximumBrushRadius, 0.25f), 5.0f),
        ["elongation"] = new Dial(Group.Stroke, "笔触长宽比", new Vector3(1, 9, 0.05f), 3.0f),
        ["angle"] = new Dial(Group.Stroke, "铺笔角度 · °", new Vector3(-180, 180, 1), -26.0f),
        [ContourFollowDial] = new Dial(Group.Stroke, "沿轮廓转向", new Vector3(0, 1, 0.01f), 0.8f),
        ["fusion"] = new Dial(Group.Stroke, "色块融合", new Vector3(0, 1, 0.01f), 0.65f),
        ["tolerance"] = new Dial(Group.Stroke, "跨色采样容差", new Vector3(0.005f, 0.8f, 0.005f), 0.07f),
        ["outline"] = new Dial(Group.Pigment, "暗边刻画", new Vector3(0, 2.5f, 0.01f), 0.23f),
        ["levels"] = new Dial(Group.Pigment, "明度色阶数", new Vector3(2, 128, 1), 22.0f),
        ["poster"] = new Dial(Group.Pigment, "分色力度", new Vector3(0, 1, 0.01f), 0.2f),
        ["saturation"] = new Dial(Group.Pigment, "颜料饱和度", new Vector3(0, 2.5f, 0.01f), 1.03f),
        ["warmth"] = new Dial(Group.Pigment, "冷暖偏移", new Vector3(-1, 1, 0.01f), 0.0f),
        ["tile_size"] = new Dial(Group.Surface, "笔触纹理尺度", new Vector3(16, 768, 1), 155.0f),
        ["relief"] = new Dial(Group.Surface, "刀痕起伏", new Vector3(0, 3, 0.01f), 0.48f),
        ["broken"] = new Dial(Group.Surface, "并置色差", new Vector3(0, 1, 0.01f), 0.18f),
        ["weave"] = new Dial(Group.Surface, "亚麻布纹", new Vector3(0, 1, 0.01f), 0.0f),
        ["glare"] = new Dial(Group.Depth, "高光保护", new Vector3(0, 1, 0.01f), 0.78f),
        ["near_keep"] = new Dial(Group.Depth, "近景保护 · m", new Vector3(0, 60, 0.25f), 5.0f),
        ["fade_span"] = new Dial(Group.Depth, "景深过渡 · m", new Vector3(0.25f, 240, 0.25f), 18.0f),
        ["depth_guard"] = new Dial(Group.Depth, "轮廓深度保护", new Vector3(0, 1, 0.01f), 0.88f),
        ["form_keep"] = new Dial(Group.Depth, "形体明暗保留", new Vector3(0, 1, 0.01f), 0.48f),
        ["haze_keep"] = new Dial(Group.Depth, "远雾保留", new Vector3(0, 1, 0.01f), 0.64f),
        ["haze_reach"] = new Dial(Group.Depth, "远雾距离 · m", new Vector3(15, 1500, 1), 220.0f),
        [SpatialFinishDial] = new Dial(Group.Depth, "绘画空间层次", new Vector3(0, 1, 0.01f), 0.0f)
    };
    internal static readonly string[] PushDialKeys = Dials.Keys.Where(id => id != SpatialFinishDial).ToArray();
    public static readonly Dictionary<string, float> Bristle = new()
    {
        ["strength"] = 0.81f,
        ["radius"] = 9.0f,
        ["elongation"] = 5.8f,
        ["relief"] = 1.45f,
        ["broken"] = 0.41f,
        ["weave"] = 0.25f,
        ["tile_size"] = 230.0f,
        ["fusion"] = 0.78f,
        ["poster"] = 0.31f
    };
    public static readonly Dictionary<string, float> Knife = new()
    {
        ["strength"] = 0.96f,
        ["radius"] = 21.0f,
        ["elongation"] = 2.9f,
        ["follow"] = 0.91f,
        ["fusion"] = 0.97f,
        ["tolerance"] = 0.15f,
        ["levels"] = 11.0f,
        ["poster"] = 0.71f,
        ["outline"] = 0.72f,
        ["relief"] = 1.72f,
        ["weave"] = 0.09f,
        ["tile_size"] = 375.0f,
        ["broken"] = 0.38f,
        ["saturation"] = 1.13f
    };
    public static readonly Dictionary<string, float> Landscape = new()
    {
        ["strength"] = 0.88f,
        ["radius"] = 12.0f,
        ["fusion"] = 0.94f,
        ["levels"] = 10.0f,
        ["poster"] = 0.84f,
        ["tile_size"] = 260.0f,
        ["relief"] = 0.62f,
        ["broken"] = 0.68f,
        ["saturation"] = 1.06f,
        ["outline"] = 0.12f,
        ["form_keep"] = 0.38f,
        ["haze_keep"] = 0.82f,
        ["haze_reach"] = 460.0f,
        [SpatialFinishDial] = 0.90f,
        ["fade_span"] = 14.0f
    };
    private static readonly Dictionary<string, float> PaintedForm = new()
    {
        ["strength"] = 0.96f,
        ["radius"] = 36.0f,
        ["elongation"] = 4.4f,
        ["angle"] = 78.0f,
        ["follow"] = 0.92f,
        ["fusion"] = 0.94f,
        ["tolerance"] = 0.23f,
        ["levels"] = 9.0f,
        ["poster"] = 0.91f,
        ["outline"] = 0.19f,
        ["saturation"] = 1.06f,
        ["tile_size"] = 358.0f,
        ["relief"] = 0.28f,
        ["broken"] = 0.82f,
        ["weave"] = 0.0f,
        ["near_keep"] = 2.0f,
        ["fade_span"] = 9.0f,
        ["depth_guard"] = 0.98f,
        ["form_keep"] = 0.31f,
        ["haze_keep"] = 0.50f
    };
    private static readonly Dictionary<string, float> ProjectDefault = new()
    {
        ["strength"] = 1.0f,
        ["radius"] = 5.0f,
        ["elongation"] = 3.0f,
        ["angle"] = 180.0f,
        [ContourFollowDial] = 0.8f,
        ["fusion"] = 0.64f,
        ["tolerance"] = 0.07f,
        ["outline"] = 0.0f,
        ["levels"] = 128.0f,
        ["poster"] = 0.47f,
        ["saturation"] = 1.22f,
        ["warmth"] = 0.0f,
        ["tile_size"] = 16.0f,
        ["relief"] = 0.0f,
        ["broken"] = 0.0f,
        ["weave"] = 0.0f,
        ["glare"] = 0.36f,
        ["near_keep"] = 0.0f,
        ["fade_span"] = 0.25f,
        ["depth_guard"] = 0.72f,
        ["form_keep"] = 0.64f,
        ["haze_keep"] = 0.30f,
        ["haze_reach"] = 390.0f,
        [SpatialFinishDial] = 0.0f
    };
    public Algorithm CurrentAlgorithm = Algorithm.Kuwahara;
    internal bool UsesDepthBrush { get; private set; }
    private Dictionary<string, float> _amounts = new();

    public OilPaintProfile()
    {
        ApplyPreset(Preset.Everyday);
    }

    public void ApplyPreset(Preset preset)
    {
        if (!Enum.IsDefined(typeof(Preset), preset))
            throw new InvalidOperationException("Unknown oil paint preset.");
        IReadOnlyDictionary<string, float> overrides = preset switch
        {
            Preset.Bristle => Bristle,
            Preset.Knife => Knife,
            Preset.Landscape => Landscape,
            Preset.PaintedForm => PaintedForm,
            Preset.ProjectDefault => ProjectDefault,
            _ => new Dictionary<string, float>()
        };
        CurrentAlgorithm = preset switch
        {
            Preset.Bristle or Preset.Knife => Algorithm.Directional,
            Preset.PaintedForm => Algorithm.SurfacePigment,
            _ => Algorithm.Kuwahara
        };
        UsesDepthBrush = preset == Preset.ProjectDefault;
        foreach (string id in Dials.Keys)
        {
            _amounts[id] = overrides.GetValueOrDefault(id, Dials[id].Default);
        }
    }

    public float Amount(StringName id)
    {
        return _amounts[id];
    }

    public Error SetAmount(StringName id, float value)
    {
        if (!Dials.ContainsKey(id) || !float.IsFinite(value))
            return Error.InvalidParameter;
        Vector3 limits = Dials[id].Range;
        if (value < limits.X - 1e-05f || value > limits.Y + 1e-05f)
            return Error.ParameterRangeError;
        _amounts[id] = Mathf.Clamp(value, limits.X, limits.Y);
        return Error.Ok;
    }

    public float[] Pack(float split)
    {
        var packed = new List<float>();
        foreach (string id in PushDialKeys)
        {
            // These controls belong to disjoint kernels, keeping the push constants within 128 bytes.
            string setting = id == ContourFollowDial && CurrentAlgorithm == Algorithm.Kuwahara ? SpatialFinishDial : id;
            packed.Add(_amounts[setting]);
        }
        packed.AddRange(new float[] { split, ((float)CurrentAlgorithm), 0.0f, 0.0f, 0.0f });
        return packed.ToArray();
    }

    public Error SaveTo(string path)
    {
        var config = new ConfigFile();
        foreach (string id in Dials.Keys)
        {
            config.SetValue("paint", id, _amounts[id]);
        }
        config.SetValue("filter", "algorithm", (int)CurrentAlgorithm);
        if (UsesDepthBrush) config.SetValue("filter", DepthBrushKey, true);
        var temporary = path + string.Format(".{0}.tmp", Time.GetTicksUsec());
        var status = config.Save(temporary);
        if (status == Error.Ok)
        {
            status = DirAccess.RenameAbsolute(ProjectSettings.GlobalizePath(temporary), ProjectSettings.GlobalizePath(path));
        }
        if (status != Error.Ok && Godot.FileAccess.FileExists(temporary))
        {
            DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath(temporary));
        }
        return status;
    }

    public Error LoadFrom(string path)
    {
        using var config = new ConfigFile();
        var status = config.Load(path);
        if (status != Error.Ok)
            return status;
        using var candidate = new OilPaintProfile();
        foreach (string id in Dials.Keys)
        {
            if (id == SpatialFinishDial && !config.HasSectionKey("paint", id))
                continue;
            if (!config.HasSectionKey("paint", id))
                return Error.InvalidData;
            Variant value = config.GetValue("paint", id);
            if (value.VariantType is not (Variant.Type.Int or Variant.Type.Float) || candidate.SetAmount(id, (float)value) != Error.Ok)
                return Error.InvalidData;
        }
        Variant mode = config.GetValue("filter", "algorithm", (int)Algorithm.Directional);
        if (mode.VariantType != Variant.Type.Int || !Enum.IsDefined(typeof(Algorithm), (int)mode))
            return Error.InvalidData;
        Variant depthBrush = config.GetValue("filter", DepthBrushKey, false);
        if (depthBrush.VariantType != Variant.Type.Bool) return Error.InvalidData;
        CurrentAlgorithm = (Algorithm)(int)mode;
        UsesDepthBrush = (bool)depthBrush;
        _amounts = candidate._amounts;
        return Error.Ok;
    }
}
