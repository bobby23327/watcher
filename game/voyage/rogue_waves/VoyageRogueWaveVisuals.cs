using Godot;
using System;
using Watcher.Domain.Voyage;

internal sealed class VoyageRogueWaveVisuals
{
    private const int MaxSprayInstances = 220;
    private const int CrestAnchorCount = 5;
    private const float CrestAnchorLimit = 0.90f;
    private const float SprayGridSpan = 0.35f;
    private const float VisibleRangeMeters = 580f;
    private const string SprayShaderPath = "res://game/voyage/rogue_waves/rogue_wave_spray.gdshader";

    private static readonly StringName SprayTimeParam = "spray_time";
    private static readonly StringName SpraySkyFillParam = "spray_sky_fill";
    private static readonly StringName SpraySunColorParam = "spray_sun_color";
    private static readonly StringName SpraySunDirParam = "spray_sun_dir";

    private readonly MultiMeshInstance3D _sprayNode;
    private readonly MultiMesh _sprayMesh;
    private readonly ShaderMaterial _sprayMaterial;
    private readonly bool _enabled;
    private readonly Ocean _sea;

    internal VoyageRogueWaveVisuals(Node3D parent, Ocean sea)
    {
        ArgumentNullException.ThrowIfNull(parent);
        _sea = sea ?? throw new ArgumentNullException(nameof(sea));
        _enabled = DisplayServer.GetName() != "headless";
        if (!_enabled) return;

        var quad = new QuadMesh { Size = Vector2.One };
        _sprayMaterial = new ShaderMaterial
        {
            Shader = GD.Load<Shader>(SprayShaderPath) ?? throw new InvalidOperationException($"Missing shader {SprayShaderPath}."),
        };
        _sprayMesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseCustomData = true,
            Mesh = quad,
            InstanceCount = MaxSprayInstances,
            VisibleInstanceCount = 0,
        };
        _sprayNode = new MultiMeshInstance3D
        {
            Name = "RogueWaveSprayBatch",
            Multimesh = _sprayMesh,
            MaterialOverride = _sprayMaterial,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            ExtraCullMargin = 380f,
            Visible = false,
        };
        parent.AddChild(_sprayNode);
    }

    internal void Present(
        ReadOnlySpan<RogueWaveSlot> slots,
        Vector2 origin,
        Vector3 cameraPos,
        float waveClock,
        Vector2 windVelocity,
        Vector3 skyFill,
        Vector3 sunColor,
        Vector3 sunDir,
        float qualityScale)
    {
        if (!_enabled) return;
        if (slots.Length == 0)
        {
            if (_sprayNode.Visible) _sprayNode.Hide();
            return;
        }

        int written = 0;
        float density = Mathf.Clamp(qualityScale, 0.35f, 1f);
        Vector2 windDir = windVelocity.LengthSquared() > 1f ? windVelocity.Normalized() : Vector2.Zero;
        Span<float> crestCorrections = stackalloc float[CrestAnchorCount];

        for (int i = 0; i < slots.Length && written < MaxSprayInstances; i++)
        {
            ref readonly var slot = ref slots[i];
            if (slot.Strength <= 0.03f || slot.SprayIntensity <= 0.02f) continue;

            Vector2 localCenter = new Vector2(slot.ChartX, slot.ChartZ) - origin;
            float maxCheck = VisibleRangeMeters + slot.HalfLength;
            if (localCenter.DistanceSquaredTo(new(cameraPos.X, cameraPos.Z)) > maxCheck * maxCheck) continue;

            int baseDesired = slot.Tier switch
            {
                RogueWaveTier.MonsterWall => 148,
                RogueWaveTier.FreakWave => 112,
                _ => 76,
            };
            int count = Math.Min(MaxSprayInstances - written, Math.Max(10, Mathf.RoundToInt(baseDesired * density)));
            Vector2 dir = new(slot.DirX, slot.DirZ);
            Vector2 trans = new(-dir.Y, dir.X);
            Vector2 leanDir2 = windDir.LengthSquared() > 0.1f ? (dir * 0.72f + windDir * 0.45f).Normalized() : dir;
            SampleCrestCorrections(in slot, origin, dir, trans, crestCorrections);

            for (int k = 0; k < count; k++)
            {
                float h0 = Hash01(slot.Id + 307, k);
                float h1 = Hash01(slot.Id + 613, k);
                float h2 = Hash01(slot.Id + 919, k);
                bool isVeil = (k % 3) == 0;

                float cycleSpeed = isVeil ? Mathf.Lerp(0.46f, 0.78f, h0) : Mathf.Lerp(0.62f, 1.12f, h0);
                float life = Mathf.PosMod(waveClock * cycleSpeed + h1, 1f);

                // Distribute densely across the active crest ridge with organic jitter.
                float baseFrac = ((k + 0.5f) / count) * 2f - 1f;
                float tn = Mathf.Clamp(baseFrac * 0.86f + (h2 - 0.5f) * 0.11f, -CrestAnchorLimit, CrestAnchorLimit);
                float tMeters = tn * slot.HalfLength;
                float wEnv = 1f - tn * tn;
                float transEnv = wEnv * wEnv;

                var (bend, lobe) = RogueWaveField.SampleCrestRibbon(in slot, tMeters);
                // Anchor breaking plumes tightly along the sharp curling crest lip & jagged peaks!
                float sOffset = isVeil
                    ? bend + Mathf.Lerp(-0.6f, 3.8f, h0) + life * 2.6f
                    : bend + Mathf.Lerp(-1.4f, 2.8f, h1) + life * 1.4f;
                Vector2 chartPt = new Vector2(slot.ChartX, slot.ChartZ) + dir * sOffset + trans * tMeters;
                var surf = RogueWaveField.SampleSlotSurface(in slot, chartPt.X, chartPt.Y, SprayGridSpan);
                Vector3 surfNormal = new Vector3(-surf.GradientX, 1f, -surf.GradientZ).Normalized();

                // Tight, frothy crest spray bursts anchored directly into the breaking wave lip (no detached floating mist!).
                float peakScale = Mathf.Clamp(lobe * (0.78f + 0.36f * h2), 0.60f, 1.42f);
                float sizeGrow = Mathf.Lerp(0.76f, 1.20f, Mathf.SmoothStep(0f, 0.78f, life));
                float waveScale = Mathf.Clamp(slot.Height * 0.46f + 0.85f, 1.6f, 3.6f) * peakScale;

                float width = isVeil
                    ? waveScale * Mathf.Lerp(1.35f, 1.95f, h1) * sizeGrow
                    : waveScale * Mathf.Lerp(1.05f, 1.65f, h1) * sizeGrow;
                float height = isVeil
                    ? waveScale * Mathf.Lerp(0.70f, 1.08f, h0) * sizeGrow
                    : waveScale * Mathf.Lerp(0.58f, 0.96f, h0) * sizeGrow;

                float arc = 4f * life * (1f - life);
                float lift = isVeil
                    ? -height * 0.04f + arc * Mathf.Clamp(slot.Height * 0.24f, 0.45f, 1.25f)
                    : -height * 0.12f + arc * Mathf.Clamp(slot.Height * 0.18f, 0.35f, 0.95f);
                Vector2 localPt = chartPt - origin;
                float crestPosition = (tn + CrestAnchorLimit) / (2f * CrestAnchorLimit) * (CrestAnchorCount - 1);
                int anchor = Math.Min((int)crestPosition, CrestAnchorCount - 2);
                float correction = Mathf.Lerp(crestCorrections[anchor], crestCorrections[anchor + 1], crestPosition - anchor);
                Vector3 basePos = new(localPt.X, correction + surf.Height, localPt.Y);
                Vector3 pos = basePos + surfNormal * lift + new Vector3(leanDir2.X, 0f, leanDir2.Y) * (life * (isVeil ? 1.8f : 0.9f));

                var basis = new Basis(
                    new Vector3(trans.X, 0f, trans.Y) * width,
                    new Vector3(0f, height, 0f),
                    new Vector3(leanDir2.X, 0f, leanDir2.Y));

                float envLife = Mathf.SmoothStep(0f, 0.14f, life) * (1f - Mathf.SmoothStep(0.68f, 1f, life));
                float alphaBase = isVeil ? 0.76f : 0.90f;
                float alpha = Mathf.Clamp(slot.Strength * slot.SprayIntensity * transEnv * alphaBase * envLife * Mathf.Clamp(lobe, 0.68f, 1.42f), 0f, 0.94f);
                _sprayMesh.SetInstanceTransform(written, new Transform3D(basis, pos));
                _sprayMesh.SetInstanceCustomData(written, new Color(alpha, life, h1, isVeil ? 1f : 0f));
                written++;
            }
        }

        _sprayMesh.VisibleInstanceCount = written;
        _sprayNode.Visible = written > 0;
        if (written <= 0) return;
        _sprayMaterial.SetShaderParameter(SprayTimeParam, waveClock);
        _sprayMaterial.SetShaderParameter(SpraySkyFillParam, skyFill);
        _sprayMaterial.SetShaderParameter(SpraySunColorParam, sunColor);
        _sprayMaterial.SetShaderParameter(SpraySunDirParam, sunDir);
    }

    private void SampleCrestCorrections(in RogueWaveSlot slot, Vector2 origin, Vector2 dir, Vector2 trans, Span<float> corrections)
    {
        Span<Vector3> anchors = stackalloc Vector3[CrestAnchorCount];
        Vector2 center = new(slot.ChartX, slot.ChartZ);
        for (int i = 0; i < anchors.Length; i++)
        {
            float t = Mathf.Lerp(-CrestAnchorLimit, CrestAnchorLimit, (float)i / (anchors.Length - 1)) * slot.HalfLength;
            var (bend, _) = RogueWaveField.SampleCrestRibbon(in slot, t);
            Vector2 chart = center + dir * bend + trans * t;
            float ownHeight = RogueWaveField.SampleSlotSurface(in slot, chart.X, chart.Y, SprayGridSpan).Height;
            anchors[i] = new(chart.X - origin.X, ownHeight, chart.Y - origin.Y);
        }
        // The depth query subtracts the single-wave height so each sprite keeps its own crest profile.
        _sea.SampleRenderedDepths(anchors, corrections);
    }

    internal void Release()
    {
        if (_enabled && GodotObject.IsInstanceValid(_sprayNode)) _sprayNode.QueueFree();
    }

    private static float Hash01(ulong id, int index)
    {
        ulong h = id * 0x9e3779b97f4a7c15UL ^ ((ulong)(uint)index * 0xbf58476d1ce4e5b9UL);
        h ^= h >> 30;
        h *= 0x94d049bb133111ebUL;
        h ^= h >> 31;
        return (h & 0xFFFFFFUL) / (float)0x1000000UL;
    }
}
