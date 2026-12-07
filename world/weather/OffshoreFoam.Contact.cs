using Godot;
using System;

public partial class OffshoreFoam
{
    // After eight seconds the maximum source-free contact concentration is below 0.0001.
    private const float ContactTailSeconds = 8f;
    private static readonly StringName ContactHistory = "offshore_contact_history";
    private static readonly StringName ContactActive = "offshore_contact_active";
    private static readonly StringName HasPreviousContact = "has_previous_foam";
    private static readonly StringName NearNow = "near_domain", NearOrbit = "near_orbits";
    private static readonly StringName FarNow = "far_domain", FarOrbit = "far_orbits";
    private static readonly StringName NearOld = "previous_near_domain", NearOldOrbit = "previous_near_orbits";
    private static readonly StringName FarOld = "previous_far_domain", FarOldOrbit = "previous_far_orbits";
    private HistoryTargets _contactTargets;
    private bool _contactOrderReady;
    private Texture2D _contactHistory;
    private float _sinceLastVolume;

    private void UpdateContactFilm(bool occupied, HistoryField nearBefore, HistoryField farBefore)
    {
        _sinceLastVolume = occupied ? 0f : _sinceLastVolume + _elapsed;
        if (!occupied && (_contactHistory == null || _sinceLastVolume >= ContactTailSeconds))
        {
            ClearContactFilm();
            return;
        }
        _contactTargets ??= CreateContactTargets();
        OrderContactDependencies();
        var pass = _contactTargets.Begin();
        pass.Set(Previous, _contactHistory);
        pass.Set(HasPreviousContact, _contactHistory != null);
        (_near?.Current ?? default).Bind(pass, NearNow, NearOrbit);
        (_far?.Current ?? default).Bind(pass, FarNow, FarOrbit);
        nearBefore.Bind(pass, NearOld, NearOldOrbit);
        farBefore.Bind(pass, FarOld, FarOldOrbit);
        pass.Set(Step, _elapsed);
        _capture.Bind(_contactTargets.Material, _contactTargets.FirstViewport);
        if (_contactHistory == null) _water.SetShaderParameter(ContactActive, true);
        _contactHistory = _contactTargets.Publish();
        _water.SetShaderParameter(ContactHistory, _contactHistory);
    }

    private HistoryTargets CreateContactTargets() => new(this, LoadContactTransport(), "ContactFilm");

    private void OrderContactDependencies()
    {
        if (_contactOrderReady) return;
        // Either history can write next. A fixed render-parent chain keeps late-created producers ahead of both.
        var first = _contactTargets.FirstViewport;
        _near?.DrawBefore(first);
        _far?.DrawBefore(first);
        _contactTargets.OrderPair();
        _contactOrderReady = true;
    }

    internal static Shader LoadContactTransport() => GD.Load<Shader>("res://world/weather/offshore_contact_transport.gdshader")
        ?? throw new InvalidOperationException("The contact film transport shader is missing.");

    private void ClearContactFilm()
    {
        if (_contactHistory == null) return;
        _contactHistory = null;
        _contactTargets.Clear();
        _water.SetShaderParameter(ContactHistory, default(Variant));
        _water.SetShaderParameter(ContactActive, false);
    }
}
