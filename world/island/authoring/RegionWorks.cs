using Godot;
using System;
using System.Collections.Generic;

internal static class RegionWorks
{
    private const float FlagLength = 1.06f;
    private const float FlagWidth = 0.64f;
    private const float JointHalfWidth = 0.009f;
    private const float JointDepth = 0.018f;
    private const float BevelWidth = 0.014f;
    private const float FoundationKey = 0.18f;
    private const float FootingSamplePitch = 0.40f;
    private const float WallCourseHeight = 0.36f;
    private const float WallJointHeight = 0.019f;
    private const float RearEaveThickness = 0.30f;
    private static readonly Color Flagstone = new(0.205f, 0.212f, 0.199f);
    private static readonly Color WallStone = new(0.155f, 0.162f, 0.152f);
    private static readonly Color Mortar = new(0.105f, 0.109f, 0.101f);
    private static readonly Color Basalt = new(0.88f, 0.89f, 0.90f);

    private readonly record struct Cell(float Left, float Right, float Front, float Rear);
    private readonly record struct RockProfile(float Across, float LipDepth, float Eave, float Ridge, float Sweep);

    private static readonly RockProfile[] OverhangProfiles =
    [
        new(-3.04f, -1.94f, 2.94f, 3.78f, 0.22f),
        new(-2.36f, -2.64f, 2.77f, 4.31f, 0.05f),
        new(-1.28f, -2.86f, 2.72f, 4.62f, -0.08f),
        new(-0.12f, -2.73f, 2.64f, 4.72f, -0.01f),
        new(1.19f, -2.89f, 2.69f, 4.59f, 0.17f),
        new(2.38f, -2.58f, 2.78f, 4.28f, -0.05f),
        new(3.06f, -2.05f, 3.02f, 3.87f, 0.06f),
    ];

    // The nine edges follow the rock from the weathered lip over the crown, around the buried heel and back along the underside.
    private static readonly float[] OverhangFaceTones = [0.98f, 1.08f, 1.02f, 0.93f, 0.84f, 0.77f, 0.78f, 0.74f, 0.82f];

    internal static ArrayMesh BakePaving(Transform3D groundFrame, Vector2 span, BedrockBearing bed, int seed)
    {
        ValidateFrame(groundFrame);
        ArgumentNullException.ThrowIfNull(bed);
        if (!span.IsFinite() || span.X < FlagLength || span.Y < FlagWidth)
            throw new ArgumentOutOfRangeException(nameof(span), "A paved terrace needs space for a full flagstone.");
        var mesh = new MeshBuilder();
        var random = new RandomNumberGenerator { Seed = unchecked((uint)seed) };
        LayPaving(mesh, groundFrame, span, random);
        RetainPaving(mesh, groundFrame, span, bed);
        return mesh.Commit();
    }

    private static void LayPaving(MeshBuilder mesh, Transform3D frame, Vector2 span, RandomNumberGenerator random)
    {
        int rows = Mathf.CeilToInt(span.Y / FlagWidth);
        int tiles = Mathf.CeilToInt(span.X / FlagLength);
        var half = span * 0.5f;
        for (int row = 0; row < rows; row++)
        {
            float front = Mathf.Lerp(-half.Y, half.Y, (float)row / rows);
            float rear = Mathf.Lerp(-half.Y, half.Y, (float)(row + 1) / rows);
            float stagger = row % 2 == 0 ? -0.24f : 0.24f;
            float left = -half.X;
            for (int tile = 0; tile < tiles; tile++)
            {
                float offset = stagger + random.RandfRange(-0.16f, 0.16f);
                float right = tile + 1 == tiles ? half.X : Mathf.Lerp(-half.X, half.X, (tile + 1 + offset) / tiles);
                LayFlagstone(mesh, frame, new Cell(left, right, front, rear), random);
                left = right;
            }
        }
    }

    private static void LayFlagstone(MeshBuilder mesh, Transform3D frame, Cell cell, RandomNumberGenerator random)
    {
        float chip = random.RandfRange(0.026f, 0.069f);
        var tint = Flagstone * random.RandfRange(0.83f, 1.14f);
        var border = FlagRing(frame, cell, 0f, 0f, -JointDepth);
        var bedding = FlagRing(frame, cell, JointHalfWidth, chip, -JointDepth);
        var surface = FlagRing(frame, cell, JointHalfWidth + BevelWidth, chip, 0f);
        var centre = frame * new Vector3((cell.Left + cell.Right) * 0.5f, 0f, (cell.Front + cell.Rear) * 0.5f);
        for (int edge = 0; edge < surface.Length; edge++)
        {
            int next = (edge + 1) % surface.Length;
            mesh.Quad(border[edge], border[next], bedding[next], bedding[edge], Mortar);
            mesh.Quad(bedding[edge], bedding[next], surface[next], surface[edge], tint.Lightened(0.045f));
            mesh.Triangle(centre, surface[edge], surface[next], tint);
        }
    }

    private static Vector3[] FlagRing(Transform3D frame, Cell cell, float inset, float chip, float elevation)
    {
        float left = cell.Left + inset;
        float right = cell.Right - inset;
        float front = cell.Front + inset;
        float rear = cell.Rear - inset;
        return
        [
            frame * new Vector3(left, elevation, front + chip),
            frame * new Vector3(left, elevation, rear - chip),
            frame * new Vector3(left + chip, elevation, rear),
            frame * new Vector3(right - chip, elevation, rear),
            frame * new Vector3(right, elevation, rear - chip),
            frame * new Vector3(right, elevation, front + chip),
            frame * new Vector3(right - chip, elevation, front),
            frame * new Vector3(left + chip, elevation, front),
        ];
    }

    private static void RetainPaving(MeshBuilder mesh, Transform3D frame, Vector2 span, BedrockBearing bed)
    {
        var crown = RetainingRim(frame, span * 0.5f);
        var toe = new Vector3[crown.Count];
        var bottom = frame.Origin;
        for (int i = 0; i < crown.Count; i++)
        {
            toe[i] = KeyIntoRock(bed, crown[i]);
            bottom.Y = Mathf.Min(bottom.Y, toe[i].Y);
        }
        for (int i = 0; i < crown.Count; i++)
        {
            int next = (i + 1) % crown.Count;
            AddWallCourses(mesh, crown[i], crown[next], toe[i], toe[next], i);
            mesh.Triangle(bottom, toe[next], toe[i], WallStone.Darkened(0.35f));
        }
    }

    private static List<Vector3> RetainingRim(Transform3D frame, Vector2 half)
    {
        Vector3[] corners =
        [
            frame * new Vector3(-half.X, -JointDepth, -half.Y),
            frame * new Vector3(-half.X, -JointDepth, half.Y),
            frame * new Vector3(half.X, -JointDepth, half.Y),
            frame * new Vector3(half.X, -JointDepth, -half.Y),
        ];
        var rim = new List<Vector3>();
        for (int edge = 0; edge < corners.Length; edge++)
        {
            var a = corners[edge];
            var b = corners[(edge + 1) % corners.Length];
            int count = Mathf.CeilToInt(a.DistanceTo(b) / FootingSamplePitch);
            for (int i = 0; i < count; i++)
                rim.Add(a.Lerp(b, (float)i / count));
        }
        return rim;
    }

    private static void AddWallCourses(MeshBuilder mesh, Vector3 a, Vector3 b, Vector3 footA, Vector3 footB, int edge)
    {
        int courses = Mathf.CeilToInt((a.Y - Mathf.Min(footA.Y, footB.Y)) / WallCourseHeight);
        for (int course = 0; course < courses; course++)
        {
            float top = a.Y - course * WallCourseHeight;
            float bottom = top - WallCourseHeight;
            float joint = bottom + WallJointHeight;
            var tint = WallStone * (0.93f + 0.09f * Mathf.Sin(edge * 1.71f + course * 5.37f));
            WallBand(mesh, footA, footB, joint, top, tint);
            WallBand(mesh, footA, footB, bottom, joint, Mortar);
        }
    }

    private static void WallBand(MeshBuilder mesh, Vector3 a, Vector3 b, float bottom, float top, Color tint)
    {
        mesh.Quad(Lift(a, bottom), Lift(b, bottom), Lift(b, top), Lift(a, top), tint);
    }

    private static Vector3 Lift(Vector3 toe, float elevation) => toe with { Y = Mathf.Max(toe.Y, elevation) };

    internal static ArrayMesh BakeOverhang(Transform3D groundFrame, BedrockBearing bed)
    {
        ValidateFrame(groundFrame);
        ArgumentNullException.ThrowIfNull(bed);
        var mesh = new MeshBuilder();
        var previous = RockSection(groundFrame, bed, OverhangProfiles[0]);
        EndFace(mesh, groundFrame, previous, -groundFrame.Basis.X);
        for (int section = 1; section < OverhangProfiles.Length; section++)
        {
            var current = RockSection(groundFrame, bed, OverhangProfiles[section]);
            ConnectRock(mesh, previous, current, section);
            previous = current;
        }
        EndFace(mesh, groundFrame, previous, groundFrame.Basis.X);
        return mesh.Commit();
    }

    private static Vector3[] RockSection(Transform3D frame, BedrockBearing bed, RockProfile rock)
    {
        float x = rock.Across;
        float eave = rock.Eave;
        float lip = rock.LipDepth;
        float rear = 3.64f + rock.Sweep;
        return
        [
            frame * new Vector3(x, eave, lip),
            frame * new Vector3(x, eave + 0.52f, lip + 0.32f),
            frame * new Vector3(x, rock.Ridge, -0.46f + rock.Sweep),
            frame * new Vector3(x, rock.Ridge - 0.47f, 1.91f + rock.Sweep),
            frame * new Vector3(x, eave + RearEaveThickness, rear - 0.22f),
            KeyIntoRock(bed, frame * new Vector3(x, 0f, rear)),
            KeyIntoRock(bed, frame * new Vector3(x, 0f, 2.72f + rock.Sweep * 0.35f)),
            frame * new Vector3(x, eave + 0.21f, 2.42f + rock.Sweep * 0.24f),
            frame * new Vector3(x, eave - 0.03f, 0.62f + rock.Sweep),
        ];
    }

    private static void ConnectRock(MeshBuilder mesh, Vector3[] a, Vector3[] b, int section)
    {
        float weathering = 0.97f + 0.06f * Mathf.Cos(section * 1.63f);
        for (int edge = 0; edge < a.Length; edge++)
        {
            int next = (edge + 1) % a.Length;
            var tint = Basalt * (OverhangFaceTones[edge] * weathering);
            mesh.Quad(a[edge], a[next], b[next], b[edge], tint);
        }
    }

    private static void EndFace(MeshBuilder mesh, Transform3D frame, Vector3[] section, Vector3 outward)
    {
        var plane = new Vector2[section.Length];
        var inverse = frame.AffineInverse();
        for (int i = 0; i < section.Length; i++)
        {
            var point = inverse * section[i];
            plane[i] = new Vector2(point.Z, point.Y);
        }
        var indices = Geometry2D.TriangulatePolygon(plane);
        if (indices.Length != (section.Length - 2) * 3)
            throw new InvalidOperationException($"The basalt overhang end profile at {section[0]} is not a simple polygon.");
        for (int i = 0; i < indices.Length; i += 3)
        {
            var a = section[indices[i]];
            var b = section[indices[i + 1]];
            var c = section[indices[i + 2]];
            if ((b - a).Cross(c - a).Dot(outward) < 0f)
                (b, c) = (c, b);
            mesh.Triangle(a, b, c, Basalt.Darkened(0.13f));
        }
    }

    private static Vector3 KeyIntoRock(BedrockBearing bed, Vector3 point) =>
        point with { Y = Mathf.Min(point.Y, bed.Seat(point)) - FoundationKey };

    private static void ValidateFrame(Transform3D frame)
    {
        if (!frame.IsFinite() || !frame.Basis.Y.IsEqualApprox(Vector3.Up) ||
            !frame.Basis.X.IsEqualApprox(Vector3.Up.Cross(frame.Basis.Z)) ||
            !Mathf.IsZeroApprox(frame.Basis.Z.Y) || !Mathf.IsEqualApprox(frame.Basis.Z.LengthSquared(), 1f))
            throw new ArgumentException("Regional masonry and rock require an upright rigid frame.", nameof(frame));
    }
}
