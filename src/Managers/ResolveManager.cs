using Godot;
using Unrendered.Core;

namespace Unrendered.Managers;

/// <summary>
/// Resolve: the player's nerve. Dream verbs drain it while held, and a boss's aura drains it per turn. An
/// empty bar sends the player back to camp.
/// </summary>
public partial class ResolveManager : Node
{
    public static ResolveManager Instance { get; private set; }

    public float Current { get; private set; } = GameConfig.ResolveMax;

    /// <summary>
    /// The ceiling, which rises by one point per Dream knowledge pocket. See <see cref="RaiseMax"/>.
    /// </summary>
    public float Max { get; private set; } = GameConfig.ResolveMax;

    /// <summary>Off until the first room is entered, and during menus.</summary>
    public bool Active { get; set; }

    public override void _EnterTree() => Instance = this;

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
    }

    public override void _Process(double delta)
    {
        if (!Active) return;

        var rate = CurrentRatePerSecond();
        if (Mathf.IsZeroApprox(rate)) return;

        SetTo(Current - rate * (float)delta);
    }

    /// <summary>Resolve spent per second. Nonzero only while a Dream verb is held.</summary>
    public float CurrentRatePerSecond() => DreamVerbs.RatePerSecond();

    /// <summary>
    /// Spend a flat amount for one turn of a boss fight, so that thinking time costs nothing. The bar may
    /// be full again when this returns, because emptying it sends the player to a camp.
    /// </summary>
    public void SpendForTurn(float amount)
    {
        if (amount <= 0f) return;
        Modify(-amount);
    }

    public void Modify(float amount) => SetTo(Current + amount);

    public void Restore(float amount) => Modify(Mathf.Abs(amount));

    /// <summary>Top the bar back up.</summary>
    public void Replenish(float fraction = 1f)
        => SetTo(Mathf.Max(Current, Max * Mathf.Clamp(fraction, 0f, 1f)));

    public void SetTo(float value)
    {
        var next = Mathf.Clamp(value, 0f, Max);
        if (Mathf.IsEqualApprox(next, Current)) return;

        Current = next;
        EventBus.Instance?.EmitResolveChanged(Current, Max);

        if (Current <= 0f) Deplete();
    }

    /// <summary>
    /// Called once, on the change to zero. The message goes out before the signal, because the respawn runs
    /// inside the signal and prints its own.
    /// </summary>
    private void Deplete()
    {
        EventBus.Instance?.EmitNotify("Your nerve goes all at once, and the dark takes the rest.");
        EventBus.Instance?.EmitResolveDepleted();
    }

    public bool IsEmpty => Current <= 0f;

    // ---- The ceiling -----------------------------------------------------

    /// <summary>
    /// Raise the ceiling permanently and fill the new room. Returns whether it moved. Only Dream knowledge
    /// pockets call this.
    /// </summary>
    public bool RaiseMax(float amount)
    {
        if (amount <= 0f) return false;

        Max += amount;
        SetTo(Current + amount);

        // SetTo is silent when the bar was already full, but the ceiling has changed, so announce it
        // anyway.
        EventBus.Instance?.EmitResolveChanged(Current, Max);
        return true;
    }

    /// <summary>Restore a saved ceiling.</summary>
    public void ImportMax(float max) =>
        Max = max > 0f ? Mathf.Max(max, GameConfig.ResolveMax) : GameConfig.ResolveMax;

    /// <summary>For a new game, and for the verifier. Resets the ceiling too.</summary>
    public void ResetAll()
    {
        Max = GameConfig.ResolveMax;
        SetTo(Max);
    }
}
