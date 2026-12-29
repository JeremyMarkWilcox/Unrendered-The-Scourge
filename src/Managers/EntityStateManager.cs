using System.Collections.Generic;
using System.Linq;
using Godot;
using Unrendered.Core;
using Unrendered.Data;

namespace Unrendered.Managers;

/// <summary>
/// Owns the persistent condition of every entity instance, and decides what each state looks like.
/// Corrupted blocks the road, Severed is deformed and passable, and Purified is harmless and can be
/// harvested.
/// </summary>
public partial class EntityStateManager : Node
{
    public static EntityStateManager Instance { get; private set; }

    private readonly Dictionary<string, EntityState> _states = new();

    public override void _EnterTree() => Instance = this;

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
    }

    // ---- State -----------------------------------------------------------

    /// <summary>
    /// Seeds an instance's state the first time it is seen. Later calls are ignored, so reloading a room
    /// cannot undo progress.
    /// </summary>
    public void Register(EntityPlacement placement)
    {
        if (placement?.Entity == null || string.IsNullOrEmpty(placement.InstanceId)) return;
        if (_states.ContainsKey(placement.InstanceId)) return;

        _states[placement.InstanceId] = placement.Entity.InitialState;
    }

    public EntityState GetState(string instanceId)
    {
        if (string.IsNullOrEmpty(instanceId)) return EntityState.Corrupted;
        return _states.TryGetValue(instanceId, out var s) ? s : EntityState.Corrupted;
    }

    public bool IsKnown(string instanceId) =>
        !string.IsNullOrEmpty(instanceId) && _states.ContainsKey(instanceId);

    public void SetState(string instanceId, EntityState state)
    {
        if (string.IsNullOrEmpty(instanceId)) return;
        if (_states.TryGetValue(instanceId, out var existing) && existing == state) return;

        _states[instanceId] = state;
        EventBus.Instance?.EmitEntityStateChanged(instanceId, state);
    }

    /// <summary>
    /// Cut the anchor. Returns whether anything was cut. Refuses a body that is already down, which would
    /// otherwise come back.
    /// </summary>
    public bool Sever(string instanceId)
    {
        if (GetState(instanceId) == EntityState.Purified) return false;

        SetState(instanceId, EntityState.Severed);
        return true;
    }

    /// <summary>Complete the exorcism.</summary>
    public void Purify(string instanceId) => SetState(instanceId, EntityState.Purified);

    /// <summary>Every instance the player has met, for the debug panel and the save file.</summary>
    public IReadOnlyDictionary<string, EntityState> All => _states;

    // ---- Presentation ----------------------------------------------------

    /// <summary>Resolve what a given entity looks like and offers.</summary>
    public EntityPresentation Resolve(EntityData data, string instanceId)
    {
        if (data == null) return new EntityPresentation { Visible = false };

        return ResolveWaking(data, GetState(instanceId));
    }

    private static EntityPresentation ResolveWaking(EntityData data, EntityState state) => state switch
    {
        // The mutated host, blocking the road.
        EntityState.Corrupted => new EntityPresentation
        {
            Texture = data.CorruptedTexture,
            Label = data.NameFor(EntityState.Corrupted),
            Modulate = Colors.White,
            BlocksPath = data.BlocksPath,
            Interactable = true,
            Verb = "Approach",
            InteractText = "It will not die by hands. Whatever holds it is not here.",
            PlaceholderColor = new Color("#7a3b2e"),
            PlaceholderSize = new Vector2(320, 240),
            PlaceholderJagged = true,
        },

        // Deformed. The anchor is cut.
        EntityState.Severed => new EntityPresentation
        {
            Texture = data.SeveredTexture ?? data.CorruptedTexture,
            Label = data.NameFor(EntityState.Severed),
            Modulate = new Color(0.62f, 0.60f, 0.66f),
            BlocksPath = false,
            Interactable = true,
            Verb = "Observe",
            InteractText = "It drags itself in circles, hollowed out. Something left in a hurry.",
            PlaceholderColor = new Color("#4e4048"),
            PlaceholderSize = new Vector2(280, 190),
            PlaceholderJagged = true,
        },

        // What it was before it was possessed.
        _ => new EntityPresentation
        {
            Texture = data.PurifiedTexture,
            Label = data.NameFor(EntityState.Purified),
            Modulate = Colors.White,
            BlocksPath = false,
            Interactable = !string.IsNullOrEmpty(data.HarvestItemId),
            Verb = string.IsNullOrEmpty(data.HarvestItemId) ? "Observe" : "Harvest",
            InteractText = "It regards you without fear, and goes back to foraging.",
            PlaceholderColor = new Color("#8a6b45"),
            PlaceholderSize = new Vector2(150, 110),
            PlaceholderJagged = false,
        },
    };

    // ---- Persistence -----------------------------------------------------

    public Dictionary<string, int> ExportStates() =>
        _states.ToDictionary(kv => kv.Key, kv => (int)kv.Value);

    public void ImportStates(Dictionary<string, int> states)
    {
        _states.Clear();
        if (states == null) return;

        foreach (var kv in states)
        {
            _states[kv.Key] = (EntityState)kv.Value;
            EventBus.Instance?.EmitEntityStateChanged(kv.Key, (EntityState)kv.Value);
        }
    }

    public void ResetAll() => _states.Clear();
}
