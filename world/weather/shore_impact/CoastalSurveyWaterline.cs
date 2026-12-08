using Godot;
using System;
using System.Collections.Generic;
using static CoastalImpactCells;

internal sealed class CoastalSurveyWaterline(CoastalBathymetry bed) : IWaterlineSection
{
    private static readonly Vector2 SurveyOrigin = Vector2.One * (CellMeters * 0.5f - HalfExtentMeters);

    public Rect2 Bounds => bed.Bounds;

    // The station survey expresses water elevation as offshore rise with a local flood weight.
    public float SignedAt(Vector2 point, float elevation) => bed.DepthAt(point, elevation);

    internal float LastDryElevation(Vector2 point, float signed)
    {
        float weight = bed.OffshoreRiseAt(point, 1f);
        return weight > 0f ? -signed / weight : float.PositiveInfinity;
    }

    public void CollectContacts(float elevation, List<WaterlineContact> contacts)
    {
        contacts.Clear();
        Span<float> previousRow = stackalloc float[FieldSide];
        for (int z = 0; z < FieldSide; z++)
        {
            float left = 0f;
            for (int x = 0; x < FieldSide; x++)
            {
                Vector2 point = SurveyOrigin + new Vector2(x, z) * CellMeters;
                float signed = SignedAt(point, elevation);
                if (x > 0) AddCrossing(contacts, point, Vector2.Left, signed, left, elevation);
                if (z > 0) AddCrossing(contacts, point, Vector2.Up, signed, previousRow[x], elevation);
                left = previousRow[x] = signed;
            }
        }
    }

    private void AddCrossing(List<WaterlineContact> contacts, Vector2 point, Vector2 axis, float signed,
        float adjacent, float elevation)
    {
        if (!WaterlineContact.TryCrossing(signed, adjacent, out float fraction)) return;
        Vector2 zero = point + axis * (CellMeters * fraction);
        Vector2 gradient = bed.DepthGradient(zero, elevation);
        Vector2 outward = gradient.IsZeroApprox() ? (signed > 0f ? -axis : axis) : gradient.Normalized();
        Vector2 solid = signed > 0f ? point + axis * CellMeters : point;
        contacts.Add(new(zero, outward, gradient.Length()) { SolidSample = solid });
    }
}
