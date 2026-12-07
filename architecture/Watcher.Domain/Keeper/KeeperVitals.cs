using System;

namespace Watcher.Domain.Keeper;

public enum HealthChangeReason { Restore, Damage, Treatment, Regeneration }

public sealed class KeeperVitals
{
    public const float FullHealth = 100f;
    public const float CriticalHealth = 25f;
    public const float RegenerationDelaySeconds = 30f;
    public const float RegenerationPointsPerGameHour = 5f;
    private const float InjuryTensionStart = 60f;
    // Double the safe drop height (+100%) from 5.5 m/s (~1.54 m) via v = sqrt(2gh) and halve fall damage (-50%).
    private const float BaseSafeImpactSpeed = 5.5f;
    private const float BaseImpactSpan = 14f - BaseSafeImpactSpeed;
    private const float SafeDropHeightScale = 2f;
    private const float FallDamageScale = 0.5f;
    public static readonly float SafeImpactSpeed = BaseSafeImpactSpeed * MathF.Sqrt(SafeDropHeightScale);
    public static readonly float LethalImpactSpeed = SafeImpactSpeed + BaseImpactSpan / FallDamageScale;

    private float _secondsSinceDamage;

    public float Health { get; private set; } = FullHealth;
    public bool IsDown => Health == 0f;
    public bool CanHeal => !IsDown && Health < FullHealth;
    public float SecondsSinceDamage => _secondsSinceDamage;
    public float SecondsUntilRegeneration => CanHeal ? Math.Max(0f, RegenerationDelaySeconds - _secondsSinceDamage) : 0f;
    public HealthChangeReason LastChangeReason { get; private set; } = HealthChangeReason.Restore;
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
        if (IsDown) return false;
        _secondsSinceDamage = 0f;
        return ChangeHealth(Math.Max(0f, Health - points), HealthChangeReason.Damage);
    }

    public bool TryHeal(float points)
    {
        ValidatePoints(points);
        return CanHeal && ChangeHealth(Math.Min(FullHealth, Health + points), HealthChangeReason.Treatment);
    }

    public bool AdvanceRegeneration(float realSeconds, float gameHours)
    {
        ValidateElapsed(realSeconds, nameof(realSeconds));
        ValidateElapsed(gameHours, nameof(gameHours));
        if (!CanHeal) return false;
        float remainingDelay = RegenerationDelaySeconds - _secondsSinceDamage;
        if (remainingDelay > 0f)
        {
            if (realSeconds <= remainingDelay)
            {
                _secondsSinceDamage += realSeconds;
                return false;
            }
            gameHours *= (realSeconds - remainingDelay) / realSeconds;
            _secondsSinceDamage = RegenerationDelaySeconds;
        }
        float points = gameHours * RegenerationPointsPerGameHour;
        return points > 0f && ChangeHealth(Math.Min(FullHealth, Health + points), HealthChangeReason.Regeneration);
    }

    public void Restore(float health) => Restore(health, 0f);

    public void Restore(float health, float secondsSinceDamage)
    {
        if (!float.IsFinite(health) || health is < 0f or > FullHealth)
            throw new ArgumentOutOfRangeException(nameof(health));
        ValidateElapsed(secondsSinceDamage, nameof(secondsSinceDamage));
        _secondsSinceDamage = secondsSinceDamage;
        Tension.Reset();
        ChangeHealth(health, HealthChangeReason.Restore);
    }

    private bool ChangeHealth(float health, HealthChangeReason reason)
    {
        float previous = Health;
        Health = health;
        float ratio = Math.Clamp((InjuryTensionStart - health) / (InjuryTensionStart - CriticalHealth), 0f, 1f);
        Tension.SetInjury(ratio * ratio * (3f - 2f * ratio));
        if (previous == health) return false;
        LastChangeReason = reason;
        HealthChanged?.Invoke(health);
        return true;
    }

    private static void ValidatePoints(float points)
    {
        if (!float.IsFinite(points) || points <= 0f) throw new ArgumentOutOfRangeException(nameof(points));
    }

    private static void ValidateElapsed(float duration, string name)
    {
        if (!float.IsFinite(duration) || duration < 0f) throw new ArgumentOutOfRangeException(name);
    }
}
