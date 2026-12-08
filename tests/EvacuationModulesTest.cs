using Godot;
using System;
using System.Threading.Tasks;
using Phase = ShiftEpilogueOverlay.Phase;

public partial class EvacuationModulesTest : AsyncSceneTest
{
    private const float Tolerance = 0.003f;
    private const float SampleInterval = 0.25f;
    private const string Page = "Epilogue/Card/Page/";

    protected override async Task RunTest()
    {
        await CheckCorridor();
        await CheckEpilogue();
        GD.Print("Evacuation modules passed.");
        Quit();
    }

    private async Task CheckCorridor()
    {
        var station = new Node3D();
        var sea = GD.Load<PackedScene>("res://world/weather/ocean.tscn").Instantiate<Ocean>();
        var corridor = new OpeningDebrisCorridor();
        station.AddChild(sea);
        station.AddChild(corridor);
        Root.AddChild(station);
        sea.SetProcess(false);
        sea.EnableVoyage();
        sea.SetTideLevel(0f);
        sea.RestoreVoyageWaveTime(23.5);

        var frame = new VoyageFrame();
        corridor.Activate(sea, frame);
        var bodies = CheckPlacements(corridor, sea);
        await CheckContact(bodies[0]);
        CheckWaveStep(corridor, sea, bodies[0]);
        CheckRebase(station, frame, corridor, sea, bodies[0]);
        CheckStepAllocations(corridor, sea);
        await CheckDisposal(corridor, bodies);

        corridor.Activate(sea, frame);
        Require(corridor.ActiveCount == 7, "The corridor could not be reactivated after release.");
        var first = corridor.GetChild<AnimatableBody3D>(0).GlobalPosition;
        Require(Mathf.IsEqualApprox(first.Y, sea.SampleVoyageHeight(Xz(first))), "Activation used stale sea coordinates.");
        station.Free();
    }

    private static AnimatableBody3D[] CheckPlacements(OpeningDebrisCorridor corridor, Ocean sea)
    {
        const int ExpectedCount = 7;
        Require(corridor.IsActive && corridor.ActiveCount == ExpectedCount && corridor.GetChildCount() == ExpectedCount,
            "Opening activation must create exactly seven obstacles.");
        var start = new Vector2(-420f, 680f);
        var route = new Vector2(-80f, 180f) - start;
        var ahead = route.Normalized();
        var across = new Vector2(-ahead.Y, ahead.X);
        var bodies = new AnimatableBody3D[ExpectedCount];
        float previous = 0f;
        for (int i = 0; i < bodies.Length; i++)
        {
            var body = bodies[i] = corridor.GetChild<AnimatableBody3D>(i);
            var mesh = body.GetNode<MeshInstance3D>("Mesh");
            var contact = body.GetNode<CollisionShape3D>("Contact");
            var offset = Xz(body.GlobalPosition) - start;
            float along = offset.Dot(ahead);
            float side = offset.Dot(across);
            Require(along > previous && along + 70f < route.Length() && MathF.Sign(side) == (i % 2 == 0 ? -1 : 1),
                "The obstacles must alternate along the route and leave a clear final approach.");
            CheckClearance(body, contact, start, across);
            Require(mesh.Mesh is ArrayMesh && mesh.Mesh.GetSurfaceCount() == 1 && mesh.MaterialOverride is ShaderMaterial,
                "Every obstacle must reuse a single-surface shoal-kit mesh and material.");
            Require(Mathf.IsEqualApprox(body.GlobalPosition.Y, sea.SampleVoyageHeight(Xz(body.GlobalPosition))),
                "An obstacle did not spawn on its voyage water sample.");
            previous = along;
        }
        return bodies;
    }

    private static void CheckClearance(AnimatableBody3D body, CollisionShape3D contact, Vector2 start, Vector2 across)
    {
        var size = ((BoxShape3D)contact.Shape).Size;
        float span = 0.5f * (MathF.Abs(Xz(body.GlobalBasis.X).Dot(across)) * size.X
            + MathF.Abs(Xz(body.GlobalBasis.Z).Dot(across)) * size.Z);
        float side = MathF.Abs((Xz(contact.GlobalPosition) - start).Dot(across));
        Require(side - span >= 2.5f, "The debris collision envelope obstructs the center of the fairway.");
    }

    private async Task CheckContact(AnimatableBody3D body)
    {
        const int ContactSteps = 24;
        var contact = body.GetNode<CollisionShape3D>("Contact");
        float halfWidth = ((BoxShape3D)contact.Shape).Size.Z * 0.5f;
        Vector3 direction = -contact.GlobalBasis.Z;
        Vector3 start = contact.GlobalPosition - direction * (halfWidth + 1.4f);
        Vector3 otherStart = start + contact.GlobalBasis.X * 2f;
        var hull = AddContactProbe(start, direction, body.CollisionLayer);
        var other = AddContactProbe(otherStart, direction, 1u);
        for (int i = 0; i < ContactSteps; i++) await ToSignal(this, SignalName.PhysicsFrame);

        float hullAdvance = (hull.GlobalPosition - start).Dot(direction);
        float otherAdvance = (other.GlobalPosition - otherStart).Dot(direction);
        Require(hullAdvance < 1.2f && otherAdvance > 2.5f,
            $"Debris must stop only the hull probe, advances were {hullAdvance:F2} and {otherAdvance:F2} m.");
        hull.QueueFree();
        other.QueueFree();
    }

    private RigidBody3D AddContactProbe(Vector3 start, Vector3 direction, uint mask)
    {
        var body = new RigidBody3D
        {
            Position = start, LinearVelocity = direction * 8f, CollisionLayer = 1, CollisionMask = mask,
            GravityScale = 0f, LockRotation = true, CanSleep = false,
        };
        body.AddChild(new CollisionShape3D { Shape = new SphereShape3D { Radius = 0.4f } });
        Root.AddChild(body);
        return body;
    }

    private static void CheckWaveStep(OpeningDebrisCorridor corridor, Ocean sea, AnimatableBody3D first)
    {
        const float HalfInterval = SampleInterval * 0.5f;
        float previous = first.GlobalPosition.Y;
        sea.SetTideLevel(0.8f);
        float next = sea.SampleVoyageHeight(Xz(first.GlobalPosition));
        Require(MathF.Abs(next - previous) > 0.1f, "The sea fixture did not change height.");

        corridor.Step(HalfInterval);
        Require(MathF.Abs(first.GlobalPosition.Y - previous) < Tolerance, "The corridor sampled before its 4 Hz tick.");
        corridor.Step(HalfInterval);
        Require(MathF.Abs(first.GlobalPosition.Y - previous) < Tolerance, "A new water sample caused a height snap.");
        corridor.Step(HalfInterval);
        Require(MathF.Abs(first.GlobalPosition.Y - (previous + next) * 0.5f) < Tolerance && first.GlobalBasis.Y.Dot(Vector3.Up) < 1f,
            "The obstacle did not interpolate heave and roll toward its water sample.");
    }

    private static void CheckRebase(Node3D station, VoyageFrame frame, OpeningDebrisCorridor corridor, Ocean sea, AnimatableBody3D first)
    {
        Vector3 previous = first.GlobalPosition;
        Vector3 shift = frame.RebaseNear(new(1350f, 0f, -1500f));
        Require(shift != Vector3.Zero, "The rebase fixture must cross an origin boundary.");
        station.Position += shift;
        sea.SetVoyageOrigin(frame.Origin);
        corridor.Rebase(shift);
        Require(first.GlobalPosition.DistanceTo(previous + shift) < Tolerance && corridor.ActiveCount == 7,
            "Origin migration did not shift the active obstacle exactly once.");

        sea.SetTideLevel(1.2f);
        corridor.Step(SampleInterval);
        corridor.Step(SampleInterval);
        float height = sea.SampleVoyageHeight(Xz(first.GlobalPosition));
        Require(MathF.Abs(first.GlobalPosition.Y - height) < Tolerance, "Wave sampling used the wrong engine point after rebase.");
    }

    private static void CheckStepAllocations(OpeningDebrisCorridor corridor, Ocean sea)
    {
        const int WarmupIntervals = 8;
        const int MeasuredIntervals = 32;
        long allocation = 0;
        for (int i = 0; i < WarmupIntervals + MeasuredIntervals; i++)
        {
            sea.SetTideLevel(i % 2 == 0 ? 1.2f : 0.4f);
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int step = 0; step < 4; step++) corridor.Step(SampleInterval * 0.25f);
            if (i >= WarmupIntervals) allocation += GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Require(allocation == 0, $"The active corridor allocated {allocation} managed bytes across {MeasuredIntervals} sample intervals.");
        GD.Print($"Opening debris managed allocation: {allocation} bytes over {MeasuredIntervals} sample intervals with all seven active.");
    }

    private async Task CheckDisposal(OpeningDebrisCorridor corridor, AnimatableBody3D[] bodies)
    {
        corridor.DisposeCorridor();
        Require(!corridor.IsActive && corridor.ActiveCount == 0, "Disposal must stop debris updates immediately.");
        foreach (var body in bodies) Require(body.IsQueuedForDeletion(), "Disposal did not queue an obstacle for release.");
        corridor.Step(SampleInterval);
        corridor.DisposeCorridor();
        await ToSignal(this, SignalName.ProcessFrame);
        await ToSignal(this, SignalName.ProcessFrame);
        Require(corridor.GetChildCount() == 0, "A released collision or mesh node was retained in the tree.");
        foreach (var body in bodies) Require(!GodotObject.IsInstanceValid(body), "An obstacle survived the deletion queue.");
    }

    private async Task CheckEpilogue()
    {
        var overlay = new ShiftEpilogueOverlay();
        Root.AddChild(overlay);
        RequireHidden(overlay);
        var theme = SeaInkAssets.Theme;
        UiText.ApplyLanguage(UiLanguage.Chinese);
        overlay.BeginBlackoutSequence(TimeSpan.FromSeconds(1084), 3, 7, theme);
        CheckDefaultTimeline(overlay);
        Require(overlay.GetNode<Label>(Page + "Message").Text == "撤离警报已发出。\n无应答。" &&
            overlay.GetNode<Label>(Page + "Stats").Text.Contains("18:04   ·   值班簿 3 / 7", StringComparison.Ordinal),
            "The Chinese epilogue copy or statistics were incorrect.");
        CheckActions(overlay);
        overlay.ResetToHidden();
        RequireHidden(overlay);

        UiText.ApplyLanguage(UiLanguage.English);
        overlay.BeginBlackoutSequence(TimeSpan.FromSeconds(3722), 4, 9, theme, silenceSeconds: 0.125, fadeSeconds: 0.5);
        overlay._Process(0.25);
        Require(overlay.CurrentPhase == Phase.FadingToBlack && Mathf.IsEqualApprox(overlay.GetNode<ColorRect>("Blackout").Color.A, 0.15625f),
            "A frame spanning the silence boundary lost time from the fade.");
        overlay._Process(2);
        Require(overlay.GetNode<Label>(Page + "Message").Text == "Evacuation warning transmitted.\nNo response." &&
            overlay.GetNode<Label>(Page + "Stats").Text.Contains("62:02   ·   Logbook 4 / 9", StringComparison.Ordinal),
            "The English epilogue or total-minute formatting was incorrect.");
        await CheckCentering(overlay);
        overlay.ResetToHidden();
        RequireHidden(overlay);
        overlay.Free();
    }

    private static void CheckDefaultTimeline(ShiftEpilogueOverlay overlay)
    {
        var black = overlay.GetNode<ColorRect>("Blackout");
        var card = overlay.GetNode<PanelContainer>("Epilogue/Card");
        overlay._Process(2.75);
        Require(overlay.CurrentPhase == Phase.HoldingSilence && black.Color.A == 0f && !black.IsVisibleInTree()
            && !card.IsVisibleInTree() && overlay.MouseFilter == Control.MouseFilterEnum.Ignore,
            "The hold must leave the room visible and avoid capturing GUI input.");
        overlay._Process(0.25);
        Require(overlay.CurrentPhase == Phase.FadingToBlack && black.IsVisibleInTree() && black.Color.A == 0f,
            "The blackout must start at zero opacity after three seconds.");
        overlay._Process(0.875);
        Require(Mathf.IsEqualApprox(black.Color.A, 0.15625f) && !card.IsVisibleInTree(), "The blackout is not easing independently of the card.");
        overlay._Process(2.625);
        Require(overlay.CurrentPhase == Phase.ShowingEpilogue && black.Color == Colors.Black && card.Modulate.A == 0f,
            "The card must start appearing only after the screen is fully black.");
        overlay._Process(0.25);
        Require(card.IsVisibleInTree() && card.Modulate.A > 0f && card.Modulate.A < 1f, "The epilogue card appeared without fading.");
        overlay._Process(0.75);
        Require(!overlay.IsProcessing() && card.Modulate.A == 1f, "The settled card must stop processing.");
    }

    private static void CheckActions(ShiftEpilogueOverlay overlay)
    {
        int logbook = 0, roam = 0, restart = 0;
        overlay.OpenLogbookRequested += () => { logbook++; overlay.HideForLogbook(); };
        overlay.FreeRoamRequested += () => roam++;
        overlay.RestartShiftRequested += () => restart++;
        var open = overlay.GetNode<Button>(Page + "Actions/OpenLogbook");
        var free = overlay.GetNode<Button>(Page + "Actions/FreeRoam");
        var again = overlay.GetNode<Button>(Page + "Actions/RestartShift");
        Require(!open.Disabled && !free.Disabled && !again.Disabled, "The finished epilogue must enable all actions.");
        open.EmitSignal(Button.SignalName.Pressed);
        Require((logbook, roam, restart) == (1, 0, 0), "The logbook button emitted the wrong request.");
        RequireHidden(overlay);
        overlay.ReturnFromLogbook();
        Require(overlay.CurrentPhase == Phase.ShowingEpilogue && overlay.IsVisibleInTree() && !overlay.IsProcessing() && open.HasFocus(),
            "Returning from the logbook must restore the finished epilogue and its focus.");
        free.EmitSignal(Button.SignalName.Pressed);
        Require((logbook, roam, restart) == (1, 1, 0), "The free roam button emitted the wrong request.");
        again.EmitSignal(Button.SignalName.Pressed);
        Require((logbook, roam, restart) == (1, 1, 1), "The restart button emitted the wrong request.");
    }

    private async Task CheckCentering(ShiftEpilogueOverlay overlay)
    {
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        var card = overlay.GetNode<PanelContainer>("Epilogue/Card");
        foreach (var size in new[] { new Vector2I(960, 540), new Vector2I(480, 360) })
        {
            Root.Size = size;
            await ToSignal(this, SignalName.ProcessFrame);
            await ToSignal(this, SignalName.ProcessFrame);
            var drawnCard = new Rect2(card.GlobalPosition, card.Size * card.Scale);
            var viewport = overlay.GetGlobalRect();
            Require(drawnCard.GetCenter().DistanceTo(viewport.GetCenter()) < 2f && viewport.Encloses(drawnCard),
                $"The epilogue {drawnCard} did not fit and stay centered in {viewport} after resizing to {size}.");
        }
    }

    private static void RequireHidden(ShiftEpilogueOverlay overlay) =>
        Require(overlay.CurrentPhase == Phase.Hidden && !overlay.IsVisibleInTree() && !overlay.IsProcessing(),
            "A hidden epilogue is still processing or drawing.");

    private static Vector2 Xz(Vector3 point) => new(point.X, point.Z);

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
