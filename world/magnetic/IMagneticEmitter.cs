using Watcher.Domain.Magnetic;

// Implemented by any scene node, handheld prop, salvage item, or dynamic actor that emits a magnetic field.
public interface IMagneticEmitter
{
    bool IsMagneticActive { get; }
    MagneticSourceSpec GetMagneticSourceWorld();
}
