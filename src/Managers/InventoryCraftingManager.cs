using System.Collections.Generic;
using System.Linq;
using Godot;
using Unrendered.Core;
using Unrendered.Data;

namespace Unrendered.Managers;

/// <summary>
/// The satchel and the workbench: what the player carries, what they know how to make, and what using or
/// crafting something does. The panels are thin views over this.
/// </summary>
public partial class InventoryCraftingManager : Node
{
    public static InventoryCraftingManager Instance { get; private set; }

    private readonly Dictionary<string, ItemData> _catalogue = new();
    private readonly Dictionary<string, RecipeData> _recipes = new();
    private readonly Dictionary<string, int> _stacks = new();

    /// <summary>The shared cache. There is one for the whole game, reachable from every camp.</summary>
    private readonly Dictionary<string, int> _stash = new();

    /// <summary>Blueprints the player has learned.</summary>
    private readonly HashSet<string> _discovered = new();

    /// <summary>What is worn, by slot.</summary>
    private readonly Dictionary<EquipSlot, string> _equipped = new();

    public override void _EnterTree() => Instance = this;

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
    }

    public override void _Ready()
    {
        LoadCatalogue();
        LoadRecipes();
    }

    // ---- Catalogue -------------------------------------------------------

    private void LoadCatalogue()
    {
        _catalogue.Clear();

        using var dir = DirAccess.Open(GameConfig.ItemDataDir);
        if (dir == null)
        {
            GD.PushWarning($"[Inventory] No item directory at {GameConfig.ItemDataDir}");
            return;
        }

        dir.ListDirBegin();
        for (var file = dir.GetNext(); file != ""; file = dir.GetNext())
        {
            if (dir.CurrentIsDir()) continue;

            var name = file.EndsWith(".remap") ? file[..^6] : file;
            if (!name.EndsWith(".tres")) continue;

            var item = GD.Load<ItemData>($"{GameConfig.ItemDataDir}/{name}");
            if (item == null || string.IsNullOrEmpty(item.Id)) continue;

            _catalogue[item.Id] = item;
        }
        dir.ListDirEnd();

        GD.Print($"[Inventory] Registered {_catalogue.Count} item(s).");
    }

    private void LoadRecipes()
    {
        _recipes.Clear();

        using var dir = DirAccess.Open(GameConfig.RecipeDataDir);
        if (dir == null)
        {
            GD.Print("[Inventory] No recipe directory yet.");
            return;
        }

        dir.ListDirBegin();
        for (var file = dir.GetNext(); file != ""; file = dir.GetNext())
        {
            if (dir.CurrentIsDir()) continue;

            var name = file.EndsWith(".remap") ? file[..^6] : file;
            if (!name.EndsWith(".tres")) continue;

            var recipe = GD.Load<RecipeData>($"{GameConfig.RecipeDataDir}/{name}");
            if (recipe == null || string.IsNullOrEmpty(recipe.Id)) continue;

            _recipes[recipe.Id] = recipe;
        }
        dir.ListDirEnd();

        GD.Print($"[Inventory] Registered {_recipes.Count} recipe(s).");
    }

    public ItemData GetItem(string itemId)
    {
        if (string.IsNullOrEmpty(itemId)) return null;
        return _catalogue.TryGetValue(itemId, out var i) ? i : null;
    }

    public RecipeData GetRecipe(string recipeId)
    {
        if (string.IsNullOrEmpty(recipeId)) return null;
        return _recipes.TryGetValue(recipeId, out var r) ? r : null;
    }

    /// <summary>Every registered recipe, for the crafting panel.</summary>
    public IReadOnlyDictionary<string, RecipeData> Recipes => _recipes;

    /// <summary>Every registered item.</summary>
    public IReadOnlyDictionary<string, ItemData> Catalogue => _catalogue;

    /// <summary>Register a recipe built in code. For the verifier only.</summary>
    public void DebugRegisterRecipe(RecipeData recipe)
    {
        if (recipe == null || string.IsNullOrEmpty(recipe.Id)) return;
        _recipes[recipe.Id] = recipe;
    }

    public string DisplayNameOf(string itemId)
    {
        var item = GetItem(itemId);
        return item != null && !string.IsNullOrEmpty(item.DisplayName) ? item.DisplayName : itemId;
    }

    // ---- Stacks ----------------------------------------------------------

    public int GetCount(string itemId)
    {
        if (string.IsNullOrEmpty(itemId)) return 0;
        return _stacks.TryGetValue(itemId, out var n) ? n : 0;
    }

    public bool Has(string itemId, int amount = 1) => GetCount(itemId) >= amount;

    public void AddItem(string itemId, int amount = 1)
    {
        if (string.IsNullOrEmpty(itemId) || amount <= 0) return;

        _stacks[itemId] = GetCount(itemId) + amount;

        // Picking up a blueprint teaches it.
        if (GetItem(itemId)?.Category == ItemCategory.Lore) Discover(itemId);

        EventBus.Instance?.EmitItemAcquired(itemId, amount);
        EventBus.Instance?.EmitInventoryChanged();
    }

    public bool RemoveItem(string itemId, int amount = 1)
    {
        if (!Has(itemId, amount)) return false;

        var left = GetCount(itemId) - amount;
        if (left > 0) _stacks[itemId] = left;
        else _stacks.Remove(itemId);

        EventBus.Instance?.EmitInventoryChanged();
        return true;
    }

    /// <summary>Every held stack, for the grid UI and the debug panel.</summary>
    public IReadOnlyDictionary<string, int> Stacks => _stacks;

    // ---- The cache -------------------------------------------------------

    /// <summary>Everything in the shared cache.</summary>
    public IReadOnlyDictionary<string, int> Stash => _stash;

    public int GetStashCount(string itemId)
    {
        if (string.IsNullOrEmpty(itemId)) return 0;
        return _stash.TryGetValue(itemId, out var n) ? n : 0;
    }

    /// <summary>Whether an item takes up a slot. Materials and key items do not.</summary>
    public static bool CountsAgainstSlots(ItemCategory category) => category switch
    {
        ItemCategory.Component => false,
        ItemCategory.Lore => false,
        ItemCategory.Relic => false,
        _ => true,
    };

    /// <summary>
    /// Give the player <see cref="GameConfig.StartingItems"/>. Skips anything already held, so it is safe
    /// to call twice.
    /// </summary>
    public void GrantStartingKit()
    {
        var granted = false;

        foreach (var id in GameConfig.StartingItems)
        {
            if (string.IsNullOrEmpty(id) || Has(id)) continue;
            if (GetItem(id) == null)
            {
                GD.PushError($"[Inventory] Starting kit names '{id}', which is not in the catalogue.");
                continue;
            }

            _stacks[id] = _stacks.GetValueOrDefault(id) + 1;
            granted = true;
        }

        if (granted) EventBus.Instance?.EmitInventoryChanged();
    }

    /// <summary>
    /// Why moving <paramref name="amount"/> of something into the cache would be refused.
    /// </summary>
    public StashBlock InspectDeposit(string itemId, int amount = 1)
    {
        if (GetItem(itemId) == null) return StashBlock.NoSuchItem;
        if (CampManager.Instance?.AtCamp != true) return StashBlock.NotAtCamp;
        return Has(itemId, amount) ? StashBlock.None : StashBlock.NotEnough;
    }

    public StashBlock InspectWithdraw(string itemId, int amount = 1)
    {
        if (GetItem(itemId) == null) return StashBlock.NoSuchItem;
        if (CampManager.Instance?.AtCamp != true) return StashBlock.NotAtCamp;
        return GetStashCount(itemId) >= amount ? StashBlock.None : StashBlock.NotEnough;
    }

    public bool Deposit(string itemId, int amount = 1)
    {
        if (amount <= 0 || InspectDeposit(itemId, amount) != StashBlock.None) return false;
        if (!RemoveItem(itemId, amount)) return false;

        _stash[itemId] = GetStashCount(itemId) + amount;
        EventBus.Instance?.EmitInventoryChanged();
        return true;
    }

    public bool Withdraw(string itemId, int amount = 1)
    {
        if (amount <= 0 || InspectWithdraw(itemId, amount) != StashBlock.None) return false;

        var left = GetStashCount(itemId) - amount;
        if (left > 0) _stash[itemId] = left;
        else _stash.Remove(itemId);

        // Through AddItem, so that the usual pickup rules and events apply.
        AddItem(itemId, amount);
        return true;
    }

    // ---- Knowledge -------------------------------------------------------

    public bool IsDiscovered(string blueprintId) =>
        !string.IsNullOrEmpty(blueprintId) && _discovered.Contains(blueprintId);

    /// <summary>
    /// Learn a blueprint. Returns whether it was new, and only announces it the first time.
    /// </summary>
    public bool Discover(string blueprintId)
    {
        if (string.IsNullOrEmpty(blueprintId)) return false;
        if (!_discovered.Add(blueprintId)) return false;

        EventBus.Instance?.EmitBlueprintDiscovered(blueprintId);
        return true;
    }

    /// <summary>Everything known, for the journal and the save.</summary>
    public IReadOnlyCollection<string> DiscoveredBlueprints => _discovered;

    // ---- Which half of the journal ----------------------------------------

    // Blueprint id prefixes for the two halves of the journal.
    private const string CraftPagePrefix = "lore_craft_";
    private const string PhysickPagePrefix = "lore_physick_";

    /// <summary>Which half of the journal teaches this recipe, derived from its blueprint id.</summary>
    public KnowledgeTrack TrackOf(RecipeData recipe)
    {
        if (recipe == null) return KnowledgeTrack.Craft;

        if (recipe.RequiredBlueprintId.StartsWith(PhysickPagePrefix)) return KnowledgeTrack.Physick;
        if (recipe.RequiredBlueprintId.StartsWith(CraftPagePrefix)) return KnowledgeTrack.Craft;

        return GetItem(recipe.OutputItemId)?.Track ?? KnowledgeTrack.Craft;
    }

    /// <summary>
    /// Whether this recipe belongs on the given side of the journal. One that needs both halves is on both.
    /// </summary>
    public bool BelongsToSide(RecipeData recipe, KnowledgeTrack side) =>
        recipe != null && (recipe.RequiresBothTracks || TrackOf(recipe) == side);

    /// <summary>Whether the player holds any page from the given side of the journal.</summary>
    public bool KnowsAnyPageOn(KnowledgeTrack side)
    {
        var prefix = side == KnowledgeTrack.Physick ? PhysickPagePrefix : CraftPagePrefix;

        foreach (var id in _discovered)
            if (id.StartsWith(prefix)) return true;

        return false;
    }

    // ---- Crafting --------------------------------------------------------

    /// <summary>Whether a room holds a given station. A camp bench counts when it carries the id.</summary>
    public static bool RoomHasStation(RoomData room, string stationId) =>
        !string.IsNullOrEmpty(stationId) &&
        room?.Hotspots is not null &&
        room.Hotspots.Any(h => h != null && h.StationId == stationId &&
                               h.Kind is HotspotKind.Station or HotspotKind.Workbench);

    /// <summary>
    /// Whether the player is somewhere this recipe can be made. A camp bench works for every recipe, and a
    /// station only for its own.
    /// </summary>
    public bool AtVenueFor(RecipeData recipe)
    {
        if (recipe == null) return false;
        if (PocketManager.InsideTheDream) return false;

        if (CampManager.Instance?.AtCamp == true) return true;
        if (string.IsNullOrEmpty(recipe.RequiresStation)) return false;

        return RoomHasStation(NavigationManager.Instance?.CurrentRoom, recipe.RequiresStation);
    }

    /// <summary>
    /// Whether this recipe has already produced its one permanent result. Always false for anything
    /// stackable.
    /// </summary>
    public bool AlreadyMade(RecipeData recipe)
    {
        if (recipe == null) return false;

        if (!string.IsNullOrEmpty(recipe.SetsFlag) &&
            WorldStateManager.Instance?.GetFlag(recipe.SetsFlag) == true)
            return true;

        var made = GetItem(recipe.OutputItemId)?.Category;
        return made is ItemCategory.Trap or ItemCategory.Equipment &&
               GetCount(recipe.OutputItemId) + GetStashCount(recipe.OutputItemId) > 0;
    }

    /// <summary>Why a recipe cannot be made right now, or <see cref="CraftBlock.None"/>.</summary>
    public CraftBlock Inspect(string recipeId)
    {
        var recipe = GetRecipe(recipeId);
        if (recipe == null) return CraftBlock.NoSuchRecipe;

        // Knowledge first, so that an unknown recipe does not reveal its inputs.
        if (recipe.NeedsBlueprint && !IsDiscovered(recipe.RequiredBlueprintId))
            return CraftBlock.Unknown;

        // Then the other half of the journal, for recipes that need both.
        if (recipe.RequiresBothTracks &&
            (!KnowsAnyPageOn(KnowledgeTrack.Craft) || !KnowsAnyPageOn(KnowledgeTrack.Physick)))
            return CraftBlock.HalfKnown;

        // A recipe must produce an item or set a flag. One with neither is a content error.
        if (string.IsNullOrEmpty(recipe.OutputItemId) && !recipe.RepairsWorld)
            return CraftBlock.NoSuchRecipe;

        // Before the venue and the materials, so nobody is sent to a bench for something they already own.
        if (AlreadyMade(recipe)) return CraftBlock.AlreadyMade;

        // The venue comes after knowledge and before materials.
        if (!AtVenueFor(recipe)) return CraftBlock.NotAtStation;

        foreach (var input in recipe.Inputs)
        {
            if (input == null || string.IsNullOrEmpty(input.ItemId)) continue;
            if (!Has(input.ItemId, input.Amount)) return CraftBlock.MissingMaterials;
        }

        return CraftBlock.None;
    }

    public bool CanCraft(string recipeId) => Inspect(recipeId) == CraftBlock.None;

    /// <summary>Player-facing text for a refusal, or "" for none.</summary>
    public static string Words(CraftBlock block) => block switch
    {
        CraftBlock.NoSuchRecipe => "The page is spoiled. Nothing on it can be made.",
        CraftBlock.Unknown => "He does not know how.",
        CraftBlock.HalfKnown => "One side of the book is still blank. This needs both hands.",
        CraftBlock.MissingMaterials => "Not enough to hand.",
        CraftBlock.NotAtStation => "Not here. The bench at camp, or the right station.",
        CraftBlock.AlreadyMade => "Already made.",
        _ => "",
    };

    /// <summary>Spend the inputs, gain the output. Nothing is touched when it is refused.</summary>
    public bool Craft(string recipeId)
    {
        if (!CanCraft(recipeId)) return false;

        var recipe = GetRecipe(recipeId);

        foreach (var input in recipe.Inputs)
        {
            if (input == null || string.IsNullOrEmpty(input.ItemId)) continue;
            RemoveItem(input.ItemId, input.Amount);
        }

        var amount = Mathf.Max(1, recipe.OutputAmount);
        if (!string.IsNullOrEmpty(recipe.OutputItemId))
        {
            AddItem(recipe.OutputItemId, amount);
            EventBus.Instance?.EmitItemCrafted(recipe.OutputItemId, amount);
        }

        // Set the flag after granting the item. Most recipes with a flag also give an item; the major
        // repairs only set a flag.
        if (!string.IsNullOrEmpty(recipe.SetsFlag))
            WorldStateManager.Instance?.SetFlag(recipe.SetsFlag);

        return true;
    }

    // ---- Using things ----------------------------------------------------

    /// <summary>
    /// Why <see cref="UseItem"/> would refuse. Items cannot be used during a fight unless
    /// <paramref name="asFightTurn"/> is set, which only <see cref="EncounterManager.Treat"/> does.
    /// </summary>
    public UseBlock InspectUse(string itemId, bool asFightTurn = false)
    {
        var item = GetItem(itemId);
        if (item == null) return UseBlock.NoSuchItem;
        if (!Has(itemId)) return UseBlock.NotHeld;

        if (item.Category != ItemCategory.Salve || item.VitalityRestore <= 0f)
            return UseBlock.NotUsable;

        var vitality = VitalityManager.Instance;
        if (vitality == null) return UseBlock.NotUsable;

        // Before the fight check, so that a player at full Vitality gets the more useful answer.
        if (vitality.Current >= vitality.Max) return UseBlock.NothingToTreat;

        if (!asFightTurn && EncounterManager.Instance?.InFight == true) return UseBlock.InFight;

        return UseBlock.None;
    }

    /// <summary>Whether using this item right now would do something.</summary>
    public bool CanUse(string itemId, bool asFightTurn = false) =>
        InspectUse(itemId, asFightTurn) == UseBlock.None;

    /// <summary>
    /// Spend one of an item for its effect. Returns false when it does nothing, is not held, or would be
    /// wasted. Salves restore Vitality, never Resolve.
    /// </summary>
    public bool UseItem(string itemId, bool asFightTurn = false)
    {
        // Each refusal gets its own message.
        switch (InspectUse(itemId, asFightTurn))
        {
            case UseBlock.NoSuchItem:
            case UseBlock.NotHeld:
                return false;
            case UseBlock.NotUsable:
                EventBus.Instance?.EmitNotify("Nothing to be done with that.");
                return false;
            // Refused, so that a finite salve is not wasted.
            case UseBlock.NothingToTreat:
                EventBus.Instance?.EmitNotify("Nothing to treat. Keep it.");
                return false;
            // During a fight, salves are used from the fight screen.
            case UseBlock.InFight:
                EventBus.Instance?.EmitNotify("Not from the satchel — not with this on you.");
                return false;
        }

        var item = GetItem(itemId);
        var vitality = VitalityManager.Instance;
        if (item == null || vitality == null) return false;

        if (!RemoveItem(itemId)) return false;

        vitality.Restore(item.VitalityRestore);
        EventBus.Instance?.EmitItemUsed(itemId);
        EventBus.Instance?.EmitNotify($"Used: {DisplayNameOf(itemId)}");
        return true;
    }

    // ---- Wearing things --------------------------------------------------

    /// <summary>What is in a slot, or "" when the slot is empty.</summary>
    public string EquippedIn(EquipSlot slot) =>
        slot != EquipSlot.None && _equipped.TryGetValue(slot, out var id) ? id : "";

    /// <summary>The worn weapon, or <c>null</c> when bare-handed.</summary>
    public ItemData EquippedWeapon => GetItem(EquippedIn(EquipSlot.Weapon));

    /// <summary>The worn armour, or <c>null</c> when unprotected.</summary>
    public ItemData EquippedArmour => GetItem(EquippedIn(EquipSlot.Armour));

    /// <summary>Why <see cref="Equip"/> would refuse, without changing anything.</summary>
    public EquipBlock InspectEquip(string itemId)
    {
        var item = GetItem(itemId);
        if (item == null) return EquipBlock.NoSuchItem;
        if (!Has(itemId)) return EquipBlock.NotHeld;

        // Check both, because either one alone could be authored wrong.
        if (item.Category != ItemCategory.Equipment || item.Slot == EquipSlot.None)
            return EquipBlock.NotEquipment;

        return EquippedIn(item.Slot) == itemId ? EquipBlock.AlreadyWorn : EquipBlock.None;
    }

    /// <summary>Whether equipping this right now would change anything.</summary>
    public bool CanEquip(string itemId) => InspectEquip(itemId) == EquipBlock.None;

    /// <summary>
    /// Wear something. A second item in the same slot replaces the first, and nothing leaves the satchel.
    /// </summary>
    public bool Equip(string itemId)
    {
        switch (InspectEquip(itemId))
        {
            case EquipBlock.NoSuchItem:
            case EquipBlock.NotHeld:
                return false;
            case EquipBlock.NotEquipment:
                EventBus.Instance?.EmitNotify("Not something you can wear or carry into a fight.");
                return false;
            case EquipBlock.AlreadyWorn:
                return false;
        }

        var item = GetItem(itemId);
        if (item == null) return false;

        var displaced = EquippedIn(item.Slot);
        _equipped[item.Slot] = itemId;

        // Name the item that was replaced, because it is still in the satchel.
        EventBus.Instance?.EmitNotify(string.IsNullOrEmpty(displaced)
            ? $"Equipped: {DisplayNameOf(itemId)}"
            : $"Equipped: {DisplayNameOf(itemId)} — {DisplayNameOf(displaced)} back in the satchel.");

        EventBus.Instance?.EmitInventoryChanged();
        return true;
    }

    /// <summary>Take a slot back to empty. Always allowed.</summary>
    public bool Unequip(EquipSlot slot)
    {
        if (slot == EquipSlot.None || !_equipped.Remove(slot)) return false;

        EventBus.Instance?.EmitInventoryChanged();
        return true;
    }

    // ---- Persistence -----------------------------------------------------

    public Dictionary<string, int> ExportStacks() => new(_stacks);

    /// <summary>
    /// The worn items, with each slot stored as an integer so that the save does not depend on enum names.
    /// </summary>
    public Dictionary<string, int> ExportEquipped()
    {
        var worn = new Dictionary<string, int>();
        foreach (var kv in _equipped)
            if (!string.IsNullOrEmpty(kv.Value)) worn[kv.Value] = (int)kv.Key;

        return worn;
    }

    /// <summary>Restore what was worn, silently. Entries that are no longer valid are dropped.</summary>
    public void ImportEquipped(Dictionary<string, int> worn)
    {
        _equipped.Clear();
        if (worn == null) return;

        foreach (var kv in worn)
        {
            var item = GetItem(kv.Key);
            if (item == null || item.Slot == EquipSlot.None) continue;
            if ((int)item.Slot != kv.Value) continue;

            // The same checks as InspectEquip, plus whether the item is still held.
            if (!Has(kv.Key)) continue;

            _equipped[item.Slot] = kv.Key;
        }
    }

    public Dictionary<string, int> ExportStash() => new(_stash);

    /// <summary>Restore the cache, silently.</summary>
    public void ImportStash(Dictionary<string, int> stash)
    {
        _stash.Clear();
        if (stash == null) return;

        foreach (var kv in stash)
            if (!string.IsNullOrEmpty(kv.Key) && kv.Value > 0) _stash[kv.Key] = kv.Value;
    }

    public void ImportStacks(Dictionary<string, int> stacks)
    {
        _stacks.Clear();
        if (stacks != null)
            foreach (var kv in stacks) _stacks[kv.Key] = kv.Value;

        EventBus.Instance?.EmitInventoryChanged();
    }

    public List<string> ExportDiscovered() => new(_discovered);

    /// <summary>Restore known blueprints, silently.</summary>
    public void ImportDiscovered(List<string> blueprints)
    {
        _discovered.Clear();
        if (blueprints == null) return;

        foreach (var id in blueprints)
            if (!string.IsNullOrEmpty(id)) _discovered.Add(id);
    }

    public void ResetAll()
    {
        _stacks.Clear();
        _stash.Clear();
        _discovered.Clear();
        _equipped.Clear();
        EventBus.Instance?.EmitInventoryChanged();
    }
}
