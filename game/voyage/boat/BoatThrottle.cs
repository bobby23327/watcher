using Godot;

internal enum BoatGear { Neutral, Ahead, Astern }

internal sealed class BoatThrottle
{
    private const float FullTravelSeconds = 0.8f;
    private const float FrequencyHz = 3.8f;
    private const float DetentTravel = 0.075f;
    private const float DetentSpeedScale = 0.65f;
    private const float EngageTravel = 0.12f;
    private const float DisengageTravel = 0.06f;
    private const float ShiftDelaySeconds = 0.15f;

    private BoatSpring _lever;
    private float _demand;
    private float _neutralTime = ShiftDelaySeconds;
    private BoatGear _lastGear;
    private bool _waitForReleasedInput;

    internal float Position => _lever.Position;
    internal float Demand => _demand;
    internal BoatGear Gear { get; private set; }
    internal bool Shifted { get; private set; }
    internal float Effective => Gear == BoatGear.Neutral ? 0f : Mathf.Sign(Position)
        * Mathf.Clamp((Mathf.Abs(Position) - DisengageTravel) / (1f - DisengageTravel), 0f, 1f);

    internal void Step(HelmIntent input, bool powered, bool displayOnly, float delta)
    {
        Shifted = false;
        if (powered) ReadDemand(input, delta);
        else
        {
            Disengage(!input.LeversReleased);
            if (displayOnly) _demand = input.LeverTarget ?? input.LeverRate;
        }
        _lever.Step(_demand, FrequencyHz, 1f, delta);
        _lever.Limit(1f);
        if (powered) ShiftGear(delta);
    }

    private void ReadDemand(HelmIntent input, float delta)
    {
        bool released = input.LeversReleased;
        if (_waitForReleasedInput)
        {
            _waitForReleasedInput = !released;
            _demand = 0f;
            return;
        }
        if (released)
        {
            if (Mathf.Abs(_demand) <= DisengageTravel) _demand = 0f;
            return;
        }
        float target = input.LeverTarget ?? Mathf.Sign(input.LeverRate);
        float speed = input.LeverTarget.HasValue ? 1f : Mathf.Abs(input.LeverRate);
        float resistance = Mathf.Abs(_demand) < DetentTravel ? DetentSpeedScale : 1f;
        _demand = Mathf.MoveToward(_demand, target, delta * speed * resistance / FullTravelSeconds);
    }

    private void ShiftGear(float delta)
    {
        if (Gear != BoatGear.Neutral)
        {
            if (Gear == BoatGear.Ahead ? Position > DisengageTravel : Position < -DisengageTravel) return;
            _lastGear = Gear;
            _neutralTime = 0f;
            Gear = BoatGear.Neutral;
            Shifted = true;
        }

        _neutralTime = Mathf.Min(ShiftDelaySeconds, _neutralTime + delta);
        var requested = Position >= EngageTravel ? BoatGear.Ahead
            : Position <= -EngageTravel ? BoatGear.Astern : BoatGear.Neutral;
        if (requested == BoatGear.Neutral || (requested != _lastGear && _neutralTime < ShiftDelaySeconds)) return;
        Gear = requested;
        Shifted = true;
    }

    internal void Disengage(bool waitForReleasedInput = true)
    {
        _demand = 0f;
        Gear = _lastGear = BoatGear.Neutral;
        _neutralTime = ShiftDelaySeconds;
        _waitForReleasedInput = waitForReleasedInput;
    }

    internal void Reset()
    {
        Disengage(false);
        _lever.Reset();
        Shifted = false;
    }
}
