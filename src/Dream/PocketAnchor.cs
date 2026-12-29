using Godot;
using Unrendered.Managers;

namespace Unrendered.Dream;

/// <summary>
/// The goal of a pocket. Reaching it calls <see cref="PocketManager.Complete"/>, which grants the reward
/// and returns the player. Attach it to an <c>Area3D</c>.
/// </summary>
[GlobalClass]
public partial class PocketAnchor : Area3D
{
    /// <summary>Whether it has already been reached this visit.</summary>
    private bool _pulled;

    /// <summary>Whether it has been pulled, for scenes that drive this from their own script.</summary>
    public bool Pulled => _pulled;

    public override void _Ready()
    {
        BodyEntered += OnBodyEntered;

        // An anchor with no collision shape makes a pocket that can never be finished.
        if (GetChildCount() == 0)
            GD.PushWarning($"[PocketAnchor] '{Name}' has no collision shape; nothing can reach it.");
    }

    public override void _ExitTree() => BodyEntered -= OnBodyEntered;

    private void OnBodyEntered(Node3D body) => Pull();

    /// <summary>
    /// Finish the pocket. Public so that a scene can trigger it from a button, a cutscene or a puzzle.
    /// </summary>
    public bool Pull()
    {
        if (_pulled) return false;

        var pockets = PocketManager.Instance;
        if (pockets == null || !pockets.InPocket) return false;

        _pulled = true;
        return pockets.Complete();
    }
}
