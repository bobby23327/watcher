using Godot;

internal static class ShaderUniformValue
{
    internal static bool Same(Variant a, Variant b)
    {
        if (a.VariantType != b.VariantType) return false;
        return a.VariantType switch
        {
            Variant.Type.Nil => true,
            Variant.Type.Bool => a.AsBool() == b.AsBool(),
            Variant.Type.Int => a.AsInt64() == b.AsInt64(),
            Variant.Type.Float => a.AsDouble() == b.AsDouble(),
            Variant.Type.Vector2 => a.AsVector2() == b.AsVector2(),
            Variant.Type.Vector3 => a.AsVector3() == b.AsVector3(),
            Variant.Type.Vector4 => a.AsVector4() == b.AsVector4(),
            Variant.Type.Transform3D => a.AsTransform3D() == b.AsTransform3D(),
            Variant.Type.Object => a.AsGodotObject() == b.AsGodotObject(),
            _ => false
        };
    }
}
