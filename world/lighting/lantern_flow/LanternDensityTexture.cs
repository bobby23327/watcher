using Godot;
using System;

internal sealed class LanternDensityTexture : IDisposable
{
    private const int SliceBytes = LanternFlowDomain.Width * LanternFlowDomain.Height;
    private readonly Godot.Collections.Array<Image> _layers = new();
    public ImageTexture3D Texture { get; } = new();

    public LanternDensityTexture(byte[] data)
    {
        for (int z = 0; z < LanternFlowDomain.Depth; z++)
            _layers.Add(Image.CreateFromData(LanternFlowDomain.Width, LanternFlowDomain.Height, false,
                Image.Format.R8, data.AsSpan(z * SliceBytes, SliceBytes)));
        var status = Texture.Create(Image.Format.R8, LanternFlowDomain.Width, LanternFlowDomain.Height,
            LanternFlowDomain.Depth, false, _layers);
        if (status != Error.Ok)
            throw new InvalidOperationException($"Cannot allocate lantern fog density texture: {status}.");
    }

    public void Upload(byte[] data)
    {
        for (int z = 0; z < _layers.Count; z++)
            _layers[z].SetData(LanternFlowDomain.Width, LanternFlowDomain.Height, false, Image.Format.R8,
                data.AsSpan(z * SliceBytes, SliceBytes));
        Texture.Update(_layers);
    }

    public void Dispose()
    {
        Texture.Dispose();
        foreach (var layer in _layers) layer.Dispose();
        _layers.Clear();
    }
}
