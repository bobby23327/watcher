using Godot;
using System;

// Fixed draw slots. The vertex shaders fetch all live transforms and shapes from GPU storage images.
internal sealed class WetLensBatch
{
    private readonly MultiMeshInstance2D _node;
    internal ShaderMaterial Material { get; }

    internal WetLensBatch(MultiMeshInstance2D node, int count)
    {
        _node = node;
        Material = node.Material as ShaderMaterial ?? throw new InvalidOperationException($"{node.Name} needs a wet lens shader.");
        var mesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform2D,
            Mesh = new QuadMesh { Size = Vector2.One }, InstanceCount = count };
        var transforms = new float[count * 8];
        for (int i = 0; i < transforms.Length; i += 8) transforms[i] = transforms[i + 5] = 1;
        mesh.Buffer = transforms;
        node.Multimesh = mesh;
    }

    internal void Resize(Vector2 size)
    {
        Material.SetShaderParameter("lens_size", size);
        RenderingServer.CanvasItemSetCustomRect(_node.GetCanvasItem(), true, new Rect2(Vector2.Zero, size));
    }
}
