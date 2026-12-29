using System.Collections.Generic;
using System.Linq;
using Godot;
using Unrendered.Core;
using Unrendered.Data;

namespace Unrendered.Managers;

/// <summary>
/// Runs a fight: whose turn it is, what each action costs and how the fight ends. All damage numbers come
/// from <see cref="CombatManager"/>.
/// </summary>
public partial class EncounterManager : Node
{
    public static EncounterManager Instance { get; private set; }

    /// <summary>Traps on each creature's rig sites, keyed by instance id, in the order they fire.</summary>
    private readonly Dictionary<string, List<string>> _rigs = new();

    /// <summary>The live fight, or "" when there is none.</summary>
    private string _opponentId = "";

    private bool _playersTurn = true;
    private int _turn;
    private int _salvesUsed;

    public override void _EnterTree() => Instance = this;

    public override void _Ready()
    {
        var bus = EventBus.Instance;
        if (bus == null) return;

        bus.VitalityDepleted += OnCollapsed;
        bus.RoomEntered += OnRoomEntered;
    }

    public override void _ExitTree()
    {
        var bus = EventBus.Instance;
        if (bus != null)
        {
            bus.VitalityDepleted -= OnCollapsed;
            bus.RoomEntered -= OnRoomEntered;
        }

        if (Instance == this) Instance = null;
    }

    /// <summary>A fight ends when the player leaves the screen it was on.</summary>
    private void OnRoomEntered(string roomId)
    {
        if (!InFight) return;
        EndFight(_opponentId, "");
    }

    /// <summary>
    /// Vitality hit zero mid-fight. Handled by signal, because the respawn refills the bar before the turn
    /// code could check it.
    /// </summary>
    private void OnCollapsed()
    {
        if (!InFight) return;
        EndFight(_opponentId, "");
    }

    // ---- Readouts --------------------------------------------------------

    /// <summary>Whether a fight is running.</summary>
    public bool InFight => !string.IsNullOrEmpty(_opponentId);

    /// <summary>The placement being fought, or "".</summary>
    public string OpponentId => _opponentId;

    /// <summary>Whether it is the player's move. Always true outside a fight.</summary>
    public bool PlayersTurn => _playersTurn;

    /// <summary>Player turns taken this fight, counted from 1 on the first action.</summary>
    public int TurnNumber => _turn;

    /// <summary>Salves spent this fight, against <see cref="GameConfig.SalveSlotsPerFight"/>.</summary>
    public int SalvesUsed => _salvesUsed;

    /// <summary>Traps rigged against a creature. Empty for one never rigged against.</summary>
    public IReadOnlyList<string> RiggedAgainst(string instanceId) =>
        !string.IsNullOrEmpty(instanceId) && _rigs.TryGetValue(instanceId, out var rig)
            ? rig
            : System.Array.Empty<string>();

    // ---- Rigging ---------------------------------------------------------

    /// <summary>Why <see cref="Rig"/> would refuse.</summary>
    public RigBlock InspectRig(string instanceId, string itemId)
    {
        // Rigging is refused during any fight, not only one against this creature.
        if (InFight) return RigBlock.InFight;

        var inv = InventoryCraftingManager.Instance;
        if (inv == null || string.IsNullOrEmpty(instanceId)) return RigBlock.NoSuchItem;

        var item = inv.GetItem(itemId);
        if (item == null) return RigBlock.NoSuchItem;
        if (!inv.Has(itemId)) return RigBlock.NotHeld;
        if (item.Category != ItemCategory.Trap) return RigBlock.NotATrap;

        var rig = RiggedAgainst(instanceId);
        if (rig.Contains(itemId)) return RigBlock.AlreadyRigged;
        if (rig.Count >= GameConfig.RigSlotsPerFight) return RigBlock.SlotsFull;

        return RigBlock.None;
    }

    /// <summary>Whether rigging this here would work.</summary>
    public bool CanRig(string instanceId, string itemId) =>
        InspectRig(instanceId, itemId) == RigBlock.None;

    /// <summary>
    /// Put a trap on one of a creature's sites. Free, and only before a fight. Traps are permanent, so
    /// nothing is consumed.
    /// </summary>
    public bool Rig(string instanceId, string itemId)
    {
        switch (InspectRig(instanceId, itemId))
        {
            case RigBlock.NoSuchItem:
            case RigBlock.NotHeld:
                return false;
            case RigBlock.InFight:
                EventBus.Instance?.EmitNotify("No time to set anything now.");
                return false;
            case RigBlock.NotATrap:
                EventBus.Instance?.EmitNotify("Not something you can set as a trap.");
                return false;
            case RigBlock.AlreadyRigged:
                EventBus.Instance?.EmitNotify("That one is already set.");
                return false;
            case RigBlock.SlotsFull:
                EventBus.Instance?.EmitNotify(
                    $"Nowhere left to set it — {GameConfig.RigSlotsPerFight} at a time.");
                return false;
        }

        if (!_rigs.TryGetValue(instanceId, out var rig))
        {
            rig = new List<string>();
            _rigs[instanceId] = rig;
        }

        rig.Add(itemId);
        EventBus.Instance?.EmitNotify($"Set: {InventoryCraftingManager.Instance?.DisplayNameOf(itemId)}");
        return true;
    }

    /// <summary>Take a trap back off a site. Free, and refused mid-fight like <see cref="Rig"/>.</summary>
    public bool Unrig(string instanceId, string itemId)
    {
        if (InFight) return false;

        if (!_rigs.TryGetValue(instanceId, out var rig) || !rig.Remove(itemId)) return false;
        if (rig.Count == 0) _rigs.Remove(instanceId);

        return true;
    }

    // ---- Starting a fight ------------------------------------------------

    /// <summary>Why <see cref="Engage"/> would refuse.</summary>
    public EngageBlock InspectEngage(string instanceId)
    {
        if (InFight) return EngageBlock.AlreadyFighting;

        var placement = NavigationManager.Instance?.FindPlacement(instanceId);
        if (placement?.Entity == null) return EngageBlock.NoSuchCreature;

        var state = EntityStateManager.Instance?.GetState(instanceId) ?? EntityState.Corrupted;
        if (state == EntityState.Purified) return EngageBlock.NotHostile;

        var combat = CombatManager.Instance;
        if (combat != null && combat.IsSpent(instanceId, placement.Entity)) return EngageBlock.Spent;

        return EngageBlock.None;
    }

    /// <summary>Whether a fight could start here.</summary>
    public bool CanEngage(string instanceId) => InspectEngage(instanceId) == EngageBlock.None;

    /// <summary>
    /// The confirm text: what the creature is weak to and what it deals. Never shows a number.
    /// </summary>
    public string DescribeOpponent(string instanceId)
    {
        var placement = NavigationManager.Instance?.FindPlacement(instanceId);
        var data = placement?.Entity;
        if (data == null) return "";

        var state = EntityStateManager.Instance?.GetState(instanceId) ?? EntityState.Corrupted;
        var name = data.NameFor(state);
        var condition = CombatManager.Instance?.DescribeCondition(instanceId, data) ?? "unmarked";

        var parts = new List<string> { $"{name} — {condition}." };

        if (data.VulnerableTo != DamageType.None)
            parts.Add($"It flinches from {Words(data.VulnerableTo)}.");
        if (data.ResistantTo != DamageType.None)
            parts.Add($"It barely notices {Words(data.ResistantTo)}.");
        if (data.Deals != DamageType.None)
            parts.Add($"It comes at you with {Words(data.Deals)}.");

        // The tether goes last, because it changes what winning means.
        parts.Add(state == EntityState.Severed
            ? "Whatever was holding on has let go — what you do to it stays done."
            : "Something still has hold of it. Finish this in one sitting or not at all.");

        return string.Join(" ", parts);
    }

    /// <summary>Player-facing words for a damage type.</summary>
    public static string Words(DamageType type) => type switch
    {
        DamageType.Edge => "edges",
        DamageType.Blunt => "weight",
        DamageType.Fire => "fire",
        DamageType.Caustic => "her caustics",
        _ => "nothing in particular",
    };

    /// <summary>Start the fight. Traps that trigger themselves fire before turn 1, in rig order.</summary>
    public bool Engage(string instanceId)
    {
        switch (InspectEngage(instanceId))
        {
            case EngageBlock.NoSuchCreature:
                return false;
            case EngageBlock.AlreadyFighting:
                EventBus.Instance?.EmitNotify("One thing at a time.");
                return false;
            case EngageBlock.NotHostile:
                return false;
            case EngageBlock.Spent:
                // The body is already spent, so finish it instead of refusing.
                return Finish(instanceId);
        }

        _opponentId = instanceId;
        _playersTurn = true;
        _turn = 0;
        _salvesUsed = 0;

        var placement = NavigationManager.Instance?.FindPlacement(instanceId);
        EventBus.Instance?.EmitNotify($"You commit. {DescribeOpponent(instanceId)}");
        EventBus.Instance?.EmitFightStarted(instanceId);

        // Fire the self-triggering traps.
        foreach (var trapId in RiggedAgainst(instanceId).ToList())
        {
            var trap = InventoryCraftingManager.Instance?.GetItem(trapId);
            if (trap == null || !trap.TriggersItself) continue;

            SpringTrap(instanceId, placement?.Entity, trap);
            if (!InFight) return true;  // it died on the opening
        }

        return true;
    }

    // ---- The four verbs, each ending the turn -----------------------------

    /// <summary>Attack with the worn weapon, or bare-handed.</summary>
    public bool Strike()
    {
        if (!InFight || !_playersTurn) return false;

        var placement = NavigationManager.Instance?.FindPlacement(_opponentId);
        var data = placement?.Entity;
        var combat = CombatManager.Instance;
        if (data == null || combat == null) return false;

        var weapon = InventoryCraftingManager.Instance?.EquippedWeapon;
        var type = weapon?.Deals ?? GameConfig.BareHandedType;
        var potency = weapon != null && weapon.Potency > 0 ? weapon.Potency : GameConfig.BareHandedPotency;

        var dealt = combat.Wound(_opponentId, data, type, potency);
        var with = weapon != null ? InventoryCraftingManager.Instance.DisplayNameOf(weapon.Id) : "Bare hands";

        EventBus.Instance?.EmitNotify(dealt > 0
            ? $"{with}. It is {combat.DescribeCondition(_opponentId, data)}."
            : $"{with}, and it does not touch it.");

        if (ResolveIfSpent(placement.InstanceId, data)) return true;

        EndPlayerTurn();
        return true;
    }

    /// <summary>Set off a trap that does not trigger itself, such as oil or powder.</summary>
    public bool Trigger(string itemId)
    {
        if (!InFight || !_playersTurn) return false;
        if (!RiggedAgainst(_opponentId).Contains(itemId)) return false;

        var trap = InventoryCraftingManager.Instance?.GetItem(itemId);
        if (trap == null) return false;

        if (trap.TriggersItself)
        {
            // Already fired when the fight started.
            EventBus.Instance?.EmitNotify("That one has already done its work.");
            return false;
        }

        var placement = NavigationManager.Instance?.FindPlacement(_opponentId);
        SpringTrap(_opponentId, placement?.Entity, trap);

        if (!InFight) return true;

        EndPlayerTurn();
        return true;
    }

    /// <summary>
    /// Use a salve mid-fight, up to <see cref="GameConfig.SalveSlotsPerFight"/> per fight.
    /// </summary>
    public bool Treat(string itemId)
    {
        if (!InFight || !_playersTurn) return false;

        var inv = InventoryCraftingManager.Instance;
        if (inv == null) return false;

        if (_salvesUsed >= GameConfig.SalveSlotsPerFight)
        {
            EventBus.Instance?.EmitNotify(
                $"No hands for another — {GameConfig.SalveSlotsPerFight} to a fight.");
            return false;
        }

        // Goes through UseItem, so a salve is refused here for the same reasons as in the satchel.
        if (!inv.UseItem(itemId, asFightTurn: true)) return false;

        _salvesUsed++;
        EndPlayerTurn();
        return true;
    }

    /// <summary>Leave the fight. Always works, and costs one parting blow, which can kill.</summary>
    public bool Flee()
    {
        if (!InFight) return false;

        var instanceId = _opponentId;
        var placement = NavigationManager.Instance?.FindPlacement(instanceId);

        EventBus.Instance?.EmitNotify("You break off.");
        CreatureStrike(placement?.Entity, parting: true);

        // The parting blow may have ended the fight already.
        if (!InFight) return true;

        EndFight(instanceId, "You are out of its reach.");
        return true;
    }

    // ---- Turn machinery --------------------------------------------------

    /// <summary>Hand the turn over, let the creature act, and hand it back.</summary>
    private void EndPlayerTurn()
    {
        if (!InFight) return;

        _turn++;
        _playersTurn = false;

        var placement = NavigationManager.Instance?.FindPlacement(_opponentId);
        var aura = ActiveAura(_opponentId, placement?.Entity);

        // The aura charges for the player's turn. If that empties the bar, the player is already at a camp
        // and the fight has ended, so check InFight and not the bar.
        if (aura > 0f)
        {
            ResolveManager.Instance?.SpendForTurn(aura * (ResolveManager.Instance?.Max ?? GameConfig.ResolveMax));
            if (!InFight) return;
        }

        // The creature's turn: it regenerates, then it strikes.
        Regenerate(_opponentId, placement?.Entity, aura);
        CreatureStrike(placement?.Entity, parting: false);

        // Its blow may have ended the fight. Check InFight, because the bar has already been refilled by
        // now.
        if (!InFight) return;

        _playersTurn = true;
    }

    /// <summary>The creature's attack. A matching coat halves it, and it always does at least 1.</summary>
    private void CreatureStrike(EntityData data, bool parting)
    {
        if (data == null || data.Deals == DamageType.None || data.Damage <= 0) return;

        var armour = InventoryCraftingManager.Instance?.EquippedArmour;
        var warded = armour != null && armour.WardsAgainst == data.Deals;

        var amount = warded
            ? Mathf.Max(1, Mathf.RoundToInt(data.Damage * GameConfig.WardMultiplier))
            : data.Damage;

        VitalityManager.Instance?.Damage(amount);

        var lead = parting ? "As you turn, it" : "It";
        EventBus.Instance?.EmitNotify(warded
            ? $"{lead} strikes, and the {InventoryCraftingManager.Instance?.DisplayNameOf(armour.Id)} takes most of it."
            : $"{lead} strikes home.");
    }

    /// <summary>
    /// How strongly this body's aura is working, or 0 for none. Only bosses have one, and it stops once
    /// they are severed.
    /// </summary>
    private static float ActiveAura(string instanceId, EntityData data)
    {
        if (data == null || data.CorruptionAura <= 0f) return 0f;

        var state = EntityStateManager.Instance?.GetState(instanceId) ?? EntityState.Corrupted;
        return state == EntityState.Corrupted ? data.CorruptionAura : 0f;
    }

    /// <summary>An anchored body closes part of its wound once per creature turn.</summary>
    private static void Regenerate(string instanceId, EntityData data, float aura)
    {
        if (aura <= 0f || data == null) return;

        var combat = CombatManager.Instance;
        if (combat == null) return;

        var closed = combat.Mend(instanceId,
            Mathf.Max(1, Mathf.RoundToInt(data.Durability * GameConfig.AnchoredRegenFraction)));

        if (closed > 0)
            EventBus.Instance?.EmitNotify("The aura pulses, and the wound you opened knits shut.");
    }

    /// <summary>One trap going off. The trap stays on its site, because traps are permanent.</summary>
    private void SpringTrap(string instanceId, EntityData data, ItemData trap)
    {
        var combat = CombatManager.Instance;
        var inv = InventoryCraftingManager.Instance;
        if (data == null || combat == null || trap == null) return;

        var dealt = combat.Wound(instanceId, data, trap.Deals, trap.Potency);
        var name = inv?.DisplayNameOf(trap.Id) ?? trap.Id;

        EventBus.Instance?.EmitNotify(dealt > 0
            ? $"{name} — it is {combat.DescribeCondition(instanceId, data)}."
            : $"{name}, and it walks through it.");

        ResolveIfSpent(instanceId, data);
    }

    /// <summary>End the fight if the body has no durability left.</summary>
    private bool ResolveIfSpent(string instanceId, EntityData data)
    {
        if (CombatManager.Instance?.IsSpent(instanceId, data) != true) return false;

        Finish(instanceId);
        return true;
    }

    /// <summary>
    /// The body goes down. Sets <see cref="Flags.Freed"/> if there was a person in there, otherwise
    /// <see cref="Flags.Defeated"/>.
    /// </summary>
    private bool Finish(string instanceId)
    {
        var entities = EntityStateManager.Instance;
        var placement = NavigationManager.Instance?.FindPlacement(instanceId);
        var data = placement?.Entity;
        if (entities == null || data == null) return false;

        // A purified name means there was a person. Whether it was severed does not matter here.
        var wasPerson = !string.IsNullOrEmpty(data.PurifiedName);

        var flag = wasPerson ? Flags.Freed(instanceId) : Flags.Defeated(instanceId);
        var line = wasPerson
            ? "The thing riding it lets go and goes out through the roof. What is left is a person, "
              + "coming round, with no idea how long they have been standing there."
            : "It stops. Nothing leaves it — there was never anyone in there to leave.";

        WorldStateManager.Instance?.SetFlag(flag);
        entities.Purify(instanceId);

        EndFight(instanceId, line);

        // The screen may have just become finished.
        MendManager.Reevaluate(NavigationManager.Instance?.CurrentRoom, announce: true);
        return true;
    }

    /// <summary>Let go of the fight, whatever ended it.</summary>
    private void EndFight(string instanceId, string line)
    {
        _opponentId = "";
        _playersTurn = true;
        _turn = 0;
        _salvesUsed = 0;

        CombatManager.Instance?.SettleEngagement(instanceId);

        if (!string.IsNullOrEmpty(line)) EventBus.Instance?.EmitNotify(line);
        EventBus.Instance?.EmitFightEnded(instanceId);
    }

    // ---- Persistence -----------------------------------------------------

    /// <summary>
    /// Rigged traps as <c>"instanceId|itemId"</c> strings, in rig order. A running fight is not saved.
    /// </summary>
    public List<string> ExportRigs()
    {
        var flat = new List<string>();
        foreach (var kv in _rigs)
            foreach (var itemId in kv.Value)
                flat.Add($"{kv.Key}|{itemId}");

        return flat;
    }

    /// <summary>Restore the rigged traps, silently.</summary>
    public void ImportRigs(List<string> flat)
    {
        _rigs.Clear();
        if (flat == null) return;

        foreach (var entry in flat)
        {
            if (string.IsNullOrEmpty(entry)) continue;

            var split = entry.IndexOf('|');
            if (split <= 0 || split >= entry.Length - 1) continue;

            var instanceId = entry.Substring(0, split);
            var itemId = entry.Substring(split + 1);

            if (!_rigs.TryGetValue(instanceId, out var rig))
            {
                rig = new List<string>();
                _rigs[instanceId] = rig;
            }

            // Re-apply the cap, in case the save was written with a higher one.
            if (rig.Count < GameConfig.RigSlotsPerFight && !rig.Contains(itemId)) rig.Add(itemId);
        }
    }

    /// <summary>For a new game, and for the verifier.</summary>
    public void ResetAll()
    {
        _rigs.Clear();
        _opponentId = "";
        _playersTurn = true;
        _turn = 0;
        _salvesUsed = 0;
    }
}
