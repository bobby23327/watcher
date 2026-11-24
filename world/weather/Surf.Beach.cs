using Godot;

public partial class Surf
{
    private const int BeachTransects = 7;
    private const int SwashLevels = 4;
    internal const int BeachSites = BeachTransects * SwashLevels;
    internal const int BeachSheets = 14;
    private const float SandRearmDepthM = -0.045f;
    private const float SandRiseMps = 0.14f;
    internal const float MaxSandLaunchMps = 3.1f;
    [Export] public ShelfProfile BeachProfile { get; set; }

    private void PlaceBeach(MultiMesh batch, int beach, RandomNumberGenerator details)
    {
        int row = beach / BeachTransects;
        float column = (beach % BeachTransects + 0.5f + (row % 2 - 0.5f) * 0.45f) / BeachTransects;
        float x = BeachProfile.BankCentre.X + (2f * column - 1f) * 0.73f * BeachProfile.BeachWidth;
        float z = BeachProfile.SwashZ(x) + Mathf.Lerp(-3.8f, 3.8f, (float)row / (SwashLevels - 1));
        float dz = BeachProfile.SwashZ(x + 0.5f) - BeachProfile.SwashZ(x - 0.5f);
        var outward = new Vector2(-dz, 1).Normalized();
        _sites[BreakerSites + beach] = new ImpactSite { Position = new(x, z), Seaward = outward };
        int first = RockSheetCount + beach * BeachSheets;
        for (int sheet = 0; sheet < BeachSheets; sheet++)
        {
            _sheetSeeds[first + sheet] = details.Randf();
            batch.SetInstanceCustomData(first + sheet, new Color(0, 0, 0, _sheetSeeds[first + sheet]));
        }
    }

    private void AnchorToSand(PhysicsDirectSpaceState3D space, int index)
    {
        var site = _sites[index];
        var p = new Vector3(site.Position.X, 0, site.Position.Y);
        using var ray = PhysicsRayQueryParameters3D.Create(ToGlobal(p + Vector3.Up * 5), ToGlobal(p + Vector3.Down * 7));
        var hit = space.IntersectRay(ray);
        if (hit.Count == 0 || hit["collider"].AsGodotObject() is not StaticBody3D body || !body.IsInGroup("footstep_sand")) return;
        var ground = ToLocal(hit["position"].AsVector3());
        site.BedHeight = ground.Y;
        site.Phase = ImpactPhase.Unobserved;
        var outward = new Vector3(site.Seaward.X, 0, site.Seaward.Y);
        var tangent = Vector3.Up.Cross(outward);
        var basis = new Basis(tangent, Vector3.Up, outward);
        int first = RockSheetCount + (index - BreakerSites) * BeachSheets;
        for (int sheet = 0; sheet < BeachSheets; sheet++)
        {
            float along = Mathf.PosMod(0.618034f * sheet + 0.18f * _sheetSeeds[first + sheet], 1f) - 0.5f;
            Multimesh.SetInstanceTransform(first + sheet, new Transform3D(basis, ground + tangent * (1.35f * along)));
        }
    }

    private void ObserveSwash(int index, float clock, float interval)
    {
        var site = _sites[index];
        if (site.Phase == ImpactPhase.Unanchored) return;
        float height = _heightAt(site.Position);
        float previous = site.Phase == ImpactPhase.Unobserved ? height : site.PreviousHeight;
        _waterlines[index] = new(previous, height);
        site.PreviousHeight = height;
        float depth = height - site.BedHeight;
        if (site.Phase == ImpactPhase.Unobserved || interval > MaxSampleGap * Mathf.Max(1, EnvironmentRate))
        {
            site.Phase = depth <= 0 ? ImpactPhase.Armed : ImpactPhase.Discharged;
            return;
        }
        if (depth < SandRearmDepthM) site.Phase = ImpactPhase.Armed;
        if (site.Phase != ImpactPhase.Armed || depth <= 0 || previous > site.BedHeight) return;
        site.Phase = ImpactPhase.Discharged;
        float rise = (height - previous) / interval;
        if (rise < SandRiseMps || clock - site.LastImpact < MinimumImpactInterval) return;
        // Birth is the instant the advancing surface crossed this particular patch of the sloping beach.
        site.LastImpact = clock - depth / rise;
        float speed = Mathf.Min(MaxSandLaunchMps, 1.55f + 0.72f * rise);
        EmitImpact(index, site.LastImpact, site.BedHeight, speed);
    }
}
