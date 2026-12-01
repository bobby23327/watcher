using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;

internal static class KeeperHandCloseup
{
    internal static bool Enabled => Array.IndexOf(OS.GetCmdlineUserArgs(), "--hand-closeups") >= 0;

    internal static async Task Capture(SceneTree tree, PatrolPlayer player, KeeperHand hand, string name)
    {
        if (!Enabled) return;
        if (RenderingServer.GetRenderingDevice() == null)
            throw new InvalidOperationException("Hand closeups require a Forward+ rendering device.");
        var rig = player.GetNode<Skeleton3D>("Keeper/Model/Skeleton3D");
        var wrist = rig.FindBone(hand == KeeperHand.Left ? "HandL" : "HandR");
        var camera = new Camera3D { Projection = Camera3D.ProjectionType.Orthogonal, Size = .21f, Near = .015f,
            CullMask = player.Lens.CullMask };
        tree.Root.AddChild(camera);
        string folder = ProjectSettings.GlobalizePath("res://.godot/keeper-closeups");
        Directory.CreateDirectory(folder);
        try
        {
            await View(tree, rig, wrist, hand, camera, Path.Combine(folder, name));
        }
        finally
        {
            player.Lens.MakeCurrent();
            camera.Free();
        }
    }

    private static async Task View(SceneTree tree, Skeleton3D rig, int wrist, KeeperHand hand, Camera3D camera, string path)
    {
        var pose = await tree.ToSignal(rig, Skeleton3D.SignalName.SkeletonUpdated);
        var palm = rig.GetGlobalTransformInterpolated() * rig.GetBoneGlobalPose(wrist);
        var center = palm * (KeeperArmSolver.SocketOffset(hand) + Vector3.Forward * .005f);
        bool left = hand == KeeperHand.Left;
        var outward = left ? Vector3.Left : Vector3.Up;
        var thumbward = left ? Vector3.Up : Vector3.Left;
        var offset = (outward * .48f + thumbward + Vector3.Forward * .24f).Normalized() * .24f;
        camera.LookAtFromPosition(center + palm.Basis * offset, center, palm.Basis * -Vector3.Forward);
        camera.MakeCurrent();
        var bones = ReadBones(rig);
        await tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = SdrReferenceCapture.Read(tree.Root);
        if (image.SavePng(path + ".png") != Error.Ok) throw new IOException($"Could not save {path}.");
        File.WriteAllText(path + ".json", JsonSerializer.Serialize(bones));
    }

    private static Dictionary<string, float[]> ReadBones(Skeleton3D rig)
    {
        var bones = new Dictionary<string, float[]>();
        for (int i = 0; i < rig.GetBoneCount(); i++)
        {
            var pose = rig.GetBoneGlobalPose(i);
            var (x, y, z, p) = (pose.Basis.X, pose.Basis.Y, pose.Basis.Z, pose.Origin);
            bones.Add(rig.GetBoneName(i), new[] { x.X,x.Y,x.Z, y.X,y.Y,y.Z, z.X,z.Y,z.Z, p.X,p.Y,p.Z });
        }
        return bones;
    }
}
