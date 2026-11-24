using Godot;

internal partial class GullPoseModifier : SkeletonModifier3D
{
    internal float Bank { private get; set; }
    internal float RailGrip { get; set; }
    private int _neck, _leftWrist, _rightWrist, _leftToes, _rightToes;

    public override void _Ready()
    {
        var skeleton = GetSkeleton();
        _neck = skeleton.FindBone("Neck");
        _leftWrist = skeleton.FindBone("HandWing_L");
        _rightWrist = skeleton.FindBone("HandWing_R");
        _leftToes = skeleton.FindBone("Toes_L");
        _rightToes = skeleton.FindBone("Toes_R");
        if (_neck < 0 || _leftWrist < 0 || _rightWrist < 0 || _leftToes < 0 || _rightToes < 0)
            throw new System.InvalidOperationException("Missing gull neck, wrist or toe joint.");
    }

    public override void _ProcessModificationWithDelta(double delta)
    {
        var skeleton = GetSkeleton();
        if (RailGrip > 0.001f)
        {
            var curl = new Quaternion(Vector3.Right, RailGrip * 0.52f);
            skeleton.SetBonePoseRotation(_leftToes, skeleton.GetBonePoseRotation(_leftToes) * curl);
            skeleton.SetBonePoseRotation(_rightToes, skeleton.GetBonePoseRotation(_rightToes) * curl);
        }
        if (Mathf.Abs(Bank) < 0.001f) return;
        var neck = skeleton.GetBonePoseRotation(_neck);
        skeleton.SetBonePoseRotation(_neck, new Quaternion(Vector3.Back, -Bank * 0.48f) * neck);
        int inner = Bank > 0 ? _leftWrist : _rightWrist;
        var wrist = skeleton.GetBonePoseRotation(inner);
        skeleton.SetBonePoseRotation(inner, wrist * new Quaternion(Vector3.Up, -Bank * 0.18f));
    }
}
