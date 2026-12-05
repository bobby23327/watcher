using Godot;
using System;
using System.Threading.Tasks;

public partial class InspectionCursorTest : AsyncSceneTest
{
    private const float CaptureProgress = 0.65f;
    private const int FirstColumn = 194, ColumnSpacing = 129;
    private const int LightRow = 129, DarkRow = 229;
    private static readonly Vector2 Anchor = new(84.25f, 72.75f);
    private static readonly Vector2I CaptureSize = new(816, 300);
    private static readonly (string Label, InspectionCursorState State, float Progress)[] Samples =
    [
        ("Idle", InspectionCursorState.Idle, 0f),
        ("Hover", InspectionCursorState.Hover, 0f),
        ("Pressed", InspectionCursorState.Pressed, 0f),
        ("Busy", InspectionCursorState.Busy, 0f),
        ("Reach 65%", InspectionCursorState.Pressed, CaptureProgress),
    ];

    protected override async Task RunTest()
    {
        string outputPath = CapturePath();
        var cursor = AddCursor();
        CheckConcealed(cursor);
        CheckInvalidInput(cursor);
        CheckPlacement(cursor);
        await CheckAnimation(cursor);
        CheckReducedMotion(cursor);
        CheckHotPathAllocations(cursor);
        cursor.Conceal();
        CheckConcealed(cursor);
        cursor.Present(new(Anchor, InspectionCursorState.Idle));
        Require(cursor.Showing && !cursor.IsProcessing(), "Reopening must start in a settled pose.");
        cursor.QueueFree();
        if (outputPath != null) await Capture(outputPath);
        GD.Print("Inspection cursor passed validation, placement, state transitions, reduced motion, concealment, and allocation checks.");
        Quit();
    }

    private InspectionCursor AddCursor()
    {
        var cursor = new InspectionCursor();
        Root.AddChild(cursor);
        return cursor;
    }

    private static void CheckConcealed(InspectionCursor cursor)
    {
        Require(cursor.Layer == 8 && cursor.GetChildCount() == 1, "Cursor requires one glyph on CanvasLayer 8.");
        var glyph = cursor.GetChild<Control>(0);
        Require(glyph.MouseFilter == Control.MouseFilterEnum.Ignore, "Glyph must let all mouse input through.");
        Require(!cursor.Showing && !glyph.IsVisibleInTree() && !cursor.IsProcessing(), "Concealed cursor must be hidden and dormant.");
        Require(cursor.CursorPosition == Vector2.Zero && glyph.Position == Vector2.Zero &&
            cursor.CurrentState == InspectionCursorState.Idle && cursor.CurrentProgress == 0f,
            "Conceal must clear the position, state and progress.");
    }

    private static void CheckInvalidInput(InspectionCursor cursor)
    {
        ExpectInvalid(cursor, new(new Vector2(float.NaN, 0f), InspectionCursorState.Idle), "Position");
        ExpectInvalid(cursor, new(new Vector2(0f, float.PositiveInfinity), InspectionCursorState.Idle), "Position");
        ExpectInvalid(cursor, new(Anchor, (InspectionCursorState)(-1)), "State");
        ExpectInvalid(cursor, new(Anchor, InspectionCursorState.Hover, float.NaN), "Progress");
        ExpectInvalid(cursor, new(Anchor, InspectionCursorState.Hover, float.PositiveInfinity), "Progress");
        CheckConcealed(cursor);
    }

    private static void ExpectInvalid(InspectionCursor cursor, in InspectionCursorPresentation invalid, string parameter)
    {
        try { cursor.Present(invalid); }
        catch (ArgumentOutOfRangeException failure) when (failure.ParamName == parameter) { return; }
        throw new InvalidOperationException($"Invalid {parameter} must fail fast with ArgumentOutOfRangeException.");
    }

    private void CheckPlacement(InspectionCursor cursor)
    {
        var glyph = cursor.GetChild<Control>(0);
        cursor.Present(new(Anchor, InspectionCursorState.Idle, CaptureProgress));
        Require(cursor.Showing && glyph.IsVisibleInTree() && cursor.CursorPosition == Anchor && glyph.Position == Anchor,
            "Present must move the visible hotspot immediately, including subpixel positions.");
        Require(cursor.CurrentProgress == CaptureProgress, "Present must apply progress immediately.");

        var viewport = Root.GetVisibleRect();
        cursor.Present(new(new Vector2(float.MinValue, float.MaxValue), InspectionCursorState.Idle, 2f));
        var corner = new Vector2(viewport.Position.X, viewport.End.Y);
        Require(cursor.CursorPosition == corner && glyph.Position == corner && cursor.CurrentProgress == 1f,
            "Cursor and progress must clamp to the viewport and unit interval.");
        cursor.Present(new(new Vector2(float.MaxValue, float.MinValue), InspectionCursorState.Idle, -1f));
        corner = new Vector2(viewport.End.X, viewport.Position.Y);
        Require(cursor.CursorPosition == corner && glyph.Position == corner && cursor.CurrentProgress == 0f,
            "Cursor and progress must clamp on both ends of each axis and of the unit interval.");
        Require(!cursor.IsProcessing(), "Moving a settled cursor or changing progress must preserve dormancy.");
    }

    private async Task CheckAnimation(InspectionCursor cursor)
    {
        await CheckSettles(cursor, InspectionCursorState.Hover);
        await CheckSettles(cursor, InspectionCursorState.Pressed);
        cursor.Present(new(Anchor, InspectionCursorState.Busy));
        await WaitForSpring();
        Require(cursor.CurrentState == InspectionCursorState.Busy && cursor.IsProcessing(),
            "Busy must keep its sweep running once the spring settles.");
        await CheckSettles(cursor, InspectionCursorState.Idle);
    }

    private async Task CheckSettles(InspectionCursor cursor, InspectionCursorState state)
    {
        cursor.Present(new(Anchor, state));
        Require(cursor.CurrentState == state && cursor.IsProcessing(), $"{state} must start its transition immediately.");
        cursor.Present(new(Anchor + Vector2.One, state, CaptureProgress));
        Require(cursor.CursorPosition == Anchor + Vector2.One, "Pointer movement must remain immediate during a transition.");
        await WaitForSpring();
        Require(!cursor.IsProcessing(), $"{state} must stop processing once the spring settles.");
    }

    private SignalAwaiter WaitForSpring() => ToSignal(CreateTimer(0.5), SceneTreeTimer.SignalName.Timeout);

    private static void CheckReducedMotion(InspectionCursor cursor)
    {
        cursor.Present(new(Anchor, InspectionCursorState.Hover));
        Require(cursor.IsProcessing(), "Hover must be in motion before testing reduced motion.");
        cursor.SetMotion(false);
        Require(cursor.CurrentState == InspectionCursorState.Hover && !cursor.IsProcessing(),
            "Disabling motion must finish an active transition immediately.");
        cursor.Present(new(Anchor, InspectionCursorState.Pressed));
        Require(cursor.CurrentState == InspectionCursorState.Pressed && !cursor.IsProcessing(),
            "A state change with motion disabled must apply immediately.");
        cursor.Present(new(Anchor, InspectionCursorState.Busy));
        Require(cursor.CurrentState == InspectionCursorState.Busy && !cursor.IsProcessing(),
            "Reduced motion Busy state must stay static.");
        cursor.SetMotion(true);
        Require(cursor.IsProcessing(), "Re-enabling motion must resume the Busy sweep.");
    }

    private static void CheckHotPathAllocations(InspectionCursor cursor)
    {
        const int WarmupFrames = 64, SampleFrames = 512;
        DriveBusy(cursor, WarmupFrames);
        long before = GC.GetAllocatedBytesForCurrentThread();
        DriveBusy(cursor, SampleFrames);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Require(bytes == 0, $"Busy cursor allocated {bytes} managed bytes over {SampleFrames} Present/_Process pairs.");
        GD.Print($"Inspection cursor Busy with moving hotspot and progress allocated {bytes} bytes over {SampleFrames} Present/_Process pairs.");
    }

    private static void DriveBusy(InspectionCursor cursor, int frames)
    {
        for (int i = 0; i < frames; i++)
        {
            cursor.Present(new(Anchor + new Vector2(i % 16, 0f), InspectionCursorState.Busy, (i % 10 + 1) * 0.09f));
            cursor._Process(1.0 / 60.0);
        }
    }

    private static string CapturePath()
    {
        string[] args = OS.GetCmdlineUserArgs();
        if (args.Length == 0) return null;
        if (args.Length == 2 && args[0] == "--capture" && !string.IsNullOrWhiteSpace(args[1])) return args[1];
        throw new ArgumentException("Usage: --capture <output_png_path>");
    }

    private async Task Capture(string outputPath)
    {
        Require(RenderingServer.GetCurrentRenderingDriverName() == "d3d12" && RenderingServer.GetRenderingDevice() != null,
            "Inspection cursor capture requires a graphical D3D12 renderer.");
        Root.HdrOutputRequested = false;
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        Root.Size = CaptureSize;
        await ToSignal(this, SignalName.ProcessFrame);

        BuildCaptureBoard();
        for (int frame = 0; frame < 6; frame++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = SdrReferenceCapture.Read(Root);
        CheckCapturePixels(image);
        Error error = image.SavePng(outputPath);
        Require(error == Error.Ok, $"Could not write '{outputPath}': {error}.");
        GD.Print($"Inspection cursor D3D12 capture {image.GetSize()} on {RenderingServer.GetVideoAdapterName()} saved to {outputPath}");
    }

    private void BuildCaptureBoard()
    {
        Color lightInk = new(0.92f, 0.89f, 0.80f);
        AddSwatch(new Rect2(Vector2.Zero, CaptureSize), new Color(0.033f, 0.053f, 0.073f));
        AddLabel("Inspection cursor", new Rect2(24, 12, 300, 28), lightInk, 22);
        AddCaptureRow(LightRow, "Sunlit foam", new Color(0.90f, 0.94f, 0.92f), new Color(0.08f, 0.18f, 0.22f));
        AddCaptureRow(DarkRow, "Cabin steel", new Color(0.077f, 0.113f, 0.146f), lightInk);
        for (int i = 0; i < Samples.Length; i++)
        {
            int x = FirstColumn + i * ColumnSpacing;
            AddLabel(Samples[i].Label, new Rect2(x - 60, 52, 120, 22), lightInk, 15, HorizontalAlignment.Center);
        }
    }

    private void AddCaptureRow(int y, string label, Color background, Color ink)
    {
        AddSwatch(new Rect2(24, y - 44, CaptureSize.X - 48, 88), background);
        AddLabel(label, new Rect2(40, y - 10, 105, 20), ink, 14);
        for (int i = 0; i < Samples.Length; i++)
        {
            var sample = Samples[i];
            var cursor = AddCursor();
            cursor.Present(new(new Vector2(FirstColumn + i * ColumnSpacing, y), sample.State, sample.Progress));
        }
    }

    private void AddSwatch(Rect2 area, Color color) => Root.AddChild(new ColorRect
    {
        Position = area.Position, Size = area.Size, Color = color, MouseFilter = Control.MouseFilterEnum.Ignore,
    });

    private void AddLabel(string text, Rect2 area, Color ink, int fontSize, HorizontalAlignment alignment = HorizontalAlignment.Left)
    {
        var label = new Label
        {
            Text = text, Position = area.Position, Size = area.Size, HorizontalAlignment = alignment,
            VerticalAlignment = VerticalAlignment.Center, MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        label.AddThemeColorOverride("font_color", ink);
        label.AddThemeFontSizeOverride("font_size", fontSize);
        Root.AddChild(label);
    }

    private static void CheckCapturePixels(Image image)
    {
        Require(image.GetSize() == CaptureSize, $"Unexpected capture size {image.GetSize()}.");
        foreach (int y in new[] { LightRow, DarkRow })
        {
            for (int i = 0; i < Samples.Length; i++)
            {
                int x = FirstColumn + i * ColumnSpacing;
                Require(!image.GetPixel(x, y).IsEqualApprox(image.GetPixel(x, y + 28)),
                    $"Missing {Samples[i].Label} hotspot in capture row {y}.");
            }
            int reachX = FirstColumn + (Samples.Length - 1) * ColumnSpacing;
            Color arc = image.GetPixel(reachX + 18, y);
            Require(arc.G - arc.R > 0.15f && image.GetPixel(reachX - 18, y).IsEqualApprox(image.GetPixel(reachX, y + 28)),
                $"65% progress must cover the eastern arc and leave the western gap clear in capture row {y}.");
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
