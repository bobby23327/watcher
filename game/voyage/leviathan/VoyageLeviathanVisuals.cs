using Godot;
using System;
using System.Runtime.InteropServices;

internal sealed class VoyageLeviathanVisuals
{
    private const int MaxBeasts = 3;
    private const int MaxSplashInstances = 420;
    private const int FloatsPerInstance = 16;
    private const float SprayRange = 700f;
    private const float SprayFadeStart = SprayRange - 150f;
    private const float SprayCullMargin = 40f;
    private const float MinSprayOpacity = 0.012f;
    private const float Gravity = 9.81f;
    private const float GoldenAngleTurns = 0.61803398875f;
    private const float RingSpacingPerMeter = 0.085f;
    private const float BallisticStartMaxRadii = 0.60f;
    private const float BallisticTravelMaxRadii = 3.15f;
    private const int SprayAfterSea = 3;
    internal const string SkinShader = "res://game/voyage/leviathan/leviathan_skin.gdshader";
    internal const string SplashShader = "res://game/voyage/leviathan/leviathan_splash.gdshader";

    private static readonly StringName SpineActiveParam = "spine_active";
    private static readonly StringName SpinePosParam = "spine_pos";
    private static readonly StringName SpineUpParam = "spine_up";
    private static readonly StringName WetParam = "wet_state";
    private static readonly StringName OpacityParam = "fade_alpha";
    private static readonly StringName ClockParam = "splash_clock";
    private static readonly StringName WaterParam = "sea_level_y";
    private static readonly StringName SkyParam = "splash_sky_fill";
    private static readonly StringName SunColorParam = "splash_sun_color";
    private static readonly StringName SunDirParam = "splash_sun_dir";

    private static readonly Vector3[] DrainSockets =
    [
        new(-2.40f, -1.78f, -5.60f), new(2.40f, -1.78f, -5.60f),
        new(-4.85f, -2.20f, -4.40f), new(4.85f, -2.20f, -4.40f),
        new(-5.10f,  0.08f, 17.10f), new(5.10f,  0.08f, 17.10f),
        new(-1.84f, -1.18f, -15.20f), new(1.84f, -1.18f, -15.20f),
        new(-0.52f, -0.71f, 12.60f), new(0.52f, -0.71f, 12.60f),
    ];

    private readonly float[] _splashBuffer;
    private BeastView[] _beasts;
    private MultiMeshInstance3D _splashNode;
    private MultiMesh _splashMesh;
    private ShaderMaterial _splashMaterial;
    private Node3D _preparationHost, _preparationSources;
    private RegionalGraphicsWarmup _preparation;
    private Aabb _splashBounds;
    private Vector3 _splashOffset;
    private float _splashWaterY;
    private float _splashWaterYSum;
    private int _written;

    internal int ActiveVisibleBeasts { get; private set; }
    internal int ActiveSplashInstances { get; private set; }

    private enum SplashMode { Eruption, Curtain, Crown, Crest }

    private readonly record struct SprayFrame(Vector2 Origin, float SeaY, Vector2 CameraXZ, float Clock, Vector2 Wind,
        Func<Vector2, float> SeaLevelAtChart)
    {
        internal float LevelAtChart(Vector2 chart) => SeaLevelAtChart != null ? SeaLevelAtChart(chart) : SeaY;
    }
    private readonly record struct BurstView(Vector2 Center, float Age, LeviathanBurstKind Kind);
    private readonly record struct Sprite(Vector3 Point, Vector2 Heading, Vector3 Up, Vector2 Lean, Vector2 Size);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct SplashSlot(Vector4 RowX, Vector4 RowY, Vector4 RowZ, Vector4 Data)
    {
        internal SplashSlot(Basis basis, Vector3 origin, Vector4 data)
            : this(Row(basis.Row0, origin.X), Row(basis.Row1, origin.Y), Row(basis.Row2, origin.Z), data) { }

        private static Vector4 Row(Vector3 axis, float offset) => new(axis.X, axis.Y, axis.Z, offset);
    }

    internal VoyageLeviathanVisuals(Node3D parent)
    {
        ArgumentNullException.ThrowIfNull(parent);
        if (DisplayServer.GetName() == "headless") return;

        Shader skin = LoadShader(SkinShader);
        ArrayMesh body = LeviathanMeshBuilder.Build();
        _beasts = new BeastView[MaxBeasts];
        for (int index = 0; index < _beasts.Length; index++) _beasts[index] = new(parent, body, skin, index);

        _splashBuffer = new float[MaxSplashInstances * FloatsPerInstance];
        _splashNode = CreateSplashBatch(MaxSplashInstances);
        _splashMaterial = (ShaderMaterial)_splashNode.MaterialOverride;
        _splashMesh = _splashNode.Multimesh;
        parent.AddChild(_splashNode);
        BeginPipelinePreparation(parent, body);
    }

    private static MultiMeshInstance3D CreateSplashBatch(int capacity)
    {
        var batch = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true,
            Mesh = new QuadMesh { Size = Vector2.One }, InstanceCount = capacity, VisibleInstanceCount = 0,
        };
        return new MultiMeshInstance3D
        {
            Name = "LeviathanSplashBatch", Multimesh = batch,
            MaterialOverride = new ShaderMaterial { Shader = LoadShader(SplashShader), RenderPriority = SprayAfterSea },
            TopLevel = true, PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.Off,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = false,
        };
    }

    internal static Node3D CreatePipelineSources(ArrayMesh body)
    {
        var root = new Node3D();
        root.AddChild(CreateBody(body, new ShaderMaterial { Shader = LoadShader(SkinShader) }, "LeviathanBody"));
        root.GetChild<Node3D>(0).Show();
        var splash = CreateSplashBatch(1);
        var slot = new SplashSlot(Basis.Identity, Vector3.Zero, new(1f, 0.5f, 0.5f, (float)SplashMode.Eruption));
        splash.Multimesh.Buffer = MemoryMarshal.Cast<SplashSlot, float>(MemoryMarshal.CreateReadOnlySpan(ref slot, 1)).ToArray();
        splash.Multimesh.VisibleInstanceCount = 1;
        splash.Show();
        root.AddChild(splash);
        return root;
    }

    private static MeshInstance3D CreateBody(ArrayMesh mesh, ShaderMaterial material, string name) => new()
    {
        Name = name, Mesh = mesh, MaterialOverride = material,
        TopLevel = true, PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.Off,
        CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = false,
    };

    private void BeginPipelinePreparation(Node3D parent, ArrayMesh body)
    {
        if (!RegionalGraphicsWarmup.Supported) return;
        _preparationSources = CreatePipelineSources(body);
        _preparationHost = parent;
        _preparation = RegionalGraphicsWarmup.Create(parent, _preparationSources, RegionalGraphicsWarmup.Pacing.SingleSurface);
        parent.TreeExiting += EndPipelinePreparation;
        parent.GetTree().ProcessFrame += AdvancePipelinePreparation;
    }

    private void AdvancePipelinePreparation()
    {
        if (_preparation.IsComplete) EndPipelinePreparation();
        else if (_preparation.CanAdvance && RegionalStreamFrameBudget.TryClaim(_preparationHost, RegionalStreamLane.VoyageObstacle))
            _preparation.Advance();
    }

    private void EndPipelinePreparation()
    {
        if (_preparation == null) return;
        _preparationHost.GetTree().ProcessFrame -= AdvancePipelinePreparation;
        _preparationHost.TreeExiting -= EndPipelinePreparation;
        _preparation.Dispose();
        _preparationSources.Free();
        _preparation = null;
        _preparationHost = _preparationSources = null;
    }

    internal void Present(
        ReadOnlySpan<LeviathanVisualPose> beasts, ReadOnlySpan<LeviathanSplashBurst> bursts,
        ReadOnlySpan<LeviathanRingVisualSpec> rings, Vector2 origin, float seaLevelY, Vector3 cameraPos,
        float waveClock, Vector2 windVelocity, Vector3 skyFill, Vector3 sunColor, Vector3 sunDir,
        float qualityScale, float delta = 1f / 60f, Func<Vector2, float> seaLevelAtChart = null)
    {
        if (_splashNode == null) return;
        if (!float.IsFinite(qualityScale)) throw new ArgumentOutOfRangeException(nameof(qualityScale));

        PresentBeasts(beasts, delta, waveClock);
        var frame = new SprayFrame(origin, seaLevelY, new(cameraPos.X, cameraPos.Z), waveClock, windVelocity, seaLevelAtChart);
        _written = 0;
        _splashWaterYSum = 0f;
        if (qualityScale > 0f) PopulateSplash(bursts, rings, in frame, Mathf.Min(qualityScale, 1f));
        PublishSplash(in frame, skyFill, sunColor, sunDir);
    }

    private void PresentBeasts(ReadOnlySpan<LeviathanVisualPose> beasts, float delta, float clock)
    {
        int count = 0;
        foreach (ref readonly LeviathanVisualPose pose in beasts)
        {
            if (!pose.Visible || pose.Opacity <= 0f) continue;
            if (!(pose.BodyLengthMeters > 0f) || !float.IsFinite(pose.BodyLengthMeters))
                throw new ArgumentOutOfRangeException(nameof(beasts), "A visible leviathan needs a positive finite length.");
            _beasts[count++].Present(in pose, delta, clock);
            if (count == MaxBeasts) break;
        }
        for (int index = count; index < ActiveVisibleBeasts; index++) _beasts[index].HideAndReset();
        ActiveVisibleBeasts = count;
    }

    private void PopulateSplash(ReadOnlySpan<LeviathanSplashBurst> bursts, ReadOnlySpan<LeviathanRingVisualSpec> rings,
        in SprayFrame frame, float density)
    {
        long demand = 0;
        foreach (ref readonly LeviathanSplashBurst burst in bursts)
            if (TryBurst(in burst, in frame, out var source)) demand += BurstDemand(source.Kind);
        foreach (ref readonly LeviathanRingVisualSpec ring in rings)
            if (TryRing(in ring, in frame, out _)) demand += RingDemand(ring.RadiusMeters);
        for (int index = 0; index < ActiveVisibleBeasts; index++) demand += CurtainDemand(_beasts[index].Pose);

        int capacity = Mathf.RoundToInt(Math.Min(demand, MaxSplashInstances) * density);
        if (capacity == 0) return;
        var budget = new SprayBudget(demand, capacity);
        foreach (ref readonly LeviathanSplashBurst burst in bursts)
            if (TryBurst(in burst, in frame, out var source))
                EmitBurst(in burst, in source, in frame, budget.Take(BurstDemand(source.Kind)));
        foreach (ref readonly LeviathanRingVisualSpec ring in rings)
            if (TryRing(in ring, in frame, out Vector2 center))
                EmitRing(in ring, center, in frame, budget.Take(RingDemand(ring.RadiusMeters)));
        for (int index = 0; index < ActiveVisibleBeasts; index++)
        {
            BeastView beast = _beasts[index];
            EmitCurtains(beast, in frame, budget.Take(CurtainDemand(beast.Pose)));
        }
    }

    private struct SprayBudget(long demand, int capacity)
    {
        private long _requested;
        private int _used;

        internal int Take(int requested)
        {
            // Distribute the fixed batch by demand so one splashdown cannot starve the ring or other beasts.
            _requested += requested;
            int throughGroup = (int)(_requested * capacity / demand);
            int count = throughGroup - _used;
            _used = throughGroup;
            return count;
        }
    }

    private static Shader LoadShader(string path) =>
        GD.Load<Shader>(path) ?? throw new InvalidOperationException($"Missing leviathan shader {path}.");

    private static bool TryBurst(in LeviathanSplashBurst burst, in SprayFrame frame, out BurstView source)
    {
        source = default;
        if (burst.Intensity <= MinSprayOpacity) return false;
        if (!(burst.DurationSeconds > 0f && burst.BaseRadiusMeters > 0f && burst.PeakHeightMeters >= 0f))
            throw new ArgumentOutOfRangeException(nameof(burst), "A live burst needs a positive duration and radius and a nonnegative height.");
        float age = (frame.Clock - burst.StartClock) / burst.DurationSeconds;
        Vector2 center = burst.ChartPosition - frame.Origin;
        float extent = burst.BaseRadiusMeters * (BallisticStartMaxRadii + BallisticTravelMaxRadii);
        if (age < 0f || age >= 1f || !InSprayRange(center, frame.CameraXZ, extent)) return false;
        source = new(center, age, (LeviathanBurstKind)burst.BurstKind);
        return true;
    }

    private static bool TryRing(in LeviathanRingVisualSpec ring, in SprayFrame frame, out Vector2 center)
    {
        center = new Vector2(ring.ChartX, ring.ChartZ) - frame.Origin;
        if (ring.Strength <= 0f || ring.SprayIntensity <= 0f) return false;
        if (!(ring.RadiusMeters >= 0f && ring.HalfThicknessMeters > 0f && ring.Height >= 0f))
            throw new ArgumentOutOfRangeException(nameof(ring), "A live ring needs a positive thickness and a nonnegative radius and height.");
        return ring.RadiusMeters > 1f && ring.Height > 0f &&
            InSprayRange(center, frame.CameraXZ, ring.RadiusMeters + ring.HalfThicknessMeters);
    }

    private static bool InSprayRange(Vector2 center, Vector2 camera, float extent)
    {
        float range = SprayRange + extent + SprayCullMargin;
        return center.DistanceSquaredTo(camera) <= range * range;
    }

    private static float SprayDistanceFade(Vector2 position, Vector2 camera)
    {
        float distanceSquared = position.DistanceSquaredTo(camera);
        if (distanceSquared <= SprayFadeStart * SprayFadeStart) return 1f;
        return 1f - Mathf.SmoothStep(SprayFadeStart, SprayRange, Mathf.Sqrt(distanceSquared));
    }

    private static int BurstDemand(LeviathanBurstKind kind) => kind switch
    {
        LeviathanBurstKind.PreBreachBoil => 40,
        LeviathanBurstKind.BreachErupt => 112,
        LeviathanBurstKind.SplashdownCrown => 140,
        LeviathanBurstKind.TailSlap => 78,
        LeviathanBurstKind.BubbleNet => 48,
        LeviathanBurstKind.BlowMist => 27,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown leviathan splash burst."),
    };

    private static int RingDemand(float radius) => Mathf.RoundToInt(Mathf.Clamp(62f + radius * 0.48f, 64f, 132f));
    private static int CurtainDemand(in LeviathanVisualPose pose) => pose.Airborne ? 48 : 0;

    private void EmitBurst(in LeviathanSplashBurst burst, in BurstView source, in SprayFrame frame, int count)
    {
        float turn = Hash01(burst.Id, 0);
        for (int index = 0; index < count; index++)
        {
            float seed = Hash01(burst.Id, index + 53);
            float spread = Hash01(burst.Id, index + 119);
            float angle = SpraySlotAngle(turn, index, (seed - 0.5f) * 0.04f);
            var outward = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            float delay = 0.10f * spread;
            float life = (source.Age - delay) / (1f - delay);
            if (life <= 0f) continue;
            float alpha = burst.Intensity * Envelope(life, 0.085f, 0.63f);
            if (source.Kind is LeviathanBurstKind.PreBreachBoil or LeviathanBurstKind.BubbleNet)
                EmitBoil(in burst, source.Center, in frame, outward, life, alpha, seed);
            else if (IsWaterColumn(source.Kind, index))
                EmitColumn(in burst, in source, in frame, outward, life, alpha, seed, index);
            else
                EmitBallistic(in burst, source.Center, in frame, outward, life, alpha, seed, spread, index);
        }
    }

    private static bool IsWaterColumn(LeviathanBurstKind kind, int index) => kind switch
    {
        LeviathanBurstKind.BlowMist => index % 3 != 2,
        LeviathanBurstKind.BreachErupt => index % 4 <= 1,
        LeviathanBurstKind.SplashdownCrown => index % 6 == 0 || index % 6 == 3,
        _ => index % 7 == 0,
    };

    private void EmitColumn(in LeviathanSplashBurst burst, in BurstView source, in SprayFrame frame,
        Vector2 outward, float life, float alpha, float seed, int index)
    {
        bool core = index % 2 == 0;
        bool blow = source.Kind == LeviathanBurstKind.BlowMist;
        float radius = burst.BaseRadiusMeters * (core ? 0.19f + seed * 0.28f : 0.54f + seed * 0.41f);
        float spread = radius * Mathf.Lerp(0.64f, 1.39f, life);
        float arc = source.Kind == LeviathanBurstKind.SplashdownCrown ? FastRiseFall(life) : Parabola(life);
        float reach = burst.PeakHeightMeters * (core ? 1.18f + 0.28f * seed : 0.56f + 0.38f * seed);
        float height = Mathf.Max(0.50f, reach * arc);
        float width = Mathf.Max(0.51f, burst.BaseRadiusMeters * (core ? 0.35f : 0.65f) * (0.66f + seed * 0.59f));
        Vector2 wind = frame.Wind * (blow ? 0.18f : 0.065f);
        Vector2 position = source.Center + outward * spread + wind * (life * life);
        Vector2 lean = (outward * (core ? 0.28f + seed * 0.26f : 0.61f) + wind * 0.19f).LimitLength();
        float waterY = frame.LevelAtChart(burst.ChartPosition);
        float baseY = waterY + (core ? -0.24f : height * 0.045f);
        float opacity = alpha * SprayDistanceFade(position, frame.CameraXZ) * (core ? 0.90f : 0.66f);
        WriteSplash(new(AtHeight(position, baseY), outward, Vector3.Up, lean, new(width, height)),
            SplashMode.Eruption, opacity, life, seed, waterY);
    }

    private void EmitBallistic(in LeviathanSplashBurst burst, Vector2 center, in SprayFrame frame,
        Vector2 outward, float life, float alpha, float seed, float spread, int index)
    {
        bool droplets = index % 3 != 1;
        float peak = Mathf.Max(0.22f, burst.PeakHeightMeters * Mathf.Lerp(0.26f, droplets ? 1.03f : 0.73f, spread));
        float flight = Mathf.Sqrt(8f * peak / Gravity);
        float t = flight * life;
        float verticalSpeed = Gravity * (flight * 0.5f - t);
        float lift = Gravity * t * (flight - t) * 0.5f;
        float speed = burst.BaseRadiusMeters * Mathf.Lerp(1.18f, BallisticTravelMaxRadii, seed) / flight;
        Vector2 velocity = outward * speed + frame.Wind * (droplets ? 0.14f : 0.07f);
        float startRadius = burst.BaseRadiusMeters * Mathf.Lerp(0.16f, BallisticStartMaxRadii, spread);
        Vector2 position = center + outward * startRadius + velocity * t;
        Vector3 up = AtHeight(velocity, verticalSpeed).Normalized();
        float width = droplets ? Mathf.Lerp(0.27f, 0.97f, seed) : Mathf.Clamp(burst.BaseRadiusMeters * 0.34f, 1.15f, 6.1f);
        float height = droplets ? (0.70f + spread) * (0.78f + 0.08f * Mathf.Abs(verticalSpeed)) : width * (1.3f + spread);
        float opacity = alpha * SprayDistanceFade(position, frame.CameraXZ) * (droplets ? 0.88f : 0.69f);
        float waterY = frame.LevelAtChart(burst.ChartPosition);
        WriteSplash(new(AtHeight(position, waterY + lift), outward, up, outward * 0.18f, new(width, height)),
            SplashMode.Crown, opacity, life, seed, waterY);
    }

    private void EmitBoil(in LeviathanSplashBurst burst, Vector2 center, in SprayFrame frame,
        Vector2 outward, float life, float alpha, float seed)
    {
        float radius = burst.BaseRadiusMeters * Mathf.Lerp(0.29f, 1.11f, life) * Mathf.Lerp(0.55f, 1f, seed);
        Vector2 position = center + outward * radius + frame.Wind * (life * 0.08f);
        float lift = Mathf.Min(2.1f, burst.PeakHeightMeters * 0.46f) * Parabola(life);
        float width = Mathf.Clamp(burst.BaseRadiusMeters * 0.41f, 0.9f, 7f) * Mathf.Lerp(0.65f, 1.13f, seed);
        float height = Mathf.Clamp(0.36f + width * 0.16f + lift * 0.34f, 0.45f, 2.9f);
        float opacity = alpha * SprayDistanceFade(position, frame.CameraXZ) * 0.65f;
        float waterY = frame.LevelAtChart(burst.ChartPosition);
        WriteSplash(new(AtHeight(position, waterY + lift * 0.22f), outward, Vector3.Up,
            outward * 0.44f, new(width, height)), SplashMode.Crest, opacity, life, seed, waterY);
    }

    private void EmitRing(in LeviathanRingVisualSpec ring, Vector2 center, in SprayFrame frame, int count)
    {
        float spacing = ring.RadiusMeters * RingSpacingPerMeter;
        for (int index = 0; index < count; index++)
        {
            float seed = Hash01(ring.Id, index + 307);
            float angle = SpraySlotAngle(ring.SeedFraction, index, (seed - 0.5f) * 0.004f);
            EmitCrest(in ring, center, in frame, angle, spacing, seed, index);
        }
    }

    // A golden-angle prefix covers the circle without moving slots when the budget changes.
    private static float SpraySlotAngle(float turn, int index, float jitter) =>
        Mathf.Tau * Mathf.PosMod(turn + index * GoldenAngleTurns + jitter, 1f);

    private void EmitCrest(in LeviathanRingVisualSpec ring, Vector2 center, in SprayFrame frame,
        float angle, float spacing, float seed, int index)
    {
        var outward = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
        float variation = Hash01(ring.Id, index + 613);
        float life = Mathf.PosMod(frame.Clock * Mathf.Lerp(0.24f, 0.40f, seed) + variation, 1f);
        var (radius, crest) = RingCrest(in ring, angle);
        float lead = ring.HalfThicknessMeters * Mathf.Lerp(-0.051f, 0.065f, seed);
        Vector2 position = center + outward * Mathf.Max(1f, radius + lead + life * 0.56f);
        float arc = Parabola(life);
        float strengthFade = Mathf.Clamp(ring.Strength, 0f, 1f);
        float heightFade = Mathf.Clamp(crest / 2.2f, 0f, 1.2f);
        float strengthScale = Mathf.Lerp(0.32f, 1f, strengthFade);
        float sizeFade = Mathf.SmoothStep(0f, 0.10f, heightFade);
        float scale = Mathf.Clamp((0.35f + crest * 0.48f) * strengthScale, 0.18f, 5.25f);
        float height = scale * Mathf.Lerp(0.62f, 1.42f, variation) * sizeFade;
        float width = Mathf.Max(Mathf.Min(spacing * 1.12f, 17f) * strengthScale, scale * 1.14f);
        width *= Mathf.Lerp(0.74f, 1.18f, seed) * sizeFade;
        float waterY = frame.LevelAtChart(position + frame.Origin);
        var point = AtHeight(position, waterY + crest + height * (arc * 0.19f - 0.12f));
        Vector2 lean = (outward * 0.57f + frame.Wind * 0.032f).LimitLength();
        float distFade = SprayDistanceFade(position, frame.CameraXZ);
        float alpha = ring.SprayIntensity * strengthFade * heightFade * distFade
            * Envelope(life, 0.16f, 0.68f) * Mathf.Lerp(0.61f, 0.97f, seed);
        WriteSplash(new(point, outward, Vector3.Up, lean, new(width, height)), SplashMode.Crest, alpha, life, seed, waterY);
    }

    private static (float Radius, float Height) RingCrest(in LeviathanRingVisualSpec ring, float angle)
    {
        // These are the RingWaveField harmonics at its crest (u = 0), where the trough and tail vanish.
        float phase = Mathf.Tau * ring.SeedFraction;
        var (sin2, cos2) = MathF.SinCos(2f * angle + phase + 0.42f * ring.Phase);
        var (sin3, cos3) = MathF.SinCos(3f * angle + 1.71f * phase - 0.68f * ring.Phase);
        float meander = Mathf.Min(10f, ring.HalfThicknessMeters * 0.28f);
        float radius = ring.RadiusMeters + meander * (0.67f * cos2 + 0.33f * sin3);
        float lobe = 1f + 0.32f * (0.57f * sin2 + 0.43f * cos3);
        return (radius, ring.Height * ring.Strength * lobe * Mathf.SmoothStep(1f, 6f, radius));
    }

    private void EmitCurtains(BeastView beast, in SprayFrame frame, int count)
    {
        LeviathanVisualPose pose = beast.Pose;
        for (int index = 0; index < count; index++)
        {
            Vector3 socket = DrainSockets[index % DrainSockets.Length];
            float seed = Hash01(pose.Id, 1709 + index);
            socket.Z += (seed - 0.5f) * 0.74f;
            Vector3 anchor = beast.Spine.SampleWorldPoint(socket);
            float clearance = anchor.Y - pose.WaterlineLocalY;
            if (clearance <= 0.30f) continue;
            float life = Mathf.PosMod(frame.Clock * Mathf.Lerp(0.76f, 1.25f, seed) + seed * 5f, 1f);
            bool trailing = index >= DrainSockets.Length && index % 3 == 2;
            EmitCurtain(in pose, in frame, anchor, clearance, life, seed, trailing);
        }
    }

    private void EmitCurtain(in LeviathanVisualPose pose, in SprayFrame frame, Vector3 anchor,
        float clearance, float life, float seed, bool trailing)
    {
        float scale = pose.BodyLengthMeters / LeviathanMeshBuilder.LengthMeters;
        float drops = trailing ? Gravity * 0.74f * life * life : 0.25f * life;
        if (clearance - drops <= 0.30f) return;
        Vector2 drift = frame.Wind * 0.19f - new Vector2(pose.Velocity.X, pose.Velocity.Z) * 0.17f;
        Vector2 heading = drift.LengthSquared() > 0.01f ? drift.Normalized() : new(Mathf.Sin(pose.YawRadians), Mathf.Cos(pose.YawRadians));
        Vector2 lean = (heading * 0.30f + drift * 0.057f).LimitLength();
        Vector3 point = anchor + AtHeight(drift * (trailing ? life * life : life * 0.08f), -drops);
        float width = scale * (trailing ? 0.36f + seed * 0.58f : 0.72f + seed * 1.71f);
        float extension = trailing ? 1.73f + seed * 2.60f : 4.50f + seed * 6.80f;
        float height = Mathf.Min(clearance - drops + 0.33f, scale * extension * Mathf.Lerp(0.62f, 1f, life));
        float runoff = Mathf.Clamp(Mathf.Max(pose.Wetness * 0.80f, pose.BreachFoam), 0f, 1f);
        float alpha = runoff * pose.Opacity * (1f - 0.36f * Mathf.Clamp(pose.ActionProgress, 0f, 1f));
        var sprite = new Sprite(point, heading, Vector3.Up, lean, new(width, height));
        WriteSplash(in sprite, SplashMode.Curtain, alpha * Envelope(life, 0.10f, 0.72f), life, seed, pose.WaterlineLocalY);
    }

    private void WriteSplash(in Sprite sprite, SplashMode mode, float alpha, float life, float seed, float waterY)
    {
        if (alpha <= MinSprayOpacity) return;
        _splashWaterYSum += waterY;
        Vector3 across = new(-sprite.Heading.Y, 0f, sprite.Heading.X);
        Vector3 lean = AtHeight(sprite.Lean, 0f) + sprite.Up.Cross(across) * 0.035f;
        var basis = new Basis(across * sprite.Size.X, sprite.Up * sprite.Size.Y, lean);
        var slots = MemoryMarshal.Cast<float, SplashSlot>(_splashBuffer.AsSpan());
        slots[_written] = new(basis, sprite.Point, new Vector4(Mathf.Min(alpha, 1f), life, seed, (int)mode / 3f));
        // Billboard orientation and curl happen on the GPU, so include their full sweep in the CPU bound.
        var extents = Vector3.One * (sprite.Size.X * 0.5f + sprite.Size.Y * 1.27f);
        var bounds = new Aabb(sprite.Point - extents, extents * 2f);
        _splashBounds = _written++ == 0 ? bounds : _splashBounds.Merge(bounds);
    }

    private void PublishSplash(in SprayFrame frame, Vector3 sky, Vector3 sunColor, Vector3 sunDir)
    {
        if (_written > 0)
        {
            if (_splashOffset != Vector3.Zero)
            {
                _splashNode.Position = Vector3.Zero;
                _splashOffset = Vector3.Zero;
            }
            _splashMesh.Buffer = _splashBuffer;
            _splashMesh.CustomAabb = _splashBounds;
            _splashMaterial.SetShaderParameter(ClockParam, frame.Clock);
            _splashMaterial.SetShaderParameter(WaterParam, _splashWaterY = _splashWaterYSum / _written);
            _splashMaterial.SetShaderParameter(SkyParam, sky);
            _splashMaterial.SetShaderParameter(SunColorParam, sunColor);
            _splashMaterial.SetShaderParameter(SunDirParam, sunDir);
        }
        SetSplashCount(_written);
    }

    private void SetSplashCount(int count)
    {
        if (count == ActiveSplashInstances) return;
        _splashMesh.VisibleInstanceCount = count;
        if (count == 0 || ActiveSplashInstances == 0) _splashNode.Visible = count != 0;
        ActiveSplashInstances = count;
    }

    internal void Rebase(Vector3 shift)
    {
        if (_splashNode == null || shift == Vector3.Zero) return;
        for (int index = 0; index < ActiveVisibleBeasts; index++) _beasts[index].Rebase(shift);
        if (ActiveSplashInstances == 0) return;
        _splashNode.Position = _splashOffset += shift;
        if (shift.Y != 0f) _splashMaterial.SetShaderParameter(WaterParam, _splashWaterY += shift.Y);
    }

    internal void Reset()
    {
        if (_splashNode == null) return;
        for (int index = 0; index < ActiveVisibleBeasts; index++) _beasts[index].HideAndReset();
        ActiveVisibleBeasts = 0;
        SetSplashCount(0);
    }

    internal void Release()
    {
        if (_splashNode == null) return;
        EndPipelinePreparation();
        foreach (BeastView beast in _beasts) beast.Release();
        Retire(_splashNode);
        ActiveVisibleBeasts = ActiveSplashInstances = 0;
        _beasts = null;
        _splashNode = null;
        _splashMesh = null;
        _splashMaterial = null;
    }

    private static void Retire(Node3D node)
    {
        if (!GodotObject.IsInstanceValid(node)) return;
        node.Hide();
        node.QueueFree();
    }

    private static Vector3 AtHeight(Vector2 xz, float y) => new(xz.X, y, xz.Y);
    private static float Parabola(float t) => 4f * t * (1f - t);
    private static float FastRiseFall(float t)
    {
        float rise = Mathf.Pow(Mathf.Clamp(t, 0f, 1f), 0.38f);
        float fall = Mathf.Pow(1f - Mathf.Clamp(t, 0f, 1f), 1.15f);
        return Mathf.Min(1.12f, 2.65f * rise * fall);
    }
    private static float Envelope(float life, float birth, float decay) =>
        Mathf.SmoothStep(0f, birth, life) * (1f - Mathf.SmoothStep(decay, 1f, life));

    private static float Hash01(ulong id, int index)
    {
        ulong h = id * 0x9e3779b97f4a7c15UL ^ ((ulong)(uint)index * 0xbf58476d1ce4e5b9UL);
        h ^= h >> 30;
        h *= 0x94d049bb133111ebUL;
        h ^= h >> 31;
        return (h & 0xFFFFFFUL) / (float)0x1000000UL;
    }

    private sealed class SpineUniforms
    {
        private const int JointCount = LeviathanSoftBodySpine.JointCount;
        private readonly ShaderMaterial _material;
        private readonly Callable _publish;
        private readonly Godot.Collections.Array<Vector4> _positions = [];
        private readonly Godot.Collections.Array<Vector4> _ups = [];
        private Variant _positionUniform;
        private Variant _upUniform;
        private readonly object _publication = new();
        private Vector4[] _pending = new Vector4[JointCount * 2];
        private Vector4[] _reading = new Vector4[JointCount * 2];
        private bool _queued;

        internal SpineUniforms(ShaderMaterial material)
        {
            _material = material;
            _positions.Resize(JointCount);
            _ups.Resize(JointCount);
            _positionUniform = _positions;
            _upUniform = _ups;
            _publish = Callable.From(Publish);
        }

        internal void Present(LeviathanSoftBodySpine spine)
        {
            if (RenderingServer.IsOnRenderThread())
            {
                Upload(spine.PackedPositions, spine.PackedUps);
                return;
            }

            lock (_publication)
            {
                spine.PackedPositions.AsSpan().CopyTo(_pending);
                spine.PackedUps.AsSpan().CopyTo(_pending.AsSpan(JointCount));
                if (_queued) return;
                _queued = true;
            }
            RenderingServer.CallOnRenderThread(_publish);
        }

        private void Publish()
        {
            lock (_publication)
            {
                (_pending, _reading) = (_reading, _pending);
                _queued = false;
            }
            Upload(_reading.AsSpan(0, JointCount), _reading.AsSpan(JointCount));
        }

        private void Upload(ReadOnlySpan<Vector4> positions, ReadOnlySpan<Vector4> ups)
        {
            // Reuse Variant arrays on the render thread because Godot reads their shared contents when filling uniforms.
            for (int index = 0; index < JointCount; index++)
            {
                _positions[index] = positions[index];
                _ups[index] = ups[index];
            }
            Rid material = _material.GetRid();
            RenderingServer.MaterialSetParam(material, SpinePosParam, _positionUniform);
            RenderingServer.MaterialSetParam(material, SpineUpParam, _upUniform);
        }

        internal void Release() => RenderingServer.CallOnRenderThread(Callable.From(DisposeUniforms));

        private void DisposeUniforms()
        {
            _positionUniform.Dispose();
            _upUniform.Dispose();
            ((Godot.Collections.Array)_positions).Dispose();
            ((Godot.Collections.Array)_ups).Dispose();
        }
    }

    private sealed class BeastView
    {
        private readonly ShaderMaterial _material;
        private readonly LeviathanSoftBodySpine _spine = new();
        private readonly SpineUniforms _spineUniforms;
        private Vector4 _wet = new(1f, 0f, 0f, 0f);
        private float _opacity = 1f;

        internal MeshInstance3D Node { get; }
        internal LeviathanVisualPose Pose { get; private set; }
        internal LeviathanSoftBodySpine Spine => _spine;

        internal BeastView(Node3D parent, ArrayMesh mesh, Shader skin, int index)
        {
            _material = new ShaderMaterial { Shader = skin };
            _material.SetShaderParameter(SpineActiveParam, 1);
            _spineUniforms = new(_material);
            Node = CreateBody(mesh, _material, $"Leviathan{index + 1}");
            parent.AddChild(Node);
        }

        internal void Present(in LeviathanVisualPose pose, float delta, float clock)
        {
            Pose = pose;
            _spine.Step(in pose, delta, clock);
            float scale = pose.BodyLengthMeters / LeviathanMeshBuilder.LengthMeters;
            Node.Transform = new Transform3D(Basis.Identity.Scaled(Vector3.One * scale), _spine.RootOrigin);
            Node.CustomAabb = _spine.LocalBounds;
            _spineUniforms.Present(_spine);
            float opacity = Mathf.Clamp(pose.Opacity, 0f, 1f);
            if (_opacity != opacity) _material.SetShaderParameter(OpacityParam, _opacity = opacity);
            SetWet(new(Mathf.Clamp(pose.Wetness, 0f, 1f), Mathf.Clamp(pose.BreachFoam, 0f, 1f), clock, pose.WaterlineLocalY));
            if (!Node.Visible) Node.Show();
        }

        internal void HideAndReset()
        {
            _spine.Reset();
            if (Node.Visible) Node.Hide();
        }

        internal void Rebase(Vector3 shift)
        {
            _spine.Rebase(shift);
            Node.Transform = new Transform3D(Node.Transform.Basis, _spine.RootOrigin);
            SetWet(_wet + new Vector4(0f, 0f, 0f, shift.Y));
        }

        internal void Release()
        {
            Retire(Node);
            _spineUniforms.Release();
        }

        private void SetWet(Vector4 wet)
        {
            if (wet != _wet) _material.SetShaderParameter(WetParam, _wet = wet);
        }
    }
}
