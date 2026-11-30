using Godot;

// Forged marlinspike carried on a chest hook; its working use is prying rusted lockers open.
[GlobalClass]
public partial class MarlinspikeItem : HandheldItem
{
    // Flattened chisel tip in item space; a locker wedges this point under its lid lip.
    internal Vector3 PryTip => GetNode<Marker3D>("PryTip").Position;
}
