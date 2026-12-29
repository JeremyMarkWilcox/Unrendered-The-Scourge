using System.Collections.Generic;
using System.Linq;
using Godot;
using Unrendered.Core;

namespace Unrendered.Managers;

/// <summary>
/// Tracks which Dream verbs are held and what they cost. The movement and light effects live in the Dream
/// scripts.
/// </summary>
public static class DreamVerbs
{
    private static readonly HashSet<DreamVerb> Held = new();

    /// <summary>Which verbs are being held right now.</summary>
    public static IReadOnlyCollection<DreamVerb> HeldVerbs => Held;

    /// <summary>Whether that verb is being held this instant.</summary>
    public static bool IsHolding(DreamVerb verb) => Held.Contains(verb);

    /// <summary>
    /// Start spending on a verb. Returns whether the hold began. Refuses outside a pocket, for a verb not
    /// yet learned, and on an empty bar.
    /// </summary>
    public static bool BeginHold(DreamVerb verb)
    {
        if (verb == DreamVerb.None) return false;
        if (!PocketManager.InsideTheDream) return false;
        if (!PocketManager.Holds(verb)) return false;
        if (ResolveManager.Instance is null or { IsEmpty: true }) return false;

        return Held.Add(verb);
    }

    /// <summary>Stop spending on a verb.</summary>
    public static bool EndHold(DreamVerb verb) => Held.Remove(verb);

    /// <summary>Resolve per second for everything currently held. Costs are added together.</summary>
    public static float RatePerSecond() =>
        Held.Sum(verb => verb switch
        {
            DreamVerb.Suppress => GameConfig.SuppressDrainPerSecond,
            DreamVerb.Float => GameConfig.FloatDrainPerSecond,
            DreamVerb.Flare => GameConfig.FlareDrainPerSecond,
            _ => 0f,
        });

    /// <summary>
    /// Drop every hold. Called whenever a pocket ends, so that a held verb cannot keep draining in the
    /// Waking world.
    /// </summary>
    public static void ReleaseAll() => Held.Clear();
}
