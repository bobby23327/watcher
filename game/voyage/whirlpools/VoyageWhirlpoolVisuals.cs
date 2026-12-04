using Godot;
using System;
using Watcher.Domain.Voyage;

internal sealed class VoyageWhirlpoolVisuals
{
    private const int MaxMistInstances = 64;
    private const int MaxDebrisInstances = 64;
    private const int MaxRingInstances = WhirlpoolSettings.HardSlotLimit * 2;
    private const float MistVisibleRangeMeters = 920f;
    private const float DebrisVisibleRangeMeters = 225f;
    private const string MistShaderPath = "res://game/voyage/whirlpools/whirlpool_mist.gdshader";
    private const string DebrisShaderPath = "res://game/voyage/whirlpools/whirlpool_debris.gdshader";
    private const string RingShaderPath = "res://game/voyage/whirlpools/whirlpool_debug_ring.gdshader";

    private readonly MultiMeshInstance3D _mistNode;
    private readonly MultiMesh _mistMesh;
    private readonly ShaderMaterial _mistMaterial;

    private readonly MultiMeshInstance3D _debrisNode;
    private readonly MultiMesh _debrisMesh;

    private readonly MultiMeshInstance3D _ringNode;
    private readonly MultiMesh _ringMesh;

    private readonly bool _enabled;

    internal VoyageWhirlpoolVisuals(Node3D parent)
    {
        ArgumentNullException.ThrowIfNull(parent);
        _enabled = DisplayServer.GetName() != "headless";
        if (!_enabled) return;

        (_mistNode, _mistMesh, _mistMaterial) = CreateMistBatch(parent);
        (_debrisNode, _debrisMesh) = CreateDebrisBatch(parent);
        (_ringNode, _ringMesh) = CreateRingBatch(parent);
    }

    internal void Present(
        ReadOnlySpan<WhirlpoolSlot> slots,
        VoyageWhirlpoolDirector director,
        Vector2 origin,
        float seaLevelY,
        Vector3 cameraPos,
        float waveClock,
        Vector3 skyFill,
        Vector3 sunColor,
        Vector3 sunDir,
        float qualityScale,
        bool showDebugRings)
    {
        if (!_enabled) return;
        if (slots.Length == 0)
        {
            HideAll();
            return;
        }
        UpdateMist(slots, origin, seaLevelY, cameraPos, waveClock, skyFill, sunColor, sunDir, qualityScale);
        UpdateDebris(slots, director, origin, seaLevelY, cameraPos, qualityScale);
        UpdateDebugRings(slots, origin, seaLevelY, showDebugRings);
    }

    internal void Release()
    {
        if (!_enabled) return;
        FreeNode(_mistNode);
        FreeNode(_debrisNode);
        FreeNode(_ringNode);
    }

    private void HideAll()
    {
        if (_mistNode.Visible) _mistNode.Hide();
        if (_debrisNode.Visible) _debrisNode.Hide();
        if (_ringNode.Visible) _ringNode.Hide();
    }

    private void UpdateMist(
        ReadOnlySpan<WhirlpoolSlot> slots,
        Vector2 origin,
        float seaLevelY,
        Vector3 cameraPos,
        float waveClock,
        Vector3 skyFill,
        Vector3 sunColor,
        Vector3 sunDir,
        float qualityScale)
    {
        int written = 0;
        float rangeSq = MistVisibleRangeMeters * MistVisibleRangeMeters;
        float densityScale = Mathf.Clamp(qualityScale, 0.35f, 1f);

        for (int i = 0; i < slots.Length && written < MaxMistInstances; i++)
        {
            ref readonly var slot = ref slots[i];
            if (slot.MistIntensity <= 0.01f || slot.Strength <= 0.02f) continue;

            Vector2 localCenter = new Vector2(slot.ChartX, slot.ChartZ) - origin;
            float distSq = localCenter.DistanceSquaredTo(new(cameraPos.X, cameraPos.Z));
            if (distSq > rangeSq) continue;

            int desired = slot.Tier == WhirlpoolTier.ExtraLarge ? 36 : 22;
            int count = Math.Min(MaxMistInstances - written, Math.Max(4, Mathf.RoundToInt(desired * densityScale)));
            float spin = slot.SpinSign;
            Vector2 axisA = new(slot.EllipseCos, slot.EllipseSin);
            Vector2 axisB = new(-axisA.Y, axisA.X);
            float invAspect = slot.InvAspect;

            for (int k = 0; k < count; k++)
            {
                float frac = (k + 0.5f) / count;
                float hash = Hash01(slot.Id, k);
                float rho = Mathf.Lerp(0.32f, 0.88f, hash);
                float angle = frac * Mathf.Tau + spin * (slot.Phase * 0.72f + hash * 1.4f);
                Vector2 ell = new(Mathf.Cos(angle) * rho, Mathf.Sin(angle) * rho);
                Vector2 offset = (ell.X * axisA + (ell.Y / invAspect) * axisB) * slot.OuterRadius;
                Vector2 chartPt = new Vector2(slot.ChartX, slot.ChartZ) + offset;

                float surfY = seaLevelY + WhirlpoolField.SampleSlotSurface(in slot, chartPt.X, chartPt.Y, 1f).Height;
                float width = slot.OuterRadius * Mathf.Lerp(0.24f, 0.42f, Hash01(slot.Id + 31, k));
                float height = Mathf.Clamp(slot.OuterRadius * 0.085f + slot.Depth * 0.32f, 3.8f, 13.5f)
                    * Mathf.Lerp(0.75f, 1.20f, hash);

                Vector3 pos = new(localCenter.X + offset.X, surfY + height * 0.28f, localCenter.Y + offset.Y);
                var xform = new Transform3D(Basis.FromScale(new Vector3(width, height, 1f)), pos);
                float alpha = Mathf.Clamp(slot.Strength * slot.MistIntensity * 0.34f * (1f - 0.35f * rho), 0f, 0.52f);
                _mistMesh.SetInstanceTransform(written, xform);
                _mistMesh.SetInstanceCustomData(written, new Color(alpha, hash, frac, 1f));
                written++;
            }
        }

        _mistMesh.VisibleInstanceCount = written;
        _mistNode.Visible = written > 0;
        if (written <= 0) return;
        _mistMaterial.SetShaderParameter("mist_time", waveClock);
        _mistMaterial.SetShaderParameter("mist_sky_fill", skyFill);
        _mistMaterial.SetShaderParameter("mist_sun_color", sunColor);
        _mistMaterial.SetShaderParameter("mist_sun_dir", sunDir);
    }

    private void UpdateDebris(
        ReadOnlySpan<WhirlpoolSlot> slots,
        VoyageWhirlpoolDirector director,
        Vector2 origin,
        float seaLevelY,
        Vector3 cameraPos,
        float qualityScale)
    {
        int written = 0;
        float rangeSq = DebrisVisibleRangeMeters * DebrisVisibleRangeMeters;
        float density = Mathf.Clamp(qualityScale * director.Config.DebrisDensityMultiplier, 0f, 2f);

        for (int i = 0; i < slots.Length && written < MaxDebrisInstances; i++)
        {
            ref readonly var slot = ref slots[i];
            if (slot.Strength <= 0.02f) continue;

            Vector2 localCenter = new Vector2(slot.ChartX, slot.ChartZ) - origin;
            float distSq = localCenter.DistanceSquaredTo(new(cameraPos.X, cameraPos.Z));
            if (distSq > rangeSq) continue;

            int baseCount = director.DebrisCountForSlot(i);
            int count = Math.Min(MaxDebrisInstances - written, Mathf.RoundToInt(baseCount * density));
            if (count <= 0) continue;

            float spin = slot.SpinSign;
            Vector2 axisA = new(slot.EllipseCos, slot.EllipseSin);
            Vector2 axisB = new(-axisA.Y, axisA.X);
            float invAspect = slot.InvAspect;

            for (int k = 0; k < count; k++)
            {
                float h1 = Hash01(slot.Id + 97, k);
                float h2 = Hash01(slot.Id + 193, k);
                float cycle = Mathf.PosMod(slot.Phase * 0.14f + h1, 1f);
                float rho = Mathf.Lerp(0.86f, 0.24f, cycle);
                float fade = Mathf.SmoothStep(0f, 0.12f, cycle) * (1f - Mathf.SmoothStep(0.84f, 1f, cycle)) * slot.Strength;
                float angle = h2 * Mathf.Tau + spin * (slot.Phase * (0.65f + 0.85f * (1f - rho)));

                Vector2 ell = new(Mathf.Cos(angle) * rho, Mathf.Sin(angle) * rho);
                Vector2 offset = (ell.X * axisA + (ell.Y / invAspect) * axisB) * slot.OuterRadius;
                Vector2 chartPt = new Vector2(slot.ChartX, slot.ChartZ) + offset;
                var surf = WhirlpoolField.SampleSlotSurface(in slot, chartPt.X, chartPt.Y, 0.5f);

                Vector3 normal = new Vector3(-surf.GradientX, 1f, -surf.GradientZ).Normalized();
                Vector3 tangent = new Vector3(-spin * ell.Y, 0f, spin * ell.X).Normalized();
                Vector3 right = normal.Cross(tangent).Normalized();
                tangent = right.Cross(normal).Normalized();
                float size = Mathf.Lerp(0.55f, 1.45f, Hash01(slot.Id + 311, k));
                var basis = new Basis(right * size, normal * (size * 0.5f), tangent * (size * 1.45f));
                Vector3 pos = new(localCenter.X + offset.X, seaLevelY + surf.Height + 0.04f, localCenter.Y + offset.Y);

                _debrisMesh.SetInstanceTransform(written, new Transform3D(basis, pos));
                _debrisMesh.SetInstanceCustomData(written, new Color(h2 > 0.55f ? 1f : 0f, fade, 0f, 0f));
                written++;
            }
        }

        _debrisMesh.VisibleInstanceCount = written;
        _debrisNode.Visible = written > 0;
    }

    private void UpdateDebugRings(ReadOnlySpan<WhirlpoolSlot> slots, Vector2 origin, float seaLevelY, bool visible)
    {
        if (!visible)
        {
            if (_ringNode.Visible) _ringNode.Hide();
            return;
        }
        int written = 0;
        for (int i = 0; i < slots.Length && written + 2 <= MaxRingInstances; i++)
        {
            ref readonly var slot = ref slots[i];
            Vector2 local = new Vector2(slot.ChartX, slot.ChartZ) - origin;
            float angle = Mathf.Atan2(slot.EllipseSin, slot.EllipseCos);
            float minorRatio = 1f / slot.InvAspect;

            WriteRing(written++, local, seaLevelY + 0.35f, slot.OuterRadius, minorRatio, angle, new Color(0.18f, 0.88f, 0.96f, 0.85f));
            WriteRing(written++, local, seaLevelY - slot.Depth * slot.Strength * 0.45f + 0.35f, slot.CoreRadius, minorRatio, angle, new Color(0.98f, 0.42f, 0.16f, 0.92f));
        }
        _ringMesh.VisibleInstanceCount = written;
        _ringNode.Visible = written > 0;
    }

    private void WriteRing(int index, Vector2 localCenter, float y, float radius, float minorRatio, float yaw, Color color)
    {
        var basis = Basis.FromEuler(new Vector3(0f, -yaw, 0f)).Scaled(new Vector3(radius * 2f, 1f, radius * 2f * minorRatio));
        _ringMesh.SetInstanceTransform(index, new Transform3D(basis, new Vector3(localCenter.X, y, localCenter.Y)));
        _ringMesh.SetInstanceCustomData(index, color);
    }

    private static (MultiMeshInstance3D, MultiMesh, ShaderMaterial) CreateMistBatch(Node3D parent)
    {
        var quad = new QuadMesh { Size = Vector2.One };
        var material = new ShaderMaterial
        {
            Shader = GD.Load<Shader>(MistShaderPath) ?? throw new InvalidOperationException($"Missing shader {MistShaderPath}."),
        };
        var multi = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseCustomData = true,
            Mesh = quad,
            InstanceCount = MaxMistInstances,
            VisibleInstanceCount = 0,
        };
        var node = new MultiMeshInstance3D
        {
            Name = "WhirlpoolMistBatch",
            Multimesh = multi,
            MaterialOverride = material,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            ExtraCullMargin = 400f,
            Visible = false,
        };
        parent.AddChild(node);
        return (node, multi, material);
    }

    private static (MultiMeshInstance3D, MultiMesh) CreateDebrisBatch(Node3D parent)
    {
        var material = new ShaderMaterial
        {
            Shader = GD.Load<Shader>(DebrisShaderPath) ?? throw new InvalidOperationException($"Missing shader {DebrisShaderPath}."),
        };
        var multi = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseCustomData = true,
            Mesh = CreateDebrisChipMesh(),
            InstanceCount = MaxDebrisInstances,
            VisibleInstanceCount = 0,
        };
        var node = new MultiMeshInstance3D
        {
            Name = "WhirlpoolDebrisBatch",
            Multimesh = multi,
            MaterialOverride = material,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            ExtraCullMargin = 180f,
            Visible = false,
        };
        parent.AddChild(node);
        return (node, multi);
    }

    private static (MultiMeshInstance3D, MultiMesh) CreateRingBatch(Node3D parent)
    {
        var plane = new PlaneMesh { Size = Vector2.One };
        var material = new ShaderMaterial
        {
            Shader = GD.Load<Shader>(RingShaderPath) ?? throw new InvalidOperationException($"Missing shader {RingShaderPath}."),
        };
        var multi = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseCustomData = true,
            Mesh = plane,
            InstanceCount = MaxRingInstances,
            VisibleInstanceCount = 0,
        };
        var node = new MultiMeshInstance3D
        {
            Name = "WhirlpoolDebugRings",
            Multimesh = multi,
            MaterialOverride = material,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            ExtraCullMargin = 400f,
            Visible = false,
        };
        parent.AddChild(node);
        return (node, multi);
    }

    private static ArrayMesh CreateDebrisChipMesh()
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        // Simple tapered curved plank / kelp ribbon (4 triangles, low-poly, crisp silhouette).
        Vector3[] pts =
        [
            new(-0.22f, 0.00f, -0.50f), new(0.20f, 0.02f, -0.45f),
            new(-0.30f, 0.04f, 0.00f), new(0.28f, 0.03f, 0.05f),
            new(-0.14f, 0.01f, 0.50f), new(0.18f, 0.00f, 0.46f),
        ];
        int[] idx = [0, 1, 2, 1, 3, 2, 2, 3, 4, 3, 5, 4];
        for (int i = 0; i < idx.Length; i++)
        {
            st.SetNormal(Vector3.Up);
            st.AddVertex(pts[idx[i]]);
        }
        return st.Commit();
    }

    private static float Hash01(ulong id, int index)
    {
        ulong h = id * 0x9e3779b97f4a7c15UL ^ ((ulong)(uint)index * 0xbf58476d1ce4e5b9UL);
        h ^= h >> 30;
        h *= 0x94d049bb133111ebUL;
        h ^= h >> 31;
        return (h & 0xFFFFFFUL) / (float)0x1000000UL;
    }

    private static void FreeNode(Node node)
    {
        if (GodotObject.IsInstanceValid(node)) node.QueueFree();
    }
}
