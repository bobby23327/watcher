#nullable enable
using System;
using Godot;
using Watcher.Domain.Investigation;

internal sealed partial class EvacuationDirector
{
    private const string Act2BriefTransmissionId = "evac.act1.wake_brief";
    private const string Act2RevealCueKey = "EVAC_ACT1_WAKE_BRIEF_03";

    private ObjectiveCatalog _objectives = null!;
    private BindingDevice _hintDevice = BindingDevice.KeyboardMouse;
    private bool _act2ObjectiveDeferred;

    internal event Action<ObjectiveView, bool>? ObjectiveUpdated;
    internal event Action<ObjectiveView?>? ObjectiveRestored;
    internal event Action? ObjectiveClearRequested;
    internal event Action? ObjectivePulseRequested;

    internal void SetHintDevice(BindingDevice device) => _hintDevice = device;

    internal ObjectiveView? BuildCurrentObjectiveView() => BuildCurrentObjectiveView(_hintDevice);

    internal ObjectiveView? BuildCurrentObjectiveView(BindingDevice device)
    {
        if (_objectives == null || _journal == null || Phase is EvacuationPhase.Epilogue or EvacuationPhase.FreeRoam)
            return null;
        if (Phase == EvacuationPhase.RetrieveCores && _act2ObjectiveDeferred) return null;
        return BuildObjectiveViewFor(Phase, device);
    }

    internal ObjectiveView? BuildObjectiveViewById(string? objectiveId)
    {
        if (_objectives == null || _journal == null || string.IsNullOrWhiteSpace(objectiveId)) return null;
        if (!_objectives.TryGetEntry(objectiveId, out var entry) || entry.ParentId is not null) return null;
        return Enum.TryParse<EvacuationPhase>(entry.Phase, ignoreCase: false, out var phase)
            ? BuildObjectiveViewFor(phase, _hintDevice)
            : null;
    }

    private void InitializeObjectives()
    {
        _objectives = NarrativeCatalogLoader.LoadObjectives();
        _radio.CaptionChanged += OnObjectiveRadioCaption;
        _radio.Finished += OnObjectiveRadioFinished;
    }

    private void DisposeObjectives()
    {
        ObjectiveUpdated = null;
        ObjectiveRestored = null;
        ObjectiveClearRequested = null;
        ObjectivePulseRequested = null;
        _act2ObjectiveDeferred = false;
        if (IsInstanceValid(_radio))
        {
            _radio.CaptionChanged -= OnObjectiveRadioCaption;
            _radio.Finished -= OnObjectiveRadioFinished;
        }
    }

    private ObjectiveView BuildObjectiveViewFor(EvacuationPhase phase, BindingDevice device)
    {
        var group = _objectives.RequirePhase(phase.ToString());
        string locale = TranslationServer.GetLocale();
        string primary = FormatObjectiveLine(group.Primary, locale, device);
        if (group.SubSteps.IsEmpty) return ObjectiveView.Single(group.Primary.Id, primary);

        var items = new ObjectiveSubItemView[group.SubSteps.Length];
        for (int i = 0; i < items.Length; i++)
        {
            var step = group.SubSteps[i];
            bool completed = step.FactId is not null && _journal.Contains(step.FactId);
            items[i] = new(step.Id, FormatObjectiveLine(step, locale, device), completed);
        }
        return new(group.Primary.Id, primary, items);
    }

    private static string FormatObjectiveLine(ObjectiveStepDefinition step, string locale, BindingDevice device) =>
        EvacuationSideHints.FormatControls(step.ResolveText(locale), device);

    private void PublishCurrentObjective(bool completePrevious)
    {
        if (BuildCurrentObjectiveView() is { } view) ObjectiveUpdated?.Invoke(view, completePrevious);
    }

    private void PublishRestoredObjective() => ObjectiveRestored?.Invoke(BuildCurrentObjectiveView());

    private void DeferAct2ObjectiveAfterDiesel()
    {
        _act2ObjectiveDeferred = true;
        ObjectiveClearRequested?.Invoke();
    }

    private void RevealDeferredAct2Objective()
    {
        if (!_act2ObjectiveDeferred || Phase != EvacuationPhase.RetrieveCores) return;
        _act2ObjectiveDeferred = false;
        PublishCurrentObjective(completePrevious: false);
    }

    private void RequestObjectiveClear()
    {
        _act2ObjectiveDeferred = false;
        ObjectiveClearRequested?.Invoke();
    }

    private void RequestObjectivePulse() => ObjectivePulseRequested?.Invoke();

    private void OnObjectiveRadioCaption(StationRadioCaption? caption)
    {
        if (_act2ObjectiveDeferred && caption?.TranslationKey == Act2RevealCueKey)
            RevealDeferredAct2Objective();
    }

    private void OnObjectiveRadioFinished(string transmissionId)
    {
        if (_act2ObjectiveDeferred && transmissionId == Act2BriefTransmissionId)
            RevealDeferredAct2Objective();
    }

    private void StepDeferredAct2Objective()
    {
        if (_act2ObjectiveDeferred && !_wakeDialoguePending && !_radio.IsPlaying)
            RevealDeferredAct2Objective();
    }
}
