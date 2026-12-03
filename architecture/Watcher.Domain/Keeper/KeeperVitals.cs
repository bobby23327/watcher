using System;

namespace Watcher.Domain.Keeper;

public sealed class KeeperVitals
{
    public const float FullHealth = 100f;
    public const float CriticalHealth = 25f;
    private const float InjuryTensionStart = 60f;
    private const float SafeImpactSpeed = 5.5f;
    private const float LethalImpactSpeed = 14f;

    public float Health { get; private set; } = FullHealth;
    public bool IsDown => Health == 0f;
    public bool CanHeal => !IsDown && Health < FullHealth;
    public KeeperTension Tension { get; } = new();
    public event Action<float>? HealthChanged;

    public bool ApplyImpact(float speed)
    {
        if (!float.IsFinite(speed) || speed < 0f) throw new ArgumentOutOfRangeException(nameof(speed));
        float severity = (speed - SafeImpactSpeed) / (LethalImpactSpeed - SafeImpactSpeed);
        return severity > 0f && ApplyDamage(Math.Min(severity, 1f) * FullHealth);
    }

    public bool ApplyDamage(float points)
    {
        ValidatePoints(points);
        return !IsDown && ChangeHealth(Math.Max(0f, Health - points));
    }

    public bool TryHeal(float points)
    {
        ValidatePoints(points);
        return CanHeal && ChangeHealth(Math.Min(FullHealth, Health + points));
    }

    public void Restore(float health)
    {
        if (!float.IsFinite(health) || health is < 0f or > FullHealth)
            throw new ArgumentOutOfRangeException(nameof(health));
        Tension.Reset();
        ChangeHealth(health);
    }

    private bool ChangeHealth(float health)
    {
        float previous = Health;
        Health = health;
        float ratio = Math.Clamp((InjuryTensionStart - health) / (InjuryTensionStart - CriticalHealth), 0f, 1f);
        Tension.SetInjury(ratio * ratio * (3f - 2f * ratio));
        if (previous == health) return false;
        HealthChanged?.Invoke(health);
        return true;
    }

    private static void ValidatePoints(float points)
    {
        if (!float.IsFinite(points) || points <= 0f) throw new ArgumentOutOfRangeException(nameof(points));
    }
}
