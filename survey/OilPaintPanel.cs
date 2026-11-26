using Godot;
using System;

[GlobalClass]
public partial class OilPaintPanel : PanelContainer
{
    [Signal]
    public delegate void EditingChangedEventHandler(bool open);

    public const string SavePath = "user://oil-paint.cfg";
    public static readonly Godot.Collections.Array<string> GroupTitles = new() { "笔触", "颜料", "肌理", "空间" };
    public static readonly Godot.Collections.Array<string> PresetTitles = new() { "日常薄涂", "干刷厚涂", "宽刮刀", "参考图 · 空间色块", "随形厚涂" };
    private static int CustomPreset => PresetTitles.Count;
    public OilPaintProfile Profile => _visit.PaintProfile;
    private IslandVisit _visit;

    public override void _Ready()
    {
        ConfigureSelectors();
        GetNode<CheckButton>("%Enabled").Toggled += Enable;
        GetNode<CheckButton>("%Compare").Toggled += Compare;
        GetNode<HSlider>("%Divider").ValueChanged += _ => Apply();
        GetNode<Button>("%Close").Pressed += () => SetOpen(false);
        GetNode<Button>("%Reset").Pressed += () => SelectPreset((int)IslandVisit.DefaultPaintPreset);
        GetNode<Button>("%Save").Pressed += Save;
        GetNode<Button>("%Load").Pressed += LoadSaved;
        GetNode<Button>("%Load").Disabled = !Godot.FileAccess.FileExists(SavePath);
    }

    private void ConfigureSelectors()
    {
        var algorithm = GetNode<OptionButton>("%Algorithm");
        var presets = GetNode<OptionButton>("%Presets");
        var tabs = GetNode<TabBar>("%Tabs");
        algorithm.AddItem("随形笔触", (int)OilPaintProfile.Algorithm.Directional);
        algorithm.AddItem("四象限色块 · Kuwahara", (int)OilPaintProfile.Algorithm.Kuwahara);
        algorithm.AddItem("随形色块 · 颜料边缘", (int)OilPaintProfile.Algorithm.SurfacePigment);
        algorithm.ItemSelected += index => ChangeAlgorithm((int)index);
        foreach (var title in PresetTitles)
        {
            presets.AddItem(title);
        }
        presets.AddItem("自定义");
        presets.SetItemDisabled(CustomPreset, true);
        foreach (var title in GroupTitles)
        {
            tabs.AddTab(title);
        }
        tabs.TabChanged += index => { if (_visit != null) ShowGroup((int)index); };
        presets.ItemSelected += index => SelectPreset((int)index);
    }

    private void ChangeAlgorithm(int index)
    {
        Profile.CurrentAlgorithm = (OilPaintProfile.Algorithm)index;
        GetNode<OptionButton>("%Presets").Select(CustomPreset);
        Refresh();
    }

    internal void Bind(IslandVisit visit)
    {
        _visit = visit ?? throw new ArgumentNullException(nameof(visit));
        GetNode<CheckButton>("%Enabled").SetPressedNoSignal(visit.Paint.PaintEnabled);
        GetNode<CheckButton>("%Compare").SetPressedNoSignal(visit.ComparingPaint);
        var divider = GetNode<HSlider>("%Divider");
        divider.SetValueNoSignal(visit.ComparisonDivider);
        divider.Visible = visit.ComparingPaint;
        GetNode<OptionButton>("%Presets").Select(visit.PaintPreset);
        RefreshControls();
    }

    internal void Unbind() => _visit = null;

    public void SetOpen(bool open)
    {
        if (Visible != open)
        {
            Visible = open;
            EmitSignal(SignalName.EditingChanged, open);
        }
    }

    public void Toggle()
    {
        SetOpen(!Visible);
    }

    public void ToggleFilter()
    {
        GetNode<CheckButton>("%Enabled").ButtonPressed = !GetNode<CheckButton>("%Enabled").ButtonPressed;
    }

    private void Enable(bool active)
    {
        _visit.Paint.SetPaintEnabled(active);
    }

    private void Compare(bool active)
    {
        GetNode<HSlider>("%Divider").Visible = active;
        Apply();
    }

    internal void Apply()
    {
        _visit.ComparingPaint = GetNode<CheckButton>("%Compare").ButtonPressed;
        _visit.ComparisonDivider = (float)GetNode<HSlider>("%Divider").Value;
        _visit.PaintPreset = GetNode<OptionButton>("%Presets").Selected;
        _visit.ApplyPaint();
    }

    private void ShowGroup(int tab)
    {
        BuildDials(GetNode<VBoxContainer>("%Dials"), (OilPaintProfile.Group)tab);
        GetNode<ScrollContainer>("%Scroll").ScrollVertical = 0;
    }

    private void BuildDials(VBoxContainer container, OilPaintProfile.Group group)
    {
        foreach (var old in container.GetChildren())
        {
            container.RemoveChild(old);
            old.QueueFree();
        }
        foreach (StringName id in OilPaintProfile.Dials.Keys)
        {
            if (id == OilPaintProfile.SpatialFinishDial && Profile.CurrentAlgorithm != OilPaintProfile.Algorithm.Kuwahara)
                continue;
            if (Profile.CurrentAlgorithm == OilPaintProfile.Algorithm.Kuwahara && new Godot.Collections.Array<string> { "elongation", "follow", "tolerance" }.Contains(id))
                continue;
            if (Profile.CurrentAlgorithm == OilPaintProfile.Algorithm.SurfacePigment && id == "weave")
                continue;
            OilPaintProfile.Dial spec = OilPaintProfile.Dials[id];
            if (spec.Group == group)
            {
                AddDial(container, id, spec);
            }
        }
    }

    private void AddDial(VBoxContainer container, StringName id, OilPaintProfile.Dial spec)
    {
        var label = new Label();
        label.Text = (string)spec.Label;
        container.AddChild(label);
        var row = new HBoxContainer();
        container.AddChild(row);
        var slider = new HSlider();
        Vector3 limits = (Vector3)spec.Range;
        slider.MinValue = limits.X;
        slider.MaxValue = limits.Y;
        slider.Step = id == "radius" && Profile.CurrentAlgorithm == OilPaintProfile.Algorithm.Kuwahara ? 1.0f : limits.Z;
        slider.Value = Profile.Amount(id);
        slider.Scrollable = false;
        slider.TooltipText = string.Format("范围 {0} 至 {1}", limits.X, limits.Y);
        slider.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        row.AddChild(slider);
        var number = new SpinBox();
        number.CustomMinimumSize = number.CustomMinimumSize with { X = 84.0f };
        row.AddChild(number);
        slider.Share(number);
        slider.ValueChanged += value => DialChanged((float)value, id);
    }

    private void DialChanged(float value, StringName id)
    {
        var status = Profile.SetAmount(id, value);
        if (status != Error.Ok)
            throw new InvalidOperationException("Dial outside its configured range: " + id.ToString());
        GetNode<OptionButton>("%Presets").Select(CustomPreset);
        GetNode<Label>("%Message").Hide();
        Apply();
    }

    private void SelectPreset(int index)
    {
        Profile.ApplyPreset((OilPaintProfile.Preset)index);
        GetNode<OptionButton>("%Presets").Select(index);
        GetNode<Label>("%Message").Hide();
        Refresh();
    }

    private void Refresh()
    {
        RefreshControls();
        Apply();
    }

    private void RefreshControls()
    {
        GetNode<OptionButton>("%Algorithm").Select((int)Profile.CurrentAlgorithm);
        BuildDials(GetNode<VBoxContainer>("%GlobalDial"), OilPaintProfile.Group.Mix);
        ShowGroup(GetNode<TabBar>("%Tabs").CurrentTab);
    }

    private void Save()
    {
        var status = Profile.SaveTo(SavePath);
        Message(status == Error.Ok ? "已保存到本机" : "保存失败 · " + status.ToString());
        if (status == Error.Ok)
        {
            GetNode<Button>("%Load").Disabled = false;
        }
    }

    private void LoadSaved()
    {
        var status = Profile.LoadFrom(SavePath);
        if (status != Error.Ok)
        {
            Message("读取失败 · " + status.ToString());
            return;
        }
        GetNode<OptionButton>("%Presets").Select(CustomPreset);
        Refresh();
        Message("已读回本机参数");
    }

    private void Message(string text)
    {
        GetNode<Label>("%Message").Text = text;
        GetNode<Label>("%Message").Show();
    }
}
