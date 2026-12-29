using System.Collections.Generic;
using Godot;
using Unrendered.Core;
using Unrendered.Managers;

namespace Unrendered.Dream;

/// <summary>
/// Turns the three Dream verb keys into <see cref="DreamVerbs"/> holds. Add one anywhere in a pocket scene.
/// </summary>
[GlobalClass]
public partial class DreamVerbHold : Node
{
    /// <summary>The input action behind each verb.</summary>
    public static readonly IReadOnlyDictionary<DreamVerb, string> Actions = new Dictionary<DreamVerb, string>
    {
        [DreamVerb.Suppress] = "dream_suppress",
        [DreamVerb.Float] = "dream_float",
        [DreamVerb.Flare] = "dream_flare",
    };

    private bool _warned;

    public override void _Process(double delta) => Poll();

    /// <summary>
    /// Read the three actions and start or end the matching holds. A refused hold is retried on the next
    /// frame, because an empty bar can refill.
    /// </summary>
    public void Poll()
    {
        foreach (var pair in Actions)
        {
            if (!InputMap.HasAction(pair.Value)) continue;

            var down = Input.IsActionPressed(pair.Value);
            var holding = DreamVerbs.IsHolding(pair.Key);

            if (down && !holding)
            {
                if (!DreamVerbs.BeginHold(pair.Key)) WarnIfNowhere();
            }
            else if (!down && holding)
            {
                DreamVerbs.EndHold(pair.Key);
            }
        }
    }

    /// <summary>Release anything still held if this node goes away before the pocket does.</summary>
    public override void _ExitTree()
    {
        foreach (var verb in Actions.Keys) DreamVerbs.EndHold(verb);
    }

    /// <summary>
    /// Warn once when a verb is pressed outside a pocket, which happens when a pocket scene is run on its
    /// own.
    /// </summary>
    private void WarnIfNowhere()
    {
        if (_warned || PocketManager.InsideTheDream) return;

        _warned = true;
        GD.PushWarning(
            "[DreamVerbHold] A Dream verb was pressed while not inside a pocket, so it does nothing. "
            + "Running a pocket scene on its own does not put you inside one — launch the game and cross in.");
    }
}
