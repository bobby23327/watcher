using Godot;
using System;
using System.IO;

public partial class AudioSettingsPage : VBoxContainer, ISettingsPage
{
    private const string Section = "audio";
    private const string MasterKey = "master";
    private const string AmbienceKey = "ambience";
    private const string EffectsKey = "effects";
    private const string DialogueKey = "dialogue";
    private const string MusicKey = "music";
    private const string RangeKey = "dynamic_range";
    private const string CaptionsKey = "captions";
    private const double LevelStep = 0.01;
    private static readonly AudioDynamicRange[] RangeOptions = [AudioDynamicRange.Natural, AudioDynamicRange.Night];
    public event Action Edited;

    private VolumeControl _master, _ambience, _effects, _dialogue, _music;
    private SettingsChoice _range;
    private CheckButton _captions;

    public override void _Ready()
    {
        var levels = GetNode<GridContainer>("Levels");
        _master = BindLevel(levels, "Master", "UI_SETTINGS_MASTER_GAIN");
        _ambience = BindLevel(levels, "Ambience", "UI_SETTINGS_AMBIENCE_GAIN");
        _effects = BindLevel(levels, "Effects", "UI_SETTINGS_EFFECTS_GAIN");
        _dialogue = BindLevel(levels, "Dialogue", "UI_SETTINGS_DIALOGUE_GAIN");
        _music = BindLevel(levels, "Music", "UI_SETTINGS_MUSIC_GAIN");
        _range = GetNode<SettingsChoice>("Dynamics/Range");
        _range.ValueChanged += () => Edited?.Invoke();
        _captions = GetNode<CheckButton>("Captions");
        _captions.Toggled += _ => Edited?.Invoke();
    }

    public void Capture(ConfigFile state) => Store(state, AudioPreferences.Current);

    internal static void WriteDefaults(ConfigFile state) => Store(state, AudioPreferences.Defaults);

    public void Edit(ConfigFile state)
    {
        var audio = Read(state);
        _master.Edit(audio.Master);
        _ambience.Edit(audio.Ambience);
        _effects.Edit(audio.Effects);
        _dialogue.Edit(audio.Dialogue);
        _music.Edit(audio.Music);
        _range.SetLocalizedOptions(Array.IndexOf(RangeOptions, audio.DynamicRange),
            "UI_SETTINGS_RANGE_NATURAL", "UI_SETTINGS_RANGE_NIGHT");
        _captions.SetPressedNoSignal(audio.Captions);
    }

    public void Write(ConfigFile state) => Store(state, new(_master.Level, _ambience.Level, _effects.Level,
        _dialogue.Level, _music.Level, RangeOptions[_range.SelectedIndex], _captions.ButtonPressed));

    public void Validate(ConfigFile state) => _ = Read(state);

    public void Apply(ConfigFile state) => AudioPreferences.Apply(Read(state));

    private VolumeControl BindLevel(GridContainer container, string name, string titleKey)
    {
        var slider = new HSlider { Name = name, AccessibilityName = titleKey, SizeFlagsHorizontal = SizeFlags.ExpandFill,
            MaxValue = 1f, Step = LevelStep, CustomMinimumSize = new(120f, 36f), Scrollable = false };
        var meter = new Label { Name = $"{name}Level", HorizontalAlignment = HorizontalAlignment.Right,
            CustomMinimumSize = new(52f, 0f), MouseFilter = MouseFilterEnum.Ignore };
        container.AddChild(new Label { Text = titleKey });
        container.AddChild(slider);
        container.AddChild(meter);
        var control = new VolumeControl(slider, meter);
        slider.ValueChanged += value => { control.ShowLevel(value); Edited?.Invoke(); };
        return control;
    }

    private static AudioPreferences Read(ConfigFile state)
    {
        var defaults = AudioPreferences.Defaults;
        Variant range = state.GetValue(Section, RangeKey, (int)defaults.DynamicRange);
        var preset = range.VariantType == Variant.Type.Int ? range.AsInt64() : long.MinValue;
        if (preset != (int)AudioDynamicRange.Natural && preset != (int)AudioDynamicRange.Night)
            throw new InvalidDataException($"Invalid audio/{RangeKey}: {range}.");
        Variant captions = state.GetValue(Section, CaptionsKey, defaults.Captions);
        if (captions.VariantType != Variant.Type.Bool)
            throw new InvalidDataException($"Invalid audio/{CaptionsKey}: {captions}.");
        return new(ReadLevel(state, MasterKey, defaults.Master), ReadLevel(state, AmbienceKey, defaults.Ambience),
            ReadLevel(state, EffectsKey, defaults.Effects), ReadLevel(state, DialogueKey, defaults.Dialogue),
            ReadLevel(state, MusicKey, defaults.Music), (AudioDynamicRange)preset, captions.AsBool());
    }

    private static float ReadLevel(ConfigFile state, string key, float fallback)
    {
        Variant value = state.GetValue(Section, key, fallback);
        if (value.VariantType is not (Variant.Type.Float or Variant.Type.Int))
            throw new InvalidDataException($"Invalid audio/{key}: {value}.");
        double level = value.AsDouble();
        if (!double.IsFinite(level) || level is < 0d or > 1d)
            throw new InvalidDataException($"Volume at audio/{key} must be within [0, 1]: {level}.");
        return (float)level;
    }

    private static void Store(ConfigFile state, AudioPreferences audio)
    {
        state.SetValue(Section, MasterKey, audio.Master);
        state.SetValue(Section, AmbienceKey, audio.Ambience);
        state.SetValue(Section, EffectsKey, audio.Effects);
        state.SetValue(Section, DialogueKey, audio.Dialogue);
        state.SetValue(Section, MusicKey, audio.Music);
        state.SetValue(Section, RangeKey, (int)audio.DynamicRange);
        state.SetValue(Section, CaptionsKey, audio.Captions);
    }

    private readonly record struct VolumeControl(HSlider Slider, Label Meter)
    {
        internal float Level => (float)Slider.Value;
        internal void ShowLevel(double level) => Meter.Text = UiText.Format("UI_SETTINGS_PERCENT", $"{level * 100:0}");

        internal void Edit(float level)
        {
            Slider.SetValueNoSignal(level);
            ShowLevel(Slider.Value);
        }
    }
}
