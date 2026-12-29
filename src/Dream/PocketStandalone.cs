using System.Linq;
using Godot;
using Unrendered.Core;
using Unrendered.Managers;

namespace Unrendered.Dream;

/// <summary>
/// Makes running a pocket scene on its own (F6) behave like a real visit, so that verbs, creatures and the
/// exit all work.
/// </summary>
[GlobalClass]
public partial class PocketStandalone : Node
{
    /// <summary>
    /// Also grant the verbs a boss pocket would have taught, so that Float and Flare can be tried here.
    /// </summary>
    [Export] public bool GrantVerbs { get; set; } = true;

    /// <summary>
    /// Fill the bar on entry, so a session does not start part-drained from the last one.
    /// </summary>
    [Export] public bool FillResolve { get; set; } = true;

    /// <summary>Whether it decided this was a standalone run and entered.</summary>
    public bool Engaged { get; private set; }

    public override void _Ready() => CallDeferred(MethodName.Engage);

    /// <summary>
    /// Enter the pocket this scene belongs to, unless the game has already entered one. Deferred by a frame
    /// so that the rest of the scene is ready.
    /// </summary>
    public void Engage()
    {
        // This call is deferred, so the node may already have left the tree.
        if (!IsInsideTree()) return;

        var pockets = PocketManager.Instance;
        if (pockets == null) return;

        // Normal play: PocketHost entered the pocket before building this scene.
        if (PocketManager.InsideTheDream) return;

        var scene = OwningScenePath();
        if (string.IsNullOrEmpty(scene))
        {
            GD.PushWarning("[standalone] Cannot tell which scene this is, so no pocket was entered.");
            return;
        }

        var owner = pockets.Pockets.Values.FirstOrDefault(p => p.ScenePath == scene);
        if (owner == null)
        {
            // A pocket scene that no PocketData names cannot be reached in the built game.
            GD.PushWarning($"[standalone] No PocketData names '{scene}', so there is no pocket to enter. "
                + "Point one at it, or this scene is unreachable in the game.");
            return;
        }

        if (!pockets.Enter(owner.Id))
        {
            GD.PushWarning($"[standalone] '{owner.Id}' refused entry: {pockets.InspectEnter(owner.Id)}.");
            return;
        }

        Engaged = true;

        if (FillResolve && ResolveManager.Instance is { } resolve) resolve.SetTo(resolve.Max);

        // Same as Main.LearnGrantableDreamVerbs, which does not exist when the scene runs alone.
        if (GrantVerbs && WorldStateManager.Instance is { } world)
        {
            foreach (DreamVerb verb in System.Enum.GetValues<DreamVerb>())
            {
                if (verb == DreamVerb.None || PocketManager.Holds(verb)) continue;

                world.SetFlag(Flags.VerbLearned(verb), true);
            }
        }

        AttachVerbInput();

        // Gates have already read their flags by now, so re-read them after granting.
        var reopened = PocketGate.ReapplyAll(GetTree()?.Root);

        GD.Print($"[standalone] Running '{owner.Id}' as a pocket. Verbs, creatures and the exit are live "
            + $"({reopened} gate(s) re-read after the grant). "
            + "This does nothing when you cross in from the game.");
    }

    /// <summary>Whether it added its own <see cref="DreamVerbHold"/>.</summary>
    public bool VerbInputLive => GetNodeOrNull<DreamVerbHold>("VerbInput") != null;

    /// <summary>Add a <see cref="DreamVerbHold"/>, since <c>PocketHost</c> is not here to do it.</summary>
    private void AttachVerbInput()
    {
        if (VerbInputLive) return;

        AddChild(new DreamVerbHold { Name = "VerbInput" });
    }

    /// <summary>
    /// The path of the scene this node was saved into. Walks up the tree for nodes created in code, which
    /// have no owner.
    /// </summary>
    private string OwningScenePath()
    {
        if (!string.IsNullOrEmpty(Owner?.SceneFilePath)) return Owner.SceneFilePath;
        if (!string.IsNullOrEmpty(SceneFilePath)) return SceneFilePath;

        var parent = GetParent();
        while (parent != null)
        {
            if (!string.IsNullOrEmpty(parent.SceneFilePath)) return parent.SceneFilePath;
            parent = parent.GetParent();
        }

        return "";
    }
}
