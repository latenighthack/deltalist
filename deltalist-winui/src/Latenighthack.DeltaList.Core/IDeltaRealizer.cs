namespace Latenighthack.DeltaList;

/// <summary>The collection that owns a slot's lease. The WinUI binding calls these; apps and basekit do not.</summary>
public interface IDeltaRealizer
{
    /// <summary>A container shows the slot: refcount up; the first call acquires the lease.</summary>
    void Realize(DeltaSlot slot);

    /// <summary>A container let go of the slot: refcount down (clamped at 0); the last call releases the lease.</summary>
    void Unrealize(DeltaSlot slot);

    /// <summary>Positions in this realizer's own coordinates (flat list index, or item index within a section). Never acquires.</summary>
    void RequestVisible(int first, int last);

    /// <summary>The slot's current index in this realizer, or -1.</summary>
    int IndexOf(DeltaSlot slot);

    /// <summary>Number of slots.</summary>
    int Count { get; }
}
