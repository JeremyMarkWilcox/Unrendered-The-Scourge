using System.Collections.Generic;
using Godot;
using Unrendered.Core;
using Unrendered.Data;

namespace Unrendered.Managers;

/// <summary>
/// The wound ledger and the damage resolver: how much a hit is worth, and how much each body has taken. No
/// turns and no UI.
/// </summary>
public partial class CombatManager : Node
{
    public static CombatManager Instance { get; private set; }

    /// <summary>Accumulated damage per entity instance id. Absent means unwounded.</summary>
    private readonly Dictionary<string, int> _wounds = new();

    public override void _EnterTree() => Instance = this;

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
    }

    // ---- What a hit is worth ---------------------------------------------

    /// <summary>
    /// Damage after the target's type multiplier: double when vulnerable, half when resistant, otherwise
    /// unchanged.
    /// </summary>
    public static int DamageAgainst(DamageType incoming, EntityData target, int potency)
    {
        if (potency <= 0 || incoming == DamageType.None || target == null) return 0;

        var scale = 1f;
        if (incoming == target.VulnerableTo) scale = GameConfig.VulnerableMultiplier;
        else if (incoming == target.ResistantTo) scale = GameConfig.ResistantMultiplier;

        // Floor of 1, so that a halved weak hit still counts.
        return Mathf.Max(1, Mathf.RoundToInt(potency * scale));
    }

    // ---- The ledger ------------------------------------------------------

    /// <summary>Damage standing against a body. Zero for anything never fought.</summary>
    public int WoundsOn(string instanceId) =>
        string.IsNullOrEmpty(instanceId) ? 0 : _wounds.GetValueOrDefault(instanceId, 0);

    /// <summary>Apply a typed hit and return the damage dealt, after the multiplier.</summary>
    public int Wound(string instanceId, EntityData data, DamageType incoming, int potency)
    {
        if (string.IsNullOrEmpty(instanceId) || data == null) return 0;

        var dealt = DamageAgainst(incoming, data, potency);
        if (dealt <= 0) return 0;

        // Clamped at durability, so the condition ladder never depends on how hard the last hit was.
        _wounds[instanceId] = Mathf.Min(WoundsOn(instanceId) + dealt, Mathf.Max(0, data.Durability));
        return dealt;
    }

    /// <summary>Durability remaining.</summary>
    public int RemainingDurability(string instanceId, EntityData data) =>
        data == null ? 0 : Mathf.Max(0, data.Durability - WoundsOn(instanceId));

    /// <summary>Whether the body has taken everything it can take.</summary>
    public bool IsSpent(string instanceId, EntityData data) =>
        data != null && data.Durability > 0 && WoundsOn(instanceId) >= data.Durability;

    /// <summary>Close part of a wound and return how much actually closed.</summary>
    public int Mend(string instanceId, int amount)
    {
        if (string.IsNullOrEmpty(instanceId) || amount <= 0) return 0;

        var standing = WoundsOn(instanceId);
        if (standing <= 0) return 0;

        var closed = Mathf.Min(amount, standing);
        var left = standing - closed;

        if (left > 0) _wounds[instanceId] = left;
        else _wounds.Remove(instanceId);

        return closed;
    }

    /// <summary>
    /// Wipe the ledger for one body. Callers should normally use <see cref="SettleEngagement"/>.
    /// </summary>
    public void CloseWounds(string instanceId)
    {
        if (!string.IsNullOrEmpty(instanceId)) _wounds.Remove(instanceId);
    }

    /// <summary>
    /// End-of-fight bookkeeping. A corrupted body's wounds close. A severed body's wounds stay open, so it
    /// can be finished over several visits.
    /// </summary>
    public void SettleEngagement(string instanceId)
    {
        if (string.IsNullOrEmpty(instanceId)) return;
        if (EntityStateManager.Instance?.GetState(instanceId) == EntityState.Severed) return;

        CloseWounds(instanceId);
    }

    // ---- The condition ladder --------------------------------------------

    /// <summary>The condition band for a body, derived from the durability it has left.</summary>
    public Condition ConditionOf(string instanceId, EntityData data)
    {
        if (data == null || data.Durability <= 0) return Condition.Unmarked;

        // Stated outright, so that an untouched body reads Unmarked even if the thresholds change.
        var wounds = WoundsOn(instanceId);
        if (wounds <= 0) return Condition.Unmarked;

        var left = (float)RemainingDurability(instanceId, data) / data.Durability;

        if (left <= GameConfig.CollapsingBelow) return Condition.Collapsing;
        if (left <= GameConfig.FalteringBelow) return Condition.Faltering;
        if (left <= GameConfig.BleedingBelow) return Condition.Bleeding;
        return Condition.Unmarked;
    }

    /// <summary>The shared vocabulary, used by any creature that does not override it.</summary>
    private static readonly string[] DefaultWords =
    {
        "unmarked", "bleeding", "faltering", "collapsing",
    };

    /// <summary>
    /// The word for a body's condition. Falls back to the shared vocabulary when
    /// <see cref="EntityData.ConditionWords"/> is empty or the wrong length.
    /// </summary>
    public string DescribeCondition(string instanceId, EntityData data)
    {
        var band = (int)ConditionOf(instanceId, data);
        var authored = data?.ConditionWords;

        if (authored != null && authored.Count == DefaultWords.Length
            && !string.IsNullOrWhiteSpace(authored[band]))
            return authored[band];

        return DefaultWords[band];
    }

    // ---- Persistence -----------------------------------------------------

    /// <summary>A plain dictionary, matching every other manager's export.</summary>
    public Dictionary<string, int> ExportWounds() => new(_wounds);

    public void ImportWounds(Dictionary<string, int> wounds)
    {
        _wounds.Clear();
        if (wounds == null) return;

        foreach (var kv in wounds)
        {
            // Zero and negative entries are dropped rather than stored.
            if (!string.IsNullOrEmpty(kv.Key) && kv.Value > 0) _wounds[kv.Key] = kv.Value;
        }
    }

    /// <summary>For a new game, and for the verifier.</summary>
    public void ResetAll() => _wounds.Clear();
}
