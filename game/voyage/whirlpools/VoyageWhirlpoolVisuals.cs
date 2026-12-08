using Godot;
using System;
using Watcher.Domain.Voyage;

internal sealed class VoyageWhirlpoolVisuals
{
    private const int MaxMistInstances = 48;
    private const int MaxSplashInstances = 96;
    private const int MaxDebrisInstances = 64;
    private const int MaxRingInstances = WhirlpoolSettings.HardSlotLimit * 2;
    private const int SurfaceAnchorCount = 6;
    private const float SurfaceAnchorRadius = 0.55f;
    private const float SurfaceGridSpan = 0.5f;
    private const float MistVisibleRangeMeters = 920f;
    private const float SplashVisibleRangeMeters = 460f;
    private const float DebrisVisibleRangeMeters = 225f;
    private const string MistShaderPath = "res://game/voyage/whirlpools/whirlpool_mist.gdshader";
    private const string SplashShaderPath = "res://game/voyage/whirlpools/whirlpool_splash.gdshader";
    private const string DebrisShaderPath = "res://game/voyage/whirlpools/whirlpool_debris.gdshader";
    private const string RingShaderPath = "res://game/voyage/whirlpools/whirlpool_debug_ring.gdshader";

    private static readonly StringName MistTimeParam = "mist_time";
    private static readonly StringName MistSkyFillParam = "mist_sky_fill";
    private static readonly StringName MistSunColorParam = "mist_sun_color";
    private static readonly StringName MistSunDirParam = "mist_sun_dir";
    private static readonly StringName SplashTimeParam = "splash_time";
    private static readonly StringName SplashSkyFillParam = "splash_sky_fill";
    private static readonly StringName SplashSunColorParam = "splash_sun_color";
    private static readonly StringName SplashSunDirParam = "splash_sun_dir";

    private readonly MultiMeshInstance3D _mistNode;
    private readonly MultiMesh _mistMesh;
    private readonly ShaderMaterial _mistMaterial;

    private readonly MultiMeshInstance3D _splashNode;
    private readonly MultiMesh _splashMesh;
    private readonly ShaderMaterial _splashMaterial;

    private readonly MultiMeshInstance3D _debrisNode;
    private readonly MultiMesh _debrisMesh;

    private readonly MultiMeshInstance3D _ringNode;
    private readonly MultiMesh _ringMesh;

    private readonly bool _enabled;
    private readonly Ocean _sea;

    internal VoyageWhirlpoolVisuals(Node3D parent, Ocean sea)
    {
        ArgumentNullException.ThrowIfNull(parent);
        _sea = sea ?? throw new ArgumentNullException(nameof(sea));
        _enabled = DisplayServer.GetName() != "headless";
        if (!_enabled) return;

        (_mistNode, _mistMesh, _mistMaterial) = CreateQuadBatch(parent, "WhirlpoolMistBatch", MistShaderPath, MaxMistInstances, 400f);
        (_splashNode, _splashMesh, _splashMaterial) = CreateQuadBatch(parent, "WhirlpoolSplashBatch", SplashShaderPath, MaxSplashInstances, 300f);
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
        bool showDebugRings,
        Func<Vector2, float> seaLevelAtChart = null)
    {
        if (!_enabled) return;
        if (slots.Length == 0)
        {
            HideAll();
            return;
        }
        Span<float> corrections = stackalloc float[WhirlpoolSettings.HardSlotLimit * SurfaceAnchorCount];
        SampleSurfaceCorrections(slots, origin, new(cameraPos.X, cameraPos.Z), corrections);
        UpdateMist(slots, origin, cameraPos, waveClock, skyFill, sunColor, sunDir, qualityScale, corrections);
        UpdateSplashes(slots, origin, cameraPos, waveClock, skyFill, sunColor, sunDir, qualityScale, corrections);
        UpdateDebris(slots, director, origin, cameraPos, qualityScale, corrections);
        UpdateDebugRings(slots, origin, seaLevelY, showDebugRings, seaLevelAtChart);
    }

    private void SampleSurfaceCorrections(ReadOnlySpan<WhirlpoolSlot> slots, Vector2 origin, Vector2 cameraPos,
        Span<float> corrections)
    {
        Span<Vector3> anchors = stackalloc Vector3[SurfaceAnchorCount];
        for (int i = 0; i < slots.Length; i++)
        {
            ref readonly var slot = ref slots[i];
            float range = slot.MistIntensity > 0.02f ? MistVisibleRangeMeters : SplashVisibleRangeMeters;
            Vector2 chartCenter = new(slot.ChartX, slot.ChartZ);
            if (slot.Strength <= 0.02f || (chartCenter - origin).DistanceSquaredTo(cameraPos) > range * range) continue;
            FillSurfaceAnchors(in slot, chartCenter, origin, anchors);
            _sea.SampleRenderedDepths(anchors, corrections.Slice(i * SurfaceAnchorCount, SurfaceAnchorCount));
        }
    }

    private static void FillSurfaceAnchors(in WhirlpoolSlot slot, Vector2 center, Vector2 origin, Span<Vector3> anchors)
    {
        Vector2 majorAxis = new(slot.EllipseCos, slot.EllipseSin);
        Vector2 minorAxis = new Vector2(-slot.EllipseSin, slot.EllipseCos) / slot.InvAspect;
        for (int i = 0; i < anchors.Length; i++)
        {
            float angle = i * (Mathf.Tau / SurfaceAnchorCount);
            Vector2 chart = center + (Mathf.Cos(angle) * majorAxis + Mathf.Sin(angle) * minorAxis)
                * (slot.OuterRadius * SurfaceAnchorRadius);
            float ownHeight = WhirlpoolField.SampleSlotSurface(in slot, chart.X, chart.Y, SurfaceGridSpan).Height;
            anchors[i] = new(chart.X - origin.X, ownHeight, chart.Y - origin.Y);
        }
    }

    private static float SurfaceCorrection(ReadOnlySpan<float> corrections, int slotIndex, float angle)
    {
        float index = Mathf.PosMod(angle * (SurfaceAnchorCount / Mathf.Tau), SurfaceAnchorCount);
        int start = Math.Min((int)index, SurfaceAnchorCount - 1);
        int offset = slotIndex * SurfaceAnchorCount;
        return Mathf.Lerp(corrections[offset + start], corrections[offset + (start + 1) % SurfaceAnchorCount], index - start);
    }

    internal void Release()
    {
        if (!_enabled) return;
        FreeNode(_mistNode);
        FreeNode(_splashNode);
        FreeNode(_debrisNode);
        FreeNode(_ringNode);
    }

    private void HideAll()
    {
        if (_mistNode.Visible) _mistNode.Hide();
        if (_splashNode.Visible) _splashNode.Hide();
        if (_debrisNode.Visible) _debrisNode.Hide();
        if (_ringNode.Visible) _ringNode.Hide();
    }

    private void UpdateMist(
        ReadOnlySpan<WhirlpoolSlot> slots,
        Vector2 origin,
        Vector3 cameraPos,
        float waveClock,
        Vector3 skyFill,
        Vector3 sunColor,
        Vector3 sunDir,
        float qualityScale,
        ReadOnlySpan<float> corrections)
    {
        int written = 0;
        float rangeSq = MistVisibleRangeMeters * MistVisibleRangeMeters;
        float densityScale = Mathf.Clamp(qualityScale, 0.35f, 1f);

        for (int i = 0; i < slots.Length && written < MaxMistInstances; i++)
        {
            ref readonly var slot = ref slots[i];
            if (slot.MistIntensity <= 0.02f || slot.Strength <= 0.02f) continue;

            Vector2 localCenter = new Vector2(slot.ChartX, slot.ChartZ) - origin;
            float distSq = localCenter.DistanceSquaredTo(new(cameraPos.X, cameraPos.Z));
            if (distSq > rangeSq) continue;

            int desired = slot.Tier switch
            {
                WhirlpoolTier.ExtraLarge => 26,
                WhirlpoolTier.Large => 18,
                WhirlpoolTier.Medium => 10,
                _ => 6,
            };
            int count = Math.Min(MaxMistInstances - written, Math.Max(3, Mathf.RoundToInt(desired * densityScale)));
            float spin = slot.SpinSign;
            Vector2 axisA = new(slot.EllipseCos, slot.EllipseSin);
            Vector2 axisB = new(-axisA.Y, axisA.X);
            float invAspect = slot.InvAspect;

            for (int k = 0; k < count; k++)
            {
                float frac = (k + 0.5f) / count;
                float hash = Hash01(slot.Id, k);
                float rho = Mathf.Lerp(0.24f, 0.80f, hash);
                float angle = frac * Mathf.Tau + spin * (slot.Phase * 0.95f + hash * 1.4f);
                Vector2 ell = new(Mathf.Cos(angle) * rho, Mathf.Sin(angle) * rho);
                Vector2 offset = (ell.X * axisA + (ell.Y / invAspect) * axisB) * slot.OuterRadius;
                Vector2 chartPt = new Vector2(slot.ChartX, slot.ChartZ) + offset;

                float surfY = SurfaceCorrection(corrections, i, angle)
                    + WhirlpoolField.SampleSlotSurface(in slot, chartPt.X, chartPt.Y, 1f).Height;
                float width = slot.OuterRadius * Mathf.Lerp(0.22f, 0.38f, Hash01(slot.Id + 31, k));
                float height = Mathf.Clamp(slot.OuterRadius * 0.085f + slot.Depth * 0.30f, 2.4f, 13.0f)
                    * Mathf.Lerp(0.75f, 1.20f, hash);

                Vector3 pos = new(localCenter.X + offset.X, surfY + height * 0.44f, localCenter.Y + offset.Y);
                var xform = new Transform3D(Basis.FromScale(new Vector3(width, height, 1f)), pos);
                float alpha = Mathf.Clamp(slot.Strength * slot.MistIntensity * 0.34f * (1f - 0.32f * rho), 0f, 0.50f);
                _mistMesh.SetInstanceTransform(written, xform);
                _mistMesh.SetInstanceCustomData(written, new Color(alpha, hash, frac, 1f));
                written++;
            }
        }

        _mistMesh.VisibleInstanceCount = written;
        _mistNode.Visible = written > 0;
        if (written <= 0) return;
        _mistMaterial.SetShaderParameter(MistTimeParam, waveClock);
        _mistMaterial.SetShaderParameter(MistSkyFillParam, skyFill);
        _mistMaterial.SetShaderParameter(MistSunColorParam, sunColor);
        _mistMaterial.SetShaderParameter(MistSunDirParam, sunDir);
    }

    private void UpdateSplashes(
        ReadOnlySpan<WhirlpoolSlot> slots,
        Vector2 origin,
        Vector3 cameraPos,
        float waveClock,
        Vector3 skyFill,
        Vector3 sunColor,
        Vector3 sunDir,
        float qualityScale,
        ReadOnlySpan<float> corrections)
    {
        int written = 0;
        float rangeSq = SplashVisibleRangeMeters * SplashVisibleRangeMeters;
        float densityScale = Mathf.Clamp(qualityScale, 0.35f, 1f);

        for (int i = 0; i < slots.Length && written < MaxSplashInstances; i++)
        {
            ref readonly var slot = ref slots[i];
            if (slot.Strength <= 0.03f) continue;

            Vector2 localCenter = new Vector2(slot.ChartX, slot.ChartZ) - origin;
            float distSq = localCenter.DistanceSquaredTo(new(cameraPos.X, cameraPos.Z));
            if (distSq > rangeSq) continue;

            int desired = slot.Tier switch
            {
                WhirlpoolTier.ExtraLarge => 38,
                WhirlpoolTier.Large => 28,
                WhirlpoolTier.Medium => 18,
                _ => 10,
            };
            int count = Math.Min(MaxSplashInstances - written, Math.Max(4, Mathf.RoundToInt(desired * densityScale)));
            float spin = slot.SpinSign;
            int arms = Math.Max(2, slot.ArmCount - 1);
            Vector2 axisA = new(slot.EllipseCos, slot.EllipseSin);
            Vector2 axisB = new(-axisA.Y, axisA.X);
            float invAspect = slot.InvAspect;
            float tierSpeed = slot.Tier switch
            {
                WhirlpoolTier.ExtraLarge => 0.42f,
                WhirlpoolTier.Large => 0.54f,
                WhirlpoolTier.Medium => 0.72f,
                _ => 0.92f,
            };

            for (int k = 0; k < count; k++)
            {
                float h0 = Hash01(slot.Id + 503, k);
                float h1 = Hash01(slot.Id + 709, k);
                float h2 = Hash01(slot.Id + 911, k);
                float life = Mathf.PosMod(waveClock * tierSpeed * Mathf.Lerp(0.75f, 1.30f, h0) + h1, 1f);

                // Anchor bursts along the spiraling whitewater crests, keeping the pointed throat clean and unobstructed.
                float rhoBase = Mathf.Lerp(0.32f, 0.78f, h2 * h2 * 0.65f + h2 * 0.35f);
                float rho = Mathf.Clamp(rhoBase - life * 0.06f, 0.28f, 0.82f);
                int armIndex = k % arms;
                float armTheta = (armIndex * Mathf.Tau - spin * 8.6f * Mathf.Log(rho + 0.085f)) / arms;
                float angle = armTheta + spin * (slot.Phase * 1.15f + life * 0.42f) + (h0 - 0.5f) * 0.42f;

                Vector2 ell = new(Mathf.Cos(angle) * rho, Mathf.Sin(angle) * rho);
                Vector2 offset = (ell.X * axisA + (ell.Y / invAspect) * axisB) * slot.OuterRadius;
                Vector2 chartPt = new Vector2(slot.ChartX, slot.ChartZ) + offset;
                var surf = WhirlpoolField.SampleSlotSurface(in slot, chartPt.X, chartPt.Y, SurfaceGridSpan);
                Vector3 surfNormal = new Vector3(-surf.GradientX, 1f, -surf.GradientZ).Normalized();

                Vector2 radial2 = offset.LengthSquared() > 1e-3f ? offset.Normalized() : axisA;
                Vector2 tangent2 = new Vector2(-radial2.Y, radial2.X) * spin;
                Vector2 flow2 = (tangent2 - radial2 * 0.24f).Normalized();

                float baseScale = Mathf.Clamp(slot.OuterRadius * 0.085f + slot.Depth * 0.20f, 1.30f, 7.6f);
                float sizeGrow = Mathf.Lerp(0.65f, 1.28f, Mathf.SmoothStep(0f, 0.75f, life));
                float width = baseScale * Mathf.Lerp(1.15f, 1.75f, h1) * sizeGrow;
                float height = baseScale * Mathf.Lerp(0.42f, 0.74f, h0) * sizeGrow;

                // Lift cleanly off the sloped funnel surface along surface normal so quads never clip into the water wall.
                float arc = 4f * life * (1f - life);
                float lift = arc * Mathf.Clamp(slot.Depth * 0.11f + 0.45f, 0.55f, 2.5f) * Mathf.Lerp(0.75f, 1.25f, h2);
                float surfaceY = SurfaceCorrection(corrections, i, angle) + surf.Height;
                Vector3 basePos = new(localCenter.X + offset.X, surfaceY, localCenter.Y + offset.Y);
                Vector3 pos = basePos + surfNormal * (height * 0.48f + lift * 0.65f);

                // Basis columns: X = swirl tangent * width, Y = vertical scale (height), Z = radial outward stabilizer.
                var basis = new Basis(
                    new Vector3(flow2.X, 0f, flow2.Y) * width,
                    new Vector3(0f, height, 0f),
                    new Vector3(radial2.X, 0f, radial2.Y));

                float env = Mathf.SmoothStep(0f, 0.14f, life) * (1f - Mathf.SmoothStep(0.66f, 1f, life));
                float alpha = Mathf.Clamp(slot.Strength * slot.FoamIntensity * 0.68f * env, 0f, 0.80f);
                _splashMesh.SetInstanceTransform(written, new Transform3D(basis, pos));
                _splashMesh.SetInstanceCustomData(written, new Color(alpha, life, h1, spin));
                written++;
            }
        }

        _splashMesh.VisibleInstanceCount = written;
        _splashNode.Visible = written > 0;
        if (written <= 0) return;
        _splashMaterial.SetShaderParameter(SplashTimeParam, waveClock);
        _splashMaterial.SetShaderParameter(SplashSkyFillParam, skyFill);
        _splashMaterial.SetShaderParameter(SplashSunColorParam, sunColor);
        _splashMaterial.SetShaderParameter(SplashSunDirParam, sunDir);
    }

    private void UpdateDebris(
        ReadOnlySpan<WhirlpoolSlot> slots,
        VoyageWhirlpoolDirector director,
        Vector2 origin,
        Vector3 cameraPos,
        float qualityScale,
        ReadOnlySpan<float> corrections)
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
                float cycle = Mathf.PosMod(slot.Phase * 0.16f + h1, 1f);
                float rho = Mathf.Lerp(0.86f, 0.18f, cycle);
                float fade = Mathf.SmoothStep(0f, 0.12f, cycle) * (1f - Mathf.SmoothStep(0.84f, 1f, cycle)) * slot.Strength;
                float angle = h2 * Mathf.Tau + spin * (slot.Phase * (0.85f + 1.15f * (1f - rho)));

                Vector2 ell = new(Mathf.Cos(angle) * rho, Mathf.Sin(angle) * rho);
                Vector2 offset = (ell.X * axisA + (ell.Y / invAspect) * axisB) * slot.OuterRadius;
                Vector2 chartPt = new Vector2(slot.ChartX, slot.ChartZ) + offset;
                var surf = WhirlpoolField.SampleSlotSurface(in slot, chartPt.X, chartPt.Y, SurfaceGridSpan);

                Vector3 normal = new Vector3(-surf.GradientX, 1f, -surf.GradientZ).Normalized();
                Vector3 tangent = new Vector3(-spin * ell.Y, 0f, spin * ell.X).Normalized();
                Vector3 right = normal.Cross(tangent).Normalized();
                tangent = right.Cross(normal).Normalized();
                float size = Mathf.Lerp(0.55f, 1.45f, Hash01(slot.Id + 311, k));
                var basis = new Basis(right * size, normal * (size * 0.5f), tangent * (size * 1.45f));
                float surfaceY = SurfaceCorrection(corrections, i, angle) + surf.Height;
                Vector3 pos = new(localCenter.X + offset.X, surfaceY + 0.04f, localCenter.Y + offset.Y);

                _debrisMesh.SetInstanceTransform(written, new Transform3D(basis, pos));
                _debrisMesh.SetInstanceCustomData(written, new Color(h2 > 0.55f ? 1f : 0f, fade, 0f, 0f));
                written++;
            }
        }

        _debrisMesh.VisibleInstanceCount = written;
        _debrisNode.Visible = written > 0;
    }

    private void UpdateDebugRings(ReadOnlySpan<WhirlpoolSlot> slots, Vector2 origin, float seaLevelY, bool visible,
        Func<Vector2, float> seaLevelAtChart)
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
            float slotSeaLevel = seaLevelAtChart != null ? seaLevelAtChart(new(slot.ChartX, slot.ChartZ)) : seaLevelY;
            float angle = Mathf.Atan2(slot.EllipseSin, slot.EllipseCos);
            float minorRatio = 1f / slot.InvAspect;

            WriteRing(written++, local, slotSeaLevel + 0.35f, slot.OuterRadius, minorRatio, angle, new Color(0.18f, 0.88f, 0.96f, 0.85f));
            WriteRing(written++, local, slotSeaLevel - slot.Depth * slot.Strength * 0.45f + 0.35f, slot.CoreRadius, minorRatio, angle, new Color(0.98f, 0.42f, 0.16f, 0.92f));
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

    private static (MultiMeshInstance3D, MultiMesh, ShaderMaterial) CreateQuadBatch(
        Node3D parent, string name, string shaderPath, int maxInstances, float extraCullMargin)
    {
        var quad = new QuadMesh { Size = Vector2.One };
        var material = new ShaderMaterial
        {
            Shader = GD.Load<Shader>(shaderPath) ?? throw new InvalidOperationException($"Missing shader {shaderPath}."),
        };
        var multi = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseCustomData = true,
            Mesh = quad,
            InstanceCount = maxInstances,
            VisibleInstanceCount = 0,
        };
        var node = new MultiMeshInstance3D
        {
            Name = name,
            Multimesh = multi,
            MaterialOverride = material,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            ExtraCullMargin = extraCullMargin,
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
