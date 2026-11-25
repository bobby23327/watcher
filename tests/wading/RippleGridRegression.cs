using Godot;
using System;
using System.Threading.Tasks;

public partial class RippleGridRegression : SceneTree
{
    private const int Size = WadingRippleGpu.Resolution;
    private const float Cell = PlayerWadingRipples.CellMeters;
    private static readonly Vector2I Origin = -Vector2I.One * (Size / 2);
    private static readonly Vector2 Center = -Vector2.One * (Cell / 2);

    public override void _Initialize() => Callable.From(Run).CallDeferred();

    private async void Run()
    {
        try
        {
            using (var gpu = new WadingRippleGpu())
            {
                var first = Tick(Origin, Origin, Origin, 0, Vector2.Right);
                using var driven = await Read(gpu.Advance(first, default, 1));
                CheckDipole(driven);
                var coast = Tick(Origin + Vector2I.Right, Origin, Origin, 1, Vector2.Zero);
                using var propagated = await Read(gpu.Advance(coast, default, 1));
                CheckPropagation(driven, propagated);
                var distant = Origin + Vector2I.Right * Size;
                var leave = Tick(distant, coast.Origin, Origin, 2, Vector2.Zero);
                var back = Tick(Origin, distant, coast.Origin, 2, Vector2.Zero);
                using var reset = await Read(gpu.Advance(leave, back, 2));
                CheckEmpty(reset);
            }
            await Draw();
            GD.Print("Wading grid passed: signed seam, moving overlap, propagation and two-step teleport.");
            Quit();
        }
        catch (InvalidOperationException error) { GD.PushError(error.Message); Quit(1); }
    }

    private static WadingRippleGpu.Step Tick(Vector2I origin, Vector2I last, Vector2I older, int age, Vector2 drive) =>
        new(origin, last, older, age, Cell, Center, drive);

    private SignalAwaiter Draw() => ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);

    private async Task<Image> Read(Texture2Drd texture)
    {
        await Draw();
        var image = texture.GetImage() ?? throw new InvalidOperationException("Cannot read back the ripple field.");
        if (image.GetSize() != Vector2I.One * Size || image.GetFormat() != Image.Format.Rh)
            throw new InvalidOperationException("Expected a 256-square R16F field.");
        return image;
    }

    private static void CheckDipole(Image image)
    {
        float bow = image.GetPixel(0, Size - 1).R;
        float wake = image.GetPixel(Size - 2, Size - 1).R;
        if (bow <= 0 || wake >= 0 || !Mathf.IsEqualApprox(bow, -wake))
            throw new InvalidOperationException("The positive bow and negative wake must straddle texture coordinate zero.");
    }

    private static void CheckEmpty(Image image)
    {
        byte[] texels = image.GetData();
        for (int i = 0; i < texels.Length; i += sizeof(ushort))
            if (BitConverter.ToHalf(texels, i) != (Half)0)
                throw new InvalidOperationException("Toroidal history returned after teleport.");
    }

    private static void CheckPropagation(Image driven, Image propagated)
    {
        int beyondDrive = Mathf.CeilToInt(0.29f / Cell) - 1;
        if (driven.GetPixel(beyondDrive, Size - 1).R != 0 || propagated.GetPixel(beyondDrive, Size - 1).R <= 0)
            throw new InvalidOperationException("An outgoing wave must reach the next cell after the window moves.");
    }
}
