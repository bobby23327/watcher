using Godot;
using System;
using System.Collections.Generic;

internal readonly record struct ClapotisWall(Vector2 Center, Vector2 SeawardNormal, float HalfLength)
{
    // Sampled rock contacts are typically 3.2 m apart. A gap, a corner or a change of material ends the wall.
    private const float MaxContactGap = 5.5f;
    private const float MaxFitDistance = 1.3f;
    private const float MinNormalAgreement = 0.85f;
    private const float MinIncidence = 0.35f;
    private const float MaxAlongReach = 36f;
    private const float ObliquityPenaltyM = 10f;

    internal static bool TrySelect(IReadOnlyList<CoastalImpactCell> cells, Vector2 target, Vector2 incidentHeading,
        out ClapotisWall wall)
    {
        ArgumentNullException.ThrowIfNull(cells);
        if (!target.IsFinite()) throw new ArgumentOutOfRangeException(nameof(target));
        if (!incidentHeading.IsFinite() || !incidentHeading.IsNormalized()) throw new ArgumentOutOfRangeException(nameof(incidentHeading));
        var candidates = new List<(float Score, int Index)>();
        for (int i = 0; i < cells.Count; i++)
        {
            var cell = cells[i];
            float incidence = -cell.Outward.Dot(incidentHeading);
            if (!IsWall(cell) || incidence < MinIncidence) continue;
            float score = cell.Position.DistanceTo(target) + ObliquityPenaltyM * (1f - incidence);
            candidates.Add((score, i));
        }
        candidates.Sort();
        foreach (var candidate in candidates)
            if (TryFit(cells, cells[candidate.Index], out wall)) return true;
        wall = default;
        return false;
    }

    private static bool IsWall(CoastalImpactCell cell) => cell.Kind == CoastalImpactKind.Rock && cell.IsletCenter == null;

    private static bool TryFit(IReadOnlyList<CoastalImpactCell> cells, CoastalImpactCell face, out ClapotisWall wall)
    {
        Vector2 tangent = face.Outward.Orthogonal();
        var stations = new List<float> { 0 };
        foreach (var cell in cells)
        {
            if (!IsWall(cell) || cell.Outward.Dot(face.Outward) < MinNormalAgreement) continue;
            Vector2 offset = cell.Position - face.Position;
            float along = offset.Dot(tangent);
            if (Mathf.Abs(along) <= MaxAlongReach && Mathf.Abs(offset.Dot(face.Outward)) <= MaxFitDistance)
                stations.Add(along);
        }
        stations.Sort();
        int low = stations.BinarySearch(0f), high = low;
        while (low > 0 && stations[low] - stations[low - 1] <= MaxContactGap) low--;
        while (high + 1 < stations.Count && stations[high + 1] - stations[high] <= MaxContactGap) high++;
        float half = 0.5f * (stations[high] - stations[low]);
        var center = face.Position + tangent * (0.5f * (stations[high] + stations[low]));
        wall = new(center, face.Outward, half);
        return half >= CoastalImpactCells.CellMeters;
    }
}
