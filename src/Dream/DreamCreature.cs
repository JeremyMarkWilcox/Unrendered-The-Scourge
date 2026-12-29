using Godot;
using Unrendered.Core;
using Unrendered.Data;
using Unrendered.Managers;

namespace Unrendered.Dream;

/// <summary>
/// A Dream creature that costs Resolve on contact. Attach it to an <c>Area3D</c> and assign a
/// <see cref="DreamCreatureData"/>; the scene needs no script.
/// </summary>
[GlobalClass]
public partial class DreamCreature : Area3D
{
    /// <summary>What this one does.</summary>
    [Export] public DreamCreatureData Data { get; set; }

    private float _cooldownLeft;

    /// <summary>Seconds until it can cost you again.</summary>
    public float CooldownRemaining => _cooldownLeft;

    /// <summary>How many times it has landed a touch.</summary>
    public int Touches { get; private set; }

    public override void _Ready()
    {
        BodyEntered += OnBodyEntered;

        // A creature with no data costs nothing, which looks like one the player is avoiding, so warn about
        // it.
        if (Data == null)
            GD.PushWarning($"[DreamCreature] '{Name}' has no DreamCreatureData; it will cost nothing.");
    }

    public override void _ExitTree() => BodyEntered -= OnBodyEntered;

    public override void _Process(double delta)
    {
        if (_cooldownLeft > 0f) _cooldownLeft -= (float)delta;
    }

    private void OnBodyEntered(Node3D body) => Touch();

    /// <summary>
    /// Land a touch if the cooldown allows it. Returns whether it cost anything. Public so that a scene can
    /// call it from its own pursuit code.
    /// </summary>
    public bool Touch()
    {
        if (Data == null) return false;
        if (_cooldownLeft > 0f) return false;

        var pockets = PocketManager.Instance;
        if (pockets == null || !pockets.InPocket) return false;

        _cooldownLeft = Data.TouchCooldownSeconds > 0f
            ? Data.TouchCooldownSeconds
            : GameConfig.CreatureTouchCooldownSeconds;
        Touches++;

        if (Data.Banishes)
        {
            // A boss ejects the player. Nothing is written, so the entrance survives.
            EventBus.Instance?.EmitNotify(
                $"{Called(Data)} puts something through you that is not a hand. You are in the cold again.");
            pockets.Eject();
            CampManager.Instance?.RespawnAtCamp();
            return true;
        }

        // A minor creature takes a chunk of Resolve. If that empties the bar, CampManager handles it.
        EventBus.Instance?.EmitNotify($"{Called(Data)} is on you, and something goes out of you.");
        ResolveManager.Instance?.Modify(-Data.ResolveCost);
        return true;
    }

    // Not called Name, which would shadow Node.Name.
    private static string Called(DreamCreatureData data) =>
        string.IsNullOrEmpty(data.DisplayName) ? "Something" : data.DisplayName;
}
