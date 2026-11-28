using Godot;
using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

public partial class ShoreFringeBatchesTest : AsyncSceneTest
{
    private const float Birth = 10;
    private const int Stride = 16, Custom = 12;
    private static readonly CoastalImpactCell[] Sites = [
        new(Vector2.Zero, Vector2.Down, CoastalImpactKind.Rock),
        new(new Vector2(4, 0), Vector2.Down, CoastalImpactKind.Rock),
        new(new Vector2(8, 0), Vector2.Down, CoastalImpactKind.Pile),
        new(new Vector2(12, 0), Vector2.Down, CoastalImpactKind.Beach)];
    private static readonly Aabb Bounds = new(new Vector3(-20, -2, -20), new Vector3(40, 20, 40));
    private readonly Texture2Drd _history = new();
    private RenderingDevice _device;
    private Rid _texture;

    protected override async Task RunTest()
    {
        _device = RenderingServer.GetRenderingDevice() ?? throw new NotSupportedException("Use a Forward+ device.");
        using var quad = new QuadMesh();
        foreach (bool mist in new[] { false, true }) CheckFixed(quad, mist);
        if (RenderingServer.GetCurrentRenderingDriverName() == "vulkan") await CheckCompaction(quad);
        _history.Dispose();
        Quit();
    }

    private static void CheckFixed(Mesh quad, bool mist)
    {
        using var mesh = CoastalSprayDrawCells.Build(Sites, quad, Bounds, mist);
        var data = mesh.Buffer;
        int count = 2 * (CoastalSprayDrawCells.MaximumSheetsPerCell - (mist ? 0 : 2 * CoastalImpactGpu.SpraySlots))
            + CoastalImpactGpu.SpraySlots;
        Require(count == mesh.InstanceCount && data.Length == count * Stride, "Incorrect rock, pile or beach allocation.");
        for (int slot = 0; slot < CoastalImpactGpu.SpraySlots; slot++)
            foreach (var rock in Sites.Where(c => c.Kind == CoastalImpactKind.Rock))
                CheckPanels(data, rock.Position.X, slot, [0, 1, 2, 3, 4, 5]);
        CheckPanels(data, Sites[2].Position.X, 0, []);
        CheckPanels(data, Sites[3].Position.X, 0, []);
        GD.Print($"Fixed shore batch with mist={mist}: {mesh.InstanceCount} instances, each rock slot has primary, three fringes, its tall column and its cliff spume.");
    }

    private async Task CheckCompaction(Mesh quad)
    {
        Seed();
        await Drawn();
        var owner = new Surf();
        using (var batch = new CoastalSprayDrawIndirect(_history, owner, quad, Bounds))
        {
            batch.Rebuild(Sites);
            await Drawn();
            await CheckAt(batch, owner, 0.0f, 6, [0], [0]);
            await CheckAt(batch, owner, 0.55f, 6, [0, 1, 2, 3, 4, 5], [0, 1]);
            await CheckAt(batch, owner, 0.55f, 46, [0, 1, 2, 4, 5], [0, 1]);
            await CheckAt(batch, owner, 0.55f, 76, [0, 4, 5], [0]);
            await CheckAt(batch, owner, 3.0f, 6, [4, 5], []);
            await CheckAt(batch, owner, 3.40f, 6, [5], []);
            // The 2.21 m column has faded before its wind-carried crown.
            await CheckAt(batch, owner, 3.90f, 6, [5], [], tailVisible: true);
            await CheckAt(batch, owner, 3.99f, 6, [5], [], tailVisible: false);
            await CheckAt(batch, owner, 4.32f, 76, [5], []);
            await CheckAt(batch, owner, 4.38f, 76, [], []);
        }
        using var compacted = owner.Multimesh;
        owner.Multimesh = null;
        owner.Free();
        RenderingServer.CallOnRenderThread(Callable.From(() => { _history.TextureRdRid = default; _device.FreeRid(_texture); }));
        await Drawn();
    }

    private async Task CheckAt(CoastalSprayDrawIndirect batch, Surf owner, float age, float distanceM, int[] strong, int[] weak, bool? tailVisible = null)
    {
        var mesh = owner.Multimesh.GetRid();
        float[] data = null;
        batch.Advance(Birth + age, 1.0f, new Vector3(0, 0, distanceM), true, 0);
        RenderingServer.CallOnRenderThread(Callable.From(() =>
        {
            var command = RenderingServer.MultimeshGetCommandBufferRdRid(mesh);
            int count = BitConverter.ToInt32(_device.BufferGetData(command, sizeof(uint), sizeof(uint)));
            var source = RenderingServer.MultimeshGetBufferRdRid(mesh);
            data = count == 0 ? [] : MemoryMarshal.Cast<byte, float>(_device.BufferGetData(source, 0, checked((uint)(count * Stride * sizeof(float))))).ToArray();
        }));
        await Drawn();
        CheckPanels(data, Sites[0].Position.X, 1, strong);
        CheckPanels(data, Sites[1].Position.X, 1, weak);
        CheckPanels(data, Sites[2].Position.X, 1, []);
        CheckPanels(data, Sites[3].Position.X, 1, []);
        Require(Panels(data, Sites[0].Position.X, 0).Contains(4) == strong.Contains(4), "Equal peak heights have different tall-column gates.");
        Require(!Panels(data, Sites[0].Position.X, 2).Contains(5), "A sub-threshold drive produced cliff spume.");
        Require(Panels(data, Sites[1].Position.X, 2).Contains(5) == strong.Contains(5), "Equal peak heights have different cliff-crown gates.");
        if (tailVisible.HasValue)
            Require(Panels(data, Sites[1].Position.X, 0).Contains(5) == tailVisible.Value, "The lightly driven spume tail has the wrong lifetime.");
        GD.Print($"Vulkan fringe age {age:F2}s, eye {distanceM}m: strong [{string.Join(',', strong)}], weak [{string.Join(',', weak)}].");
    }

    private static void CheckPanels(float[] data, float x, int slot, int[] panels)
    {
        var actual = Panels(data, x, slot);
        if (actual.Contains(5)) Require(actual[0] == 5, "The spume core must draw behind the water sheets at its own site.");
        Require(actual.Order().SequenceEqual(panels), $"x={x}, slot={slot}: expected [{string.Join(',', panels)}], got [{string.Join(',', actual)}].");
    }

    private static int[] Panels(float[] data, float x, int slot) =>
        Enumerable.Range(0, data.Length / Stride).Select(i => i * Stride + Custom)
            .Where(i => data[i] == x && data[i + 2] == slot * CoastalSprayDrawCells.SheetCount)
            .Select(i => (int)data[i + 3]).ToArray();

    private void Seed()
    {
        const int side = CoastalImpactGpu.Side, slots = CoastalImpactGpu.SpraySlots;
        int height = side * slots * (CoastalImpactGpu.SprayBands + 2);
        using var image = Image.CreateEmpty(side, height, false, Image.Format.Rgbaf);
        image.Fill(Colors.Transparent);
        foreach (var cell in Sites)
        {
            var p = (Vector2I)cell.Position + Vector2I.One * (side / 2) + Vector2I.Down * (side * CoastalImpactGpu.SprayBands);
            image.SetPixelv(p, new Color(Birth, 0, 1, cell == Sites[1] ? 0.22f : 2.93f));
            image.SetPixelv(p + Vector2I.Down * side, new Color(-0.7f, 1, 4, 0));
        }
        var lowEnergy = (Vector2I)Sites[0].Position + Vector2I.One * (side / 2);
        image.SetPixelv(lowEnergy, new Color(Birth, 0, 0.20f, 2.93f));
        image.SetPixelv(lowEnergy + Vector2I.Right * 4, new Color(Birth, 0, 0.79f, 2.21f));
        var thirdSlot = Vector2I.Down * (2 * side * CoastalImpactGpu.SprayBands);
        image.SetPixelv(lowEnergy + thirdSlot, new Color(Birth, 0, 1.0f, 0.94f));
        image.SetPixelv(lowEnergy + thirdSlot + Vector2I.Right * 4, new Color(Birth, 0, 0.37f, 2.93f));
        var pixels = image.GetData();
        RenderingServer.CallOnRenderThread(Callable.From(() =>
        {
            using var format = new RDTextureFormat { Width = side, Height = (uint)height, Format = RenderingDevice.DataFormat.R32G32B32A32Sfloat,
                UsageBits = RenderingDevice.TextureUsageBits.StorageBit | RenderingDevice.TextureUsageBits.SamplingBit };
            using var view = new RDTextureView();
            _texture = _device.TextureCreate(format, view, [pixels]);
            _history.TextureRdRid = _texture;
        }));
    }

    private async Task Drawn() => await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    private static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
}
