using System.Collections.Generic;
using Godot;

namespace Unrendered.Dream;

/// <summary>
/// Debug flood light for building a pocket. B lights the whole pocket and drops the monochrome look; B
/// again restores both.
/// </summary>
[GlobalClass]
public partial class DreamAuthorLight : Node
{
    /// <summary>Ambient energy while flooded.</summary>
    public const float FloodAmbientEnergy = 1.6f;

    /// <summary>
    /// The input action for the toggle. An action and not a raw key, so that the verifier can press it from
    /// code.
    /// </summary>
    public const string ToggleAction = "debug_author_light";

    /// <summary>
    /// The one instance that answers the key. There can be two, because PocketHost adds one and a scene may
    /// hold its own.
    /// </summary>
    private static DreamAuthorLight _owner;

    private readonly Dictionary<WorldEnvironment, float> _ambient = new();
    private readonly Dictionary<SubViewportContainer, Material> _looks = new();

    private bool _keyDown;

    /// <summary>Whether the flood is up right now.</summary>
    public bool IsFlooded { get; private set; }

    /// <summary>Whether this is the instance the key talks to.</summary>
    public bool OwnsTheKey => _owner == this;

    public override void _Process(double delta) => Poll();

    /// <summary>
    /// Claim the key if no living instance holds it. An owner can be freed without leaving the tree, so
    /// check that it is still valid.
    /// </summary>
    public override void _EnterTree()
    {
        if (_owner == null || !GodotObject.IsInstanceValid(_owner)) _owner = this;
    }

    /// <summary>
    /// Restore everything if this node goes away before the pocket does, and drop the claim.
    /// </summary>
    public override void _ExitTree()
    {
        Restore();
        if (_owner == this) _owner = null;
    }

    /// <summary>
    /// Read the key and toggle on the press edge. Public so that the verifier can drive it without waiting
    /// for a frame.
    /// </summary>
    public void Poll()
    {
        // Claim it here too: PocketHost frees its light before the scene, which would leave the key with no
        // owner.
        if (_owner == null || !GodotObject.IsInstanceValid(_owner)) _owner = this;
        if (!OwnsTheKey || !InputMap.HasAction(ToggleAction)) return;

        var down = Input.IsActionPressed(ToggleAction);
        if (down && !_keyDown) Toggle();
        _keyDown = down;
    }

    /// <summary>Flood if dark, restore if flooded.</summary>
    public void Toggle()
    {
        if (IsFlooded) Restore();
        else Flood();
    }

    /// <summary>
    /// Light every <c>WorldEnvironment</c> under this node's parent and take the look material off every
    /// container, remembering what was there.
    /// </summary>
    public void Flood()
    {
        if (IsFlooded) return;

        var root = GetParent();
        if (root == null) return;

        foreach (var node in Descendants(root))
        {
            switch (node)
            {
                case WorldEnvironment { Environment: not null } we when !_ambient.ContainsKey(we):
                    _ambient[we] = we.Environment.AmbientLightEnergy;
                    we.Environment.AmbientLightEnergy = FloodAmbientEnergy;
                    break;

                case SubViewportContainer svc when !_looks.ContainsKey(svc):
                    _looks[svc] = svc.Material;
                    svc.Material = null;
                    break;
            }
        }

        IsFlooded = true;
    }

    /// <summary>Put back exactly what was there.</summary>
    public void Restore()
    {
        foreach (var pair in _ambient)
            if (GodotObject.IsInstanceValid(pair.Key) && pair.Key.Environment != null)
                pair.Key.Environment.AmbientLightEnergy = pair.Value;

        foreach (var pair in _looks)
            if (GodotObject.IsInstanceValid(pair.Key))
                pair.Key.Material = pair.Value;

        _ambient.Clear();
        _looks.Clear();
        IsFlooded = false;
    }

    /// <summary>Every node under <paramref name="root"/>, at any depth, including itself.</summary>
    private static IEnumerable<Node> Descendants(Node root)
    {
        yield return root;

        foreach (var child in root.GetChildren())
            foreach (var descendant in Descendants(child))
                yield return descendant;
    }
}
