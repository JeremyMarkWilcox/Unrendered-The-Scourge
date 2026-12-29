using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Unrendered.Dream;

/// <summary>
/// The invisible box a pocket is played inside. Builds four walls and a ceiling out of collision from one
/// size.
/// </summary>
[GlobalClass]
public partial class PocketBounds : Node3D
{
    /// <summary>The clear volume in metres: width, height, depth.</summary>
    [Export] public Vector3 Size { get; set; } = new(40.0f, 12.0f, 40.0f);

    /// <summary>How thick each slab is.</summary>
    [Export(PropertyHint.Range, "0.1,10,0.1")]
    public float Thickness { get; set; } = 2.0f;

    /// <summary>
    /// The ceiling that stops Float. On by default, because a pocket without one can be escaped.
    /// </summary>
    [Export] public bool BuildCap { get; set; } = true;

    /// <summary>
    /// A floor slab under everything. Off by default, because pockets have their own visible floor.
    /// </summary>
    [Export] public bool BuildFloor { get; set; }

    /// <summary>Draw the walls as unshaded grey, so that the boundary can be seen.</summary>
    [Export] public bool BorderShell { get; set; }

    /// <summary>How bright the shell reads, 0 to 1. Tune it live with <c>G</c> and <c>H</c>.</summary>
    [Export(PropertyHint.Range, "0,1,0.01")]
    public float BorderValue { get; set; } = 0.30f;

    private StaticBody3D _body;

    /// <summary>The body the shapes hang off, or null before <c>_Ready</c>.</summary>
    public StaticBody3D Body => _body;

    /// <summary>How many slabs exist.</summary>
    public int ShapeCount => _body?.GetChildCount() ?? 0;

    public override void _Ready() => Rebuild();

    /// <summary>
    /// Clear the old box and build a new one from the current fields. Clearing first stops a rebuild from
    /// stacking a second set of walls.
    /// </summary>
    public void Rebuild()
    {
        if (_body == null)
        {
            _body = new StaticBody3D { Name = "Bounds" };
            AddChild(_body);
        }

        foreach (var child in _body.GetChildren())
        {
            _body.RemoveChild(child);
            child.QueueFree();
        }

        var half = Size * 0.5f;
        var t = Mathf.Max(Thickness, 0.01f);
        var mid = half.Y;

        // Walls run past the cap and the floor, so there is no gap at the corners.
        var wallHeight = Size.Y + t * 2.0f;

        Slab("WallEast", new Vector3(half.X + t * 0.5f, mid, 0.0f), new Vector3(t, wallHeight, Size.Z + t * 2.0f));
        Slab("WallWest", new Vector3(-half.X - t * 0.5f, mid, 0.0f), new Vector3(t, wallHeight, Size.Z + t * 2.0f));
        Slab("WallNorth", new Vector3(0.0f, mid, -half.Z - t * 0.5f), new Vector3(Size.X + t * 2.0f, wallHeight, t));
        Slab("WallSouth", new Vector3(0.0f, mid, half.Z + t * 0.5f), new Vector3(Size.X + t * 2.0f, wallHeight, t));

        if (BuildCap)
            Slab("Cap", new Vector3(0.0f, Size.Y + t * 0.5f, 0.0f),
                new Vector3(Size.X + t * 2.0f, t, Size.Z + t * 2.0f));

        if (BuildFloor)
            Slab("Floor", new Vector3(0.0f, -t * 0.5f, 0.0f),
                new Vector3(Size.X + t * 2.0f, t, Size.Z + t * 2.0f));
    }

    /// <summary>Whether a point in this node's local space is inside the clear volume.</summary>
    public bool Contains(Vector3 local) =>
        Mathf.Abs(local.X) <= Size.X * 0.5f
        && Mathf.Abs(local.Z) <= Size.Z * 0.5f
        && local.Y >= 0.0f && local.Y <= Size.Y;

    /// <summary>
    /// Whether a point in this node's local space is inside one of the slabs. Computed here because a
    /// headless run has no physics step.
    /// </summary>
    public bool Blocks(Vector3 local)
    {
        foreach (var slab in Slabs())
        {
            var d = local - slab.Position;
            var h = ((BoxShape3D)slab.Shape).Size * 0.5f;
            if (Mathf.Abs(d.X) <= h.X && Mathf.Abs(d.Y) <= h.Y && Mathf.Abs(d.Z) <= h.Z) return true;
        }

        return false;
    }

    /// <summary>The drawn faces of the border, if it is drawn at all.</summary>
    public IEnumerable<MeshInstance3D> ShellFaces =>
        Slabs().Select(s => s.GetNodeOrNull<MeshInstance3D>("Shell")).Where(m => m != null);

    /// <summary>The collision slabs.</summary>
    public IEnumerable<CollisionShape3D> Slabs()
    {
        if (_body == null) yield break;

        foreach (var child in _body.GetChildren())
            if (child is CollisionShape3D { Shape: BoxShape3D } shape)
                yield return shape;
    }

    private void Slab(string name, Vector3 at, Vector3 size)
    {
        var shape = new CollisionShape3D
        {
            Name = name,
            Position = at,
            Shape = new BoxShape3D { Size = size },
        };

        _body.AddChild(shape);

        if (BorderShell) shape.AddChild(Shell(size));
    }

    /// <summary>
    /// The drawn face of a slab. A child of its shape, so it shares the same transform and lifetime.
    /// Culling is off because the wall is seen from inside.
    /// </summary>
    private MeshInstance3D Shell(Vector3 size)
    {
        var value = Mathf.Clamp(BorderValue, 0.0f, 1.0f);

        return new MeshInstance3D
        {
            Name = "Shell",
            Mesh = new BoxMesh { Size = size },
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                AlbedoColor = new Color(value, value, value),
            },
        };
    }
}
