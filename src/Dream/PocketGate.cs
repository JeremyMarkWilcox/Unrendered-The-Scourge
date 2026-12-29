using Godot;
using Unrendered.Core;
using Unrendered.Managers;

namespace Unrendered.Dream;

/// <summary>
/// Geometry that only exists once the player has learned a Dream verb, such as a ledge that needs
/// <see cref="DreamVerb.Float"/>. Add it as a child of the node to gate; that node's whole subtree obeys.
/// </summary>
[GlobalClass]
public partial class PocketGate : Node
{
    /// <summary>The verb this gate wants. <see cref="DreamVerb.None"/> means always open.</summary>
    [Export] public DreamVerb Requires { get; set; } = DreamVerb.None;

    /// <summary>Invert it, so the geometry is only there until the verb is learned.</summary>
    [Export] public bool Inverted { get; set; }

    /// <summary>Whether the gate is currently letting its subtree exist.</summary>
    public bool IsOpen { get; private set; } = true;

    public override void _Ready() => Apply();

    /// <summary>
    /// Re-read every gate in a subtree and return how many were found. Only needed when a verb is granted
    /// while a pocket is already open.
    /// </summary>
    public static int ReapplyAll(Node from)
    {
        if (from == null) return 0;

        var applied = 0;
        if (from is PocketGate gate)
        {
            gate.Apply();
            applied++;
        }

        foreach (var child in from.GetChildren()) applied += ReapplyAll(child);

        return applied;
    }

    /// <summary>Show or hide the parent's subtree, and turn its collision off while it is hidden.</summary>
    public void Apply()
    {
        var held = PocketManager.Holds(Requires);
        IsOpen = Inverted ? !held : held;

        // The parent, so that this can be a plain Node child of whatever is being gated.
        var target = GetParent();
        if (target == null) return;

        if (target is Node3D spatial) spatial.Visible = IsOpen;

        SetCollision(target, IsOpen);
    }

    /// <summary>
    /// Turn collision on or off through a subtree. CSG shapes are handled separately, because they are not
    /// a CollisionObject3D.
    /// </summary>
    private static void SetCollision(Node node, bool on)
    {
        if (node is CollisionObject3D body)
        {
            // Layer 0 collides with nothing.
            body.ProcessMode = on ? ProcessModeEnum.Inherit : ProcessModeEnum.Disabled;
            body.CollisionLayer = on ? 1u : 0u;
            body.CollisionMask = on ? 1u : 0u;
        }

        // Zero the layers and leave UseCollision alone, so that the value authored in the scene is not
        // overwritten.
        if (node is CsgShape3D csg)
        {
            csg.CollisionLayer = on ? 1u : 0u;
            csg.CollisionMask = on ? 1u : 0u;
        }

        foreach (var child in node.GetChildren()) SetCollision(child, on);
    }
}
