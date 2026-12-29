using Godot;
using Unrendered.Managers;

namespace Unrendered.Dream;

/// <summary>
/// The way back out without finishing. Calls <see cref="PocketManager.Leave"/>, which writes nothing, so
/// the entrance stays open.
/// </summary>
[GlobalClass]
public partial class PocketExit : Area3D
{
    public override void _Ready()
    {
        BodyEntered += OnBodyEntered;

        if (GetChildCount() == 0)
            GD.PushWarning($"[PocketExit] '{Name}' has no collision shape; nobody can reach the way out.");
    }

    public override void _ExitTree() => BodyEntered -= OnBodyEntered;

    private void OnBodyEntered(Node3D body) => Leave();

    /// <summary>Leave without taking anything.</summary>
    public bool Leave() => PocketManager.Instance?.Leave() ?? false;
}
