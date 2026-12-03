using Godot;
using System;

[GlobalClass]
public partial class HealthTreatmentItem : HandheldItem
{
    [Export] public float HealthPoints { get; set; }
    [Export] public StringName ItemLabelKey { get; set; }

    private string _localizedLabel;
    internal override string DisplayLabel => _localizedLabel ?? base.DisplayLabel;

    public override void _EnterTree()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ItemLabelKey?.ToString());
        UpdateLabel();
        UiText.LanguageChanged += UpdateLabel;
    }

    public override void _Ready()
    {
        if (!float.IsFinite(HealthPoints) || HealthPoints <= 0f)
            throw new ArgumentOutOfRangeException(nameof(HealthPoints), "A treatment must restore positive health.");
        if (VoyageItemId is not { } id || !id.IsTreatment())
            throw new InvalidOperationException($"{SceneFilePath} has no registered treatment ID.");
    }

    public override void _ExitTree() => UiText.LanguageChanged -= UpdateLabel;

    private void UpdateLabel() => _localizedLabel = UiText.Format(ItemLabelKey, HealthPoints);
}
