using Godot;
using System;

public partial class ImmersionAudio
{
    private const float PortalResponseSeconds = 0.20f;
    private const float MaximumPortalBlend = 0.92f;
    private readonly AcousticSpaces _spaces = new();
    private readonly StringName[] _rooms = new StringName[Enum.GetValues<AcousticRoom>().Length];
    internal AcousticRoom ListenerRoom { get; private set; }
    internal AcousticPortal ListenerPortal { get; private set; }
    internal float PortalMix { get; private set; }
    internal StringName NearBus => _rooms[(int)ListenerRoom];

    internal readonly record struct BedMix(AcousticRoom Room, float Water, float Portal, Vector3? PortalPosition);

    internal BedMix SampleBedMix()
    {
        var portal = ListenerPortal;
        return new(ListenerRoom, WaterMix, PortalMix, IsInstanceValid(portal) ? portal.GlobalPosition : null);
    }

    internal void TrackSpaces(Node root) => _spaces.Track(root);

    private void AddRoomBuses()
    {
        _rooms[(int)AcousticRoom.OpenAir] = LocalBus;
        AddRoom(AcousticRoom.Stone, 0.42f, 0.48f, 0.19f, 13);
        AddRoom(AcousticRoom.Wood, 0.26f, 0.72f, 0.09f, 7);
        AddRoom(AcousticRoom.Glass, 0.34f, 0.23f, 0.13f, 9);
        AddRoom(AcousticRoom.Wheelhouse, 0.16f, 0.52f, 0.06f, 4);
        AddRoom(AcousticRoom.Cave, 0.61f, 0.45f, 0.23f, 22);
        ListenerRoom = AcousticRoom.OpenAir;
        ListenerPortal = null;
        PortalMix = 0;
    }

    private void AddRoom(AcousticRoom room, float size, float damping, float wet, float delay)
    {
        _rooms[(int)room] = AddBus(room.ToString(), LocalBus, new AudioEffectReverb
        {
            RoomSize = size, Damping = damping, Dry = 1, Wet = wet, PredelayMsec = delay
        });
    }

    internal float SampleSpace(float delta) => SampleSpace(ListenerPosition(), delta);

    private float SampleSpace(Vector3? listener, float delta)
    {
        var space = listener is { } position ? _spaces.Sample(position) : default;
        ListenerRoom = space.Room;
        if (space.Portal != null || !IsInstanceValid(ListenerPortal)) ListenerPortal = space.Portal;
        float desired = space.Opening * MaximumPortalBlend;
        PortalMix = Approach(PortalMix, desired, delta, PortalResponseSeconds, PortalResponseSeconds);
        if (PortalMix == 0) ListenerPortal = null;
        bool sealedRoom = ListenerRoom is AcousticRoom.Stone or AcousticRoom.Wood or AcousticRoom.Glass or AcousticRoom.Cave;
        return Sheltered || sealedRoom ? 1 - space.Opening : 0;
    }
}
