using Godot;

internal sealed class OffshoreVoyageOpening
{
    private const float NearbyCoastMeters = 420f;
    private const double FirstScenerySeconds = 2d;
    private const double BetweenSectionsSeconds = 1d;
    private const double HorizonSeconds = 6d;

    private readonly record struct Section(Node3D Root, bool Visible, bool Coastal, bool SharedVisibility);
    private const string HorizonPath = "Weather/Horizon";
    private readonly WatchIslandVisuals _islandVisuals;
    private readonly Section[] _sections;
    private readonly int _openingFrame = Engine.GetFramesDrawn();
    private bool _drawn = DisplayServer.GetName() == "headless";
    private int _nextSection;
    private double _elapsed;
    private double _nextReveal = FirstScenerySeconds;

    internal bool AllowScenery => _elapsed >= FirstScenerySeconds;
    internal bool AllowHorizon => _elapsed >= HorizonSeconds;

    internal OffshoreVoyageOpening(WatchStation station, Vector2 start, WatchIslandVisuals islandVisuals = null)
    {
        _islandVisuals = islandVisuals;
        if (NearCoast(start))
        {
            _sections = [];
            return;
        }
        _sections =
        [
            Hold(station, "BasaltIsland/Geology", coastal: false),
            Hold(station, HorizonPath, coastal: false),
            Hold(station, "BasaltIsland/Littoral", coastal: true),
            Hold(station, "BasaltIsland/StationStructures", coastal: true),
            Hold(station, "Harbour", coastal: true),
            Hold(station, "CoastalDetails", coastal: true),
            Hold(station, "OffshoreFlotsam", coastal: true),
        ];
    }

    internal void AdvanceClock(float delta)
    {
        _drawn |= Engine.GetFramesDrawn() > _openingFrame;
        if (_drawn) _elapsed += delta;
    }

    internal void RevealReadySection(Vector2 position)
    {
        if (_elapsed < _nextReveal || _nextSection == _sections.Length) return;
        var section = _sections[_nextSection];
        if (section.Coastal && !NearCoast(position)) return;
        if (!RegionalStreamFrameBudget.TryClaimScenery(section.Root, RegionalStreamLane.StationRegion)) return;
        Reveal(section);
        _nextSection++;
        _nextReveal = _elapsed + BetweenSectionsSeconds;
    }

    internal void Arrive(Vector2 position)
    {
        if (!NearCoast(position)) return;
        foreach (var section in _sections) Reveal(section);
        _nextSection = _sections.Length;
    }

    private static bool NearCoast(Vector2 position) => position.LengthSquared() < NearbyCoastMeters * NearbyCoastMeters;

    private Section Hold(WatchStation station, string path, bool coastal)
    {
        var root = station.GetNode<Node3D>(path);
        bool sharedVisibility = _islandVisuals != null && path != HorizonPath;
        var section = new Section(root, root.Visible, coastal, sharedVisibility);
        if (sharedVisibility) _islandVisuals.HoldForOffshoreOpening(root);
        else root.Hide();
        return section;
    }

    private void Reveal(Section section)
    {
        if (section.SharedVisibility) _islandVisuals.ReleaseFromOffshoreOpening(section.Root);
        else section.Root.Visible = section.Visible;
    }
}
