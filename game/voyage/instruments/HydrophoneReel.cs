using Godot;

public partial class HydrophoneReel : Node3D
{
    private const float StowedLength = .065f;
    private const float ListeningLength = 2.10f;
    private const float PayOutSpeed = 1.55f;
    private const float SpoolRadius = .071f;

    private Node3D _fairlead;
    private Node3D _spool;
    private MeshInstance3D _lead;
    private Node3D _probe;
    private float _length = StowedLength;

    internal bool Deployed { get; private set; }

    public override void _Ready()
    {
        _fairlead = GetNode<Node3D>("Fairlead");
        _spool = GetNode<Node3D>("Spool");
        _lead = GetNode<MeshInstance3D>("Lead");
        _probe = GetNode<Node3D>("Probe");
        Present();
        SetPhysicsProcess(false);
    }

    internal void SetDeployed(bool deployed)
    {
        if (Deployed == deployed) return;
        Deployed = deployed;
        SetPhysicsProcess(true);
    }

    public override void _PhysicsProcess(double delta)
    {
        float target = Deployed ? ListeningLength : StowedLength;
        _length = Mathf.MoveToward(_length, target, PayOutSpeed * (float)delta);
        Present();
        if (_length == target) SetPhysicsProcess(false);
    }

    private void Present()
    {
        _spool.Rotation = Vector3.Back * ((_length - StowedLength) / SpoolRadius);
        _lead.Position = _fairlead.Position + Vector3.Down * (_length / 2f);
        _lead.Scale = new Vector3(1f, _length, 1f);
        _probe.Position = _fairlead.Position + Vector3.Down * _length;
    }
}
