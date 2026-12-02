using Godot;
using System;

[GlobalClass]
public partial class OilPaintPanel : PanelContainer
{
    [Signal]
    public delegate void EditingChangedEventHandler(bool open);

    private const float DialValueWidth = 84f;
    private static readonly string[] GroupTitles = ["笔触", "颜料", "肌理", "空间"];
    private static readonly string[] PresetTitles = ["日常薄涂", "干刷厚涂", "宽刮刀", "参考图 · 空间色块", "随形厚涂", "项目默认"];
    private static readonly string[] EditingButtons = ["%Enabled", "%Compare", "%Algorithm", "%Presets", "%Reset", "%Save"];
    private static int CustomPreset => PresetTitles.Length;
    public OilPaintProfile Profile => Visit.PaintProfile;
    internal event Action<string, bool> OperationCompleted;

    private IslandVisit Visit => _visit ?? throw new InvalidOperationException("The oil paint panel needs a bound visit.");
    private IslandVisit _visit;
    private bool _editingEnabled = true;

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
    }

    private void ConfigureSelectors()
    {
        var algorithm = GetNode<OptionButton>("%Algorithm");
        var presets = GetNode<OptionButton>("%Presets");
        var tabs = GetNode<TabBar>("%Tabs");
        algorithm.AddItem("随形笔触", (int)OilPaintProfile.Algorithm.Directional);
        algorithm.AddItem("四象限色块 · Kuwahara", (int)OilPaintProfile.Algorithm.Kuwahara);
        algorithm.AddItem("随形色块 · 颜料边缘", (int)OilPaintProfile.Algorithm.SurfacePigment);
        algorithm.ItemSelected += index => ChangeAlgorithm((OilPaintProfile.Algorithm)algorithm.GetItemId((int)index));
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

    private void ChangeAlgorithm(OilPaintProfile.Algorithm algorithm)
    {
        if (!_editingEnabled) return;
        if (!Enum.IsDefined(algorithm)) throw new ArgumentOutOfRangeException(nameof(algorithm));
        Profile.CurrentAlgorithm = algorithm;
        GetNode<OptionButton>("%Presets").Select(CustomPreset);
        Refresh();
        RecordAction($"油画算法 · {GetNode<OptionButton>("%Algorithm").Text}");
    }

    internal void Bind(IslandVisit visit)
    {
        ArgumentNullException.ThrowIfNull(visit);
        if (_visit != null) throw new InvalidOperationException("The oil paint panel is already bound.");
        _visit = visit;
        RefreshFromVisit();
        RefreshControls();
        RefreshLoadButton();
    }

    internal void RefreshFromVisit()
    {
        var visit = Visit;
        GetNode<CheckButton>("%Enabled").SetPressedNoSignal(visit.Paint.PaintEnabled);
        GetNode<CheckButton>("%Compare").SetPressedNoSignal(visit.ComparingPaint);
        var divider = GetNode<HSlider>("%Divider");
        divider.SetValueNoSignal(visit.ComparisonDivider);
        divider.Visible = visit.ComparingPaint;
        GetNode<OptionButton>("%Presets").Select(visit.PaintPreset is { } preset ? (int)preset : CustomPreset);
    }

    internal void Unbind() => _visit = null;

    internal void UseEmbeddedLayout()
    {
        RemoveThemeStyleboxOverride("panel");
        ThemeTypeVariation = "DebugSection";
        GetNode<Control>("Stack/Header").Hide();
    }

    internal void SetEditingEnabled(bool enabled)
    {
        if (_editingEnabled == enabled) return;
        _editingEnabled = enabled;
        foreach (var path in EditingButtons) GetNode<BaseButton>(path).Disabled = !enabled;
        GetNode<HSlider>("%Divider").Editable = enabled;
        SetDialsEditable(GetNode<VBoxContainer>("%GlobalDial"));
        SetDialsEditable(GetNode<VBoxContainer>("%Dials"));
        RefreshLoadButton();
        if (!enabled) TryDismissPopup();
    }

    internal bool TryDismissPopup() => DismissPopup("%Algorithm") || DismissPopup("%Presets");

    private bool DismissPopup(string path)
    {
        var popup = GetNode<OptionButton>(path).GetPopup();
        if (!popup.Visible) return false;
        popup.Hide();
        return true;
    }

    private void SetDialsEditable(VBoxContainer container)
    {
        foreach (var child in container.GetChildren())
        {
            if (child is not HBoxContainer row) continue;
            foreach (var input in row.GetChildren())
            {
                if (input is HSlider slider) slider.Editable = _editingEnabled;
                if (input is SpinBox number) number.Editable = _editingEnabled;
            }
        }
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
        if (!_editingEnabled) return;
        bool active = !Visit.Paint.PaintEnabled;
        GetNode<CheckButton>("%Enabled").SetPressedNoSignal(active);
        Enable(active);
    }

    private void Enable(bool active)
    {
        if (!_editingEnabled) return;
        Visit.Paint.SetPaintEnabled(active);
        RecordAction(active ? "已启用油画滤镜" : "已关闭油画滤镜");
    }

    private void Compare(bool active)
    {
        if (!_editingEnabled) return;
        GetNode<HSlider>("%Divider").Visible = active;
        Apply();
        RecordAction(active ? "已启用油画分屏" : "已关闭油画分屏");
    }

    internal void Apply()
    {
        if (!_editingEnabled) return;
        var visit = Visit;
        visit.ComparingPaint = GetNode<CheckButton>("%Compare").ButtonPressed;
        visit.ComparisonDivider = (float)GetNode<HSlider>("%Divider").Value;
        int selected = GetNode<OptionButton>("%Presets").Selected;
        visit.PaintPreset = selected == CustomPreset ? null : (OilPaintProfile.Preset)selected;
        visit.ApplyPaint();
    }

    private void ShowGroup(int tab) =>
        BuildDials(GetNode<VBoxContainer>("%Dials"), (OilPaintProfile.Group)tab);

    private void BuildDials(VBoxContainer container, OilPaintProfile.Group group)
    {
        foreach (var old in container.GetChildren())
        {
            container.RemoveChild(old);
            old.QueueFree();
        }
        var algorithm = Profile.CurrentAlgorithm;
        foreach (var (id, spec) in OilPaintProfile.Dials)
        {
            if (spec.Group == group && HasDial(algorithm, id)) AddDial(container, id, spec);
        }
    }

    private static bool HasDial(OilPaintProfile.Algorithm algorithm, string id) => id switch
    {
        OilPaintProfile.SpatialFinishDial => algorithm == OilPaintProfile.Algorithm.Kuwahara,
        "elongation" or "follow" or "tolerance" => algorithm != OilPaintProfile.Algorithm.Kuwahara,
        "weave" => algorithm != OilPaintProfile.Algorithm.SurfacePigment,
        _ => true
    };

    private void AddDial(VBoxContainer container, StringName id, OilPaintProfile.Dial spec)
    {
        container.AddChild(new Label { Text = spec.Label });
        var row = new HBoxContainer();
        container.AddChild(row);
        var limits = spec.Range;
        var slider = new HSlider
        {
            MinValue = limits.X, MaxValue = limits.Y, Step = DialStep(id, limits.Z), Value = Profile.Amount(id),
            Editable = _editingEnabled, Scrollable = false, TooltipText = $"范围 {limits.X} 至 {limits.Y}",
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        row.AddChild(slider);
        var number = new SpinBox { CustomMinimumSize = new(DialValueWidth, 0f), Editable = _editingEnabled };
        row.AddChild(number);
        slider.Share(number);
        slider.ValueChanged += value => DialChanged((float)value, id);
    }

    private float DialStep(StringName id, float defaultStep) =>
        id == "radius" && Profile.CurrentAlgorithm == OilPaintProfile.Algorithm.Kuwahara ? 1f : defaultStep;

    private void DialChanged(float value, StringName id)
    {
        if (!_editingEnabled) return;
        var status = Profile.SetAmount(id, value);
        if (status != Error.Ok)
            throw new InvalidOperationException("Dial outside its configured range: " + id.ToString());
        GetNode<OptionButton>("%Presets").Select(CustomPreset);
        GetNode<Label>("%Message").Hide();
        Apply();
    }

    private void SelectPreset(int index)
    {
        if (!_editingEnabled) return;
        Profile.ApplyPreset((OilPaintProfile.Preset)index);
        GetNode<OptionButton>("%Presets").Select(index);
        GetNode<Label>("%Message").Hide();
        Refresh();
        RecordAction($"油画预设 · {PresetTitles[index]}");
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
        if (!_editingEnabled) return;
        var status = Profile.SaveTo(Visit.PaintProfilePath);
        Report(status, "油画参数已保存，下次进入时自动加载", "油画参数保存失败");
        RefreshLoadButton();
    }

    private void LoadSaved()
    {
        if (!_editingEnabled) return;
        var status = Profile.LoadFrom(Visit.PaintProfilePath);
        if (status == Error.Ok)
        {
            GetNode<OptionButton>("%Presets").Select(CustomPreset);
            Refresh();
        }
        Report(status, "已读回本机油画参数", "油画参数读取失败");
    }

    private void RefreshLoadButton() =>
        GetNode<Button>("%Load").Disabled = !_editingEnabled || !Godot.FileAccess.FileExists(Visit.PaintProfilePath);

    private void Report(Error status, string success, string failure)
    {
        var notice = GetNode<Label>("%Message");
        notice.Text = status == Error.Ok ? success : $"{failure} · {status}";
        notice.Show();
        RecordAction(notice.Text, status != Error.Ok);
    }

    private void RecordAction(string message, bool failed = false) => OperationCompleted?.Invoke(message, failed);
}
