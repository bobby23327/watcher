using Godot;
using System.Runtime.InteropServices;

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct VoyageInstanceTransform(Vector4 RowX, Vector4 RowY, Vector4 RowZ)
{
    internal const int FloatCount = 12;

    internal VoyageInstanceTransform(Basis basis, Vector3 origin)
        : this(Row(basis.Row0, origin.X), Row(basis.Row1, origin.Y), Row(basis.Row2, origin.Z)) { }

    private static Vector4 Row(Vector3 row, float translation) => new(row.X, row.Y, row.Z, translation);
}
