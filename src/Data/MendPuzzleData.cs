using Godot;

namespace Unrendered.Data;

/// <summary>
/// The jigsaw behind one blight: click the parts in the right order. It has its own file because Godot
/// resolves a C# resource script by filename.
/// </summary>
[GlobalClass]
public partial class MendPuzzleData : Resource
{
    /// <summary>What the player is being asked to put right.</summary>
    [Export(PropertyHint.MultilineText)] public string Prompt { get; set; } = "";

    /// <summary>The parts on the board, in the order they are laid out.</summary>
    [Export] public string[] Parts { get; set; } = System.Array.Empty<string>();

    /// <summary>Indices into <see cref="Parts"/>, in the order they must be clicked.</summary>
    [Export] public int[] Solution { get; set; } = System.Array.Empty<int>();

    /// <summary>Whether the order matters.</summary>
    public bool IsOrdered => Solution != null && Solution.Length > 1;

    /// <summary>
    /// Whether the puzzle can be finished: it has parts, and every step names a part that exists, with no
    /// step repeated.
    /// </summary>
    public bool IsSolvable()
    {
        if (Parts == null || Parts.Length == 0) return false;
        if (Solution == null || Solution.Length == 0) return false;

        var seen = new System.Collections.Generic.HashSet<int>();
        foreach (var step in Solution)
        {
            if (step < 0 || step >= Parts.Length) return false;
            if (!seen.Add(step)) return false;
        }

        return true;
    }
}
