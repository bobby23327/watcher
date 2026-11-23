using Godot;
using System;

[GlobalClass]
public partial class OilPaintPanel : PanelContainer
{
    [Signal]
    public delegate void EditingChangedEventHandler(bool open);

    public const string SavePath = "user://oil-paint.cfg";
    public static readonly Godot.Collections.Array<string> GroupTitles = new() { "笔触", "颜料", "肌理", "空间" };
    public static readonly Godot.Collections.Array<string> PresetTitles = new() { "日常薄涂", "干刷厚涂", "宽刮刀", "参考图 · 空间色块" };
    public const int CustomPreset = 4;
    public OilPaintProfile Profile = new OilPaintProfile();
    private OilPaintEffect _effect;

    public override void _Ready()
    {
        ConfigureSelectors();
        GetNode<CheckButton>("%Enabled").Toggled += Enable;
        GetNode<CheckButton>("%Compare").Toggled += Compare;
        GetNode<HSlider>("%Divider").ValueChanged += _ => Apply();
        GetNode<Button>("%Close").Pressed += () => SetOpen(false);
        GetNode<Button>("%Reset").Pressed += () => SelectPreset((int)OilPaintProfile.Preset.Everyday);
        GetNode<Button>("%Save").Pressed += Save;
        GetNode<Button>("%Load").Pressed += LoadSaved;
        GetNode<Button>("%Load").Disabled = !Godot.FileAccess.FileExists(SavePath);
        BuildDials(GetNode<VBoxContainer>("%GlobalDial"), OilPaintProfile.Group.Mix);
        ShowGroup((int)OilPaintProfile.Group.Stroke);
    }

    private void ConfigureSelectors()
    {
        var algorithm = GetNode<OptionButton>("%Algorithm");
        var presets = GetNode<OptionButton>("%Presets");
        var tabs = GetNode<TabBar>("%Tabs");
        algorithm.AddItem("随形笔触", (int)OilPaintProfile.Algorithm.Directional);
        algorithm.AddItem("四象限色块 · Kuwahara", (int)OilPaintProfile.Algorithm.Kuwahara);
        algorithm.Select((int)Profile.CurrentAlgorithm);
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
        tabs.TabChanged += index => ShowGroup((int)index);
        presets.ItemSelected += index => SelectPreset((int)index);
    }

    private void ChangeAlgorithm(int index)
    {
        Profile.CurrentAlgorithm = (OilPaintProfile.Algorithm)index;
        GetNode<OptionButton>("%Presets").Select(CustomPreset);
        Refresh();
    }

    public void Bind(OilPaintEffect effect)
    {
        if (effect == null)
            throw new InvalidOperationException("The paint controls require the survey lens compositor.");
        _effect = effect;
        GetNode<CheckButton>("%Enabled").SetPressedNoSignal(effect.Enabled);
        Apply();
    }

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
        _effect.Enabled = active;
    }

    private void Compare(bool active)
    {
        GetNode<HSlider>("%Divider").Visible = active;
        Apply();
    }

    internal void Apply()
    {
        _effect.Apply(Profile, (float)(GetNode<CheckButton>("%Compare").ButtonPressed ? GetNode<HSlider>("%Divider").Value : 0.0f));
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
            if (Profile.CurrentAlgorithm == OilPaintProfile.Algorithm.Kuwahara && new Godot.Collections.Array<string> { "elongation", "follow", "tolerance" }.Contains(id))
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
        GetNode<OptionButton>("%Algorithm").Select((int)Profile.CurrentAlgorithm);
        BuildDials(GetNode<VBoxContainer>("%GlobalDial"), OilPaintProfile.Group.Mix);
        ShowGroup(GetNode<TabBar>("%Tabs").CurrentTab);
        Apply();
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
