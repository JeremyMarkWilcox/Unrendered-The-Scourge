using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Unrendered.Core;
using Unrendered.Data;
using Unrendered.Dream;
using Unrendered.Managers;
using Unrendered.Save;
using Unrendered.UI;
using Unrendered.World;

namespace Unrendered.Tools;

/// <summary>
/// Automated test suite. Plays the game with no mouse and no window, and checks both the rules and the
/// authored content. Run with <c>godot --headless --path . -- --verify-slice</c>; exit code 0 means every
/// check passed.
/// </summary>
public static class SliceVerifier
{
    /// <summary>The creature the state table and the core loop act on.</summary>
    private const string LoopBeast = "verify.loop_beast";

    private static readonly List<string> Failures = new();
    private static int _checks;

    // The live view and HUD, so that checks can look at what is on screen.
    private static RoomView _view;
    private static Hud _hud;

    /// <summary>The live <see cref="PocketHost"/>.</summary>
    private static PocketHost _host;

    public static int Run(RoomView view = null, Hud hud = null, PocketHost host = null)
    {
        Failures.Clear();
        _checks = 0;
        _view = view;
        _hud = hud;
        _host = host;

        // No drain running in the background while the checks run.
        if (ResolveManager.Instance != null) ResolveManager.Instance.Active = false;

        RegisterVerifyRooms();

        // If a section throws, report it and fail instead of hanging.
        try
        {
            RunGates();
        }
        catch (Exception e)
        {
            Failures.Add($"[crash] a gate threw and the rest never ran — {e.GetType().Name}: {e.Message}");
        }

        GD.Print("");
        GD.Print(new string('-', 62));
        if (Failures.Count == 0)
        {
            GD.Print($"  ALL GATES PASSED  ({_checks} checks)");
            GD.Print(new string('-', 62));
            return 0;
        }

        GD.Print($"  {Failures.Count} FAILURE(S) of {_checks} checks");
        foreach (var f in Failures) GD.Print($"    x {f}");
        GD.Print(new string('-', 62));
        return 1;
    }

    private static void RunGates()
    {
        GateHarness();

        GateM2_StatePresentationTable();
        GateM3_MicroLoop();
        GateVitalityPool();
        GatePersistence();

        GateWoundLedger();

        // After persistence, because reaching a camp refills both pools.
        GateCamps();

        // Late, because it churns the satchel and persistence uses what the core loop harvested.
        GateCraftingAndUse();
        GateInventoryPanel();

        // After the camps, because it needs their bench.
        GateCraftingPanel();

        // After the wound ledger, because this is the only section that equips anything.
        GateEncounters();

        // After the fights, because it needs a live fight to be refused in.
        GateTravel();

        // After travel, because it borrows that section's camp and creature.
        GatePockets();

        GateMultiFlagGating();
        GateChapterSpine();
        GateAuthoredContent();

        // Last, because it leaves the player on a synthetic screen.
        GatePlaceholderCues();
    }

    // ---- The harness itself ----------------------------------------------

    /// <summary>
    /// Checks the harness itself. View checks pass when there is no view, so this confirms that there is
    /// one.
    /// </summary>
    private static void GateHarness()
    {
        Section("harness  the gates can see what the player sees");

        Check("the live RoomView was handed to the verifier", _view != null);
        Check("the live Hud was handed to the verifier", _hud != null);
        Check("the live PocketHost was handed to the verifier", _host != null);

        Check($"a new game begins in {GameConfig.StartingRoomId}",
            NavigationManager.Instance.CurrentRoomId == GameConfig.StartingRoomId);

        Check("and the room it begins in is a camp",
            CampManager.IsCamp(NavigationManager.Instance.CurrentRoom));

        Check("and a new game starts in the Waking world",
            RealmTransitionManager.Instance.CurrentRealm == GameRealm.Waking);
    }

    // ---- State presentation ----------------------------------------------

    private static void GateM2_StatePresentationTable()
    {
        Section("M2  state presentation table");

        var entities = EntityStateManager.Instance;

        NavigationManager.Instance.GoToRoom(LoopRoomId);

        var beast = Placement(LoopBeast)?.Entity;

        Check("the body was registered on first sight", entities.IsKnown(LoopBeast));
        Check("the body starts Corrupted", entities.GetState(LoopBeast) == EntityState.Corrupted);

        var corrupt = entities.Resolve(beast, LoopBeast);
        Check("Form 1 blocks the path", corrupt.BlocksPath);
        Check("Form 1 is named as the cursed thing", corrupt.Label == LoopCorruptedName);

        // A signal must carry the change, not just the field.
        var heard = new List<string>();
        void Listener(string id, int state) => heard.Add($"{id}:{(EntityState)state}");
        EventBus.Instance.EntityStateChanged += Listener;
        entities.SetState(LoopBeast, EntityState.Severed);
        EventBus.Instance.EntityStateChanged -= Listener;

        Check("EntityStateChanged fires on transition",
            heard.Contains($"{LoopBeast}:{EntityState.Severed}"));

        var severed = entities.Resolve(beast, LoopBeast);
        Check("Severed clears the road", !severed.BlocksPath);
        // The name stays the same, so the tint is what tells the two apart.
        Check("and a severed body reads as drained", severed.Modulate != corrupt.Modulate);

        entities.SetState(LoopBeast, EntityState.Purified);
        var purified = entities.Resolve(beast, LoopBeast);
        Check("Form 3 is a plain animal in reality", purified.Label == LoopPurifiedName);
        Check("Form 3 does not block", !purified.BlocksPath);

        // Put it back for the next section.
        entities.SetState(LoopBeast, EntityState.Corrupted);
        Check("state is restorable for the next gate",
            entities.GetState(LoopBeast) == EntityState.Corrupted);
    }

    // ---- The core loop, in order -----------------------------------------

    private static void GateM3_MicroLoop()
    {
        Section("M3  the micro-loop  (barred road -> severing -> finish -> payoff)");

        var entities = EntityStateManager.Instance;
        var world = WorldStateManager.Instance;
        var inv = InventoryCraftingManager.Instance;
        var encounters = EncounterManager.Instance;

        // 1. The road is barred.
        SetRealm(GameRealm.Waking);
        Check("the way further in is refused while the body is Corrupted",
            !InteractionService.ActivateHotspot(Hotspot(LoopDoor)));
        Check("and the player did not move",
            NavigationManager.Instance.CurrentRoomId == LoopRoomId);
        Check("the payoff is not there yet", !IsAvailable(LoopHarvest));
        Check("what the cairn hides is hidden until it is searched",
            !IsAvailable(LoopRelic));

        // 2. Clicking the creature starts a fight.
        Check("clicking the body starts a fight rather than a severing",
            InteractionService.ActivateEntity(LoopBeast) && encounters.InFight);
        Check("and breaking off is always allowed", encounters.Flee());
        Check("the body is still Corrupted", entities.GetState(LoopBeast) == EntityState.Corrupted);

        // 3. Searching one hotspot reveals another.
        Check("searching the cairn succeeds", InteractionService.ActivateHotspot(Hotspot(LoopCairn)));
        Check("what it hid is now exposed", IsAvailable(LoopRelic));
        Check("and the cairn cannot be searched twice", !IsAvailable(LoopCairn));

        // 4. The tether is cut.
        entities.SetState(LoopBeast, EntityState.Severed);
        Check("the tether can be cut", entities.GetState(LoopBeast) == EntityState.Severed);

        // 5. The road opens.
        Check("the road is now passable", InteractionService.ActivateHotspot(Hotspot(LoopDoor)));
        Check("and the player is through it",
            NavigationManager.Instance.CurrentRoomId == LoopInnerRoomId);

        Check("the node behind it harvests",
            InteractionService.ActivateHotspot(Hotspot(LoopInnerHarvest)));
        Check("and what it gave is in the satchel", inv.GetCount("herb_bitterroot") == 1);
        Check("a stripped node refuses a second take",
            !InteractionService.ActivateHotspot(Hotspot(LoopInnerHarvest)));
        Check("the consumed node is gone from the screen",
            !IsAvailable(LoopInnerHarvest));
        Check("the bench sets its flag", InteractionService.ActivateHotspot(Hotspot(LoopInnerBench)));
        Check("and that flag is recorded", world.GetFlag(LoopBenchFlag));

        // 6. Nothing resets on the way back.
        InteractionService.ActivateHotspot(Hotspot(LoopInnerDoor));
        Check("back out in the road", NavigationManager.Instance.CurrentRoomId == LoopRoomId);
        Check("the body is still Severed, not reset",
            entities.GetState(LoopBeast) == EntityState.Severed);

        // 7. Finish the creature.
        Check("engaging the anchorless body starts a fight",
            InteractionService.ActivateEntity(LoopBeast) && encounters.InFight);

        var huskTurns = 0;
        while (encounters.InFight && huskTurns < 40)
        {
            encounters.Strike();
            huskTurns++;
        }

        Check("finishing the severed body succeeds", !encounters.InFight && huskTurns < 40);
        Check("the body is Purified", entities.GetState(LoopBeast) == EntityState.Purified);
        Check("the screen is cleansed", world.GetFlag(Flags.Cleansed(LoopRoomId)));

        // 8. Collect the reward.
        Check("the flag-gated growth has appeared", IsAvailable(LoopHarvest));
        Check("it harvests", InteractionService.ActivateHotspot(Hotspot(LoopHarvest)));
        Check("two bitterroot in the satchel", inv.GetCount("herb_bitterroot") == 2);

        var form3 = entities.Resolve(Placement(LoopBeast).Entity, LoopBeast);
        Check("Form 3 is a plain animal", form3.Label == LoopPurifiedName);
        Check("the animal is farmable", InteractionService.ActivateEntity(LoopBeast));
        Check("tallow taken", inv.GetCount("mat_tallow") == 1);
    }

    // ---- Vitality --------------------------------------------------------

    /// <summary>Vitality: the player's body.</summary>
    private static void GateVitalityPool()
    {
        Section("vitality  the body, and the two-pool split");

        var vitality = VitalityManager.Instance;

        Check("the manager is registered", vitality != null);
        if (vitality == null) return;

        vitality.ResetAll();
        Check("starts on a full bar", Mathf.IsEqualApprox(vitality.Current, vitality.Max));
        Check("and is not empty", !vitality.IsEmpty);

        vitality.Damage(30f);
        Check("a wound takes it down", Mathf.IsEqualApprox(vitality.Current, vitality.Max - 30f));

        vitality.Restore(10f);
        Check("treating a wound puts some back",
            Mathf.IsEqualApprox(vitality.Current, vitality.Max - 20f));

        // A negative amount must not heal.
        vitality.Damage(-5f);
        Check("Damage ignores the sign it was handed",
            Mathf.IsEqualApprox(vitality.Current, vitality.Max - 25f));

        vitality.Restore(999f);
        Check("healing clamps at the ceiling", Mathf.IsEqualApprox(vitality.Current, vitality.Max));

        // -- Emptying the bar --
        var borrowed = InventoryCraftingManager.Instance.Stacks
            .ToDictionary(kv => kv.Key, kv => kv.Value);

        // Watched through VitalityChanged, because the respawn refills the bar.
        var lowestSeen = float.MaxValue;
        void TrackLow(float current, float _)
        {
            if (current < lowestSeen) lowestSeen = current;
        }
        EventBus.Instance.VitalityChanged += TrackLow;

        var depletions = 0;
        void CountDepletion() => depletions++;
        EventBus.Instance.VitalityDepleted += CountDepletion;

        vitality.Damage(9999f);
        Check("a big enough wound empties it", Mathf.IsZeroApprox(lowestSeen));
        Check("and the collapse is announced", depletions == 1);
        Check("and something picked you up off the floor", !vitality.IsEmpty);

        // Another wound on an empty bar must not announce a second collapse.
        vitality.Import(0f);
        Check("the bar can be held at zero", vitality.IsEmpty);
        Check("and holding it there announces nothing", depletions == 1);
        vitality.Damage(20f);
        Check("wounding a downed player announces nothing further", depletions == 1);

        vitality.Restore(15f);
        vitality.Damage(9999f);
        Check("recovering and collapsing again announces again", depletions == 2);

        // -- Loading must not replay events --
        vitality.ResetAll();
        Check("resetting refills the bar", Mathf.IsEqualApprox(vitality.Current, vitality.Max));

        vitality.Import(0f);
        Check("importing an empty bar applies the value", vitality.IsEmpty);
        Check("but announces no collapse", depletions == 2);

        EventBus.Instance.VitalityDepleted -= CountDepletion;
        EventBus.Instance.VitalityChanged -= TrackLow;

        InventoryCraftingManager.Instance.ImportStacks(borrowed);
        Check("the satchel the collapses emptied was handed back",
            InventoryCraftingManager.Instance.Stacks.Count == borrowed.Count);

        // -- No drain over time --
        Check("the body has no clock of its own",
            typeof(VitalityManager).GetMethod("_Process")?.DeclaringType != typeof(VitalityManager));

        // -- The HUD puts the pool that can change on top --
        Check("the body is the top bar in the Waking world",
            _hud == null || _hud.TopPoolLabel == "VITALITY");
        Check("and is drawn at full strength out here",
            _hud == null || Mathf.IsEqualApprox(_hud.VitalityOpacity, 1f));

        // Depends on being inside a pocket, not on the realm.
        SetRealm(GameRealm.Dream);
        Check("standing in the Dream with no run does not reorder them",
            _hud == null || _hud.TopPoolLabel == "VITALITY");
        Check("nor dim the body when nothing is hunting you",
            _hud == null || Mathf.IsEqualApprox(_hud.VitalityOpacity, 1f));
        SetRealm(GameRealm.Waking);

        // A missing input action fails silently, so check for it here.
        Check("the debug wound key is bound", InputMap.HasAction("debug_wound"));

        vitality.ResetAll();
    }

    // ---- Crafting, knowledge and item use --------------------------------

    /// <summary>Crafting rules, blueprint knowledge and using items.</summary>
    private static void GateCraftingAndUse()
    {
        Section("crafting  recipes, knowledge and spending things");

        var inv = InventoryCraftingManager.Instance;
        var vitality = VitalityManager.Instance;

        Check("these run at a bench, which crafting now requires",
            CampManager.Instance?.AtCamp == true);

        // -- Authored recipes load completely --
        var recipe = inv.GetRecipe("recipe_salve_clearmind");
        Check("the authored recipe is registered", recipe != null);
        if (recipe == null) return;

        Check("and its inputs survived the load", recipe.Inputs.Count == 2);
        // Checks the ids and that amounts are positive, not the amounts themselves.
        Check("with their ingredients intact",
            recipe.Inputs[0].ItemId == "herb_bitterroot" && recipe.Inputs[0].Amount > 0 &&
            recipe.Inputs[1].ItemId == "mat_tallow" && recipe.Inputs[1].Amount > 0);
        Check("and it points at a real item", inv.GetItem(recipe.OutputItemId) != null);

        Check("the salve's VitalityRestore came through the rename",
            inv.GetItem("salve_clearmind").VitalityRestore > 0f);

        // -- Refusing to craft what you cannot afford --
        inv.ResetAll();
        Check("an empty satchel cannot craft", !inv.CanCraft("recipe_salve_clearmind"));
        Check("and says why", inv.Inspect("recipe_salve_clearmind") == CraftBlock.MissingMaterials);
        Check("a nonexistent recipe is its own kind of no",
            inv.Inspect("recipe_does_not_exist") == CraftBlock.NoSuchRecipe);

        // Partial materials must not craft, and must not be consumed.
        inv.AddItem("herb_bitterroot", 2);
        Check("two of three ingredients is still no", !inv.CanCraft("recipe_salve_clearmind"));
        Check("attempting it anyway fails", !inv.Craft("recipe_salve_clearmind"));
        Check("a refused craft consumes nothing", inv.GetCount("herb_bitterroot") == 2);
        Check("and produces nothing", inv.GetCount("salve_clearmind") == 0);

        // -- A craft that works --
        inv.AddItem("mat_tallow", 1);
        Check("with everything in hand it can be made", inv.CanCraft("recipe_salve_clearmind"));
        Check("and crafting reports success", inv.Craft("recipe_salve_clearmind"));
        Check("the output arrives", inv.GetCount("salve_clearmind") == 1);
        Check("the inputs are gone",
            inv.GetCount("herb_bitterroot") == 0 && inv.GetCount("mat_tallow") == 0);
        Check("and it cannot be made twice off one set of materials",
            !inv.CanCraft("recipe_salve_clearmind"));

        // -- Knowledge gating --
        var gated = new RecipeData
        {
            Id = "verify_gated",
            OutputItemId = "salve_clearmind",
            RequiredBlueprintId = "lore_verify_page",
        };
        gated.Inputs.Add(new RecipeIngredient { ItemId = "herb_graveflower", Amount = 1 });
        inv.DebugRegisterRecipe(gated);

        Check("a recipe needing a blueprint knows it does", gated.NeedsBlueprint);
        Check("an unlearned blueprint is not discovered", !inv.IsDiscovered("lore_verify_page"));

        // Materials in hand, so that only the knowledge is missing.
        inv.AddItem("herb_graveflower", 1);
        Check("and without it the recipe refuses", !inv.CanCraft("verify_gated"));
        Check("naming knowledge, not materials, as the reason",
            inv.Inspect("verify_gated") == CraftBlock.Unknown);
        Check("attempting an unknown recipe fails", !inv.Craft("verify_gated"));
        Check("and consumes nothing", inv.GetCount("herb_graveflower") == 1);

        Check("learning it reports newly-learned", inv.Discover("lore_verify_page"));
        Check("and it is now known", inv.IsDiscovered("lore_verify_page"));
        Check("learning it again is not news", !inv.Discover("lore_verify_page"));
        Check("and now the same recipe is craftable", inv.CanCraft("verify_gated"));
        Check("so knowledge was the only thing missing",
            inv.Inspect("verify_gated") == CraftBlock.None);

        // Picking up a Lore item teaches it.
        Check("a blueprint not yet seen is unknown", !inv.IsDiscovered("catalyst_ashincense"));
        inv.AddItem("herb_graveflower", 1);
        Check("picking up a non-Lore item teaches nothing",
            !inv.IsDiscovered("herb_graveflower"));

        Check("a page he has not found is unknown", !inv.IsDiscovered("lore_physick_deepmend"));
        inv.AddItem("lore_physick_deepmend", 1);
        Check("but picking one up teaches what is written on it",
            inv.IsDiscovered("lore_physick_deepmend"));
        Check("which opens the recipe it teaches",
            inv.Inspect("recipe_salve_deepmend") != CraftBlock.Unknown);

        // Learning survives losing the page.
        Check("losing the page does not unlearn it",
            inv.RemoveItem("lore_physick_deepmend", 1) && inv.IsDiscovered("lore_physick_deepmend"));

        // -- Using a salve --
        vitality.SetTo(vitality.Max - 20f);
        Check("a wounded body can be treated", inv.UseItem("salve_clearmind"));
        Check("the salve is spent", inv.GetCount("salve_clearmind") == 0);
        Check("and Vitality came back, capped at full",
            Mathf.IsEqualApprox(vitality.Current, vitality.Max));

        // Refused at full Vitality, because salves are finite.
        inv.AddItem("salve_clearmind", 1);
        vitality.ResetAll();
        Check("a salve is refused at full Vitality", !inv.UseItem("salve_clearmind"));
        Check("and is not consumed by the refusal", inv.GetCount("salve_clearmind") == 1);

        // A salve must never touch Resolve.
        var resolve = ResolveManager.Instance;
        resolve.SetTo(resolve.Max * 0.5f);
        vitality.SetTo(vitality.Max - 40f);
        var resolveBefore = resolve.Current;
        Check("using a salve while short of nerve still works", inv.UseItem("salve_clearmind"));
        Check("but Resolve is untouched by it",
            Mathf.IsEqualApprox(resolve.Current, resolveBefore));
        resolve.SetTo(resolve.Max);

        // -- Items that cannot be used --
        inv.AddItem("herb_bitterroot", 1);
        vitality.SetTo(vitality.Max - 10f);
        var vitalityBefore = vitality.Current;
        Check("a raw reagent cannot be used", !inv.UseItem("herb_bitterroot"));
        Check("and using it changes nothing",
            inv.GetCount("herb_bitterroot") == 1 &&
            Mathf.IsEqualApprox(vitality.Current, vitalityBefore));
        Check("an item you do not hold cannot be used", !inv.UseItem("salve_clearmind"));

        inv.ResetAll();
        vitality.ResetAll();
    }

    // ---- Persistence -----------------------------------------------------

    private static void GatePersistence()
    {
        Section("save / load round trip");

        const string path = "user://verify_slice.json";

        NavigationManager.Instance.GoToRoom("verify_wilds");

        const float wounded = 64f;
        VitalityManager.Instance.SetTo(wounded);

        Check("save writes", SaveService.Save(path));

        // Wipe everything the save is supposed to carry.
        WorldStateManager.Instance.ResetAll();
        EntityStateManager.Instance.ResetAll();
        InventoryCraftingManager.Instance.ResetAll();
        VitalityManager.Instance.ResetAll();
        SetRealm(GameRealm.Dream);

        Check("world was actually cleared",
            !WorldStateManager.Instance.GetFlag(Flags.Cleansed(LoopRoomId)) &&
            InventoryCraftingManager.Instance.GetCount("mat_tallow") == 0);

        Check("and Vitality was actually cleared",
            Mathf.IsEqualApprox(VitalityManager.Instance.Current, VitalityManager.Instance.Max));

        Check("load reads", SaveService.Load(path));

        Check("entity states restored",
            EntityStateManager.Instance.GetState(LoopBeast) == EntityState.Purified);
        Check("the cleansed screen restored",
            WorldStateManager.Instance.GetFlag(Flags.Cleansed(LoopRoomId)));
        Check("flags restored", WorldStateManager.Instance.GetFlag(LoopBenchFlag));
        Check("inventory restored",
            InventoryCraftingManager.Instance.GetCount("herb_bitterroot") == 2 &&
            InventoryCraftingManager.Instance.GetCount("mat_tallow") == 1);
        Check("realm restored", RealmTransitionManager.Instance.CurrentRealm == GameRealm.Waking);
        Check("room restored", NavigationManager.Instance.CurrentRoomId == "verify_wilds");
        Check("Vitality restored",
            Mathf.IsEqualApprox(VitalityManager.Instance.Current, wounded));

        SaveService.DeleteSave(path);

        // -- Loading an older save format --
        const string oldPath = "user://verify_slice_legacy.json";
        const string restorePath = "user://verify_slice_restore.json";
        SaveService.Save(restorePath);

        Check("a save from before the format lost a field still loads",
            WriteLegacySave(oldPath, EntityState.Purified) && SaveService.Load(oldPath));
        Check("and its cleansed screen comes back",
            WorldStateManager.Instance.GetFlag(Flags.Cleansed(LoopRoomId)));

        // The other direction: with the creature still standing, the screen must load uncleansed.
        Check("the same save with the creature still standing loads too",
            WriteLegacySave(oldPath, EntityState.Corrupted) && SaveService.Load(oldPath));
        Check("and that screen comes back uncleansed, from what is standing on it",
            !WorldStateManager.Instance.GetFlag(Flags.Cleansed(LoopRoomId)));

        // Put the world back for the next section.
        SaveService.DeleteSave(oldPath);
        Check("the world this section borrowed is handed back", SaveService.Load(restorePath));
        SaveService.DeleteSave(restorePath);
    }

    /// <summary>
    /// Writes a save in the older format, with a <c>ZonePhases</c> field and no cleansed flags.
    /// </summary>
    private static bool WriteLegacySave(string path, EntityState beast)
    {
        using var file = FileAccess.Open(path, FileAccess.ModeFlags.Write);
        if (file == null) return false;

        file.StoreString($@"{{
  ""Version"": 1,
  ""CurrentRoomId"": ""{LoopRoomId}"",
  ""CurrentRealm"": 0,
  ""Resolve"": 100,
  ""Vitality"": 100,
  ""ReturnCampRoomId"": """",
  ""Flags"": {{ ""{LoopBenchFlag}"": true }},
  ""ZonePhases"": {{ ""waystation"": 2 }},
  ""EntityStates"": {{ ""{LoopBeast}"": {(int)beast} }},
  ""Inventory"": {{}},
  ""Stash"": {{}},
  ""DiscoveredBlueprints"": [],
  ""Wounds"": {{}}
}}");
        return true;
    }

    // ---- The wound ledger --------------------------------------------------

    /// <summary>
    /// <c>CombatManager</c>: what a hit is worth, what a body has taken, and what carries over after a
    /// fight.
    /// </summary>
    private static void GateWoundLedger()
    {
        Section("wounds  what a hit is worth, and what survives the fight");

        var combat = CombatManager.Instance;
        var states = EntityStateManager.Instance;

        Check("the manager is registered", combat != null);
        if (combat == null) return;

        combat.ResetAll();

        const string Body = "verify_body_01";
        const string Anchored = "verify_anchored_01";
        const string Cut = "verify_cut_01";
        const string Husk = "verify_husk_01";
        const string Named = "verify_named_01";
        const string Malformed = "verify_malformed_01";
        const int Potency = 10;

        var body = new EntityData
        {
            Id = "verify_body",
            CorruptedName = "Verification Body",
            Durability = 40,
            VulnerableTo = DamageType.Fire,
            ResistantTo = DamageType.Blunt,
            Deals = DamageType.Edge,
        };

        // -- What a hit is worth --
        var weak = CombatManager.DamageAgainst(DamageType.Fire, body, Potency);
        var plain = CombatManager.DamageAgainst(DamageType.Edge, body, Potency);
        var resisted = CombatManager.DamageAgainst(DamageType.Blunt, body, Potency);

        Check("the type it fears hurts more than one it feels nothing about", weak > plain);
        Check("and one it feels nothing about hurts more than the type it resists", plain > resisted);
        Check("a type it neither fears nor resists lands exactly as thrown", plain == Potency);

        // Floored at 1, so that the resisted type never reads as immunity.
        Check("the resisted type still lands for something, so half never reads as immune",
            CombatManager.DamageAgainst(DamageType.Blunt, body, 1) >= 1);

        Check("an untyped hit is not a hit at all",
            CombatManager.DamageAgainst(DamageType.None, body, Potency) == 0);
        Check("and neither is a hit with nothing behind it",
            CombatManager.DamageAgainst(DamageType.Fire, body, 0) == 0);

        // -- The ledger --
        Check("an untouched body carries no wounds", combat.WoundsOn(Body) == 0);
        Check("and is whole", combat.RemainingDurability(Body, body) == body.Durability);
        Check("and is not spent", !combat.IsSpent(Body, body));
        Check("and reads as unmarked", combat.ConditionOf(Body, body) == Condition.Unmarked);

        var dealt = combat.Wound(Body, body, DamageType.Fire, Potency);
        Check("a hit reports what it took off rather than the running total", dealt == weak);
        Check("and the ledger holds it", combat.WoundsOn(Body) == weak);
        Check("and what is left fell by exactly that much",
            combat.RemainingDurability(Body, body) == body.Durability - weak);
        Check("and one hit is not enough to be spent", !combat.IsSpent(Body, body));

        // On a fresh ledger the hit and the total are the same, so check a second hit.
        var second = combat.Wound(Body, body, DamageType.Edge, Potency);
        Check("a second hit reports itself, not the running total", second == plain);
        Check("and the ledger is the sum of the two", combat.WoundsOn(Body) == weak + plain);

        // Overkill must not push the total past durability.
        combat.Wound(Body, body, DamageType.Fire, body.Durability * 10);
        Check("overkill is spent, not banked", combat.WoundsOn(Body) == body.Durability);
        Check("and what is left bottoms out at nothing",
            combat.RemainingDurability(Body, body) == 0);
        Check("and the body is spent", combat.IsSpent(Body, body));

        // -- The condition ladder --
        var backwards = new List<string>();
        var wordless = new List<string>();
        var rungs = new HashSet<Condition>();
        var worst = Condition.Unmarked;

        for (var taken = 0; taken <= body.Durability; taken++)
        {
            combat.ResetAll();
            if (taken > 0) combat.Wound(Body, body, DamageType.Edge, taken);  // neutral, so exact

            var band = combat.ConditionOf(Body, body);
            if (band < worst) backwards.Add($"{taken}/{body.Durability}: {worst}->{band}");
            worst = band;
            rungs.Add(band);

            if (string.IsNullOrWhiteSpace(combat.DescribeCondition(Body, body)))
                wordless.Add($"{taken}/{body.Durability}");
        }

        Check($"the ladder only ever gets worse as damage lands{Listing(backwards)}",
            backwards.Count == 0);
        Check($"and every point of damage on the bar has a word for it{Listing(wordless)}",
            wordless.Count == 0);
        Check("and the far end of it is collapsing", worst == Condition.Collapsing);

        // A word that no wound total can reach means two thresholds have collided.
        Check($"and no rung of the ladder is unreachable ({rungs.Count} of "
            + $"{Enum.GetValues<Condition>().Length} reached)",
            rungs.Count == Enum.GetValues<Condition>().Length);

        // -- Words can be overridden, bands cannot --
        var named = new EntityData { Id = "verify_named", Durability = body.Durability };
        foreach (var w in new[] { "uncracked", "hairlined", "the crown is cracking", "coming apart" })
            named.ConditionWords.Add(w);

        var malformed = new EntityData { Id = "verify_malformed", Durability = body.Durability };
        malformed.ConditionWords.Add("cracked");
        malformed.ConditionWords.Add("crazed");

        combat.ResetAll();
        combat.Wound(Body, body, DamageType.Edge, 30);
        combat.Wound(Named, named, DamageType.Edge, 30);

        Check("a creature's own vocabulary replaces the shared one",
            combat.DescribeCondition(Named, named) == "the crown is cracking");
        Check("and is not the words anything else would have used",
            combat.DescribeCondition(Named, named) != combat.DescribeCondition(Body, body));
        Check("but it does not move the band those words describe",
            combat.ConditionOf(Named, named) == combat.ConditionOf(Body, body));

        // A short array is ignored entirely.
        var partly = new List<string>();
        foreach (var taken in new[] { 15, 38 })
        {
            combat.ResetAll();
            combat.Wound(Body, body, DamageType.Edge, taken);
            combat.Wound(Malformed, malformed, DamageType.Edge, taken);

            var got = combat.DescribeCondition(Malformed, malformed);
            if (got != combat.DescribeCondition(Body, body)) partly.Add($"{taken}: \"{got}\"");
        }

        Check($"a wrong-length vocabulary is ignored outright, at both ends of it{Listing(partly)}",
            partly.Count == 0);

        // -- What survives a fight --
        combat.ResetAll();
        states.SetState(Anchored, EntityState.Corrupted);
        states.SetState(Husk, EntityState.Severed);
        states.SetState(Cut, EntityState.Corrupted);

        combat.Wound(Anchored, body, DamageType.Edge, 20);
        combat.Wound(Husk, body, DamageType.Edge, 20);
        combat.Wound(Cut, body, DamageType.Edge, 20);

        Check("wounds stand while the fight is still on",
            combat.WoundsOn(Anchored) == 20 && combat.WoundsOn(Husk) == 20);

        states.Sever(Cut);

        combat.SettleEngagement(Anchored);
        combat.SettleEngagement(Husk);
        combat.SettleEngagement(Cut);

        Check("an anchored body closes its wounds when the engagement ends",
            combat.WoundsOn(Anchored) == 0);
        Check("and a severed one keeps them, so cleanup can be spread across visits",
            combat.WoundsOn(Husk) == 20);
        Check("and severing mid-fight keeps what the fight already cost",
            combat.WoundsOn(Cut) == 20);

        // -- Persistence --
        const string path = "user://verify_wounds.json";

        Check("a save carrying wounds writes", SaveService.Save(path));

        combat.ResetAll();
        Check("the ledger was actually cleared", combat.WoundsOn(Husk) == 0);

        Check("and the save reads back", SaveService.Load(path));
        Check("a severed body's wounds survive the file", combat.WoundsOn(Husk) == 20);
        Check("and an anchored body's do not, because they never reached disk",
            combat.WoundsOn(Anchored) == 0);

        SaveService.DeleteSave(path);
        combat.ResetAll();

        // -- Closing part of a wound --
        const string Mended = "verify_mended_01";

        combat.Wound(Mended, body, DamageType.Edge, 20);
        Check("closing part of a wound leaves the rest standing",
            combat.Mend(Mended, 5) == 5 && combat.WoundsOn(Mended) == 15);
        Check("and asking for more than stands closes only what stood, rather than running past nothing",
            combat.Mend(Mended, 500) == 15 && combat.WoundsOn(Mended) == 0);

        // Mended to nothing has to look the same as never fought.
        Check("and a body closed all the way is absent from the ledger rather than a zero in it",
            !combat.ExportWounds().ContainsKey(Mended));

        Check("a body carrying nothing has nothing to close, and says so",
            combat.Mend(Mended, 10) == 0 && combat.WoundsOn(Mended) == 0);
        Check("and neither has one nobody ever fought", combat.Mend("verify_no_such_body_at_all", 10) == 0);

        combat.Wound(Mended, body, DamageType.Edge, 20);
        Check("closing nothing moves nothing, so a creature with no aura cannot narrate a heal",
            combat.Mend(Mended, 0) == 0 && combat.Mend(Mended, -5) == 0
            && combat.WoundsOn(Mended) == 20);

        combat.ResetAll();
    }

    // ---- Camps -----------------------------------------------------------

    /// <summary>
    /// Camps: the bench that makes a room safe, the shared cache, and what a collapse costs.
    /// </summary>
    private static void GateCamps()
    {
        Section("camps  the bench, the cache, and what a collapse costs");

        var camp = CampManager.Instance;
        var nav = NavigationManager.Instance;
        var inv = InventoryCraftingManager.Instance;
        var vitality = VitalityManager.Instance;
        var resolve = ResolveManager.Instance;

        Check("the manager is registered", camp != null);
        if (camp == null) return;

        camp.ResetAll();
        inv.ResetAll();
        SetRealm(GameRealm.Waking);

        // -- What makes a room a camp --
        Check("a room holding a workbench is a camp", CampManager.IsCamp("verify_camp"));
        Check("a room without one is not", !CampManager.IsCamp("verify_wilds"));
        Check("an unregistered room is not", !CampManager.IsCamp("no_such_room_anywhere"));
        Check("and neither is nothing at all", !CampManager.IsCamp((RoomData)null));

        // -- Out in the open --
        nav.GoToRoom("verify_wilds");
        Check("standing on open ground is not being at camp", !camp.AtCamp);
        Check("and nothing has bound a return point yet", camp.ReturnCampRoomId == "");

        // -- Crafting needs a bench --
        inv.AddItem("herb_bitterroot", 5);
        inv.AddItem("mat_tallow", 5);
        Check("a full satchel still will not craft in the open",
            !inv.CanCraft("recipe_salve_clearmind"));
        Check("and the refusal names the venue, not the materials",
            inv.Inspect("recipe_salve_clearmind") == CraftBlock.NotAtStation);

        // An unlearned recipe must stay Unknown even away from a bench.
        var gated = new RecipeData
        {
            Id = "verify_camp_gated",
            OutputItemId = "salve_clearmind",
            RequiredBlueprintId = "lore_verify_camp_page",
        };
        gated.Inputs.Add(new RecipeIngredient { ItemId = "herb_bitterroot", Amount = 1 });
        inv.DebugRegisterRecipe(gated);
        Check("an unlearned recipe stays unknown rather than complaining about the venue",
            inv.Inspect("verify_camp_gated") == CraftBlock.Unknown);

        // -- The cache needs a bench too --
        Check("the cache will not take a deposit in the open",
            inv.InspectDeposit("herb_bitterroot") == StashBlock.NotAtCamp);
        Check("attempting one anyway does nothing",
            !inv.Deposit("herb_bitterroot") && inv.GetCount("herb_bitterroot") == 5);
        Check("nor will it hand anything back",
            inv.InspectWithdraw("herb_bitterroot") == StashBlock.NotAtCamp);
        Check("and an item that does not exist is its own kind of no",
            inv.InspectDeposit("no_such_item_at_all") == StashBlock.NoSuchItem);

        // -- Arriving --
        vitality.SetTo(vitality.Max - 40f);
        resolve.SetTo(resolve.Max * 0.4f);

        nav.GoToRoom("verify_camp");
        Check("reaching a bench is being at camp", camp.AtCamp);
        Check("and arriving refills the body", Mathf.IsEqualApprox(vitality.Current, vitality.Max));
        Check("and the nerve", Mathf.IsEqualApprox(resolve.Current, resolve.Max));
        Check("and binds where you wake, with no claim to click",
            camp.ReturnCampRoomId == "verify_camp");

        // -- A stale RoomEntered payload --
        nav.GoToRoom("verify_wilds");
        vitality.SetTo(vitality.Max - 30f);
        EventBus.Instance.EmitRoomEntered("verify_camp");
        Check("a stale arrival at a camp is ignored",
            Mathf.IsEqualApprox(vitality.Current, vitality.Max - 30f));

        // -- Inside the Dream --
        nav.GoToRoom("verify_camp");
        SetRealm(GameRealm.Dream);
        Check("the realm alone does not close the bench", camp.AtCamp);
        SetRealm(GameRealm.Waking);

        nav.GoToRoom(StationRoomId);
        Check("a room can be a venue without being a camp", !camp.AtCamp);
        Check("and its recipe is makeable there", inv.Inspect(StationRecipeId) == CraftBlock.None);
        SetRealm(GameRealm.Waking);

        // -- One cache, reachable from every bench --
        nav.GoToRoom("verify_camp");
        Check("the cache takes a deposit at a bench", inv.Deposit("herb_bitterroot", 2));
        Check("the satchel is lighter by exactly that", inv.GetCount("herb_bitterroot") == 3);
        Check("and the cache heavier by it", inv.GetStashCount("herb_bitterroot") == 2);
        Check("depositing more than you carry is refused",
            inv.InspectDeposit("herb_bitterroot", 99) == StashBlock.NotEnough);
        Check("and attempting it takes nothing",
            !inv.Deposit("herb_bitterroot", 99) && inv.GetCount("herb_bitterroot") == 3);
        Check("withdrawing more than you cached is refused",
            inv.InspectWithdraw("herb_bitterroot", 99) == StashBlock.NotEnough);

        nav.GoToRoom("verify_camp_two");
        Check("a second bench is a camp too", camp.AtCamp);
        Check("and the return point follows you to the newest one",
            camp.ReturnCampRoomId == "verify_camp_two");
        Check("the same cache is open at the other bench",
            inv.GetStashCount("herb_bitterroot") == 2);
        Check("and gives it back there", inv.Withdraw("herb_bitterroot", 2));
        Check("the satchel has it again", inv.GetCount("herb_bitterroot") == 5);
        Check("and the cache is empty", inv.GetStashCount("herb_bitterroot") == 0);

        // -- With a bench, the same recipe goes through --
        Check("a bench is the only thing the recipe was missing",
            inv.Inspect("recipe_salve_clearmind") == CraftBlock.None);
        Check("and it can actually be made here", inv.Craft("recipe_salve_clearmind"));

        // -- What a collapse costs --
        inv.ResetAll();
        inv.AddItem("herb_bitterroot", 3);  // a farmable common
        inv.AddItem("catalyst_ashincense", 1);  // a craftable catalyst
        inv.AddItem("salve_clearmind", 2);  // finite
        inv.AddItem("herb_graveflower", 2);
        inv.AddItem("mat_cairnstone", 1);
        inv.AddItem("herb_graveflower", 4);
        Check("something is put in the cache before dying", inv.Deposit("herb_graveflower", 4));

        nav.GoToRoom("verify_wilds");
        vitality.SetTo(vitality.Max - 10f);
        resolve.SetTo(resolve.Max * 0.3f);
        vitality.Damage(9999f);

        Check("collapsing wakes you at the last bench you stood at",
            nav.CurrentRoomId == "verify_camp_two");
        Check("with the body back", Mathf.IsEqualApprox(vitality.Current, vitality.Max));
        Check("and the nerve back", Mathf.IsEqualApprox(resolve.Current, resolve.Max));
        // -- Nothing is lost --
        Check("nothing in the satchel was taken by the collapse",
            inv.GetCount("herb_bitterroot") == 3 &&
            inv.GetCount("catalyst_ashincense") == 1 &&
            inv.GetCount("salve_clearmind") == 2);
        Check("least of all the two the world holds a fixed number of",
            inv.GetCount("herb_graveflower") == 2 && inv.GetCount("mat_cairnstone") == 1);
        Check("and dying does not reach into the cache either",
            inv.GetStashCount("herb_graveflower") == 4);

        // -- Collapsing before finding a camp --
        camp.ResetAll();
        nav.GoToRoom("verify_wilds");
        vitality.SetTo(vitality.Max - 50f);
        camp.RespawnAtCamp();
        Check("with no camp found yet you wake where the game started",
            nav.CurrentRoomId == GameConfig.StartingRoomId);
        Check("and still get up off the ground",
            Mathf.IsEqualApprox(vitality.Current, vitality.Max));

        // -- Save round trip --
        const string path = "user://verify_camps.json";

        nav.GoToRoom("verify_camp");
        inv.ResetAll();
        inv.AddItem("mat_tallow", 3);
        Check("something is cached for the round trip", inv.Deposit("mat_tallow", 3));
        nav.GoToRoom("verify_wilds");
        Check("the camp save writes", SaveService.Save(path));

        camp.ResetAll();
        inv.ResetAll();
        Check("the return point was actually cleared", camp.ReturnCampRoomId == "");
        Check("and the cache with it", inv.GetStashCount("mat_tallow") == 0);

        Check("the camp save loads", SaveService.Load(path));
        Check("and it puts you back on open ground, where nothing can rebind",
            nav.CurrentRoomId == "verify_wilds");
        Check("so the return point came out of the file", camp.ReturnCampRoomId == "verify_camp");
        Check("and so did the cache", inv.GetStashCount("mat_tallow") == 3);

        SaveService.DeleteSave(path);

        // Left at a bench with an empty satchel, because the crafting section starts from there.
        inv.ResetAll();
        nav.GoToRoom("verify_camp");
        vitality.ResetAll();
        resolve.SetTo(resolve.Max);
        Check("the gates below are left standing at a bench", camp.AtCamp);
    }

    /// <summary>
    /// Registers the rooms and pockets the checks run in. All are prefixed <c>verify_</c>, so that the
    /// content sweeps skip them.
    /// </summary>
    private static void RegisterVerifyRooms()
    {
        var nav = NavigationManager.Instance;
        if (nav == null) return;

        nav.DebugRegisterRoom(VerifyRoom("verify_camp", "A Bench Under Canvas", withBench: true));
        nav.DebugRegisterRoom(VerifyRoom("verify_camp_two", "A Second Bench", withBench: true));
        nav.DebugRegisterRoom(VerifyRoom("verify_wilds", "Open Ground", withBench: false));
        nav.DebugRegisterRoom(VerifyRoom(StationRoomId, "A Mortar In The Open",
            withBench: false, station: StationId));

        nav.DebugRegisterRoom(CueRoom("verify_cues", painted: false));
        nav.DebugRegisterRoom(CueRoom("verify_cues_painted", painted: true));

        nav.DebugRegisterRoom(BlightRoom("verify_blighted", withCreature: false));
        nav.DebugRegisterRoom(BlightRoom("verify_held", withCreature: true));

        nav.DebugRegisterRoom(ArenaRoom());
        nav.DebugRegisterRoom(PocketDoorRoom());

        nav.DebugRegisterRoom(LoopRoom());
        nav.DebugRegisterRoom(LoopInnerRoom());

        // A pocket for the travel checks to be refused inside.
        PocketManager.Instance?.DebugRegisterPocket(new PocketData
        {
            Id = TravelPocketId,
            DisplayName = "Somewhere Else",
            Kind = PocketKind.Knowledge,
        });
    }

    /// <summary>
    /// Fixture for <see cref="GateEncounters"/>: one screen with seven bodies, each built to test one
    /// thing.
    /// </summary>
    private static RoomData ArenaRoom()
    {
        var room = new RoomData
        {
            Id = ArenaRoomId,
            DisplayName = "Somewhere To Fight",
            ChapterId = "verify",
        };

        // Frail enough to fall to the weakest attack in the game.
        var husk = Arena("verify_arena_husk", GameConfig.BareHandedPotency, purifiedName: "");
        var person = Arena("verify_arena_person", GameConfig.BareHandedPotency, purifiedName: "Somebody");

        // Durable enough that nothing below finishes it by accident.
        var tough = Arena("verify_arena_tough", ArenaDurable, purifiedName: "Somebody");
        tough.VulnerableTo = DamageType.Edge;
        tough.ResistantTo = DamageType.Blunt;

        // These two differ only in the damage type they deal, for the armour test.
        var edged = Arena("verify_arena_edged", ArenaDurable, purifiedName: "Somebody");
        edged.VulnerableTo = DamageType.Blunt;
        edged.ResistantTo = DamageType.Caustic;
        edged.Deals = DamageType.Edge;
        edged.Damage = ArenaBlow;

        var burning = Arena("verify_arena_burning", ArenaDurable, purifiedName: "Somebody");
        burning.VulnerableTo = DamageType.Blunt;
        burning.ResistantTo = DamageType.Caustic;
        burning.Deals = DamageType.Fire;
        burning.Damage = ArenaBlow;

        // The one the fight screen section uses, so it has to fall in a few turns.
        var shown = Arena("verify_arena_shown", 30, purifiedName: "Somebody");
        shown.VulnerableTo = DamageType.Fire;
        shown.Deals = DamageType.Caustic;
        shown.Damage = 1;

        // The only bodies with an aura. Two placements of one EntityData, so that they can differ in state
        // alone.
        var anchored = Arena("verify_arena_anchored", ArenaAnchoredDurability, purifiedName: "Somebody");
        anchored.VulnerableTo = DamageType.Edge;
        anchored.CorruptionAura = ArenaAura;

        var faint = Arena("verify_arena_faint", ArenaSlight, purifiedName: "Somebody");
        faint.CorruptionAura = ArenaAura;

        room.Entities.Add(new EntityPlacement { InstanceId = ArenaBeast, Entity = husk });
        room.Entities.Add(new EntityPlacement { InstanceId = ArenaFreed, Entity = person });
        room.Entities.Add(new EntityPlacement { InstanceId = ArenaKilled, Entity = person });
        room.Entities.Add(new EntityPlacement { InstanceId = ArenaTough, Entity = tough });
        room.Entities.Add(new EntityPlacement { InstanceId = ArenaCut, Entity = tough });
        room.Entities.Add(new EntityPlacement { InstanceId = ArenaHitter, Entity = edged });
        room.Entities.Add(new EntityPlacement { InstanceId = ArenaBurner, Entity = burning });
        room.Entities.Add(new EntityPlacement { InstanceId = ArenaShown, Entity = shown });
        room.Entities.Add(new EntityPlacement { InstanceId = ArenaAnchored, Entity = anchored });
        room.Entities.Add(new EntityPlacement { InstanceId = ArenaLoosed, Entity = anchored });
        room.Entities.Add(new EntityPlacement { InstanceId = ArenaFaint, Entity = faint });

        // A way out, to check that leaving ends the fight.
        room.Hotspots.Add(new HotspotData
        {
            Id = ArenaDoor,
            Label = "A Way Out",
            Kind = HotspotKind.Navigate,
            TargetRoomId = "verify_wilds",
        });

        return room;
    }

    /// <summary>A body with only the fields the checks need.</summary>
    private static EntityData Arena(string id, int durability, string purifiedName) => new()
    {
        Id = id,
        CorruptedName = "Something In The Way",
        PurifiedName = purifiedName,
        Durability = durability,
        Deals = DamageType.None,
        Damage = 0,
    };

    private const string ArenaRoomId = "verify_arena";

    private const string ArenaBeast = "verify.arena_beast";
    private const string ArenaFreed = "verify.arena_freed";
    private const string ArenaKilled = "verify.arena_killed";
    private const string ArenaTough = "verify.arena_tough";
    private const string ArenaCut = "verify.arena_cut";
    private const string ArenaHitter = "verify.arena_hitter";
    private const string ArenaBurner = "verify.arena_burner";
    private const string ArenaShown = "verify.arena_shown";
    private const string ArenaAnchored = "verify.arena_anchored";
    private const string ArenaLoosed = "verify.arena_loosed";
    private const string ArenaFaint = "verify.arena_faint";

    private const string ArenaDoor = "verify_arena_door";

    /// <summary>Enough that no sequence of strikes below can finish one of the durable bodies.</summary>
    private const int ArenaDurable = 400;

    /// <summary>What the two hitters hit for. Even, so that halving it gives a whole number.</summary>
    private const int ArenaBlow = 10;

    /// <summary>The fixture bosses' aura: a quarter of the bar per player turn.</summary>
    private const float ArenaAura = 0.25f;

    /// <summary>A body so slight that its regeneration rounds to nothing.</summary>
    private const int ArenaSlight = 8;

    /// <summary>Half of <see cref="ArenaDurable"/>, so that the axe outpaces the regeneration.</summary>
    private const int ArenaAnchoredDurability = ArenaDurable / 2;

    /// <summary>
    /// Fixture for the core loop: a barred road, a creature barring it, a two-step puzzle, and a harvest
    /// node that appears once the screen is clean.
    /// </summary>
    private static RoomData LoopRoom()
    {
        var room = new RoomData
        {
            Id = LoopRoomId,
            DisplayName = "The Road, Barred",
            ChapterId = "verify",
        };

        room.Entities.Add(new EntityPlacement { InstanceId = LoopBeast, Entity = LoopCreature() });

        // Blocked by the creature while it is Corrupted.
        room.Hotspots.Add(new HotspotData
        {
            Id = LoopDoor,
            Label = "Further In",
            Kind = HotspotKind.Navigate,
            TargetRoomId = LoopInnerRoomId,
            BlockedByEntityId = LoopBeast,
            BlockedText = "verify: it is in the way.",
        });

        // Can only be searched once.
        room.Hotspots.Add(new HotspotData
        {
            Id = LoopCairn,
            Label = "Something Piled Up",
            Kind = HotspotKind.Interact,
            ExamineText = "verify: there is something under it.",
            RequiredFlag = LoopRelicFlag,
            RequiredFlagValue = false,
            SetsFlag = LoopRelicFlag,
        });

        // Hidden until the cairn is searched.
        room.Hotspots.Add(new HotspotData
        {
            Id = LoopRelic,
            Label = "The Thing Under It",
            Kind = HotspotKind.Interact,
            RequiredFlag = LoopRelicFlag,
        });

        // The reward, which does not exist until the screen is clean.
        room.Hotspots.Add(new HotspotData
        {
            Id = LoopHarvest,
            Label = "Something Growing",
            Kind = HotspotKind.Harvest,
            ItemId = "herb_bitterroot",
            ItemAmount = 1,
            RequiredFlag = Flags.Cleansed(LoopRoomId),
        });

        return room;
    }

    /// <summary>
    /// Fixture for the core loop: the room behind the barred door, with a bench and a harvest node that can
    /// be taken once.
    /// </summary>
    private static RoomData LoopInnerRoom()
    {
        var room = new RoomData
        {
            Id = LoopInnerRoomId,
            DisplayName = "Behind The Road",
            ChapterId = "verify",
        };

        room.Hotspots.Add(new HotspotData
        {
            Id = LoopInnerDoor,
            Label = "Back Out",
            Kind = HotspotKind.Navigate,
            TargetRoomId = LoopRoomId,
        });

        room.Hotspots.Add(new HotspotData
        {
            Id = LoopInnerHarvest,
            Label = "Something Growing",
            Kind = HotspotKind.Harvest,
            ItemId = "herb_bitterroot",
            ItemAmount = 1,
        });

        room.Hotspots.Add(new HotspotData
        {
            Id = LoopInnerBench,
            Label = "Your Workbench",
            Kind = HotspotKind.Workbench,
            SetsFlag = LoopBenchFlag,
        });

        return room;
    }

    /// <summary>The creature in the road.</summary>
    private static EntityData LoopCreature() => new()
    {
        Id = "verify_loop_creature",
        CorruptedName = LoopCorruptedName,
        PurifiedName = LoopPurifiedName,
        HarvestItemId = "mat_tallow",
        Deals = DamageType.None,
        Damage = 0,
    };

    private const string LoopRoomId = "verify_loop";
    private const string LoopInnerRoomId = "verify_loop_inner";

    private const string LoopDoor = "verify_loop_door";
    private const string LoopCairn = "verify_loop_cairn";
    private const string LoopRelic = "verify_loop_relic";
    private const string LoopHarvest = "verify_loop_harvest";

    private const string LoopInnerDoor = "verify_loop_inner_door";
    private const string LoopInnerHarvest = "verify_loop_inner_harvest";
    private const string LoopInnerBench = "verify_loop_inner_bench";

    private const string LoopRelicFlag = "verify.loop.relic_found";
    private const string LoopBenchFlag = "verify.loop.bench_found";

    /// <summary>The two names <c>Resolve</c> chooses between.</summary>
    private const string LoopCorruptedName = "Something In The Road";
    private const string LoopPurifiedName = "A Plain Animal";


    /// <summary>
    /// Fixture for <see cref="GateMending"/>: one blight and, optionally, one creature on the same screen.
    /// </summary>
    private static RoomData BlightRoom(string id, bool withCreature)
    {
        var room = new RoomData { Id = id, DisplayName = "Broken Ground", ChapterId = "verify" };

        room.Hotspots.Add(new HotspotData
        {
            Id = $"{id}_blight",
            Label = "Something Broken",
            Kind = HotspotKind.Mend,
            ItemId = "herb_graveflower",
            ItemAmount = 1,
            MendPuzzle = new MendPuzzleData
            {
                Prompt = "verify: put it back together.",
                Parts = new[] { "the near end", "the far end", "the piece that is wrong" },
                Solution = new[] { 2, 0 },
            },
        });

        if (withCreature)
            room.Entities.Add(new EntityPlacement { InstanceId = HeldCreature });

        return room;
    }

    private const string HeldCreature = "verify.held_01";

    /// <summary>
    /// Fixture for <see cref="GatePlaceholderCues"/>: an open hotspot, a door, a hotspot shut by a flag,
    /// and a harvest node already taken.
    /// </summary>
    private static RoomData CueRoom(string id, bool painted)
    {
        var room = new RoomData
        {
            Id = id,
            DisplayName = painted ? "A Painted Screen" : "An Unpainted Screen",
            ChapterId = "verify",
        };

        if (painted)
            room.WakingBackground = ImageTexture.CreateFromImage(
                Image.CreateEmpty(4, 4, false, Image.Format.Rgba8));

        room.Hotspots.Add(new HotspotData
        {
            Id = $"{id}_door",
            Label = "A Way Out",
            Kind = HotspotKind.Navigate,
            TargetRoomId = "verify_wilds",
        });

        room.Hotspots.Add(new HotspotData
        {
            Id = $"{id}_open",
            Label = "Something Open",
            Kind = HotspotKind.Examine,
            ExamineText = "verify: scenery.",
        });

        room.Hotspots.Add(new HotspotData
        {
            Id = $"{id}_shut",
            Label = "Something Shut",
            Kind = HotspotKind.Harvest,
            ItemId = "herb_bitterroot",
            ItemAmount = 1,
            RequiredFlag = CueShutFlag,
        });

        room.Hotspots.Add(new HotspotData
        {
            Id = $"{id}_spent",
            Label = "Something Already Taken",
            Kind = HotspotKind.Harvest,
            ItemId = "herb_bitterroot",
            ItemAmount = 1,
            HarvestedFlag = CueSpentFlag,
        });

        return room;
    }

    private const string CueShutFlag = "verify.cues.opened";
    private const string CueSpentFlag = "verify.cues.taken";

    /// <summary>A room built in code for <see cref="GateCamps"/>.</summary>
    private static RoomData VerifyRoom(string id, string displayName, bool withBench,
        string station = "")
    {
        var room = new RoomData { Id = id, DisplayName = displayName, ChapterId = "verify" };

        room.Hotspots.Add(new HotspotData
        {
            Id = $"{id}_look",
            Label = "Nothing In Particular",
            Kind = HotspotKind.Interact,
            ExamineText = "verify: scenery.",
        });

        if (withBench)
        {
            room.Hotspots.Add(new HotspotData
            {
                Id = $"{id}_bench",
                Label = "Your Workbench",
                Kind = HotspotKind.Workbench,
            });
        }

        if (!string.IsNullOrEmpty(station))
        {
            room.Hotspots.Add(new HotspotData
            {
                Id = $"{id}_station",
                Label = "A Station",
                Kind = HotspotKind.Station,
                StationId = station,
            });
        }

        return room;
    }

    /// <summary>A field station on ground that is not a camp.</summary>
    private const string StationRoomId = "verify_station";
    private const string StationId = "mortar";
    private const string StationRecipeId = "recipe_salve_clearmind";

    // ---- Authored content ------------------------------------------------

    /// <summary>The satchel panel: opening, slots, selection, tabs and the three verb buttons.</summary>
    private static void GateInventoryPanel()
    {
        Section("inventory panel  the satchel on screen");

        var panel = _hud?.Inventory;
        Check("the panel scene loaded and reached the Hud", panel != null);
        if (panel == null) return;

        var inv = InventoryCraftingManager.Instance;
        var vitality = VitalityManager.Instance;
        Check("its managers are present", inv != null && vitality != null);
        if (inv == null || vitality == null) return;

        // -- Opening and closing --
        Check("it starts closed", !panel.IsOpen);

        panel.Open();
        Check("Open puts it up", panel.IsOpen);

        panel.Close();
        Check("Close takes it down", !panel.IsOpen);

        panel.Toggle();
        Check("Toggle opens from closed", panel.IsOpen);
        panel.Toggle();
        Check("and closes from open", !panel.IsOpen);

        // -- One slot per stack --
        inv.ResetAll();
        panel.Open();
        Check("an empty satchel draws no slots", panel.SlotCount == 0);

        inv.AddItem("herb_bitterroot", 3);
        Check("a stack appears as one slot", panel.SlotCount == 1);

        inv.AddItem("salve_clearmind", 1);
        Check("a second kind is a second slot", panel.SlotCount == 2);

        // Quantity lives on the slot, so this must not add a third.
        inv.AddItem("herb_bitterroot", 2);
        Check("more of the same is still one slot", panel.SlotCount == 2);

        inv.RemoveItem("herb_bitterroot", 5);
        Check("a stack spent to nothing loses its slot", panel.SlotCount == 1);

        // Two paths to a correct grid: rebuilt at once while open, and on the next Open while closed.
        panel.Close();
        inv.AddItem("mat_tallow", 1);
        panel.Open();
        Check("a pickup made while it was down is there on opening", panel.SlotCount == 2);
        inv.RemoveItem("mat_tallow", 1);
        Check("and the grid is back to one when it goes", panel.SlotCount == 1);

        // A load replaces the whole satchel while the panel is closed.
        panel.Close();
        inv.ImportStacks(new Dictionary<string, int> { ["salve_clearmind"] = 1, ["mat_tallow"] = 2 });
        panel.Open();
        Check("a loaded satchel draws the loaded stacks", panel.SlotCount == 2);
        Check("and nothing of the old one survives", !inv.Has("herb_bitterroot"));

        // -- The detail column --
        panel.DebugSelect("");
        Check("nothing is selected to begin with", panel.SelectedItemId == "");
        Check("and the Use button is dead", !panel.UseEnabled);

        vitality.ResetAll();
        vitality.Damage(30f);

        panel.DebugSelect("salve_clearmind");
        Check("selecting a salve names it", panel.DetailName == inv.GetItem("salve_clearmind").DisplayName);
        Check("and a wounded body can use it", panel.UseEnabled);

        // The panel must react to Vitality as well as to the satchel.
        vitality.Restore(9999f);
        Check("healing to full greys the button with the satchel untouched", !panel.UseEnabled);

        vitality.Damage(30f);
        Check("and wounding again brings it back", panel.UseEnabled);

        inv.AddItem("herb_bitterroot", 1);
        panel.DebugSelect("herb_bitterroot");
        Check("a raw reagent is named but not usable",
            panel.DetailName == inv.GetItem("herb_bitterroot").DisplayName && !panel.UseEnabled);

        // -- Spending the selection --
        panel.DebugSelect("salve_clearmind");
        var before = vitality.Current;
        var slotsBefore = panel.SlotCount;
        Check("using it from the panel spends the item", inv.UseItem("salve_clearmind"));
        Check("and treats the wound", vitality.Current > before);
        Check("the spent stack takes the selection with it", panel.SelectedItemId == "");
        Check("and its slot is gone", panel.SlotCount == slotsBefore - 1);

        // -- Reading a tile without hovering --
        inv.ResetAll();
        inv.AddItem("salve_clearmind", 2);
        inv.AddItem("herb_bitterroot", 1);
        panel.Open();

        var names = panel.SlotNames.ToList();
        Check("every drawn slot carries a caption", names.Count == panel.SlotCount && names.All(n => n != ""));
        Check("and it is the item's display name, not its id",
            names.Contains(inv.GetItem("salve_clearmind").DisplayName) &&
            names.Contains(inv.GetItem("herb_bitterroot").DisplayName));

        Check("a stack count is drawn dark enough to read against a pale swatch", panel.SlotCountsAreLegible);
        // The code override steps aside once the scene sets a colour.
        Check("and the code override defers to a colour the scene sets", InventoryPanel.CountColourDefersToTheScene());

        // -- Where the caption and the count sit on the tile --
        var (caption, count, swatch) = InventoryPanel.CaptionLayoutOnATile();
        Check("the caption band is at least as wide as the swatch it labels", caption.Size.X >= swatch.Size.X);
        Check("and the stack count sits on the swatch rather than off its corner", swatch.Encloses(count));
        Check("with the caption and the count clear of one another", !caption.Intersects(count));
        Check("and the count sits above the caption rather than beside it", count.End.Y <= caption.Position.Y);
        Check("with the count the same few pixels in from both of the swatch's near edges",
            Mathf.IsEqualApprox(swatch.End.X - count.End.X, InventoryPanel.CountInset) &&
            Mathf.IsEqualApprox(swatch.End.Y - count.End.Y, InventoryPanel.CountInset));
        Check("and the swatch a square, since squaring it is what narrowing it is for",
            Mathf.IsEqualApprox(swatch.Size.X, swatch.Size.Y));

        // -- The tab strip --
        Check("All is the tab on a satchel nobody has touched", panel.ActiveTabLabel == InventoryPanel.AllTabLabel);
        Check("and under it the grid is still one slot per held stack", panel.SlotCount == 2);

        Check("the two kinds carried each get a tab, beside All", panel.TabCount == 3);

        Check("and Lore gets none, because he is carrying no page",
            !panel.TabbedCategories.Contains(ItemCategory.Lore));

        panel.DebugSelectTab(ItemCategory.Salve);
        Check("a tab narrows the grid to its kind", panel.SlotCount == 1);
        Check("and says which kind that is in the player's word", panel.ActiveTabLabel == "Salves");
        Check("the one slot left is the salve",
            panel.SlotNames.Single() == inv.GetItem("salve_clearmind").DisplayName);

        // The selection survives being filtered out of the grid.
        panel.DebugSelect("herb_bitterroot");
        panel.DebugSelectTab(ItemCategory.Salve);
        Check("an item filtered out of the grid keeps the detail column",
            panel.DetailName == inv.GetItem("herb_bitterroot").DisplayName);

        panel.DebugSelectTab(null);
        Check("All puts everything back", panel.SlotCount == 2);

        // A tab arrives with the first item of its kind and leaves with the last.
        inv.AddItem("trap_snare", 1);
        Check("a new kind brings a tab with it", panel.TabCount == 4 &&
            panel.TabbedCategories.Contains(ItemCategory.Trap));

        panel.DebugSelectTab(ItemCategory.Trap);
        inv.RemoveItem("trap_snare", 1);
        Check("spending the last of a kind takes its tab away", panel.TabCount == 3 &&
            !panel.TabbedCategories.Contains(ItemCategory.Trap));
        // Otherwise the grid would be empty with no obvious way out.
        Check("and the filter it was holding falls back to All",
            panel.ActiveTabLabel == InventoryPanel.AllTabLabel && panel.SlotCount == 2);

        // -- The Lore tab --
        inv.AddItem("lore_craft_edges", 1);
        Check("a page authored in data/ is a thing he can actually be handed",
            inv.Has("lore_craft_edges"));

        Check("carrying a page brings the Lore tab with it", panel.TabCount == 4 &&
            panel.TabbedCategories.Contains(ItemCategory.Lore));

        panel.DebugSelectTab(ItemCategory.Lore);
        Check("and the tab is no dead end — the page is drawn under it",
            panel.SlotCount == 1 && panel.SlotNames.Single() == inv.DisplayNameOf("lore_craft_edges"));
        Check("under the player's word for the shelf", panel.ActiveTabLabel == "Lore");

        inv.RemoveItem("lore_craft_edges", 1);
        Check("and it leaves with the last page, putting the strip back",
            panel.TabCount == 3 && panel.SlotCount == 2 &&
            !panel.TabbedCategories.Contains(ItemCategory.Lore));
        Check("though what it taught stays taught", inv.IsDiscovered("lore_craft_edges"));

        // -- The Set button --
        var nav = NavigationManager.Instance;
        var encounters = EncounterManager.Instance;
        Check("the room and the encounter managers are present", nav != null && encounters != null);
        if (nav == null || encounters == null) return;

        var cameFrom = nav.CurrentRoomId;
        inv.ResetAll();
        encounters.ResetAll();

        // Derived from the catalogue, so a new trap needs no edit here.
        var setTraps = inv.Catalogue.Values
            .Where(i => i != null && i.Category == ItemCategory.Trap && !string.IsNullOrEmpty(i.Id))
            .Select(i => i.Id).OrderBy(id => id).ToList();
        Check($"the arsenal has more traps than a creature has sites ({setTraps.Count} traps, "
            + $"{GameConfig.RigSlotsPerFight} sites)",
            setTraps.Count > GameConfig.RigSlotsPerFight);
        if (setTraps.Count <= GameConfig.RigSlotsPerFight) return;

        foreach (var id in setTraps) inv.AddItem(id, 1);
        inv.AddItem("herb_bitterroot", 1);

        // Empty ground first, where the button must refuse.
        Check("open ground is walkable", nav.GoToRoom("verify_wilds") && nav.CurrentRoomId == "verify_wilds");
        Check("and nothing is standing on it", nav.SoleCreatureHere() == null);

        panel.Open();
        panel.DebugSelect(setTraps[0]);
        Check("a trap in hand with nothing to set it against is dead", !panel.SetEnabled);

        // Pressed while greyed, on purpose.
        Check("the button is there to be pressed at all", panel.DebugPressSet());
        Check("and pressing it anyway sets nothing, because the manager refuses too",
            nav.SoleCreatureHere() == null && encounters.RiggedAgainst(LoopBeast).Count == 0);

        panel.Close();
        Check("the road is walkable", nav.GoToRoom(LoopRoomId) && nav.CurrentRoomId == LoopRoomId);
        Check("and one body is standing in it",
            nav.SoleCreatureHere()?.InstanceId == LoopBeast);

        panel.Open();
        panel.DebugSelect(setTraps[0]);
        Check("the same trap on a screen with a body on it is live", panel.SetEnabled);

        panel.DebugSelect("herb_bitterroot");
        Check("but a reagent is not something you can set", !panel.SetEnabled);

        panel.DebugSelect(setTraps[0]);
        Check("pressing it puts the trap on the body",
            panel.DebugPressSet() && encounters.RiggedAgainst(LoopBeast).SequenceEqual(new[] { setTraps[0] }));

        // The button has to update even though no stack moved.
        Check("and the button greys itself behind the press, with no stack having moved",
            !panel.SetEnabled && inv.Has(setTraps[0]));

        for (var i = 1; i < GameConfig.RigSlotsPerFight; i++)
        {
            panel.DebugSelect(setTraps[i]);
            panel.DebugPressSet();
        }
        Check($"the sites fill to the dial's own number "
            + $"({encounters.RiggedAgainst(LoopBeast).Count} of {GameConfig.RigSlotsPerFight})",
            encounters.RiggedAgainst(LoopBeast).Count == GameConfig.RigSlotsPerFight);

        panel.DebugSelect(setTraps[GameConfig.RigSlotsPerFight]);
        Check("and the next trap is dead with nowhere to put it", !panel.SetEnabled);
        Check("pressing it changes nothing",
            panel.DebugPressSet() &&
            encounters.RiggedAgainst(LoopBeast).Count == GameConfig.RigSlotsPerFight);

        // Put everything back.
        encounters.ResetAll();
        inv.ResetAll();
        panel.Close();
        nav.GoToRoom(cameFrom);
        Check("and the room it borrowed is handed back", nav.CurrentRoomId == cameFrom);

        Check("it is left closed for whatever runs next", !panel.IsOpen);
    }

    // ---- The journal -----------------------------------------------------

    /// <summary>The journal: two sides, row states, and crafting by pressing a row.</summary>
    private static void GateCraftingPanel()
    {
        Section("journal  the two sides of the book, and pressing a page");

        var panel = _hud?.Crafting;
        Check("the journal is in the tree, whether or not a scene authored it", panel != null);
        if (panel == null) return;

        var inv = InventoryCraftingManager.Instance;
        var nav = NavigationManager.Instance;
        Check("its managers are present", inv != null && nav != null);
        if (inv == null || nav == null) return;

        Check("it starts closed", !panel.IsOpen);

        // -- Two fixtures --
        var hisPage = new RecipeData
        {
            Id = "verify_recipe_his",
            DisplayName = "A Page Of His",
            OutputItemId = "trap_snare",
            RequiredBlueprintId = "lore_craft_verify",
        };
        hisPage.Inputs.Add(new RecipeIngredient { ItemId = "mat_scrap_iron", Amount = 1 });
        inv.DebugRegisterRecipe(hisPage);

        var herPage = new RecipeData
        {
            Id = "verify_recipe_hers",
            DisplayName = "A Page Of Hers",
            OutputItemId = "salve_clearmind",
            RequiredBlueprintId = "lore_physick_verify",
        };
        herPage.Inputs.Add(new RecipeIngredient { ItemId = "herb_bitterroot", Amount = 1 });
        inv.DebugRegisterRecipe(herPage);

        // A recipe that needs both halves, like the exorcism engine.
        var bothPage = new RecipeData
        {
            Id = "verify_recipe_both",
            DisplayName = "A Page Of Both",
            OutputItemId = "salve_clearmind",
            RequiredBlueprintId = "lore_craft_verify",
            RequiresBothTracks = true,
        };
        bothPage.Inputs.Add(new RecipeIngredient { ItemId = "mat_scrap_iron", Amount = 1 });
        inv.DebugRegisterRecipe(bothPage);

        // The same, but written on her side.
        var herBothPage = new RecipeData
        {
            Id = "verify_recipe_both_hers",
            DisplayName = "A Page Of Both, In Her Hand",
            OutputItemId = "salve_clearmind",
            RequiredBlueprintId = "lore_physick_verify",
            RequiresBothTracks = true,
        };
        inv.DebugRegisterRecipe(herBothPage);

        // -- Which side a page is written on --
        Check("a page with his prefix is his", inv.TrackOf(hisPage) == KnowledgeTrack.Craft);
        Check("a page with her prefix is hers", inv.TrackOf(herPage) == KnowledgeTrack.Physick);
        Check("and where the blueprint is silent the output item answers",
            inv.TrackOf(inv.GetRecipe(StationRecipeId)) == KnowledgeTrack.Physick);

        Check("his page is on his side and not hers",
            inv.BelongsToSide(hisPage, KnowledgeTrack.Craft) &&
            !inv.BelongsToSide(hisPage, KnowledgeTrack.Physick));
        Check("the engine is on both sides at once",
            inv.BelongsToSide(bothPage, KnowledgeTrack.Craft) &&
            inv.BelongsToSide(bothPage, KnowledgeTrack.Physick));

        // Every authored recipe lands on a side.
        var authoredRecipes = inv.Recipes
            .Where(pair => pair.Value != null && !pair.Key.StartsWith("verify_"))
            .ToList();
        var homeless = authoredRecipes
            .Where(pair => !inv.BelongsToSide(pair.Value, KnowledgeTrack.Craft) &&
                           !inv.BelongsToSide(pair.Value, KnowledgeTrack.Physick))
            .Select(pair => pair.Key).ToList();
        Check($"all {authoredRecipes.Count} authored recipes are written on a side of the book{Listing(homeless)}",
            authoredRecipes.Count > 0 && homeless.Count == 0);

        // The side comes from the blueprint, so check that it agrees with the item the recipe makes.
        var disagreeing = new List<string>();
        var crossings = 0;
        foreach (var (id, recipe) in inv.Recipes)
        {
            if (recipe == null || id.StartsWith("verify_")) continue;

            KnowledgeTrack? byPrefix =
                recipe.RequiredBlueprintId.StartsWith("lore_physick_") ? KnowledgeTrack.Physick
                : recipe.RequiredBlueprintId.StartsWith("lore_craft_") ? KnowledgeTrack.Craft
                : null;

            var byItem = inv.GetItem(recipe.OutputItemId)?.Track;
            if (byPrefix == null || byItem == null) continue;

            crossings++;
            if (byPrefix != byItem) disagreeing.Add(id);
        }
        Check($"and on the {crossings} where both sources speak, they agree about whose it is{Listing(disagreeing)}",
            crossings > 0 && disagreeing.Count == 0);

        // -- Every blueprint has a page, and every page a blueprint --
        var requiredPages = inv.Recipes
            .Where(pair => pair.Value != null && !pair.Key.StartsWith("verify_") && pair.Value.NeedsBlueprint)
            .Select(pair => pair.Value.RequiredBlueprintId)
            .Distinct().OrderBy(id => id).ToList();

        var authoredPages = inv.Catalogue.Values
            .Where(i => i != null && i.Category == ItemCategory.Lore && i.Id.StartsWith("lore_"))
            .Select(i => i.Id).OrderBy(id => id).ToList();

        var unwritten = requiredPages.Where(id => !authoredPages.Contains(id)).ToList();
        Check($"every one of the {requiredPages.Count} families a recipe demands has a page to be written on"
            + $"{Listing(unwritten)}",
            requiredPages.Count > 0 && unwritten.Count == 0);

        var orphaned = authoredPages.Where(id => !requiredPages.Contains(id)).ToList();
        Check($"and each of the {authoredPages.Count} pages teaches something{Listing(orphaned)}",
            authoredPages.Count > 0 && orphaned.Count == 0);

        var silent = inv.Catalogue.Values
            .Where(i => i != null && i.Category == ItemCategory.Lore && !i.Id.StartsWith("lore_"))
            .Select(i => i.Id).ToList();
        var mistitled = silent.Where(id => requiredPages.Contains(id)).ToList();
        Check($"and a page outside the naming rule teaches nothing, by construction "
            + $"({silent.Count} such){Listing(mistitled)}",
            mistitled.Count == 0);

        // The track on the pages themselves.
        var misfiled = authoredPages
            .Where(id => inv.GetItem(id)?.Track !=
                         (id.StartsWith("lore_physick_") ? KnowledgeTrack.Physick : KnowledgeTrack.Craft))
            .ToList();
        Check($"and every page is filed under the hand its id claims{Listing(misfiled)}",
            misfiled.Count == 0);

        // -- Unknown recipes are not listed --
        inv.ResetAll();
        nav.GoToRoom("verify_camp");
        Check("standing at a bench", CampManager.Instance?.AtCamp == true);

        Check("the book opens at a bench", panel.Open(StationId));
        Check("and the caption names the station that was clicked", panel.VenueStationId == StationId);
        Check("an unlearned page is absent rather than greyed",
            inv.Inspect("verify_recipe_his") == CraftBlock.Unknown &&
            !panel.RowRecipeIds.Contains("verify_recipe_his"));

        inv.Discover("lore_craft_verify");
        panel.DebugSelectSide(KnowledgeTrack.Craft);
        Check("learning it writes it into the book",
            panel.RowRecipeIds.Contains("verify_recipe_his"));

        // -- The room behind the book --
        Check("the book covers the screen, so nothing under it can be clicked", panel.BlocksTheRoom);
        Check("it tints the room behind it", panel.DimsTheRoom);
        Check("and the tint is behind the pages rather than over them", panel.DimDrawsBehindTheRows);

        // -- A known recipe that cannot be made --
        var shortRow = RowIndexOf(panel, "verify_recipe_his");
        Check("a page you cannot afford is still drawn", shortRow >= 0);
        Check("it cannot be pressed", shortRow >= 0 && !panel.RowEnabledAt(shortRow));
        Check("and it says why in the manager's own words",
            shortRow >= 0 && panel.RowLabelAt(shortRow)
                .Contains(InventoryCraftingManager.Words(CraftBlock.MissingMaterials)));
        Check("with the input named whether or not it is held",
            shortRow >= 0 && panel.RowLabelAt(shortRow).Contains(inv.DisplayNameOf("mat_scrap_iron")));
        Check("and pressing a dead page makes nothing",
            !panel.DebugPressRecipe("verify_recipe_his") && !inv.Has("trap_snare"));

        // Refused away from a bench.
        nav.GoToRoom("verify_wilds");
        panel.Open(StationId);
        var awayRow = RowIndexOf(panel, "verify_recipe_his");
        Check("off a bench the page is still written", awayRow >= 0);
        Check("and refuses on the venue, naming the cure",
            awayRow >= 0 && !panel.RowEnabledAt(awayRow) &&
            panel.RowLabelAt(awayRow)
                .Contains(InventoryCraftingManager.Words(CraftBlock.NotAtStation)));

        // -- Pressing a row crafts it --
        nav.GoToRoom("verify_camp");
        inv.AddItem("mat_scrap_iron", 1);
        panel.Open(StationId);
        panel.DebugSelectSide(KnowledgeTrack.Craft);

        var liveRow = RowIndexOf(panel, "verify_recipe_his");
        Check("with the material in hand the page comes alive",
            liveRow >= 0 && panel.RowEnabledAt(liveRow));
        Check("pressing it is the verb", panel.DebugPressRecipe("verify_recipe_his"));
        Check("so the thing is made", inv.Has("trap_snare"));
        Check("and the material is gone", !inv.Has("mat_scrap_iron"));

        Check("the book stays open, because crafting is repeatable", panel.IsOpen);

        // A trap is permanent, so the same row is now disabled as already made.
        var madeRow = RowIndexOf(panel, "verify_recipe_his");
        Check("and the page it was is now dead, reading as news rather than refusal",
            madeRow >= 0 && !panel.RowEnabledAt(madeRow) &&
            panel.RowLabelAt(madeRow)
                .Contains(InventoryCraftingManager.Words(CraftBlock.AlreadyMade)));

        // -- The two sides --
        inv.Discover("lore_physick_verify");
        Check("turning to her side is a click, not a table lookup", panel.DebugPressSideTab(KnowledgeTrack.Physick));
        Check("and the tab that is drawn pressed is hers", panel.ActiveSideLabel == "Physick");
        Check("her page is on her side", panel.RowRecipeIds.Contains("verify_recipe_hers"));
        Check("and his is not", !panel.RowRecipeIds.Contains("verify_recipe_his"));
        Check("the engine is on this side too", panel.RowRecipeIds.Contains("verify_recipe_both"));

        Check("turning back is a click as well", panel.DebugPressSideTab(KnowledgeTrack.Craft));
        Check("and his tab is the pressed one now", panel.ActiveSideLabel == "Craft");
        Check("his page is back", panel.RowRecipeIds.Contains("verify_recipe_his"));
        Check("hers is not", !panel.RowRecipeIds.Contains("verify_recipe_hers"));
        Check("and the engine is on both", panel.RowRecipeIds.Contains("verify_recipe_both"));

        Check("the heading counts the pages on the side that is open",
            panel.HeadingText.Contains("His craft") &&
            panel.HeadingText.Contains(panel.RowCount.ToString()));

        // Compared with the recipes that should be drawn, not with the panel's own count.
        var shouldBeDrawn = inv.Recipes.Values
            .Where(r => r != null && inv.BelongsToSide(r, KnowledgeTrack.Craft) &&
                        inv.Inspect(r.Id) != CraftBlock.Unknown)
            .ToList();
        Check($"and there are exactly the {shouldBeDrawn.Count} pages on this side that ought to be",
            panel.RowCount == shouldBeDrawn.Count && panel.RowCount > 0);
        Check("with nothing in the book he has not learned",
            panel.RowRecipeIds.All(id => inv.Inspect(id) != CraftBlock.Unknown));

        // -- Recipes that need both halves --
        panel.Close();
        inv.ResetAll();
        nav.GoToRoom("verify_camp");

        // -- A full book still fits on screen --
        var emptyDemand = panel.DemandedHeight;
        var emptyWidth = panel.DemandedWidth;
        Check("with an empty book the journal demands a size at all, so this is measuring something",
            emptyDemand > 0f && emptyWidth > 0f);

        foreach (var r in inv.Recipes.Values)
            if (r?.NeedsBlueprint == true) inv.Discover(r.RequiredBlueprintId);
        inv.Discover("lore_craft_verify");
        panel.Open(StationId);

        Check($"a full book draws more rows than an empty one ({panel.RowCount} rows), or the next check is vacuous",
            panel.RowCount > 1);
        Check($"and still demands exactly the same height, so ✕ cannot be pushed off the panel "
            + $"({panel.DemandedHeight} against {emptyDemand})",
            Mathf.IsEqualApprox(panel.DemandedHeight, emptyDemand));

        // The same for the width.
        Check($"and the same width, so a long row cannot push it off-centre or off-screen "
            + $"({panel.DemandedWidth} against {emptyWidth})",
            Mathf.IsEqualApprox(panel.DemandedWidth, emptyWidth));

        panel.Close();
        inv.ResetAll();

        Check("the mirror fixture is on both sides as well, so the two arms are the same shape",
            inv.BelongsToSide(herBothPage, KnowledgeTrack.Craft) &&
            inv.BelongsToSide(herBothPage, KnowledgeTrack.Physick));

        Check("knowing neither hand, a two-hand page is unknown like any other",
            inv.Inspect("verify_recipe_both") == CraftBlock.Unknown &&
            inv.Inspect("verify_recipe_both_hers") == CraftBlock.Unknown);

        // -- With only her half learned --
        inv.Discover("lore_physick_verify");
        Check("with her hand alone, the page in her hand refuses on his blank side",
            inv.Inspect("verify_recipe_both_hers") == CraftBlock.HalfKnown);
        Check("and the page in his hand is merely unknown, which is a different sentence",
            inv.Inspect("verify_recipe_both") == CraftBlock.Unknown);

        inv.ResetAll();
        Check("forgetting it all puts both back to unknown",
            inv.Inspect("verify_recipe_both") == CraftBlock.Unknown &&
            inv.Inspect("verify_recipe_both_hers") == CraftBlock.Unknown);

        // His half, and the material in the satchel.
        inv.Discover("lore_craft_verify");
        inv.AddItem("mat_scrap_iron", 1);
        Check("with his hand and the materials in hand, it still refuses on her blank side",
            inv.Inspect("verify_recipe_both") == CraftBlock.HalfKnown && !inv.CanCraft("verify_recipe_both"));

        Check("and the page in her hand is still unknown, because its own page is not his",
            inv.Inspect("verify_recipe_both_hers") == CraftBlock.Unknown);

        Check("pressing it makes nothing and spends nothing",
            !inv.Craft("verify_recipe_both") &&
            inv.GetCount("mat_scrap_iron") == 1 && !inv.Has("salve_clearmind"));

        // A half-known recipe must not reveal which station it needs.
        nav.GoToRoom("verify_wilds");
        Check("off a bench it is still the blank side that refuses, not the venue",
            inv.Inspect("verify_recipe_both") == CraftBlock.HalfKnown);
        nav.GoToRoom("verify_camp");

        // -- What the player sees --
        Check("the book opens", panel.Open(StationId));
        Check("turning to her blank side is a click", panel.DebugPressSideTab(KnowledgeTrack.Physick));

        var engineRow = RowIndexOf(panel, "verify_recipe_both");
        Check("the two-hand page is written on her side even though she has taught him nothing",
            engineRow >= 0);
        Check("it cannot be pressed", engineRow >= 0 && !panel.RowEnabledAt(engineRow));
        Check("and it says which no it is, in the manager's words",
            engineRow >= 0 && panel.RowLabelAt(engineRow)
                .Contains(InventoryCraftingManager.Words(CraftBlock.HalfKnown)));
        var herRows = panel.RowRecipeIds.ToList();
        var bothRows = herRows.Count(id => inv.GetRecipe(id)?.RequiresBothTracks == true);
        Check($"and the only things on her side not written in her hand are the two-hand rows "
            + $"({bothRows} of {herRows.Count} rows)",
            herRows.Count > bothRows &&
            herRows.All(id => inv.GetRecipe(id)?.RequiresBothTracks == true ||
                              inv.TrackOf(inv.GetRecipe(id)) == KnowledgeTrack.Physick));

        Check("and pressing the dead row from the book makes nothing either",
            !panel.DebugPressRecipe("verify_recipe_both") && !inv.Has("salve_clearmind"));

        // Her half arrives.
        inv.Discover("lore_physick_verify");
        Check("one of her pages, any of her pages, is what lifts it",
            inv.Inspect("verify_recipe_both") == CraftBlock.None && inv.CanCraft("verify_recipe_both"));
        Check("and the mirror lifts with the same page, from the other direction",
            inv.Inspect("verify_recipe_both_hers") == CraftBlock.None);

        Check("so the thing is made", inv.Craft("verify_recipe_both") && inv.Has("salve_clearmind"));
        Check("and the material is gone this time", !inv.Has("mat_scrap_iron"));

        // Any page from the other half is enough, not one particular page.
        Check("the page that lifted it teaches something else entirely",
            inv.GetRecipe("verify_recipe_both").RequiredBlueprintId == "lore_craft_verify" &&
            inv.GetRecipe("verify_recipe_hers").RequiredBlueprintId == "lore_physick_verify");

        inv.ResetAll();
        Check("at the start of the game he knows one of her recipes",
            inv.Inspect(StationRecipeId) != CraftBlock.Unknown);
        Check("but not one of her pages, which is the half the engine counts",
            !inv.KnowsAnyPageOn(KnowledgeTrack.Physick) && !inv.KnowsAnyPageOn(KnowledgeTrack.Craft));

        // -- Which side it opens on --
        inv.ResetAll();
        panel.Open(StationId);
        Check("with nothing makeable anywhere the book opens on his side, as a default",
            panel.ActiveSide == KnowledgeTrack.Craft);

        foreach (var input in inv.GetRecipe(StationRecipeId).Inputs)
            inv.AddItem(input.ItemId, input.Amount);

        Check("the one recipe known at the start is hers, and makeable",
            inv.Inspect(StationRecipeId) == CraftBlock.None);
        panel.Open(StationId);
        Check("so the first bench of the game opens on her side rather than a blank page",
            panel.ActiveSide == KnowledgeTrack.Physick && panel.RowCount > 0);

        // -- The bench is what opens it --
        panel.Close();
        EventBus.Instance?.EmitCraftingRequested(StationId);
        Check("a bench emitting on the bus is what puts the book up", panel.IsOpen);
        Check("and it knows which station asked", panel.VenueStationId == StationId);

        // The journal and the satchel must not be open together, in either direction.
        _hud.ToggleSatchel();
        Check("opening the satchel shuts the book",
            !panel.IsOpen && _hud.Inventory?.IsOpen == true);
        EventBus.Instance?.EmitCraftingRequested(StationId);
        Check("and opening the book shuts the satchel",
            panel.IsOpen && _hud.Inventory?.IsOpen != true);

        Check("the camp menu shuts it too", _hud.ToggleCampMenu() && !panel.IsOpen);

        // The same for the camp menu.
        Check("the menu is up for the other direction", _hud.Camp?.IsOpen == true);
        EventBus.Instance?.EmitCraftingRequested(StationId);
        Check("and a bench arriving underneath the menu takes it down",
            panel.IsOpen && _hud.Camp?.IsOpen != true);

        inv.ResetAll();
        panel.Close();
        Check("it is left closed for whatever runs next", !panel.IsOpen);
    }

    /// <summary>Where a named recipe is drawn in the book, or -1.</summary>
    private static int RowIndexOf(CraftingPanel panel, string recipeId)
    {
        var ids = panel.RowRecipeIds.ToList();
        return ids.IndexOf(recipeId);
    }

    // ---- Encounters ------------------------------------------------------

    /// <summary>
    /// Fights: turns, costs, damage as it comes out of the turn loop, and which flag a win sets.
    /// </summary>
    private static void GateEncounters()
    {
        Section("encounters  the turn loop, and what a fight leaves behind");

        var encounters = EncounterManager.Instance;
        var nav = NavigationManager.Instance;
        var inv = InventoryCraftingManager.Instance;
        var combat = CombatManager.Instance;
        var states = EntityStateManager.Instance;
        var world = WorldStateManager.Instance;
        var vitality = VitalityManager.Instance;

        Check("the manager is registered", encounters != null);
        if (encounters == null || nav == null || inv == null || combat == null
            || states == null || world == null || vitality == null) return;

        const string Axe = "weapon_splitting_axe";
        const string Maul = "weapon_bell_maul";
        const string Coat = "armour_tanners_coat";
        const string Jack = "armour_padded_jack";  // never picked up
        const string Deadfall = "trap_deadfall";  // sets itself off
        const string Oil = "trap_oil_slick";  // waits for a turn
        const string Vitriol = "trap_vitriol_flask";  // waits for a turn
        const string Salve = "salve_clearmind";
        const string Reagent = "herb_bitterroot";  // a Component

        nav.GoToRoom(ArenaRoomId);
        Check("the arena is walkable", nav.CurrentRoomId == ArenaRoomId);

        var missing = new[] { ArenaBeast, ArenaFreed, ArenaKilled, ArenaTough, ArenaCut, ArenaHitter,
                ArenaBurner, ArenaShown, ArenaAnchored, ArenaLoosed, ArenaFaint }
            .Where(id => Placement(id)?.Entity == null).ToList();
        Check($"and every body on it resolves{Listing(missing)}", missing.Count == 0);
        if (missing.Count > 0) return;

        encounters.ResetAll();
        combat.ResetAll();
        inv.ResetAll();
        vitality.ResetAll();

        foreach (var id in new[] { ArenaBeast, ArenaFreed, ArenaKilled, ArenaTough, ArenaCut, ArenaHitter,
            ArenaBurner, ArenaShown, ArenaAnchored, ArenaLoosed, ArenaFaint })
            states.SetState(id, EntityState.Corrupted);

        inv.AddItem(Axe, 1);
        inv.AddItem(Maul, 1);
        inv.AddItem(Coat, 1);
        inv.AddItem(Salve, GameConfig.SalveSlotsPerFight + 3);

        // Every trap in the game, so that this needs no edit when one is added.
        var traps = inv.Catalogue.Values
            .Where(i => i != null && i.Category == ItemCategory.Trap && !string.IsNullOrEmpty(i.Id))
            .Select(i => i.Id).OrderBy(id => id).ToList();
        foreach (var id in traps) inv.AddItem(id, 1);

        // -- 0: setup --
        var arenaBodies = new[] { ArenaBeast, ArenaFreed, ArenaKilled, ArenaTough, ArenaCut, ArenaHitter,
            ArenaBurner, ArenaShown, ArenaAnchored, ArenaLoosed, ArenaFaint };
        Check("nothing is set on the arena to begin with, which every check below assumes",
            arenaBodies.Sum(id => encounters.RiggedAgainst(id).Count) == 0);

        // -- 1: two sites, and the third is refused --
        Check($"the arsenal has more traps than a creature has sites ({traps.Count} traps, "
            + $"{GameConfig.RigSlotsPerFight} sites)",
            traps.Count > GameConfig.RigSlotsPerFight);

        var rigged = new List<string>();
        for (var i = 0; i < GameConfig.RigSlotsPerFight; i++)
            if (encounters.Rig(ArenaTough, traps[i])) rigged.Add(traps[i]);

        Check($"a creature's sites fill to the dial's own number ({rigged.Count} of "
            + $"{GameConfig.RigSlotsPerFight})",
            rigged.Count == GameConfig.RigSlotsPerFight
            && encounters.RiggedAgainst(ArenaTough).Count == GameConfig.RigSlotsPerFight);

        // Four checks and not one, because && would stop at the first failure and leave the act untested.
        var overflow = traps[GameConfig.RigSlotsPerFight];
        Check("the trap that gets refused is one you are actually carrying", inv.Has(overflow));
        Check("the sites say they are full", encounters.InspectRig(ArenaTough, overflow) == RigBlock.SlotsFull);
        Check("and the act refuses too, not only the inspection", !encounters.Rig(ArenaTough, overflow));
        Check("and nothing was quietly swapped out for it",
            !encounters.RiggedAgainst(ArenaTough).Contains(overflow)
            && encounters.RiggedAgainst(ArenaTough).Count == GameConfig.RigSlotsPerFight);

        // The more specific reason wins.
        Check("setting the same trap twice is refused as already set, not as no room",
            encounters.InspectRig(ArenaTough, rigged[0]) == RigBlock.AlreadyRigged);
        Check("a salve is not something you can set", encounters.InspectRig(ArenaTough, Salve) == RigBlock.NotATrap);
        Check("and nothing at all is nothing at all",
            encounters.InspectRig(ArenaTough, "verify_no_such_item") == RigBlock.NoSuchItem);

        // Put one down and ask again.
        inv.RemoveItem(overflow, inv.GetCount(overflow));
        Check("a trap you are not carrying cannot be set",
            encounters.InspectRig(ArenaTough, overflow) == RigBlock.NotHeld);
        inv.AddItem(overflow, 1);

        foreach (var id in rigged.ToList()) encounters.Unrig(ArenaTough, id);
        Check("taking them all back off leaves the sites empty",
            encounters.RiggedAgainst(ArenaTough).Count == 0);

        // -- 2: rigging is free, and only before a fight --
        var hitter = Placement(ArenaHitter).Entity;
        Check("the body that hits back deals something worth measuring",
            hitter.Deals != DamageType.None && hitter.Damage > 0);

        vitality.ResetAll();
        Check("rigging before you commit costs no turn and no blood",
            encounters.Rig(ArenaHitter, Oil) && encounters.Rig(ArenaHitter, Vitriol)
            && encounters.TurnNumber == 0
            && Mathf.IsEqualApprox(vitality.Current, vitality.Max));

        Check("committing is not itself a turn", encounters.Engage(ArenaHitter));
        Check("and the turn count is still nothing", encounters.TurnNumber == 0);

        var beforeRefusal = vitality.Current;

        // This body has empty sites and the trap is in the satchel, so only the fight can be the reason.
        Check("a trap that would otherwise go on cleanly is refused while a fight is running",
            inv.Has(Deadfall) && encounters.RiggedAgainst(ArenaTough).Count == 0
            && encounters.InspectRig(ArenaTough, Deadfall) == RigBlock.InFight);
        Check("and the creature in front of you is refused the same way, not differently",
            encounters.InspectRig(ArenaHitter, Deadfall) == RigBlock.InFight);

        // The fight is reported first, whatever else would also refuse.
        Check("the rule outranks the satchel",
            !inv.Has("verify_no_such_item")
            && encounters.InspectRig(ArenaHitter, "verify_no_such_item") == RigBlock.InFight);
        Check("it outranks what the thing is",
            encounters.InspectRig(ArenaHitter, Salve) == RigBlock.InFight);
        Check("and it outranks the sites being full",
            encounters.RiggedAgainst(ArenaHitter).Count == GameConfig.RigSlotsPerFight
            && encounters.InspectRig(ArenaHitter, Deadfall) == RigBlock.InFight);

        Check("the act refuses with the inspection", !encounters.Rig(ArenaTough, Deadfall));
        Check("and taking one back off is refused too",
            !encounters.Unrig(ArenaHitter, Vitriol)
            && encounters.RiggedAgainst(ArenaHitter).Contains(Vitriol));
        Check("none of which cost a turn or a drop of blood — a refusal is not an action",
            encounters.TurnNumber == 0 && Mathf.IsEqualApprox(vitality.Current, beforeRefusal));

        Check("and you can leave", encounters.Flee());
        Check("out of the fight the same two calls work again",
            encounters.Unrig(ArenaHitter, Vitriol) && encounters.Unrig(ArenaHitter, Oil));

        // -- 3: the traps that set themselves off, and the ones that wait --
        var tough = Placement(ArenaTough).Entity;
        var deadfall = inv.GetItem(Deadfall);
        var oil = inv.GetItem(Oil);

        Check("the two traps disagree about who sets them off",
            deadfall != null && oil != null && deadfall.TriggersItself && !oil.TriggersItself);

        combat.ResetAll();
        Check("both go on the sites", encounters.Rig(ArenaTough, Deadfall) && encounters.Rig(ArenaTough, Oil));

        var volley = CombatManager.DamageAgainst(deadfall.Deals, tough, deadfall.Potency);
        var waiting = CombatManager.DamageAgainst(oil.Deals, tough, oil.Potency);

        Check("committing fires the trap that fires itself", encounters.Engage(ArenaTough));
        Check("and it landed before turn 1, which is what makes placement free",
            combat.WoundsOn(ArenaTough) == volley && volley > 0 && encounters.TurnNumber == 0);
        // Shows that the oil would have done damage, or the check above would prove nothing.
        Check("and the one that waits for you has not fired, though it would have been felt",
            waiting > 0 && combat.WoundsOn(ArenaTough) == volley);

        Check("setting it off yourself lands it", encounters.Trigger(Oil));
        Check("and costs the turn the self-triggering one did not", encounters.TurnNumber == 1);
        Check("and the ledger holds both", combat.WoundsOn(ArenaTough) == volley + waiting);

        Check("a trap that has already done its work refuses a second firing", !encounters.Trigger(Deadfall));
        Check("and refusing spent nothing", encounters.TurnNumber == 1);

        Check("out again", encounters.Flee());
        encounters.Unrig(ArenaTough, Deadfall);
        encounters.Unrig(ArenaTough, Oil);

        // -- 4: type multipliers, through Strike --
        var axe = inv.GetItem(Axe);
        var maul = inv.GetItem(Maul);

        Check("the two weapons swing with the same weight, or the comparison means nothing",
            axe != null && maul != null && axe.Potency == maul.Potency && axe.Potency > 0);
        Check("and differ only in what they deal",
            axe.Deals == DamageType.Edge && maul.Deals == DamageType.Blunt);
        Check("and the body fears one of those and shrugs off the other",
            tough.VulnerableTo == axe.Deals && tough.ResistantTo == maul.Deals);

        combat.ResetAll();
        Check("the axe goes in hand", inv.Equip(Axe) && inv.EquippedWeapon?.Id == Axe);
        Check("and one swing lands", encounters.Engage(ArenaTough) && encounters.Strike());
        var edgeHit = combat.WoundsOn(ArenaTough);  // read before Flee: settling an anchored body closes it
        Check("out", encounters.Flee());

        combat.ResetAll();
        Check("the maul goes in hand", inv.Equip(Maul) && inv.EquippedWeapon?.Id == Maul);
        Check("and one swing lands", encounters.Engage(ArenaTough) && encounters.Strike());
        var bluntHit = combat.WoundsOn(ArenaTough);
        Check("out", encounters.Flee());

        Check($"the type it fears hurts more through the loop, not only beside it ({edgeHit} vs {bluntHit})",
            edgeHit > bluntHit && bluntHit > 0);
        Check("and by exactly the two dials' own ratio, rather than a number written here",
            edgeHit == Mathf.RoundToInt(
                bluntHit * (GameConfig.VulnerableMultiplier / GameConfig.ResistantMultiplier)));
        Check("and the loop's arithmetic is the resolver's, so a fight cannot disagree with the ledger",
            edgeHit == CombatManager.DamageAgainst(axe.Deals, tough, axe.Potency)
            && bluntHit == CombatManager.DamageAgainst(maul.Deals, tough, maul.Potency));

        // -- 5: a coat turns aside one type and no other --
        var coat = inv.GetItem(Coat);
        var burner = Placement(ArenaBurner).Entity;

        Check("the coat turns aside what one of the two hitters deals",
            coat != null && coat.WardsAgainst == hitter.Deals);
        Check("and not what the other deals, which is the case that makes the check mean anything",
            coat.WardsAgainst != burner.Deals);
        Check("and the two hit for the same, so what follows is about type and nothing else",
            hitter.Damage == burner.Damage && hitter.Damage > 0);

        inv.Unequip(EquipSlot.Armour);
        vitality.ResetAll();
        Check("unprotected, you take its blow", encounters.Engage(ArenaHitter) && encounters.Strike());
        var bare = vitality.Max - vitality.Current;
        Check("out", encounters.Flee());

        vitality.ResetAll();
        Check("the coat goes on", inv.Equip(Coat) && inv.EquippedArmour?.Id == Coat);
        Check("and you take the same blow again", encounters.Engage(ArenaHitter) && encounters.Strike());
        var warded = vitality.Max - vitality.Current;
        Check("out", encounters.Flee());

        Check($"the coat halves the blow it was made for ({warded} of {bare})",
            bare > 0 && Mathf.IsEqualApprox(warded,
                Mathf.Max(1, Mathf.RoundToInt(bare * GameConfig.WardMultiplier))));
        Check("and halving is not negating — a warded blow is still a blow", warded > 0);

        vitality.ResetAll();
        Check("wearing it against a type it does not ward",
            encounters.Engage(ArenaBurner) && encounters.Strike());
        var wrongType = vitality.Max - vitality.Current;
        Check("out", encounters.Flee());
        Check($"buys nothing at all ({wrongType} of {bare})", Mathf.IsEqualApprox(wrongType, bare));

        // Printed, not asserted.
        GD.Print("       armour authored: " + string.Join(", ", inv.Catalogue.Values
            .Where(i => i != null && i.Slot == EquipSlot.Armour)
            .Select(i => $"{i.Id} wards {i.WardsAgainst}").OrderBy(s => s)));

        inv.Unequip(EquipSlot.Armour);

        // -- 6: flight is guaranteed and costs one parting strike --
        vitality.ResetAll();
        Check("flight from a fresh commitment succeeds",
            encounters.Engage(ArenaHitter) && encounters.Flee());
        Check("and cost exactly one parting blow",
            Mathf.IsEqualApprox(vitality.Current, vitality.Max - hitter.Damage));
        Check("and left no fight behind it", !encounters.InFight);

        vitality.ResetAll();
        Check("flight from the middle of one succeeds too",
            encounters.Engage(ArenaHitter) && encounters.Strike() && encounters.Flee());
        Check("and cost the turn's blow plus the parting one, and no roll came into it",
            Mathf.IsEqualApprox(vitality.Current, vitality.Max - hitter.Damage * 2));

        Check("with nothing to break off from, breaking off is refused", !encounters.Flee());

        // -- 6b: a fight does not outlive the screen it started on --
        vitality.ResetAll();
        Check("committed, and then the door is clicked", encounters.Engage(ArenaHitter));
        Check("walking out works while a fight is live",
            InteractionService.ActivateHotspot(Hotspot(ArenaDoor)) && nav.CurrentRoomId == "verify_wilds");
        Check("and the fight did not come along", !encounters.InFight);
        Check("and the door charged the parting blow, because leaving IS breaking off",
            Mathf.IsEqualApprox(vitality.Current, vitality.Max - hitter.Damage));

        nav.GoToRoom(ArenaRoomId);
        vitality.ResetAll();
        Check("committed again, then moved by something that is not a door at all",
            encounters.Engage(ArenaHitter));
        nav.GoToRoom("verify_wilds");
        Check("the fight is gone that way too — the backstop, which every path goes through",
            !encounters.InFight);
        Check("and that one was free, because a collapse navigates and must not be billed twice",
            Mathf.IsEqualApprox(vitality.Current, vitality.Max));

        nav.GoToRoom(ArenaRoomId);

        // -- 7: the two win routes, and the two flags --
        foreach (var id in new[] { ArenaBeast, ArenaFreed, ArenaKilled })
        {
            world.SetFlag(Flags.Freed(id), false);
            world.SetFlag(Flags.Defeated(id), false);
        }

        combat.ResetAll();
        vitality.ResetAll();

        Check("a thing that was never a person is fought",
            encounters.Engage(ArenaBeast) && encounters.Strike() && !encounters.InFight);
        Check("and writing it down says defeated, and not freed",
            world.GetFlag(Flags.Defeated(ArenaBeast)) && !world.GetFlag(Flags.Freed(ArenaBeast)));
        Check("and the body is purified", states.GetState(ArenaBeast) == EntityState.Purified);

        states.Sever(ArenaFreed);
        Check("a person whose tether was cut first", states.GetState(ArenaFreed) == EntityState.Severed);
        Check("goes down the same way",
            encounters.Engage(ArenaFreed) && encounters.Strike() && !encounters.InFight);
        Check("and is freed rather than merely defeated",
            world.GetFlag(Flags.Freed(ArenaFreed)) && !world.GetFlag(Flags.Defeated(ArenaFreed)));

        // A person who was never severed.
        Check("a person still anchored when the last blow lands",
            states.GetState(ArenaKilled) == EntityState.Corrupted);
        Check("goes down too, because a fight is never refused for want of a sever",
            encounters.Engage(ArenaKilled) && encounters.Strike() && !encounters.InFight);
        Check("and is freed just the same — the demon in an ordinary body is minor, and it lets go",
            world.GetFlag(Flags.Freed(ArenaKilled)) && !world.GetFlag(Flags.Defeated(ArenaKilled)));
        Check("and purified all the same, whichever route you took",
            states.GetState(ArenaKilled) == EntityState.Purified);
        Check("and a finished body is no longer hostile",
            encounters.InspectEngage(ArenaKilled) == EngageBlock.NotHostile);
        Check("so it cannot be fought again — the act, not only the inspection",
            !encounters.Engage(ArenaKilled) && !encounters.InFight);

        // -- 8: how many flags the authored fights can set --
        var people = 0;
        var beasts = 0;
        foreach (var (_, room) in nav.Rooms)
        {
            if (room?.ChapterId?.StartsWith("ch") != true) continue;

            foreach (var p in room.Entities ?? new Godot.Collections.Array<EntityPlacement>())
            {
                if (p?.Entity == null) continue;
                if (string.IsNullOrEmpty(p.Entity.PurifiedName)) beasts++;
                else people++;
            }
        }

        Check($"the placed roster bills 24 people, so freed.* can only ever total 24 ({people})",
            people == 24);
        Check($"and 9 that free nobody, so defeated.* can only ever total 9 ({beasts})", beasts == 9);

        // -- 9: what the end of a fight does to the ledger --
        Check("the pair are one authored body standing in two states",
            Placement(ArenaTough)?.Entity?.Id == Placement(ArenaCut)?.Entity?.Id);

        combat.ResetAll();
        states.SetState(ArenaTough, EntityState.Corrupted);
        states.SetState(ArenaCut, EntityState.Severed);

        Check("the anchored one takes a wound", encounters.Engage(ArenaTough) && encounters.Strike());
        var anchoredHit = combat.WoundsOn(ArenaTough);
        Check("and it is on the ledger while the fight is on", anchoredHit > 0);
        Check("out", encounters.Flee());
        Check("and it closes the moment the fight ends, so an anchored body cannot be worn down in shifts",
            combat.WoundsOn(ArenaTough) == 0);

        Check("the severed one takes the same wound", encounters.Engage(ArenaCut) && encounters.Strike());
        Check("exactly the same, since it is the same body and the same weapon",
            combat.WoundsOn(ArenaCut) == anchoredHit);
        Check("out", encounters.Flee());
        Check("and keeps it, so cleanup can be spread across visits",
            combat.WoundsOn(ArenaCut) == anchoredHit);

        // -- 10: two salves per fight --
        combat.ResetAll();
        vitality.ResetAll();
        vitality.Damage(80f);

        Check("both sites are loaded before the fight",
            encounters.Rig(ArenaHitter, Oil) && encounters.Rig(ArenaHitter, Vitriol)
            && encounters.RiggedAgainst(ArenaHitter).Count == GameConfig.RigSlotsPerFight);
        Check("and the satchel has more salves than the fight will allow",
            inv.GetCount(Salve) > GameConfig.SalveSlotsPerFight);

        var heldBefore = inv.GetCount(Salve);
        Check("committed, wounded", encounters.Engage(ArenaHitter));

        // The bound only stops the loop from hanging.
        var used = 0;
        while (used <= GameConfig.SalveSlotsPerFight + 2 && encounters.Treat(Salve)) used++;

        Check($"treating inside a fight stops at the dial's own number ({used} of "
            + $"{GameConfig.SalveSlotsPerFight})",
            used == GameConfig.SalveSlotsPerFight && encounters.SalvesUsed == used);
        Check("each one cost a turn and nothing more", encounters.TurnNumber == used);
        Check("and the refusal spent no salve", inv.GetCount(Salve) == heldBefore - used);

        // Salves and trap sites have separate limits.
        Check("the trap sites were never in that trade",
            encounters.RiggedAgainst(ArenaHitter).Count == GameConfig.RigSlotsPerFight);
        Check("and a trap still goes off with the salve allowance spent out", encounters.Trigger(Oil));

        Check("out", encounters.Flee());
        encounters.Unrig(ArenaHitter, Oil);
        encounters.Unrig(ArenaHitter, Vitriol);

        // -- 11: one thing in each slot --
        Check("the axe goes in the weapon slot", inv.Equip(Axe) && inv.EquippedWeapon?.Id == Axe);
        Check("the maul replaces it rather than joining it",
            inv.Equip(Maul) && inv.EquippedWeapon?.Id == Maul);
        Check("and the axe is still in the satchel, because wearing is not spending", inv.Has(Axe));

        Check("a coat fills the other slot and leaves the weapon where it is",
            inv.Equip(Coat) && inv.EquippedArmour?.Id == Coat && inv.EquippedWeapon?.Id == Maul);
        // Equip reads the slot from the item.
        Check("and nothing put the coat where the weapon goes", inv.EquippedIn(EquipSlot.Weapon) == Maul);

        // Checked separately, so that the act is tested even if the inspection fails.
        Check("wearing what you already wear is refused",
            inv.InspectEquip(Coat) == EquipBlock.AlreadyWorn);
        Check("and the act says so too", !inv.Equip(Coat));

        Check("the coat used for the not-held case was never picked up", !inv.Has(Jack));
        Check("so it cannot be worn", inv.InspectEquip(Jack) == EquipBlock.NotHeld);
        Check("and the act refuses that too", !inv.Equip(Jack));
        Check("a salve is not equipment", inv.InspectEquip(Salve) == EquipBlock.NotEquipment);
        Check("and nothing at all is nothing at all",
            inv.InspectEquip("verify_no_such_item") == EquipBlock.NoSuchItem);

        Check("a slot empties once", inv.Unequip(EquipSlot.Weapon));
        Check("and not twice", !inv.Unequip(EquipSlot.Weapon));
        Check("and there is no slot called none", !inv.Unequip(EquipSlot.None));
        Check("bare hands are a legal way to stand", inv.EquippedWeapon == null);

        // -- 13: the fight screen --
        var fight = _hud?.Fight;
        Check("the fight panel reached the Hud", fight != null);

        if (fight != null)
        {
            combat.ResetAll();
            vitality.ResetAll();
            Check("it starts down", !fight.IsOpen);

            Check("the maul is in hand for this", inv.Equip(Maul));

            // The journal is left open on purpose, to check that the fight closes it.
            EventBus.Instance?.EmitCraftingRequested("verify_bench_before_a_fight");
            Check("a journal is open when the fight commits", _hud?.Crafting?.IsOpen == true);

            Check("committing puts it up", encounters.Engage(ArenaShown) && fight.IsOpen);
            Check("and takes the journal down with it, rather than leaving a book behind the fight screen",
                _hud?.Crafting?.IsOpen != true);
            Check("and it is about the body you committed to", fight.OpponentId == ArenaShown);
            Check("which it names, in its condition",
                fight.TitleText.Length > 0 && fight.ConditionText.Length > 0);

            // The reading has to show both what the creature is weak to and what it deals.
            var reading = fight.ReadingText;
            Check($"and the reading names what it flinches from — \"fire\"",
                reading.Contains("fire", StringComparison.OrdinalIgnoreCase));
            Check("and what it comes at you with, which is the half that decides the coat",
                reading.Contains("caustic", StringComparison.OrdinalIgnoreCase));
            Check("and whether anything still has hold of it",
                reading.Contains("hold of it", StringComparison.OrdinalIgnoreCase));

            Check("there is a strike on the strip, named for what is in hand",
                fight.VerbCount >= 1
                && Enumerable.Range(0, fight.VerbCount)
                    .Any(i => fight.VerbLabelAt(i).Contains(inv.DisplayNameOf(Maul))));

            // The strike button must name the damage type.
            var maulWords = EncounterManager.Words(inv.GetItem(Maul)?.Deals ?? DamageType.None);
            Check($"and the strike says what it will deliver — \"{maulWords}\"",
                Enumerable.Range(0, fight.VerbCount)
                    .Any(i => fight.VerbLabelAt(i).Contains(maulWords)));

            // With nothing equipped it still has to name one.
            var fistWords = EncounterManager.Words(GameConfig.BareHandedType);
            var signalsBefore = fight.SatchelSignalsSeen;
            Check("bare-handed, it names the type anyway", inv.Unequip(EquipSlot.Weapon));
            fight.DebugRepaintNow();
            Check($"which is the half a player has at the cottage — \"bare hands ({fistWords})\"",
                Enumerable.Range(0, fight.VerbCount)
                    .Any(i => fight.VerbLabelAt(i).Contains("bare hands")
                        && fight.VerbLabelAt(i).Contains(fistWords)));
            Check("and the maul goes back on for the rest of this", inv.Equip(Maul));
            fight.DebugRepaintNow();

            // Unequipping only emits InventoryChanged, so the panel has to listen for it.
            Check("and the strip heard the satchel change, not only the log",
                fight.SatchelSignalsSeen > signalsBefore);

            Check("and there is a way out on it",
                Enumerable.Range(0, fight.VerbCount)
                    .Any(i => fight.VerbLabelAt(i).Contains("Break off")));

            // Without a theme this panel would be see-through.
            Check("the panel draws on something opaque", fight.DrawsOnSomethingOpaque);
            Check("and the room behind it is tinted out", fight.DimsTheRoom);
            // In front, the tint would grey out the buttons and still pass every other check here.
            Check("with the tint behind the verbs and not over them", fight.DimDrawsBehindTheVerbs);

            Check("pressing the strike takes a turn",
                fight.DebugPressVerbNamed("Strike") && encounters.TurnNumber == 1);
            Check("and the transcript said something about it", fight.LogText.Length > 0);

            var turns = fight.DebugStrikeUntilDone();
            Check($"and striking until it stops does stop ({turns} turns)",
                turns > 0 && !encounters.InFight);
            Check("and the screen came down with the fight", !fight.IsOpen);
        }

        // -- 14: auras --
        var resolve = ResolveManager.Instance;
        var anchoredBody = Placement(ArenaAnchored)?.Entity;
        var plainBody = Placement(ArenaTough)?.Entity;
        var faintBody = Placement(ArenaFaint)?.Entity;

        var standing = resolve != null && anchoredBody != null && plainBody != null && faintBody != null;
        Check("the nerve is tracked, and the bodies this needs are still in the room", standing);
        if (standing)
        {

            // A creature with no authored aura must have none.
            Check("a body nobody authored has no aura, so having one is typed rather than inherited",
                Mathf.IsZeroApprox(new EntityData().CorruptionAura));

            Check("the fixture boss projects one and the plain body does not, or nothing below separates them",
                anchoredBody.CorruptionAura > 0f && Mathf.IsZeroApprox(plainBody.CorruptionAura));

            combat.ResetAll();
            resolve.SetTo(resolve.Max);
            Check("nothing drains the nerve just for standing in the room — the aura is never ambient",
                Mathf.IsZeroApprox(resolve.CurrentRatePerSecond())
                && Mathf.IsEqualApprox(resolve.Current, resolve.Max));

            Check("the axe is what these turns are measured in", inv.Equip(Axe) && axe != null);

            // -- no aura --
            states.SetState(ArenaTough, EntityState.Corrupted);
            var plainDealt = CombatManager.DamageAgainst(axe.Deals, plainBody, axe.Potency);

            Check("a plain body is committed to", encounters.Engage(ArenaTough));
            Check("and a turn against it lands", encounters.Strike() && plainDealt > 0);
            Check("its turn took nothing off your nerve, because it has no aura to press with",
                Mathf.IsEqualApprox(resolve.Current, resolve.Max));
            Check("and closed nothing either — the whole wound is still standing",
                combat.WoundsOn(ArenaTough) == plainDealt);
            Check("out", encounters.Flee());

            // -- an aura, with the tether intact --
            combat.ResetAll();
            resolve.SetTo(resolve.Max);
            states.SetState(ArenaAnchored, EntityState.Corrupted);

            var bill = ArenaAura * resolve.Max;
            var closes = Mathf.Max(1,
                Mathf.RoundToInt(anchoredBody.Durability * GameConfig.AnchoredRegenFraction));
            var auraDealt = CombatManager.DamageAgainst(axe.Deals, anchoredBody, axe.Potency);

            // The heal must stay below what the axe deals.
            Check($"what the axe opens outpaces what the anchor closes ({auraDealt} against {closes})",
                auraDealt > closes && closes > 0);

            Check("committed to something anchored", encounters.Engage(ArenaAnchored));
            Check("and committing spent nothing — the aura bills turns, not the engagement",
                Mathf.IsEqualApprox(resolve.Current, resolve.Max) && encounters.TurnNumber == 0);

            // The drain is per turn, not per second.
            Check("no clock is running inside the fight either — a turn is the unit, not a second",
                Mathf.IsZeroApprox(resolve.CurrentRatePerSecond()));

            Check("one turn against it", encounters.Strike());
            Check($"cost a quarter of the bar ({resolve.Current:F0} of {resolve.Max:F0})",
                Mathf.IsEqualApprox(resolve.Current, resolve.Max - bill));
            Check("and it closed part of what you opened on its own turn",
                combat.WoundsOn(ArenaAnchored) == auraDealt - closes);

            Check("a second turn bills again, so it is a rate and not an opening toll",
                encounters.Strike()
                && Mathf.IsEqualApprox(resolve.Current, resolve.Max - bill * 2f));
            Check("and the body closed again, so the fight is a race you are still winning",
                combat.WoundsOn(ArenaAnchored) == (auraDealt - closes) * 2);

            Check("out", encounters.Flee());

            // -- the same body, tether cut --
            combat.ResetAll();
            resolve.SetTo(resolve.Max);
            states.SetState(ArenaLoosed, EntityState.Severed);

            Check("the loosed one is the very same body, so only its tether differs",
                ReferenceEquals(Placement(ArenaLoosed).Entity, anchoredBody));
            Check("committed to it", encounters.Engage(ArenaLoosed));
            Check("a turn against it", encounters.Strike());
            Check("costs no nerve at all, because a cut tether has nothing to press with",
                Mathf.IsEqualApprox(resolve.Current, resolve.Max));
            Check("and nothing closes — severing took the regeneration with the drain, not one of the two",
                combat.WoundsOn(ArenaLoosed) == auraDealt);
            Check("out", encounters.Flee());
            Check("and the wound stayed open, which is what severing was for",
                combat.WoundsOn(ArenaLoosed) == auraDealt);

            // -- a body too slight to regenerate --
            combat.ResetAll();
            resolve.SetTo(resolve.Max);
            vitality.SetTo(vitality.Max - 20f);
            inv.AddItem(Salve, 1);
            states.SetState(ArenaFaint, EntityState.Corrupted);

            Check("a body slight enough that the fraction rounds away to nothing",
                Mathf.RoundToInt(faintBody.Durability * GameConfig.AnchoredRegenFraction) == 0);
            Check("committed to it", encounters.Engage(ArenaFaint));
            Check("and carrying a wound worth closing",
                combat.Wound(ArenaFaint, faintBody, axe.Deals, 4) == 4);

            // A salve instead of a strike, to show that the heal belongs to the creature's turn.
            var beforeSalve = combat.WoundsOn(ArenaFaint);
            Check("a turn passes with no blow struck at all", encounters.Treat(Salve));
            Check("and it still closed a point, because a heal that rounds to nothing is not a heal",
                combat.WoundsOn(ArenaFaint) == beforeSalve - 1);
            Check("and that turn was billed like any other", resolve.Current < resolve.Max);
            Check("out", encounters.Flee());

            // -- running out of Resolve during a fight --
            combat.ResetAll();
            vitality.ResetAll();
            states.SetState(ArenaAnchored, EntityState.Corrupted);
            resolve.SetTo(bill);

            // Armed for this check, or there would be no blow to look for.
            var anchoredDeals = anchoredBody.Deals;
            var anchoredDamage = anchoredBody.Damage;
            anchoredBody.Deals = DamageType.Edge;
            anchoredBody.Damage = 7;

            Check("committed with exactly one turn of nerve left", encounters.Engage(ArenaAnchored)
                && Mathf.IsEqualApprox(resolve.Current, bill));
            Check("that turn empties it", encounters.Strike());
            Check("and the fight is over rather than carrying on at zero", !encounters.InFight);
            Check("you are at a camp, which is where an empty nerve and an empty body both send you",
                CampManager.IsCamp(nav.CurrentRoom));
            Check("with the nerve back, because arriving at a bench refills it",
                Mathf.IsEqualApprox(resolve.Current, resolve.Max));
            Check("and the work closed over, because you left an anchored body",
                combat.WoundsOn(ArenaAnchored) == 0);

            // The fight ended mid-turn, so nothing may hit the player at the camp.
            Check("and nothing followed you — a fight that ended mid-turn cannot strike you at the camp",
                Mathf.IsEqualApprox(vitality.Current, vitality.Max));

            anchoredBody.Deals = anchoredDeals;
            anchoredBody.Damage = anchoredDamage;
            Check("and the body is disarmed again for whatever reads it next",
                anchoredBody.Damage == 0 && anchoredBody.Deals == DamageType.None);

            // Back to the arena.
            nav.GoToRoom(ArenaRoomId);
            Check("and the arena is where the section carries on", nav.CurrentRoomId == ArenaRoomId);

            combat.ResetAll();
            vitality.ResetAll();
            resolve.SetTo(resolve.Max);
            states.SetState(ArenaLoosed, EntityState.Corrupted);
        }

        // -- 12: a collapse takes nothing --
        combat.ResetAll();
        inv.AddItem(Reagent, 2);

        inv.Equip(Maul);
        inv.Equip(Coat);
        Check("dressed for it",
            inv.EquippedWeapon?.Id == Maul && inv.EquippedArmour?.Id == Coat);
        Check("and carrying something loose", inv.Has(Reagent));

        // Low enough that one warded blow empties the bar.
        vitality.SetTo(3f);
        Check("engaging at the end of your strength", encounters.Engage(ArenaHitter));
        Check("its answer puts you down", encounters.Strike() && vitality.Current > 3f);
        Check("and the fight is over rather than following you out of the room", !encounters.InFight);
        Check("you wake at a camp", CampManager.IsCamp(nav.CurrentRoom));

        Check("still wearing what you were wearing",
            inv.EquippedWeapon?.Id == Maul && inv.EquippedArmour?.Id == Coat);
        Check("and still carrying it, because worn is not spent", inv.Has(Maul) && inv.Has(Coat));
        Check("and still carrying the traps you set", traps.All(id => inv.Has(id)));
        Check("and the loose reagents too, because a collapse takes nothing", inv.Has(Reagent));

        // -- Clean up --
        inv.Unequip(EquipSlot.Weapon);
        inv.Unequip(EquipSlot.Armour);
        encounters.ResetAll();
        combat.ResetAll();
        vitality.ResetAll();

        foreach (var id in new[] { ArenaBeast, ArenaFreed, ArenaKilled })
        {
            world.SetFlag(Flags.Freed(id), false);
            world.SetFlag(Flags.Defeated(id), false);
        }

        world.SetFlag(Flags.Cleansed(ArenaRoomId), false);
    }

    // ---- Travel ----------------------------------------------------------

    /// <summary>
    /// The return-to-camp verb: works from any screen outside a fight or a pocket, and only goes to camps
    /// already visited.
    /// </summary>
    private static void GateTravel()
    {
        Section("travel  getting to a camp from anywhere");

        var camp = CampManager.Instance;
        var nav = NavigationManager.Instance;
        var world = WorldStateManager.Instance;
        var vitality = VitalityManager.Instance;
        var resolve = ResolveManager.Instance;
        var encounters = EncounterManager.Instance;
        var pockets = PocketManager.Instance;
        var states = EntityStateManager.Instance;

        Check("the verb has a manager to live on", camp != null);
        if (camp == null) return;

        // A headless run cannot press the key, so check that it is bound.
        Check("the key that opens the menu is bound", InputMap.HasAction("camp"));

        SetRealm(GameRealm.Waking);
        pockets.ForceClear();
        encounters.ResetAll();

        // -- Visiting a camp makes it a destination --
        world.SetFlag(Flags.CampFound("verify_camp"), false);
        world.SetFlag(Flags.CampFound("verify_camp_two"), false);

        nav.GoToRoom("verify_wilds");
        Check("open ground never becomes somewhere you can travel to",
            !CampManager.KnownCamps.Contains("verify_wilds"));
        Check("and a camp nobody has stood in is not offered either",
            !CampManager.KnownCamps.Contains("verify_camp"));
        Check("so the verb refuses it for not being found",
            camp.InspectTravel("verify_camp") == TravelBlock.NotFound);
        Check("and attempting it anyway moves nobody",
            !camp.TravelToCamp("verify_camp") && nav.CurrentRoomId == "verify_wilds");

        nav.GoToRoom("verify_camp");
        Check("standing in one is what makes it a destination",
            CampManager.KnownCamps.Contains("verify_camp"));

        Check("and finding one camp does not find the others",
            !CampManager.KnownCamps.Contains("verify_camp_two"));

        // -- Travelling from open ground --
        nav.GoToRoom("verify_camp_two");
        nav.GoToRoom("verify_wilds");
        vitality.SetTo(vitality.Max - 40f);
        resolve.SetTo(resolve.Max * 0.4f);

        Check("the verb carries you there from open ground", camp.TravelToCamp("verify_camp"));
        Check("and you are standing in it", nav.CurrentRoomId == "verify_camp");

        // Travelling in must do exactly what walking in does.
        Check("arriving by menu refills the body, exactly as walking in does",
            Mathf.IsEqualApprox(vitality.Current, vitality.Max));
        Check("and the nerve", Mathf.IsEqualApprox(resolve.Current, resolve.Max));
        Check("and rebinds where you would wake", camp.ReturnCampRoomId == "verify_camp");
        Check("and the camp you came from is still a destination",
            CampManager.KnownCamps.Contains("verify_camp_two"));

        // -- Refusals about the destination --
        Check("the camp you are standing in is refused, and not as a failure",
            camp.InspectTravel("verify_camp") == TravelBlock.AlreadyHere);
        Check("a room with no bench is not somewhere to travel to",
            camp.InspectTravel("verify_wilds") == TravelBlock.NotACamp);
        Check("and neither is a room that does not exist",
            camp.InspectTravel("no_such_room_anywhere") == TravelBlock.NotACamp);

        // -- Refused during a fight --
        nav.GoToRoom(ArenaRoomId);
        states.SetState(ArenaTough, EntityState.Corrupted);
        Check("a fight is running for the refusal to be about", encounters.Engage(ArenaTough));
        Check("the verb refuses inside a fight",
            camp.InspectTravel("verify_camp") == TravelBlock.InFight);
        Check("attempting it anyway leaves you in the room",
            !camp.TravelToCamp("verify_camp") && nav.CurrentRoomId == ArenaRoomId);

        Check("and the fight you were in is still running", encounters.InFight);
        encounters.Flee();
        Check("and the ordinary way out of a fight still works", !encounters.InFight);

        // -- Refused inside a pocket --
        nav.GoToRoom("verify_camp");
        SetRealm(GameRealm.Dream);
        Check("the realm alone does not close the road out",
            camp.InspectTravel("verify_camp_two") == TravelBlock.None);
        SetRealm(GameRealm.Waking);

        // Depends on being in a pocket, not on the realm.
        resolve.SetTo(resolve.Max);
        Check("a pocket is entered for the refusal", pockets.Enter(TravelPocketId));
        var insidePocket = nav.CurrentRoomId;
        Check("the verb refuses inside a pocket",
            camp.InspectTravel("verify_camp_two") == TravelBlock.InPocket);
        Check("and attempting it leaves you in the pocket",
            !camp.TravelToCamp("verify_camp_two") && nav.CurrentRoomId == insidePocket);

        pockets.Leave();
        Check("the road opens the moment you are out, from the same room",
            camp.TravelToCamp("verify_camp_two") && nav.CurrentRoomId == "verify_camp_two");
        SetRealm(GameRealm.Waking);

        // -- The menu --
        nav.GoToRoom("verify_wilds");
        var panel = _hud?.Camp;
        Check("the camp menu is in the tree, whether or not a scene authored it", panel != null);

        if (panel != null)
        {
            Check("it opens out on open ground", panel.Open());
            Check("and offers exactly the camps that are found",
                panel.RowCount == CampManager.KnownCamps.Count);
            Check("it tints the room it is drawn over", panel.DimsTheRoom);
            Check("and the tint is behind the rows rather than over them", panel.DimDrawsBehindTheRows);

            Check("pressing a row is the verb", panel.DebugPressRowNamed("A Bench Under Canvas"));
            Check("so the menu is down and you are in that camp",
                !panel.IsOpen && nav.CurrentRoomId == "verify_camp");

            // The current camp is listed, but disabled.
            Check("reopened at a bench, that bench is still listed", panel.Open());

            var here = -1;
            for (var i = 0; i < panel.RowCount; i++)
                if (panel.RowLabelAt(i).Contains("A Bench Under Canvas")) here = i;

            Check("the camp you are standing in has a row of its own", here >= 0);
            Check("it cannot be pressed, and it says why in the manager's own words",
                here >= 0 && !panel.RowEnabledAt(here) &&
                panel.RowLabelAt(here).Contains(CampManager.Words(TravelBlock.AlreadyHere)));
            Check("and pressing it moves nobody",
                !panel.DebugPressRowNamed("A Bench Under Canvas") &&
                nav.CurrentRoomId == "verify_camp");

            // -- The menu and the satchel never open together --
            panel.Close();
            _hud.ToggleSatchel();
            Check("the satchel opens", _hud.Inventory?.IsOpen == true);
            Check("and opening the camp menu shuts it", _hud.ToggleCampMenu() && panel.IsOpen);
            Check("so only one dim is ever drawn", _hud.Inventory?.IsOpen != true);
            _hud.ToggleSatchel();
            Check("and opening the satchel again shuts the menu",
                !panel.IsOpen && _hud.Inventory?.IsOpen == true);
            _hud.ToggleSatchel();

            // -- The menu never opens over a fight --
            Check("the menu covers the screen, so nothing under it can be clicked", panel.BlocksTheRoom);

            panel.Close();
            nav.GoToRoom(ArenaRoomId);
            states.SetState(ArenaCut, EntityState.Corrupted);
            Check("the menu opens in a room with a creature in it, before any fight", panel.Open());
            Check("and a fight starting takes it down rather than leaving it behind the fight screen",
                encounters.Engage(ArenaCut) && !panel.IsOpen);
            encounters.Flee();

            // The menu refuses to open instead of showing only disabled rows.
            panel.Close();
            nav.GoToRoom(ArenaRoomId);
            states.SetState(ArenaCut, EntityState.Corrupted);
            Check("a second fight, to open the menu against", encounters.Engage(ArenaCut));
            Check("the menu will not even open inside a fight", !panel.Open() && !panel.IsOpen);
            Check("and that fight is still running too", encounters.InFight);

            // -- The satchel never opens during a fight --
            var inv = InventoryCraftingManager.Instance;
            inv.ResetAll();
            inv.AddItem("salve_clearmind", 2);
            VitalityManager.Instance.SetTo(VitalityManager.Instance.Max - 20f);

            Check("the satchel will not open inside a fight either",
                !_hud.ToggleSatchel() && _hud.Inventory?.IsOpen != true);
            Check("and a salve cannot be spent from it, turn-free, while a fight is running",
                inv.InspectUse("salve_clearmind") == UseBlock.InFight);
            Check("attempting it anyway keeps the salve",
                !inv.UseItem("salve_clearmind") && inv.GetCount("salve_clearmind") == 2);

            // The fight's own salve verb must still work.
            var turnBefore = encounters.TurnNumber;
            Check("but the fight's own verb still treats", encounters.Treat("salve_clearmind"));
            Check("and that one cost a turn, which the satchel never did",
                encounters.TurnNumber == turnBefore + 1 && inv.GetCount("salve_clearmind") == 1);

            Check("and the fight survived all of that", encounters.InFight);
            encounters.Flee();
            inv.ResetAll();
            VitalityManager.Instance.ResetAll();
        }

        // -- Destinations survive a save --
        const string path = "user://verify_travel.json";

        encounters.ResetAll();
        nav.GoToRoom("verify_wilds");
        Check("the travel save writes", SaveService.Save(path));

        world.SetFlag(Flags.CampFound("verify_camp"), false);
        world.SetFlag(Flags.CampFound("verify_camp_two"), false);
        Check("both destinations were actually cleared",
            !CampManager.KnownCamps.Contains("verify_camp") &&
            !CampManager.KnownCamps.Contains("verify_camp_two"));

        Check("the travel save loads", SaveService.Load(path));
        Check("and it puts you back on open ground, where nothing can rebind",
            nav.CurrentRoomId == "verify_wilds");
        Check("so both destinations came out of the file",
            CampManager.KnownCamps.Contains("verify_camp") &&
            CampManager.KnownCamps.Contains("verify_camp_two"));

        SaveService.DeleteSave(path);

        // -- An older save, with a return point and no destinations --
        const string oldPath = "user://verify_travel_old.json";

        nav.GoToRoom("verify_camp");
        nav.GoToRoom("verify_wilds");
        world.SetFlag(Flags.CampFound("verify_camp"), false);
        Check("a save in the pre-unit-5 shape is written",
            camp.ReturnCampRoomId == "verify_camp" &&
            !CampManager.KnownCamps.Contains("verify_camp") &&
            SaveService.Save(oldPath));

        camp.ResetAll();
        Check("the travel save loads", SaveService.Load(oldPath));
        Check("and an old file's return point is a destination again",
            CampManager.KnownCamps.Contains("verify_camp"));
        Check("so the menu it loads into is not empty",
            camp.InspectTravel("verify_camp") == TravelBlock.None);

        SaveService.DeleteSave(oldPath);
    }

    /// <summary>
    /// A Waking screen with a pocket entrance: two hotspots on one flag, one shown before the pocket is
    /// cleared and one after.
    /// </summary>
    private static RoomData PocketDoorRoom()
    {
        var room = new RoomData
        {
            Id = PocketDoorRoomId,
            DisplayName = "A Broken Thing On The Ground",
            ChapterId = "verify",
        };

        var taken = Flags.PocketCleared(PocketKnot);

        room.Hotspots.Add(new HotspotData
        {
            Id = PocketDoorId,
            Label = "Something Half-Remembered",
            Kind = HotspotKind.CrossToDream,
            PocketId = PocketKnot,
            RequiredFlag = taken,
            RequiredFlagValue = false,
        });

        room.Hotspots.Add(new HotspotData
        {
            Id = PocketRemnantId,
            Label = "Broken, Now",
            Kind = HotspotKind.Examine,
            ExamineText = "Whatever it was holding is out of it.",
            RequiredFlag = taken,
            RequiredFlagValue = true,
        });

        return room;
    }

    // ---- Dream pockets ---------------------------------------------------

    private const string PocketKnowledge = "verify_pocket_knowledge";
    private const string PocketKnot = "verify_pocket_knot";
    private const string PocketBoss = "verify_pocket_boss";
    private const string PocketBlueprint = "lore_verify_pocket";

    /// <summary>A pocket that grants a real authored page.</summary>
    private const string PocketPage = "verify_pocket_page";
    private const string PocketPageBlueprint = "lore_craft_stoneworking";

    /// <summary>A pocket for <see cref="GateTravel"/> to be refused inside of.</summary>
    private const string TravelPocketId = "verify_pocket_travel";

    private const string PocketDoorRoomId = "verify_pocket_door";
    private const string PocketDoorId = "verify_pocket_entrance";
    private const string PocketRemnantId = "verify_pocket_remnant";

    /// <summary>Max Resolve the synthetic knowledge pocket grants.</summary>
    private const int PocketResolveGrant = 7;

    /// <summary>A real scene, used to give a fixture pocket some geometry.</summary>
    private const string ProbeScenePath = "res://scenes/dream/DreamProbe.tscn";

    /// <summary>
    /// Dream pockets: entering, what finishing one grants, and leaving early without losing anything.
    /// </summary>
    private static void GatePockets()
    {
        Section("pockets  the way into the Dream, and the way back");

        var pockets = PocketManager.Instance;
        var nav = NavigationManager.Instance;
        var world = WorldStateManager.Instance;
        var inv = InventoryCraftingManager.Instance;
        var resolve = ResolveManager.Instance;
        var camp = CampManager.Instance;
        var encounters = EncounterManager.Instance;
        var states = EntityStateManager.Instance;
        var vitality = VitalityManager.Instance;

        Check("the manager is registered", pockets != null);
        if (pockets == null) return;

        // A headless run cannot press the key, so check that it is bound.
        Check("the debug key that reaches the seam is bound", InputMap.HasAction("debug_pocket"));

        pockets.ForceClear();
        encounters.ResetAll();
        SetRealm(GameRealm.Waking);

        // -- Every authored pocket loads --
        var authoredPockets = pockets.Pockets
            .Where(kv => !kv.Key.StartsWith("verify_"))
            .Select(kv => kv.Value)
            .ToList();

        Check($"every pocket file on disk registered a pocket "
            + $"({authoredPockets.Count} of {FilesIn(GameConfig.PocketDataDir)})",
            FilesIn(GameConfig.PocketDataDir) > 0 &&
            authoredPockets.Count == FilesIn(GameConfig.PocketDataDir));

        // -- Every scene a pocket names exists --
        var badScene = authoredPockets
            .Where(p => p.HasScene && !ResourceLoader.Exists(p.ScenePath))
            .Select(p => $"{p.Id}: {p.ScenePath}")
            .ToList();
        Check($"every pocket that names a scene names one that is really there{Listing(badScene)}",
            badScene.Count == 0);

        var scened = authoredPockets.Where(p => p.HasScene).ToList();
        var standIns = authoredPockets.Where(p => !p.HasScene).ToList();
        Check($"and at least one pocket is still walked rather than taken, so the crossing is reachable in play "
            + $"({scened.Count} with a scene, {standIns.Count} standing in of {authoredPockets.Count})",
            scened.Count >= 1);

        // -- Fixtures --
        var knowledge = new PocketData
        {
            Id = PocketKnowledge,
            DisplayName = "Somewhere Remembered",
            Kind = PocketKind.Knowledge,
            GrantsBlueprintId = PocketBlueprint,
            GrantsMaxResolve = PocketResolveGrant,
        };
        var knot = new PocketData { Id = PocketKnot, DisplayName = "A Knot", Kind = PocketKind.Knot };
        var boss = new PocketData
        {
            Id = PocketBoss,
            DisplayName = "A Tether",
            Kind = PocketKind.Boss,
            TargetEntityId = ArenaTough,
            GrantsAbility = DreamVerb.Float,
        };

        var pagePocket = new PocketData
        {
            Id = PocketPage,
            DisplayName = "Somewhere He Wrote Down",
            Kind = PocketKind.Knowledge,
            GrantsBlueprintId = PocketPageBlueprint,
        };

        pockets.DebugRegisterPocket(knowledge);
        pockets.DebugRegisterPocket(knot);
        pockets.DebugRegisterPocket(boss);
        pockets.DebugRegisterPocket(pagePocket);

        foreach (var id in new[] { PocketKnowledge, PocketKnot, PocketBoss, PocketPage })
            world.SetFlag(Flags.PocketCleared(id), false);

        world.SetFlag(Flags.KnotCut(PocketKnot), false);
        inv.ResetAll();
        resolve.ResetAll();

        // -- Going in --
        nav.GoToRoom("verify_wilds");
        Check("out here you are not in a pocket", !pockets.InPocket);
        Check("and the shared predicate agrees", !PocketManager.InsideTheDream);

        // Sampled before entering, so that the whole visit is covered.
        var vitalityOnEntry = vitality?.Current ?? 0f;

        Check("the way in is open", pockets.CanEnter(PocketKnowledge));
        Check("crossing puts you inside", pockets.Enter(PocketKnowledge) && pockets.InPocket);
        Check("and names which pocket", pockets.CurrentPocketId == PocketKnowledge);
        Check("the realm follows you in, because you are there rather than looking",
            RealmTransitionManager.Instance.CurrentRealm == GameRealm.Dream);
        Check("and it remembers the screen to put you back on", pockets.ReturnRoomId == "verify_wilds");

        // -- What is locked while inside --
        Check("the realm is locked while you are inside", RealmTransitionManager.Instance.TransitionsLocked);
        Check("the body dims to say it is not in play",
            _hud == null || _hud.VitalityOpacity < 1f);
        Check("but stays readable rather than vanishing, because it is a promise not an absence",
            _hud == null || _hud.VitalityOpacity > 0.2f);
        Check("and the nerve is never dimmed",
            _hud == null || Mathf.IsEqualApprox(_hud.ResolveOpacity, 1f));

        // A pocket is not a room.
        Check("a pocket id is not a room, so navigation never learns about it",
            nav.GetRoom(PocketKnowledge) == null && nav.CurrentRoomId == "verify_wilds");

        // -- Waking-world systems refuse inside a pocket --
        Check("the camp verb refuses, and says which refusal",
            camp.InspectTravel("verify_camp") == TravelBlock.InPocket);
        Check("and the HUD puts the nerve above the body, because the body cannot move in here",
            _hud == null || _hud.TopPoolLabel == "RESOLVE");

        pockets.Leave();
        inv.AddItem("herb_bitterroot", 5);
        inv.AddItem("mat_tallow", 5);

        // The bench, in a room that is a camp.
        nav.GoToRoom("verify_camp");
        Check("standing at a bench out of a pocket is being at camp", camp.AtCamp);
        Check("the same bench is shut from inside one",
            pockets.Enter(PocketKnowledge) && !camp.AtCamp);
        pockets.Leave();
        Check("and open again the moment you are back", camp.AtCamp);

        // The station, in a room with no bench.
        nav.GoToRoom(StationRoomId);
        Check("a field station works out of a pocket", inv.Inspect(StationRecipeId) == CraftBlock.None);
        Check("and is shut from inside one",
            pockets.Enter(PocketKnowledge) &&
            inv.Inspect(StationRecipeId) == CraftBlock.NotAtStation);
        pockets.Leave();
        Check("and open again on the way out", inv.Inspect(StationRecipeId) == CraftBlock.None);

        inv.ResetAll();
        nav.GoToRoom("verify_wilds");
        Check("back on open ground for the rest of the section",
            pockets.Enter(PocketKnowledge) && pockets.ReturnRoomId == "verify_wilds");

        // -- One pocket at a time --
        Check("you cannot cross into a second pocket from inside one",
            pockets.InspectEnter(PocketKnot) == PocketBlock.AlreadyInside);

        // -- Completing: the grant, the flag, the return --
        var maxBefore = resolve.Max;
        Check("the blueprint is not known yet", !inv.IsDiscovered(PocketBlueprint));

        Check("finishing the pocket reports that it did", pockets.Complete());
        Check("and it grants the craft family — the only thing in the game that ever will",
            inv.IsDiscovered(PocketBlueprint));
        Check("and raises the ceiling by exactly what it was authored to give",
            Mathf.IsEqualApprox(resolve.Max, maxBefore + PocketResolveGrant));
        Check("with the new headroom arriving full, so the reward is visible in the frame it lands",
            Mathf.IsEqualApprox(resolve.Current, resolve.Max));
        Check("it writes the pocket's flag", world.GetFlag(Flags.PocketCleared(PocketKnowledge)));
        Check("you are out, and on the screen you left",
            !pockets.InPocket && nav.CurrentRoomId == "verify_wilds");
        Check("and the realm came back with you",
            RealmTransitionManager.Instance.CurrentRealm == GameRealm.Waking);
        Check("and unlocked behind you", !RealmTransitionManager.Instance.TransitionsLocked);
        Check("the camp verb works again out here",
            camp.InspectTravel("verify_camp") == TravelBlock.None);

        // -- The HUD switches back, and Vitality never moved --
        Check("the body is the top bar again once you are out",
            _hud == null || _hud.TopPoolLabel == "VITALITY");
        Check("and undimmed, because it can be hurt out here",
            _hud == null || Mathf.IsEqualApprox(_hud.VitalityOpacity, 1f));

        Check("Vitality never moved while you were in there",
            vitality == null || Mathf.IsEqualApprox(vitality.Current, vitalityOnEntry));

        // -- The view shows the right screen --
        Check("the view shows the screen you came back to",
            _view == null || _view.DisplayedRoomId == "verify_wilds");
        Check("and the HUD names it, rather than the pocket you left",
            _hud == null || _hud.DisplayedRoomName == "Open Ground");

        // Control: the view does follow a normal move.
        nav.GoToRoom("verify_camp");
        Check("and it tracks an ordinary navigation too, so it is not simply blank",
            _view == null || _view.DisplayedRoomId == "verify_camp");
        nav.GoToRoom("verify_wilds");

        // A stale RoomEntered must not change what the view draws.
        EventBus.Instance.EmitRoomEntered(PocketDoorRoomId);
        Check("a stale RoomEntered does not repaint the view over where you actually are",
            _view == null || _view.DisplayedRoomId == "verify_wilds");
        Check("nor rename the room in the HUD",
            _hud == null || _hud.DisplayedRoomName == "Open Ground");

        // -- A finished pocket stays closed --
        Check("a finished pocket cannot be entered again",
            pockets.InspectEnter(PocketKnowledge) == PocketBlock.AlreadyTaken);
        Check("and attempting it does nothing", !pockets.Enter(PocketKnowledge) && !pockets.InPocket);

        // -- The grant cannot land twice --
        var maxAfterOne = resolve.Max;
        world.SetFlag(Flags.PocketCleared(PocketKnowledge), false);
        Check("re-opened for the double-grant probe", pockets.Enter(PocketKnowledge));
        world.SetFlag(Flags.PocketCleared(PocketKnowledge));
        Check("completing a pocket whose flag is already set still returns you", pockets.Complete());
        Check("but grants nothing a second time — eight points is the whole budget",
            Mathf.IsEqualApprox(resolve.Max, maxAfterOne));

        // -- The page arrives with the knowledge --
        Check("the page this pocket teaches is an item on disk, not just a discovery key",
            inv.GetItem(PocketPageBlueprint)?.Category == ItemCategory.Lore);
        Check("and it is not in the satchel yet", !inv.Has(PocketPageBlueprint));
        Check("nor is the family known", !inv.IsDiscovered(PocketPageBlueprint));

        Check("crossing into the pocket that teaches it", pockets.Enter(PocketPage));
        Check("and finishing it reports that it did", pockets.Complete());
        Check("teaches the family", inv.IsDiscovered(PocketPageBlueprint));
        Check("and puts the page itself in the satchel, so the journal has something to show",
            inv.Has(PocketPageBlueprint));
        Check("exactly one of it, because a page is a record and not a stack",
            inv.GetCount(PocketPageBlueprint) == 1);

        // Taken back out, so that later sections do not find it.
        inv.RemoveItem(PocketPageBlueprint, 1);
        Check("and the satchel is put back the way it was found", !inv.Has(PocketPageBlueprint));

        // -- Leaving early writes nothing --
        Check("a fresh pocket is enterable", pockets.Enter(PocketKnot));
        Check("leaving reports that it did", pockets.Leave());
        Check("and you are back outside",
            !pockets.InPocket && nav.CurrentRoomId == "verify_wilds");

        Check("it wrote no flag", !world.GetFlag(Flags.PocketCleared(PocketKnot)));
        Check("it cut no knot", !world.GetFlag(Flags.KnotCut(PocketKnot)));
        Check("and the way in is still open, so an ejection costs only the trip",
            pockets.InspectEnter(PocketKnot) == PocketBlock.None);

        // -- Knot pockets --
        Check("crossing the knot pocket again", pockets.Enter(PocketKnot));
        Check("and finishing it cuts the knot",
            pockets.Complete() && world.GetFlag(Flags.KnotCut(PocketKnot)));

        // -- Boss pockets --
        nav.GoToRoom(ArenaRoomId);
        states.SetState(ArenaTough, EntityState.Corrupted);
        Check("the body is anchored before the pocket",
            states.GetState(ArenaTough) == EntityState.Corrupted);
        Check("crossing into the boss pocket", pockets.Enter(PocketBoss));

        Check("the verb is not held before the anchor is pulled", !PocketManager.Holds(DreamVerb.Float));
        Check("and finishing it severs the tether",
            pockets.Complete() && states.GetState(ArenaTough) == EntityState.Severed);
        Check("and teaches the verb the anchor was holding",
            PocketManager.Holds(DreamVerb.Float) &&
            world.GetFlag(Flags.VerbLearned(DreamVerb.Float)));
        Check("from the room the entrance was on", nav.CurrentRoomId == ArenaRoomId);

        // -- Killing the boss first and taking the pocket after --
        world.SetFlag(Flags.PocketCleared(PocketBoss), false);
        world.SetFlag(Flags.VerbLearned(DreamVerb.Float), false);
        states.SetState(ArenaTough, EntityState.Purified);

        Check("a body that already went down cannot be severed",
            !states.Sever(ArenaTough) && states.GetState(ArenaTough) == EntityState.Purified);

        Check("so taking its pocket afterwards leaves the corpse where it fell",
            pockets.Enter(PocketBoss) && pockets.Complete() &&
            states.GetState(ArenaTough) == EntityState.Purified);

        Check("and it still pays the verb, because the anchor was pulled either way",
            PocketManager.Holds(DreamVerb.Float) &&
            world.GetFlag(Flags.VerbLearned(DreamVerb.Float)) &&
            world.GetFlag(Flags.PocketCleared(PocketBoss)));

        Check("Suppress is held from the start, with no flag behind it",
            PocketManager.Holds(DreamVerb.Suppress) &&
            !world.GetFlag(Flags.VerbLearned(DreamVerb.Suppress)));
        Check("and a verb nobody has been taught is not held",
            !PocketManager.Holds(DreamVerb.Flare));

        world.SetFlag(Flags.VerbLearned(DreamVerb.Float), false);

        // -- The nodes a pocket scene is built from --
        world.SetFlag(Flags.PocketCleared(PocketKnot), false);
        Check("a pocket to reach an anchor in", pockets.Enter(PocketKnot));

        // Freed directly, because QueueFree never runs in a synchronous test.
        var anchor = new PocketAnchor();
        Check("pulling the anchor finishes the pocket", anchor.Pull() && !pockets.InPocket);
        Check("and it writes the flag the entrance reads",
            world.GetFlag(Flags.PocketCleared(PocketKnot)));

        Check("and it cannot be pulled twice", !anchor.Pull());

        world.SetFlag(Flags.PocketCleared(PocketKnot), false);
        Check("a pocket to walk out of", pockets.Enter(PocketKnot));
        var exit = new PocketExit();
        Check("the exit leaves without finishing", exit.Leave() && !pockets.InPocket);
        Check("and it wrote nothing, so the entrance survives",
            !world.GetFlag(Flags.PocketCleared(PocketKnot)) &&
            pockets.InspectEnter(PocketKnot) == PocketBlock.None);

        // The verb gate, both ways round.
        var gated = new Node3D();
        var gate = new PocketGate { Requires = DreamVerb.Float };
        gated.AddChild(gate);

        gate.Apply();
        Check("a Float gate is shut before the verb is learned", !gate.IsOpen && !gated.Visible);

        world.SetFlag(Flags.VerbLearned(DreamVerb.Float));
        gate.Apply();
        Check("and open once it is", gate.IsOpen && gated.Visible);

        gate.Inverted = true;
        gate.Apply();
        Check("inverted, it is the piece the verb takes away", !gate.IsOpen);

        gate.Inverted = false;
        gate.Requires = DreamVerb.Suppress;
        gate.Apply();
        Check("a Suppress gate is always open, because that verb needs no flag", gate.IsOpen);

        gate.Requires = DreamVerb.None;
        gate.Apply();
        Check("and an unset gate lets the player through rather than walling off a pocket", gate.IsOpen);

        // -- Gates also switch collision off --
        var csgGated = new CsgBox3D { UseCollision = true, CollisionLayer = 1, CollisionMask = 1 };
        var csgGate = new PocketGate { Requires = DreamVerb.Float };
        csgGated.AddChild(csgGate);
        (Engine.GetMainLoop() as SceneTree)?.Root.AddChild(csgGated);

        world.SetFlag(Flags.VerbLearned(DreamVerb.Float), false);
        csgGate.Apply();
        Check("a shut gate takes a CSG blockout's collision away and not just its mesh, "
            + $"so you cannot stand on it (layer {csgGated.CollisionLayer}, visible {csgGated.Visible})",
            !csgGated.Visible && csgGated.CollisionLayer == 0 && csgGated.CollisionMask == 0);

        world.SetFlag(Flags.VerbLearned(DreamVerb.Float));
        csgGate.Apply();
        Check("and opening it hands the collision back rather than leaving the ledge a ghost",
            csgGated.Visible && csgGated.CollisionLayer == 1 && csgGated.CollisionMask == 1);

        (Engine.GetMainLoop() as SceneTree)?.Root.RemoveChild(csgGated);
        csgGated.Free();

        var bodyGated = new StaticBody3D { CollisionLayer = 1, CollisionMask = 1 };
        var bodyGate = new PocketGate { Requires = DreamVerb.Float };
        bodyGated.AddChild(bodyGate);

        world.SetFlag(Flags.VerbLearned(DreamVerb.Float), false);
        bodyGate.Apply();
        Check("a shut gate does the same to a StaticBody3D, and stops it processing",
            bodyGated.CollisionLayer == 0 && bodyGated.CollisionMask == 0
            && bodyGated.ProcessMode == Node.ProcessModeEnum.Disabled);

        world.SetFlag(Flags.VerbLearned(DreamVerb.Float));
        bodyGate.Apply();
        Check("and gives both back when it opens",
            bodyGated.CollisionLayer == 1 && bodyGated.ProcessMode == Node.ProcessModeEnum.Inherit);

        bodyGated.Free();

        // -- Granting a verb after a gate has loaded --
        var late = new Node3D();
        var lateGate = new PocketGate { Requires = DreamVerb.Float };
        late.AddChild(lateGate);

        world.SetFlag(Flags.VerbLearned(DreamVerb.Float), false);
        lateGate.Apply();
        Check("a gate that read before the grant is shut", !lateGate.IsOpen && !late.Visible);

        // Setting the flag is not enough on its own; the gate has to be re-read.
        world.SetFlag(Flags.VerbLearned(DreamVerb.Float));
        Check("and stays shut on the grant alone, because gates do not poll for a change that cannot happen",
            !lateGate.IsOpen && !late.Visible);

        Check("re-reading the subtree is what opens it, and it finds every gate in there",
            PocketGate.ReapplyAll(late) == 1 && lateGate.IsOpen && late.Visible);

        // -- A deferred call that arrives after the scene is gone --
        var scenedPocket = pockets.Pockets.Values.FirstOrDefault(p => p.HasScene);
        if (scenedPocket != null)
        {
            var orphanHolder = new Node { SceneFilePath = scenedPocket.ScenePath };
            var orphan = new PocketStandalone();
            orphanHolder.AddChild(orphan);

            world.SetFlag(Flags.PocketCleared(scenedPocket.Id), false);
            Check($"'{scenedPocket.Id}' would take a standalone run as things stand, so the refusal below is "
                + "about the tree and not about the pocket",
                !PocketManager.InsideTheDream && pockets.InspectEnter(scenedPocket.Id) == PocketBlock.None);

            orphan.Engage();
            Check("a helper that has left the tree does not cross you into a pocket built from geometry that "
                + "has been freed", !orphan.Engaged && !PocketManager.InsideTheDream);

            orphanHolder.Free();
        }

        anchor.Free();
        exit.Free();
        gated.Free();
        late.Free();
        world.SetFlag(Flags.VerbLearned(DreamVerb.Float), false);

        // -- Refused during a fight --
        world.SetFlag(Flags.PocketCleared(PocketKnot), false);
        states.SetState(ArenaCut, EntityState.Corrupted);
        Check("a fight is running for the refusal to be about", encounters.Engage(ArenaCut));
        Check("a pocket refuses to open inside a fight",
            pockets.InspectEnter(PocketKnot) == PocketBlock.InFight);
        Check("attempting it leaves you in the room",
            !pockets.Enter(PocketKnot) && !pockets.InPocket && nav.CurrentRoomId == ArenaRoomId);

        encounters.Flee();

        // -- A pocket that does not exist --
        Check("an unregistered id is a content error, not a player state",
            pockets.InspectEnter("no_such_pocket_anywhere") == PocketBlock.NoSuchPocket);
        Check("and entering it does nothing", !pockets.Enter("no_such_pocket_anywhere"));

        // -- Running out of Resolve --
        world.SetFlag(Flags.PocketCleared(PocketKnot), false);
        nav.GoToRoom("verify_camp");  // sets the return point
        nav.GoToRoom("verify_wilds");
        inv.ResetAll();
        inv.AddItem("herb_graveflower", 3);

        Check("a pocket to run out of nerve in", pockets.Enter(PocketKnot));
        resolve.SetTo(1f);
        resolve.SetTo(0f);

        Check("emptying the nerve throws you out of the pocket", !pockets.InPocket);
        Check("and puts you at the last camp, exactly as an empty body does",
            nav.CurrentRoomId == "verify_camp");
        Check("with the nerve back, because arriving at a camp refills both",
            Mathf.IsEqualApprox(resolve.Current, resolve.Max));

        Check("the pocket was not spent by being thrown out of",
            !world.GetFlag(Flags.PocketCleared(PocketKnot)) &&
            pockets.InspectEnter(PocketKnot) == PocketBlock.None);
        Check("and it took nothing off you on the way",
            inv.GetCount("herb_graveflower") == 3);

        Check("and the realm came back with you rather than stranding you in the Dream",
            RealmTransitionManager.Instance.CurrentRealm == GameRealm.Waking);

        inv.ResetAll();

        // -- The entrance hotspot --
        world.SetFlag(Flags.PocketCleared(PocketKnot), false);
        nav.GoToRoom(PocketDoorRoomId);

        var entrance = Hotspot(PocketDoorId);
        var remnant = Hotspot(PocketRemnantId);

        Check("the entrance is there before it is used",
            entrance != null && InteractionService.IsAvailable(entrance));
        Check("and the broken remnant is not, because nothing is broken yet",
            remnant != null && !InteractionService.IsAvailable(remnant));

        // ---- An entrance with and without a 3D scene -------------
        knot.ScenePath = ProbeScenePath;

        Check("a pocket with a scene refuses to hand its reward over from out here",
            pockets.InspectTakeFromWaking(PocketKnot) == PocketBlock.MustBeWalked);
        Check("clicking the entrance crosses you over",
            InteractionService.ActivateHotspot(entrance) && pockets.InPocket &&
            pockets.CurrentPocketId == PocketKnot);
        Check("and finishing puts you back on the screen the door was on",
            pockets.Complete() && nav.CurrentRoomId == PocketDoorRoomId);

        Check("the entrance is gone once the pocket is taken",
            !InteractionService.IsAvailable(entrance));
        Check("and the broken thing it left behind is what is there instead",
            InteractionService.IsAvailable(remnant));
        Check("clicking the spent entrance crosses nobody over",
            !InteractionService.ActivateHotspot(entrance) && !pockets.InPocket);

        // ---- A pocket with no scene grants on click -------------------------------------
        knot.ScenePath = "";
        world.SetFlag(Flags.PocketCleared(PocketKnot), false);
        world.SetFlag(Flags.KnotCut(PocketKnot), false);

        Check("with no scene yet, the door is still open and the remnant still hidden",
            InteractionService.IsAvailable(entrance) && !InteractionService.IsAvailable(remnant));
        Check("and now it is the *taking* that is offered rather than the walking",
            pockets.InspectTakeFromWaking(PocketKnot) == PocketBlock.None);

        Check("clicking it grants what the pocket holds without crossing you over",
            InteractionService.ActivateHotspot(entrance) && !pockets.InPocket);
        Check("you never left the screen",
            nav.CurrentRoomId == PocketDoorRoomId &&
            RealmTransitionManager.Instance.CurrentRealm == GameRealm.Waking);
        Check("the knot is cut all the same, which is the whole reward of this one",
            world.GetFlag(Flags.KnotCut(PocketKnot)));

        // The same three facts that a finished pocket leaves behind.
        Check("the pocket counts as cleared, exactly as finishing it would",
            world.GetFlag(Flags.PocketCleared(PocketKnot)));
        Check("so the entrance breaks the same way",
            !InteractionService.IsAvailable(entrance));
        Check("and leaves the same remnant behind",
            InteractionService.IsAvailable(remnant));

        world.SetFlag(Flags.KnotCut(PocketKnot), false);
        Check("the spent entrance is inert, so a second click cannot even reach the grant",
            !InteractionService.ActivateHotspot(entrance) &&
            !world.GetFlag(Flags.KnotCut(PocketKnot)));
        Check("and asking the manager directly is refused as already taken, which is what guards the grant here",
            pockets.InspectTakeFromWaking(PocketKnot) == PocketBlock.AlreadyTaken &&
            !pockets.TakeFromWaking(PocketKnot) &&
            !world.GetFlag(Flags.KnotCut(PocketKnot)));

        // -- The message shown when a pocket grants on click --
        var described = (PocketManager.Instance?.Pockets ?? new Dictionary<string, PocketData>())
            .Where(kv => !kv.Key.StartsWith("verify_") && kv.Key != ContentReport.ReferencePocketId)
            .Where(kv => kv.Value != null)
            .ToList();

        List<string> Silent(Func<PocketData, bool> carries, Func<PocketData, string> expected) => described
            .Where(kv => carries(kv.Value))
            .Where(kv => !PocketManager.Describe(kv.Value).Contains(expected(kv.Value)))
            .Select(kv => kv.Key)
            .OrderBy(s => s)
            .ToList();

        var mute = described
            .Where(kv => PocketManager.Describe(kv.Value) == "nothing")
            .Select(kv => kv.Key)
            .OrderBy(s => s)
            .ToList();

        Check($"every authored pocket can say what it gives you ({described.Count} pockets){Listing(mute)}",
            mute.Count == 0);

        // The page's display name when it is a real item, otherwise its id.
        var unnamedPage = Silent(
            p => !string.IsNullOrEmpty(p.GrantsBlueprintId),
            p => InventoryCraftingManager.Instance?.GetItem(p.GrantsBlueprintId)?.DisplayName
                 ?? p.GrantsBlueprintId);
        Check($"and the ones that teach name the page{Listing(unnamedPage)}", unnamedPage.Count == 0);

        var unnamedResolve = Silent(p => p.GrantsMaxResolve > 0, p => $"+{p.GrantsMaxResolve} max Resolve");
        Check($"and the ones that raise the ceiling say by how much{Listing(unnamedResolve)}",
            unnamedResolve.Count == 0);

        // Player-facing words, not the enum name.
        var unnamedVerb = Silent(p => p.GrantsAbility != DreamVerb.None,
            p => PocketManager.Words(p.GrantsAbility));
        Check($"and the two that teach a verb name it{Listing(unnamedVerb)}", unnamedVerb.Count == 0);

        var unnamedKnot = Silent(p => p.Kind == PocketKind.Knot, _ => "knot");
        Check($"and the three that cut a knot say so{Listing(unnamedKnot)}", unnamedKnot.Count == 0);

        var unnamedTether = Silent(p => !string.IsNullOrEmpty(p.TargetEntityId), p => p.TargetEntityId);
        Check($"and the three that sever name whose tether it is{Listing(unnamedTether)}",
            unnamedTether.Count == 0);

        // -- Which pocket the debug key opens --
        var withScenes = pockets.Pockets
            .Where(kv => kv.Value is { HasScene: true })
            .Select(kv => kv.Key)
            .OrderBy(id => id)
            .ToList();

        var flagWas = withScenes.ToDictionary(id => id, id => world.GetFlag(Flags.PocketCleared(id)));
        foreach (var id in withScenes) world.SetFlag(Flags.PocketCleared(id), false);

        var picked = Main.DebugPocketToCrossInto(pockets);
        Check($"the debug crossing picks a pocket that has a scene "
            + $"({withScenes.Count} of {pockets.Pockets.Count} do) [{(picked == "" ? "none" : picked)}]",
            withScenes.Count > 0 && withScenes.Contains(picked));

        // With every built pocket cleared, the key must offer nothing.
        foreach (var id in withScenes) world.SetFlag(Flags.PocketCleared(id), true);

        var fallback = Main.DebugPocketToCrossInto(pockets);
        Check($"and with those spent it offers nothing rather than a pocket with no way out "
            + $"[{(fallback == "" ? "none" : fallback)}]",
            fallback == "");

        foreach (var (id, was) in flagWas) world.SetFlag(Flags.PocketCleared(id), was);

        // -- What verbs and creatures cost --
        world.SetFlag(Flags.PocketCleared(PocketKnot), false);
        DreamVerbs.ReleaseAll();

        // Fills the bar without touching the ceiling.
        resolve.SetTo(resolve.Max);

        Check("nothing drains while you are awake",
            Mathf.IsZeroApprox(resolve.CurrentRatePerSecond()));
        Check("and a verb cannot be held out here at all", !DreamVerbs.BeginHold(DreamVerb.Suppress));

        Check("a pocket to spend a verb in", pockets.Enter(PocketKnot));
        Check("Suppress can be held, because you have it from the first frame",
            DreamVerbs.BeginHold(DreamVerb.Suppress));
        Check("and it costs what it is priced at",
            Mathf.IsEqualApprox(resolve.CurrentRatePerSecond(), GameConfig.SuppressDrainPerSecond));

        Check("a verb you have not been taught cannot be held", !DreamVerbs.BeginHold(DreamVerb.Float));

        world.SetFlag(Flags.VerbLearned(DreamVerb.Float));
        Check("and can be the moment it is learned", DreamVerbs.BeginHold(DreamVerb.Float));
        Check("two verbs held cost the sum, not the larger",
            Mathf.IsEqualApprox(resolve.CurrentRatePerSecond(),
                GameConfig.SuppressDrainPerSecond + GameConfig.FloatDrainPerSecond));

        Check("letting one go stops paying for it",
            DreamVerbs.EndHold(DreamVerb.Float) &&
            Mathf.IsEqualApprox(resolve.CurrentRatePerSecond(), GameConfig.SuppressDrainPerSecond));

        // Every exit drops every hold.
        pockets.Leave();
        Check("leaving a pocket releases whatever was held",
            DreamVerbs.HeldVerbs.Count == 0 && Mathf.IsZeroApprox(resolve.CurrentRatePerSecond()));

        // -- The verb keys (DreamVerbHold) --
        var verbInput = new DreamVerbHold();

        // Every verb needs an action, and every action must exist in the input map.
        var keyless = System.Enum.GetValues<DreamVerb>()
            .Where(v => v != DreamVerb.None && !DreamVerbHold.Actions.ContainsKey(v))
            .Select(v => v.ToString()).ToList();
        Check($"every Dream verb has a key behind it{Listing(keyless)}", keyless.Count == 0);

        var unbound = DreamVerbHold.Actions.Values.Where(a => !InputMap.HasAction(a)).ToList();
        Check($"and the project binds every action the node reads{Listing(unbound)}", unbound.Count == 0);

        // -- The readout only lists verb keys that work --
        var benchLike = new Node();
        Check("a scene with nothing behind the verb keys is not called wired",
            !DreamLookTuner.VerbsWiredIn(benchLike));

        // One level down, because in real scenes the node is not a direct child.
        var deep = new Node();
        var deepHolder = new Node();
        deep.AddChild(deepHolder);
        deepHolder.AddChild(new DreamVerbHold());
        Check("a poller anywhere in the scene is, at any depth", DreamLookTuner.VerbsWiredIn(deep));

        // The standalone helper counts too, because it adds the poller a frame later.
        var helped = new Node();
        helped.AddChild(new PocketStandalone());
        Check("and so does the helper that brings one, so the label is right on the first frame too",
            DreamLookTuner.VerbsWiredIn(helped));

        benchLike.Free();
        deep.Free();
        helped.Free();

        world.SetFlag(Flags.PocketCleared(PocketKnot), false);
        Check("a pocket to press a key in", pockets.Enter(PocketKnot));
        resolve.SetTo(resolve.Max);

        // The host adds it, so no scene has to.
        Check("and the host gave it a verb poller, with no scene authoring one",
            _host == null || _host.VerbInputLive);

        Input.ActionPress("dream_suppress");
        verbInput.Poll();
        Check("holding the key holds the verb", DreamVerbs.IsHolding(DreamVerb.Suppress));
        Check("and the meter is spent for it",
            Mathf.IsEqualApprox(resolve.CurrentRatePerSecond(), GameConfig.SuppressDrainPerSecond));

        Input.ActionRelease("dream_suppress");
        verbInput.Poll();
        Check("letting the key go ends the hold and the cost",
            !DreamVerbs.IsHolding(DreamVerb.Suppress) && Mathf.IsZeroApprox(resolve.CurrentRatePerSecond()));

        // Flare, because Float was already learned above.
        Input.ActionPress("dream_flare");
        verbInput.Poll();
        Check("a key for a verb you have not been taught spends nothing",
            !DreamVerbs.IsHolding(DreamVerb.Flare) && Mathf.IsZeroApprox(resolve.CurrentRatePerSecond()));
        Input.ActionRelease("dream_flare");

        // Control for the check below.
        pockets.Leave();
        Check("and the poller goes away with the pocket", _host == null || !_host.VerbInputLive);

        Input.ActionPress("dream_suppress");
        verbInput.Poll();
        Check("and out here that same key on that same verb does nothing",
            !DreamVerbs.IsHolding(DreamVerb.Suppress) && Mathf.IsZeroApprox(resolve.CurrentRatePerSecond()));
        Input.ActionRelease("dream_suppress");

        // Leaving must drop the hold even while the key is still down.
        world.SetFlag(Flags.PocketCleared(PocketKnot), false);
        Check("a pocket to be holding a key inside of", pockets.Enter(PocketKnot));
        Input.ActionPress("dream_suppress");
        verbInput.Poll();
        Check("the key is down and the verb is held", DreamVerbs.IsHolding(DreamVerb.Suppress));

        pockets.Leave();
        Check("leaving drops the hold even with the key still down",
            !DreamVerbs.IsHolding(DreamVerb.Suppress));

        world.SetFlag(Flags.PocketCleared(PocketKnot), false);
        Check("crossing back in, the key never having been released", pockets.Enter(PocketKnot));
        verbInput.Poll();
        Check("picks the hold up again rather than waiting for a release",
            DreamVerbs.IsHolding(DreamVerb.Suppress));

        Input.ActionRelease("dream_suppress");
        verbInput.Poll();
        pockets.Leave();
        verbInput.Free();

        // -- The debug flood light (DreamAuthorLight) --
        var floodRoot = new Node();
        var floodTree = Engine.GetMainLoop() as SceneTree;
        Check("a live scene tree to hang the fixture in, or its teardown is untestable", floodTree != null);
        floodTree?.Root.AddChild(floodRoot);

        var floodEnv = new WorldEnvironment { Environment = new Godot.Environment { AmbientLightEnergy = 0.04f } };
        var floodLook = new ShaderMaterial();
        var floodContainer = new SubViewportContainer { Material = floodLook };
        floodRoot.AddChild(floodEnv);
        floodRoot.AddChild(floodContainer);

        var flood = new DreamAuthorLight();
        floodRoot.AddChild(flood);

        Check("the flood starts down", !flood.IsFlooded);

        flood.Toggle();
        Check("pressing it lights the pocket at once",
            flood.IsFlooded && floodEnv.Environment.AmbientLightEnergy > 1f);

        Check("and takes the monochrome off, or flooding would make it less legible rather than more",
            floodContainer.Material == null);

        flood.Toggle();
        Check("pressing it again puts the ambient back exactly",
            !flood.IsFlooded && Mathf.IsEqualApprox(floodEnv.Environment.AmbientLightEnergy, 0.04f));

        // The same material instance, not an equal one.
        Check("and the same look material, not a replacement",
            ReferenceEquals(floodContainer.Material, floodLook));

        // Leaving while it is on must restore everything.
        flood.Toggle();
        Check("flooded again, to leave while it is up", flood.IsFlooded);
        floodRoot.RemoveChild(flood);
        Check("the light going away restores what it changed, with no second press",
            Mathf.IsEqualApprox(floodEnv.Environment.AmbientLightEnergy, 0.04f)
            && ReferenceEquals(floodContainer.Material, floodLook));

        // Two lights in one tree: only one may answer the key.
        floodRoot.AddChild(flood);

        var second = new DreamAuthorLight();
        floodRoot.AddChild(second);
        Check("with two lights in the tree, the first one in holds the key",
            flood.OwnsTheKey && !second.OwnsTheKey);

        // The key is actually pressed here.
        Check("the key behind the flood is bound", InputMap.HasAction(DreamAuthorLight.ToggleAction));

        Input.ActionPress(DreamAuthorLight.ToggleAction);
        second.Poll();
        flood.Poll();
        Input.ActionRelease(DreamAuthorLight.ToggleAction);
        second.Poll();
        flood.Poll();

        Check("pressing the key reaches the holder", flood.IsFlooded);
        Check("and not the spare, which would toggle it straight back and read as a dead key",
            !second.IsFlooded);

        flood.Toggle();

        flood.Free();
        second.Poll();
        Check("the key passes on when the holder goes, rather than dying with it", second.OwnsTheKey);

        floodTree?.Root.RemoveChild(floodRoot);
        floodRoot.Free();

        // The host adds one to every pocket.
        world.SetFlag(Flags.PocketCleared(PocketKnot), false);
        Check("a pocket to author by", pockets.Enter(PocketKnot));
        Check("and the host gave it a flood light, with no scene authoring one",
            _host == null || _host.AuthorLight != null);

        pockets.Leave();
        Check("which goes away with the pocket", _host == null || _host.AuthorLight == null);

        // -- The boundary box (PocketBounds) --
        var bounds = new PocketBounds { Size = new Vector3(20.0f, 8.0f, 30.0f), Thickness = 2.0f };
        floodTree?.Root.AddChild(bounds);

        Check("four walls and a lid", bounds.ShapeCount == 5);

        // A little inside each face, and a little outside.
        var justInside = new[]
        {
            new Vector3(9.9f, 4.0f, 0.0f), new Vector3(-9.9f, 4.0f, 0.0f),
            new Vector3(0.0f, 4.0f, 14.9f), new Vector3(0.0f, 4.0f, -14.9f),
            new Vector3(0.0f, 7.9f, 0.0f), new Vector3(0.0f, 0.1f, 0.0f),
        };
        var justOutside = new[]
        {
            new Vector3(10.1f, 4.0f, 0.0f), new Vector3(-10.1f, 4.0f, 0.0f),
            new Vector3(0.0f, 4.0f, 15.1f), new Vector3(0.0f, 4.0f, -15.1f),
            new Vector3(0.0f, 8.1f, 0.0f),
        };

        Check("the volume you typed is the volume you get, right up to each face",
            justInside.All(p => bounds.Contains(p) && !bounds.Blocks(p)));
        Check("and a step past any face is solid, including straight up, which is what stops Float",
            justOutside.All(p => bounds.Blocks(p)));

        // The floor is open on purpose, so that a hole in the authored floor is noticed.
        Check("the floor is left open on purpose", !bounds.Blocks(new Vector3(0.0f, -0.1f, 0.0f)));

        // A second set of walls would sit exactly on the first, so count them.
        bounds.Rebuild();
        bounds.Rebuild();
        Check("rebuilding replaces the box rather than stacking another inside it", bounds.ShapeCount == 5);

        bounds.BuildCap = false;
        bounds.Rebuild();
        Check("and the lid can be taken off for a pocket with a real ceiling", bounds.ShapeCount == 4
            && !bounds.Blocks(new Vector3(0.0f, 8.1f, 0.0f)));

        // The border is only drawn when asked for.
        Check("no shell until it is asked for", !bounds.ShellFaces.Any());

        bounds.BuildCap = true;
        bounds.BorderShell = true;
        bounds.BorderValue = 0.55f;
        bounds.Rebuild();

        var faces = bounds.ShellFaces.ToList();
        Check($"asked for, every wall is drawn and none is drawn twice ({faces.Count} of {bounds.ShapeCount})",
            faces.Count == bounds.ShapeCount && bounds.ShapeCount == 5);

        // Unshaded, or it would be black beyond the lamp.
        Check("and drawn unshaded, so it reads out past the lamp instead of going black",
            faces.All(f => f.MaterialOverride is StandardMaterial3D
            {
                ShadingMode: BaseMaterial3D.ShadingModeEnum.Unshaded,
                CullMode: BaseMaterial3D.CullModeEnum.Disabled,
            }));

        // Grey, because the look shader turns any colour white.
        Check("and in grey, because a tinted border would be promoted to the objective white",
            faces.All(f => f.MaterialOverride is StandardMaterial3D m
                && Mathf.IsEqualApprox(m.AlbedoColor.R, m.AlbedoColor.G)
                && Mathf.IsEqualApprox(m.AlbedoColor.G, m.AlbedoColor.B)));

        floodTree?.Root.RemoveChild(bounds);
        bounds.Free();

        // -- The shared Dream environment --
        var dreamEnv = ResourceLoader.Load<Godot.Environment>("res://scenes/dream/DreamEnvironment.tres");
        Check("the Dream has one shared environment", dreamEnv != null);

        if (dreamEnv != null)
        {
            var fog = dreamEnv.FogLightColor;
            var chroma = Mathf.Max(Mathf.Max(fog.R, fog.G), fog.B) - Mathf.Min(Mathf.Min(fog.R, fog.G), fog.B);

            // The look shader turns any colour in the fog pure white.
            Check($"the Dream's fog has no colour in it, on or off (chroma {chroma:0.000}, "
                + $"enabled {dreamEnv.FogEnabled}, mode {dreamEnv.FogMode}, "
                + $"{dreamEnv.FogDepthBegin:0.#}→{dreamEnv.FogDepthEnd:0.#})",
                chroma < 0.04f);

            // Reversed values would make the fog silently disappear.
            Check("and a depth band that runs outward rather than inward",
                dreamEnv.FogDepthEnd > dreamEnv.FogDepthBegin);
        }

        // -- Suppress puts the lamp out (DreamSuppressibleLight) --
        world.SetFlag(Flags.PocketCleared(PocketKnot), false);
        Check("a pocket to put the lamp out in", pockets.Enter(PocketKnot));
        resolve.SetTo(resolve.Max);

        var lamp = new DreamSuppressibleLight { OmniRange = 6.0f, FadeSeconds = 0.2f, SuppressedFraction = 0.0f };
        floodTree?.Root.AddChild(lamp);

        // While lit, changes made by the tuner must stick.
        lamp.OmniRange = 9.0f;
        lamp.Tick(1.0);
        Check("while you are lit it does not touch the radius, so the tuner still owns it",
            Mathf.IsEqualApprox(lamp.OmniRange, 9.0f) && Mathf.IsEqualApprox(lamp.BaseRange, 9.0f));

        Check("holding the verb", DreamVerbs.BeginHold(DreamVerb.Suppress));
        lamp.Tick(1.0);
        Check("puts the lamp out", Mathf.IsZeroApprox(lamp.OmniRange) && Mathf.IsZeroApprox(lamp.Factor));

        DreamVerbs.EndHold(DreamVerb.Suppress);
        lamp.Tick(1.0);
        Check("and letting go brings back the radius it was tuned to, not the one it was built with",
            Mathf.IsEqualApprox(lamp.OmniRange, 9.0f));

        // It can also leave some light on.
        lamp.SuppressedFraction = 0.25f;
        DreamVerbs.BeginHold(DreamVerb.Suppress);
        lamp.Tick(1.0);
        Check("and how much lamp is left while hiding is authored, not fixed at nothing",
            Mathf.IsEqualApprox(lamp.OmniRange, 9.0f * 0.25f));

        DreamVerbs.EndHold(DreamVerb.Suppress);
        lamp.Tick(1.0);

        // Flare is the opposite, on the same value.
        world.SetFlag(Flags.VerbLearned(DreamVerb.Flare), true);
        lamp.FlaredMultiple = 3.0f;
        Check("holding Flare", DreamVerbs.BeginHold(DreamVerb.Flare));
        lamp.Tick(4.0);
        Check("throws the lamp wide instead of putting it out",
            Mathf.IsEqualApprox(lamp.OmniRange, 9.0f * 3.0f));

        // Suppress wins when both are held.
        DreamVerbs.BeginHold(DreamVerb.Suppress);
        lamp.Tick(4.0);
        Check("and hiding beats flaring when both are held, rather than the louder one winning",
            Mathf.IsEqualApprox(lamp.OmniRange, 9.0f * 0.25f));
        Check("while paying for both, because the meter sums them",
            Mathf.IsEqualApprox(resolve.CurrentRatePerSecond(),
                GameConfig.SuppressDrainPerSecond + GameConfig.FlareDrainPerSecond));

        DreamVerbs.EndHold(DreamVerb.Suppress);
        DreamVerbs.EndHold(DreamVerb.Flare);
        world.SetFlag(Flags.VerbLearned(DreamVerb.Flare), false);
        floodTree?.Root.RemoveChild(lamp);
        lamp.Free();
        pockets.Leave();

        // -- Dream creature files --
        var creatureFiles = new List<string>();
        using (var creatureDir = DirAccess.Open(GameConfig.DreamCreatureDataDir))
        {
            if (creatureDir != null)
            {
                creatureDir.ListDirBegin();
                for (var f = creatureDir.GetNext(); f != ""; f = creatureDir.GetNext())
                    if (!creatureDir.CurrentIsDir() && (f.EndsWith(".tres") || f.EndsWith(".tres.remap")))
                        creatureFiles.Add($"{GameConfig.DreamCreatureDataDir}/{f.TrimSuffix(".remap")}");
            }
        }

        var creatures = creatureFiles
            .Select(path => ResourceLoader.Load<DreamCreatureData>(path))
            .Where(c => c != null)
            .ToList();

        Check($"every creature file on disk loaded ({creatures.Count} of {creatureFiles.Count})",
            creatureFiles.Count > 0 && creatures.Count == creatureFiles.Count);

        var namelessCreature = creatures
            .Where(c => string.IsNullOrEmpty(c.Id) || string.IsNullOrEmpty(c.DisplayName))
            .Select(c => string.IsNullOrEmpty(c.Id) ? "<no id>" : c.Id)
            .ToList();

        // The name is what the player reads when it touches them.
        Check($"each one has an id and something to be called{Listing(namelessCreature)}",
            namelessCreature.Count == 0);

        var duplicateCreature = creatures
            .GroupBy(c => c.Id)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToList();
        Check($"and the ids are distinct{Listing(duplicateCreature)}", duplicateCreature.Count == 0);

        // A creature that banishes never takes a chunk, so a cost on one would be ignored.
        var costlyBanisher = creatures
            .Where(c => c.Banishes && c.ResolveCost != 0)
            .Select(c => $"{c.Id}: {c.ResolveCost}")
            .ToList();
        Check($"a creature that banishes authors no chunk, because nothing would read it{Listing(costlyBanisher)}",
            costlyBanisher.Count == 0);

        // One that does not banish must cost something.
        var freeMinor = creatures
            .Where(c => !c.Banishes && c.ResolveCost <= 0)
            .Select(c => c.Id)
            .ToList();
        Check($"and one that does not banish costs something, or it is scenery{Listing(freeMinor)}",
            freeMinor.Count == 0);

        // A boss creature must stop hunting when the light goes out, so that Suppress works against it.
        var relentless = creatures
            .Where(c => c.Banishes && !c.PursuesOnlyWhenLit)
            .Select(c => c.Id)
            .ToList();
        Check($"and it stops hunting when the light goes out, or Suppress is not an answer to it{Listing(relentless)}",
            relentless.Count == 0);

        // -- Every pocket scene, built and inspected --
        foreach (var pocketScene in authoredPockets.Where(p => p.HasScene && ResourceLoader.Exists(p.ScenePath)))
        {
            var packed = ResourceLoader.Load<PackedScene>(pocketScene.ScenePath);
            var root = packed?.Instantiate();

            Check($"{pocketScene.Id}'s scene builds", root != null);
            if (root == null) continue;

            // Clear the verbs first, because gates read them on entering the tree.
            if (WorldStateManager.Instance is { } gateWorld)
            {
                foreach (DreamVerb verb in System.Enum.GetValues<DreamVerb>())
                {
                    if (verb != DreamVerb.None) gateWorld.SetFlag(Flags.VerbLearned(verb), false);
                }
            }

            floodTree?.Root.AddChild(root);

            var all = new List<Node>();
            void Walk(Node n) { all.Add(n); foreach (var c in n.GetChildren()) Walk(c); }
            Walk(root);

            // The host adds it beside RoomView.
            Check($"{pocketScene.Id} is a Control, so it can sit beside the room view", root is Control);

            var containers = all.OfType<SubViewportContainer>().ToList();
            Check($"{pocketScene.Id} draws its 3D through a SubViewportContainer", containers.Count > 0);

            // The look shader sits on the container.
            Check($"{pocketScene.Id} wears the look pass, or the Dream is in colour",
                containers.Any(c => c.Material != null));

            // stretch_shrink gives the 480x270 render.
            Check($"{pocketScene.Id} shrinks its viewport, or the dither lands on the wrong grid",
                containers.All(c => c.StretchShrink > 1));

            // Nearest filtering, or the upscale would blur the pixels.
            Check($"{pocketScene.Id} upscales without filtering, so the pixels stay pixels",
                containers.All(c => c.TextureFilter is CanvasItem.TextureFilterEnum.Nearest
                    or CanvasItem.TextureFilterEnum.NearestWithMipmaps));

            var viewports = all.OfType<SubViewport>().ToList();
            Check($"{pocketScene.Id} has a viewport for the host to switch off while you are awake", viewports.Count > 0);

            // Sharing the parent world keeps the scene visible in the editor.
            var privateWorld = viewports.Where(v => v.OwnWorld3D).ToList();
            Check($"{pocketScene.Id} shares the parent world, or none of it can be authored ({privateWorld.Count} private)",
                privateWorld.Count == 0);

            // Without a way out, a wrong turn costs the whole visit.
            var ways = all.Count(n => n is PocketExit or PocketAnchor);
            Check($"{pocketScene.Id} has a way back out of it ({ways})", ways > 0);

            // Run both ways: from the game, and on its own.
            var standalones = all.OfType<PocketStandalone>().ToList();
            if (standalones.Count > 0)
            {
                var sceneGates = all.OfType<PocketGate>().ToList();
                var shutBefore = sceneGates.Count(g => !g.IsOpen);

                foreach (var standalone in standalones) standalone.Engage();
                Check($"{pocketScene.Id}'s helper crosses you in when nothing else has, and picks its own pocket",
                    standalones.All(s => s.Engaged) && pockets.CurrentPocketId == pocketScene.Id);

                // Gates must be re-read after the helper grants the verbs.
                if (standalones.Any(s => s.Engaged && s.GrantVerbs) && sceneGates.Count > 0)
                {
                    Check($"{pocketScene.Id}'s gated geometry is back after the grant, not hidden for the "
                        + $"session ({shutBefore} of {sceneGates.Count} were shut before it)",
                        sceneGates.All(g => g.IsOpen));
                }

                // The keys need a poller as well.
                Check($"{pocketScene.Id}'s helper also brings a verb poller, or the keys reach nothing",
                    standalones.All(s => s.VerbInputLive));

                Check($"{pocketScene.Id} advertises the verb keys because they are wired, not because the text is "
                    + "static", DreamLookTuner.VerbsWiredIn(root));

                // The readout's text must match what is wired.
                if (root.GetNodeOrNull<Label>("%Readout") is { } sceneReadout)
                {
                    Check($"and its readout names them on screen, where they are read from ({pocketScene.Id})",
                        sceneReadout.Text.Contains("Q hide") && sceneReadout.Text.Contains("E flare"));
                }

                // The whole standalone path, end to end.
                var poller = standalones
                    .Select(s => s.GetNodeOrNull<DreamVerbHold>("VerbInput"))
                    .FirstOrDefault(p => p != null);

                if (poller != null)
                {
                    Input.ActionPress("dream_flare");
                    poller.Poll();
                    Check($"pressing the Flare key inside {pocketScene.Id} opens the hold, binding and all",
                        DreamVerbs.IsHolding(DreamVerb.Flare));

                    Input.ActionRelease("dream_flare");
                    poller.Poll();
                    Check("and letting the key go closes it", !DreamVerbs.IsHolding(DreamVerb.Flare));

                    foreach (var sceneLamp in all.OfType<DreamSuppressibleLight>())
                    {
                        Check($"{pocketScene.Id}'s lamp starts lit, so the dimming below is a change",
                            sceneLamp.BaseRange > 0.0f
                            && Mathf.IsEqualApprox(sceneLamp.OmniRange, sceneLamp.BaseRange));

                        var dimmed = sceneLamp.BaseRange * Mathf.Clamp(sceneLamp.SuppressedFraction, 0.0f, 1.0f);

                        Input.ActionPress("dream_suppress");
                        poller.Poll();
                        sceneLamp.Tick(1.0);
                        Check($"and holding Suppress in the scene takes it down to {dimmed:0.00} "
                            + $"from {sceneLamp.BaseRange:0.00} (it is at {sceneLamp.OmniRange:0.00})",
                            Mathf.IsEqualApprox(sceneLamp.OmniRange, dimmed));

                        Input.ActionRelease("dream_suppress");
                        poller.Poll();
                        sceneLamp.Tick(1.0);
                        Check("and letting go gives the light back",
                            Mathf.IsEqualApprox(sceneLamp.OmniRange, sceneLamp.BaseRange));
                    }
                }

                pockets.Leave();
                foreach (DreamVerb granted in System.Enum.GetValues<DreamVerb>())
                    if (granted != DreamVerb.None) world.SetFlag(Flags.VerbLearned(granted), false);
            }

            floodTree?.Root.RemoveChild(root);
            root.QueueFree();
        }

        // -- A minor creature takes a chunk, then waits --
        var minor = new DreamCreatureData { Id = "verify_minor", ResolveCost = 9, TouchCooldownSeconds = 5f };
        var creature = new DreamCreature { Data = minor };

        world.SetFlag(Flags.PocketCleared(PocketKnot), false);
        Check("a pocket to be touched in", pockets.Enter(PocketKnot));
        resolve.SetTo(resolve.Max);

        var before = resolve.Current;
        Check("a touch costs a chunk of nerve rather than health",
            creature.Touch() && Mathf.IsEqualApprox(resolve.Current, before - minor.ResolveCost));
        Check("and the body is untouched, because nothing in the Dream may cost it",
            Mathf.IsEqualApprox(vitality.Current, vitality.Max));

        // Contact is reported every frame, so the second touch must cost nothing.
        var afterFirst = resolve.Current;
        Check("a second touch inside the cooldown costs nothing",
            !creature.Touch() && Mathf.IsEqualApprox(resolve.Current, afterFirst));
        Check("and it landed exactly once", creature.Touches == 1);

        // -- A boss ejects the player --
        var bossCreature = new DreamCreature
        {
            Data = new DreamCreatureData { Id = "verify_boss_thing", Banishes = true },
        };

        Check("still inside for the banish", pockets.InPocket);
        Check("a banish throws you out", bossCreature.Touch() && !pockets.InPocket);
        Check("and lands you at a camp, exactly as an empty bar does",
            CampManager.IsCamp(nav.CurrentRoom));
        Check("having taken the pocket from nobody",
            !world.GetFlag(Flags.PocketCleared(PocketKnot)) &&
            pockets.InspectEnter(PocketKnot) == PocketBlock.None);

        creature.Free();
        bossCreature.Free();
        world.SetFlag(Flags.VerbLearned(DreamVerb.Float), false);
        DreamVerbs.ReleaseAll();

        // SetTo and not ResetAll, because the raised ceiling is needed below.
        resolve.SetTo(resolve.Max);
        nav.GoToRoom("verify_wilds");

        // -- Saving keeps the ceiling, but not the pocket --
        const string pocketPath = "user://verify_pockets.json";

        nav.GoToRoom("verify_wilds");
        var savedMax = resolve.Max;
        Check("the ceiling is above the starting one, so the round trip means something",
            savedMax > GameConfig.ResolveMax);
        Check("the pocket save writes", SaveService.Save(pocketPath));

        resolve.ResetAll();
        Check("the ceiling was actually reset", Mathf.IsEqualApprox(resolve.Max, GameConfig.ResolveMax));

        Check("the pocket save loads", SaveService.Load(pocketPath));
        Check("and the raised ceiling came out of the file", Mathf.IsEqualApprox(resolve.Max, savedMax));

        // The ceiling has to be restored before the value.
        Check("and the bar with it, rather than trimmed to the old ceiling",
            resolve.Current > GameConfig.ResolveMax);

        // Loading always lands in a Waking room, with the pocket's entrance intact.
        world.SetFlag(Flags.PocketCleared(PocketKnot), false);
        Check("re-entered for the mid-pocket save", pockets.Enter(PocketKnot));
        Check("the save still writes from in there", SaveService.Save(pocketPath));
        Check("and loading it puts you outside, with no pocket live",
            SaveService.Load(pocketPath) && !pockets.InPocket);
        Check("on an ordinary Waking screen", nav.CurrentRoomId == "verify_wilds");
        Check("and the entrance was not spent by the round trip",
            pockets.InspectEnter(PocketKnot) == PocketBlock.None);

        SaveService.DeleteSave(pocketPath);

        // -- Clean up --
        pockets.ForceClear();
        world.SetFlag(Flags.PocketCleared(PocketKnot), false);
        world.SetFlag(Flags.KnotCut(PocketKnot), false);
        states.SetState(ArenaTough, EntityState.Corrupted);
        resolve.ResetAll();
        inv.ResetAll();
        SetRealm(GameRealm.Waking);
        nav.GoToRoom("verify_wilds");
    }

    /// <summary>
    /// Checks every authored room for mistakes: broken references, blank fields, and gates that can never
    /// open.
    /// </summary>
    private static void GateAuthoredContent()
    {
        Section("content  the authoring, swept for silent mistakes");

        // Skip the rooms registered by the checks themselves.
        var rooms = NavigationManager.Instance.Rooms
            .Where(kv => !kv.Key.StartsWith("verify_"))
            .ToDictionary(kv => kv.Key, kv => kv.Value);

        Check("authored rooms are registered", rooms.Count > 0);

        // -- Removed content stays removed --
        var waystation = rooms.Where(kv => kv.Value?.ChapterId?.StartsWith("waystation") == true)
            .Select(kv => kv.Key).OrderBy(k => k).ToList();
        Check($"no rooms are left over from the first map{Listing(waystation)}", waystation.Count == 0);

        var gravecap = InventoryCraftingManager.Instance.Catalogue.Keys
            .Where(id => id.StartsWith("herb_gravecap")).OrderBy(k => k).ToList();
        Check($"and so is the item only it paid out{Listing(gravecap)}", gravecap.Count == 0);

        // -- At least one camp, and a way to reach it --
        var camps = rooms.Where(kv => CampManager.IsCamp(kv.Value)).Select(kv => kv.Key).ToList();
        Check($"at least one authored room is a camp{Listing(camps)}", camps.Count > 0);

        var reached = new HashSet<string> { GameConfig.StartingRoomId };
        var queue = new Queue<string>(reached);
        while (queue.Count > 0)
        {
            if (!rooms.TryGetValue(queue.Dequeue(), out var room)) continue;
            foreach (var h in room.Hotspots)
            {
                if (h is not { Kind: HotspotKind.Navigate }) continue;
                if (!string.IsNullOrEmpty(h.TargetRoomId) && reached.Add(h.TargetRoomId))
                    queue.Enqueue(h.TargetRoomId);
            }
        }

        Check("and you can walk to one from where the game starts",
            camps.Any(reached.Contains));

        // -- Every pocket entrance names a real pocket --
        var entrances = rooms
            .SelectMany(kv => kv.Value.Hotspots
                .Where(h => h is { Kind: HotspotKind.CrossToDream })
                .Select(h => (Room: kv.Key, Hotspot: h)))
            .ToList();

        var danglingPockets = entrances
            .Where(e => PocketManager.Instance?.GetPocket(e.Hotspot.PocketId) == null)
            .Select(e => $"{e.Room}/{e.Hotspot.Id}: {e.Hotspot.PocketId}")
            .ToList();

        Check($"every authored pocket entrance names a registered pocket "
            + $"({entrances.Count} authored){Listing(danglingPockets)}",
            danglingPockets.Count == 0);

        // -- Every pocket has an entrance --
        var doorsPerPocket = entrances
            .GroupBy(e => e.Hotspot.PocketId)
            .ToDictionary(g => g.Key, g => g.Count());

        var authoredPockets = (PocketManager.Instance?.Pockets
                               ?? new Dictionary<string, PocketData>())
            .Keys
            .Where(id => id != ContentReport.ReferencePocketId && !id.StartsWith("verify_"))
            .OrderBy(id => id)
            .ToList();

        var doorless = authoredPockets.Where(id => !doorsPerPocket.ContainsKey(id)).ToList();
        Check($"and every authored pocket has one of its own "
            + $"({authoredPockets.Count} pockets){Listing(doorless)}",
            doorless.Count == 0);

        var openedTwice = doorsPerPocket
            .Where(kv => kv.Value > 1)
            .Select(kv => $"{kv.Key} ×{kv.Value}")
            .OrderBy(s => s)
            .ToList();

        Check($"and no two entrances lead into the same one{Listing(openedTwice)}", openedTwice.Count == 0);

        // -- Every entrance has a cleared version --
        var unpaired = entrances
            .Where(e => !rooms[e.Room].Hotspots.Any(h =>
                h is { Kind: HotspotKind.Examine } &&
                h.RequiredFlagValue &&
                h.RequiredFlag == Flags.PocketCleared(e.Hotspot.PocketId)))
            .Select(e => $"{e.Room}/{e.Hotspot.Id}")
            .OrderBy(s => s)
            .ToList();

        Check($"and each one leaves a remnant behind when it is spent{Listing(unpaired)}", unpaired.Count == 0);

        // -- A pocket that severs names a creature on the map --
        var placedInstances = rooms.Values
            .SelectMany(r => r.Entities ?? new Godot.Collections.Array<EntityPlacement>())
            .Where(p => p != null)
            .Select(p => p.InstanceId)
            .ToHashSet();

        var severing = (PocketManager.Instance?.Pockets ?? new Dictionary<string, PocketData>())
            .Where(kv => !kv.Key.StartsWith("verify_") && !string.IsNullOrEmpty(kv.Value?.TargetEntityId))
            .ToList();

        var phantomTethers = severing
            .Where(kv => !placedInstances.Contains(kv.Value.TargetEntityId))
            .Select(kv => $"{kv.Key}: {kv.Value.TargetEntityId}")
            .OrderBy(s => s)
            .ToList();

        Check($"every pocket that cuts a tether names a body that is standing somewhere "
            + $"({severing.Count} sever){Listing(phantomTethers)}",
            phantomTethers.Count == 0);

        // -- Only boss pockets sever --
        var strayTethers = severing
            .Where(kv => kv.Value.Kind != PocketKind.Boss)
            .Select(kv => $"{kv.Key} ({kv.Value.Kind})")
            .OrderBy(s => s)
            .ToList();

        Check($"and only a boss pocket names one at all{Listing(strayTethers)}", strayTethers.Count == 0);

        // -- One camp per chapter, each with a way out --
        var campChapters = camps
            .Select(id => rooms[id].ChapterId ?? "")
            .GroupBy(c => c)
            .ToDictionary(g => g.Key, g => g.Count());

        var campCensus = new List<string>();
        foreach (var chapter in new[] { "ch1", "ch2", "ch3" })
        {
            var count = campChapters.GetValueOrDefault(chapter);
            if (count != 1) campCensus.Add($"{chapter}: {count}");
        }
        Check($"every chapter has exactly one camp{Listing(campCensus)}", campCensus.Count == 0);

        var noWayOut = camps
            .Where(id => !rooms[id].Hotspots.Any(h => h is { Kind: HotspotKind.Navigate } &&
                                                     !string.IsNullOrEmpty(h.TargetRoomId)))
            .ToList();
        Check($"and every camp keeps a door you can walk out of{Listing(noWayOut)}", noWayOut.Count == 0);

        // -- Fields that look set but do nothing --
        var blank = new List<string>();
        var inertFlagGate = new List<string>();
        var harvestNoItem = new List<string>();
        var navNowhere = new List<string>();
        var blankRequired = new List<string>();
        var dupRequired = new List<string>();
        var doubleGated = new List<string>();
        var examineSilent = new List<string>();

        foreach (var (roomId, room) in rooms)
        {
            for (var i = 0; i < room.Hotspots.Count; i++)
            {
                var h = room.Hotspots[i];
                if (h == null) { blank.Add($"{roomId}[{i}] null"); continue; }

                // A hotspot with no id is usually an array slot replaced by a blank resource.
                if (string.IsNullOrEmpty(h.Id)) { blank.Add($"{roomId}[{i}]"); continue; }

                var where = $"{roomId}/{h.Id}";

                // False with no flag name does nothing, because the check is skipped when RequiredFlag is
                // blank.
                if (!h.RequiredFlagValue && string.IsNullOrEmpty(h.RequiredFlag))
                    inertFlagGate.Add(where);

                // A blank entry keeps the gate shut for good.
                if (h.RequiredFlags != null)
                {
                    var seen = new HashSet<string>();
                    foreach (var flag in h.RequiredFlags)
                    {
                        if (string.IsNullOrEmpty(flag)) { blankRequired.Add(where); continue; }

                        // The same flag in both fields.
                        if (flag == h.RequiredFlag) doubleGated.Add($"{where}: {flag}");
                        if (!seen.Add(flag)) dupRequired.Add($"{where}: {flag}");
                    }
                }

                if (h.Kind == HotspotKind.Harvest && string.IsNullOrEmpty(h.ItemId))
                    harvestNoItem.Add(where);

                if (h.Kind == HotspotKind.Navigate && string.IsNullOrEmpty(h.TargetRoomId))
                    navNowhere.Add(where);

                // An Examine hotspot with nothing to say.
                if (h.Kind == HotspotKind.Examine && string.IsNullOrEmpty(h.ExamineText))
                    examineSilent.Add(where);
            }
        }

        Check($"no hotspot is blank or missing an Id{Listing(blank)}", blank.Count == 0);
        Check($"no hotspot gates on RequiredFlagValue with no RequiredFlag{Listing(inertFlagGate)}",
            inertFlagGate.Count == 0);
        Check($"no blank entry in a hotspot's RequiredFlags{Listing(blankRequired)}",
            blankRequired.Count == 0);
        Check($"no flag listed twice in one hotspot's RequiredFlags{Listing(dupRequired)}",
            dupRequired.Count == 0);
        Check($"no flag in both RequiredFlag and RequiredFlags{Listing(doubleGated)}",
            doubleGated.Count == 0);
        Check($"every Harvest hotspot yields an item{Listing(harvestNoItem)}",
            harvestNoItem.Count == 0);
        Check($"every Navigate hotspot goes somewhere{Listing(navNowhere)}",
            navNowhere.Count == 0);
        Check($"every Examine hotspot says something{Listing(examineSilent)}",
            examineSilent.Count == 0);

        // -- Every flag a hotspot waits on must have something that writes it --
        var writable = new HashSet<string>();

        foreach (var (roomId, room) in rooms)
        {
            writable.Add(Flags.Cleansed(roomId));
            writable.Add(Flags.CampFound(roomId));

            foreach (var h in room.Hotspots)
            {
                if (h == null) continue;
                if (!string.IsNullOrEmpty(h.SetsFlag)) writable.Add(h.SetsFlag);
                if (h.Kind == HotspotKind.Mend) writable.Add(Flags.Mended(h.Id));
                if (h.Kind == HotspotKind.Harvest) writable.Add(Flags.Harvested(h.Id));
            }

            foreach (var p in room.Entities ?? new Godot.Collections.Array<EntityPlacement>())
            {
                if (p?.Entity == null) continue;
                writable.Add(string.IsNullOrEmpty(p.Entity.PurifiedName)
                    ? Flags.Defeated(p.InstanceId)
                    : Flags.Freed(p.InstanceId));
            }
        }

        foreach (var recipe in InventoryCraftingManager.Instance?.Recipes.Values
                               ?? Enumerable.Empty<RecipeData>())
            if (!string.IsNullOrEmpty(recipe?.SetsFlag)) writable.Add(recipe.SetsFlag);

        foreach (var blueprint in InventoryCraftingManager.Instance?.Recipes.Values
                                  .Select(r => r?.RequiredBlueprintId)
                                  .Where(id => !string.IsNullOrEmpty(id)) ?? Enumerable.Empty<string>())
            writable.Add(Flags.Learned(blueprint));

        foreach (var pocketId in PocketManager.Instance?.Pockets.Keys ?? Enumerable.Empty<string>())
        {
            writable.Add(Flags.PocketCleared(pocketId));
            writable.Add(Flags.KnotCut(pocketId));
        }

        foreach (var chapter in rooms.Values.Select(r => r?.ChapterId).Where(c => !string.IsNullOrEmpty(c)))
            writable.Add(Flags.MaterialRefill(chapter));

        foreach (DreamVerb verb in System.Enum.GetValues(typeof(DreamVerb)))
            writable.Add(Flags.VerbLearned(verb));

        var unwritable = new List<string>();
        foreach (var (roomId, room) in rooms)
            foreach (var h in room.Hotspots)
            {
                if (h == null) continue;

                var gates = new List<string>();
                if (!string.IsNullOrEmpty(h.RequiredFlag)) gates.Add(h.RequiredFlag);
                foreach (var extra in h.RequiredFlags ?? System.Array.Empty<string>())
                    if (!string.IsNullOrEmpty(extra)) gates.Add(extra);

                foreach (var gate in gates.Where(g => !writable.Contains(g)))
                    unwritable.Add($"{roomId}/{h.Id}: {gate}");
            }

        Check($"every flag a hotspot waits on has something that writes it "
            + $"({writable.Count} writable){Listing(unwritable)}",
            unwritable.Count == 0);

        // -- Every optional fight pays something --
        var unpaidFights = ContentReport.OptionalFightsPayingNothing(rooms, out var optionalCount, out _);

        Check($"every optional fight pays something beyond the person it frees "
            + $"({optionalCount} optional){Listing(unpaidFights)}",
            optionalCount > 0 && unpaidFights.Count == 0);

        // -- Required tools stay affordable, even after buying everything else --
        var DormantCommons = new HashSet<string>
        {
            "mat_heartwood", "mat_scrap_iron", "mat_cured_hide", "mat_pitch",
        };

        var chapterOrder = new[] { "ch1", "ch2", "ch3" };

        var stationChapter = rooms
            .SelectMany(kv => kv.Value.Hotspots
                .Where(h => h != null && !string.IsNullOrEmpty(h.StationId))
                .Select(h => (h.StationId, kv.Value.ChapterId)))
            .GroupBy(t => t.StationId)
            .ToDictionary(g => g.Key, g => g.First().ChapterId);

        int Window(string chapter) => System.Array.IndexOf(chapterOrder, chapter ?? "");

        // A recipe with no station is made at the camp bench, which exists from chapter 1.
        int RecipeWindow(RecipeData r) => string.IsNullOrEmpty(r.RequiresStation)
            ? 0
            : stationChapter.TryGetValue(r.RequiresStation, out var ch) ? Window(ch) : 0;

        var recipes = InventoryCraftingManager.Instance?.Recipes.Values
                          .Where(r => r != null).ToList()
                      ?? new List<RecipeData>();

        var unaffordable = new List<string>();

        foreach (var repair in recipes.Where(r => r.RepairsWorld).OrderBy(r => r.Id))
        {
            var window = RecipeWindow(repair);

            var supply = new Dictionary<string, int>();
            foreach (var room in rooms.Values.Where(r => Window(r.ChapterId) <= window))
                foreach (var h in room.Hotspots)
                {
                    if (h is not { Kind: HotspotKind.Harvest or HotspotKind.Mend }) continue;
                    if (string.IsNullOrEmpty(h.ItemId)) continue;
                    supply[h.ItemId] = supply.GetValueOrDefault(h.ItemId) + h.ItemAmount;
                }

            var demand = new Dictionary<string, int>();
            foreach (var r in recipes.Where(r => RecipeWindow(r) <= window))
                foreach (var input in r.Inputs)
                {
                    if (input == null || string.IsNullOrEmpty(input.ItemId)) continue;
                    demand[input.ItemId] = demand.GetValueOrDefault(input.ItemId) + input.Amount;
                }

            foreach (var input in repair.Inputs.Where(i => i != null && DormantCommons.Contains(i.ItemId)))
            {
                var have = supply.GetValueOrDefault(input.ItemId);
                var want = demand.GetValueOrDefault(input.ItemId);
                if (want > have)
                    unaffordable.Add($"{repair.Id} by {chapterOrder[window]}: "
                        + $"{input.ItemId} {have} in the world against {want} wanted");
            }
        }

        Check($"every repair that opens a chapter is affordable to a player who bought everything so far "
            + $"({recipes.Count(r => r.RepairsWorld)} repairs){Listing(unaffordable)}",
            unaffordable.Count == 0);

        GateWorldGraph(rooms);
        GateCombatShapes(rooms);
        GateFights(rooms);
        GateMending(rooms);
        GateStations(rooms);
        GateRoster(rooms);
    }

    /// <summary>Crafting stations, materials, and the three tools that open doors.</summary>
    private static void GateStations(Dictionary<string, RoomData> rooms)
    {
        Section("stations  the tally, the venues, and the three tools");

        var inv = InventoryCraftingManager.Instance;
        var world = WorldStateManager.Instance;
        var nav = NavigationManager.Instance;

        // Authored recipes only; the checks register some of their own.
        var authored = inv.Recipes
            .Where(pair => !pair.Key.StartsWith("verify_") && pair.Value != null)
            .ToDictionary(pair => pair.Key, pair => pair.Value);

        // -- 1. Every id the world names has to resolve --
        var danglingYield = new List<string>();
        foreach (var (roomId, room) in rooms)
            foreach (var h in room.Hotspots ?? new Godot.Collections.Array<HotspotData>())
            {
                if (h is not { Kind: HotspotKind.Harvest or HotspotKind.Mend }) continue;
                if (string.IsNullOrEmpty(h.ItemId)) continue;
                if (inv.GetItem(h.ItemId) == null) danglingYield.Add($"{roomId}/{h.Id} -> {h.ItemId}");
            }

        Check($"every item a hotspot pays out exists in the catalogue{Listing(danglingYield)}",
            danglingYield.Count == 0);

        // -- 2. Every id a recipe names has to resolve --
        var danglingRecipe = new List<string>();
        foreach (var (recipeId, recipe) in authored)
        {
            foreach (var input in recipe.Inputs)
            {
                if (input == null || string.IsNullOrEmpty(input.ItemId)) continue;
                if (inv.GetItem(input.ItemId) == null)
                    danglingRecipe.Add($"{recipeId} needs {input.ItemId}");
                if (input.Amount <= 0)
                    danglingRecipe.Add($"{recipeId} asks for {input.Amount} {input.ItemId}");
            }

            // A world repair has no output item on purpose.
            if (!recipe.RepairsWorld && inv.GetItem(recipe.OutputItemId) == null)
                danglingRecipe.Add($"{recipeId} makes {recipe.OutputItemId}");
        }

        Check($"every item a recipe names exists too{Listing(danglingRecipe)}",
            danglingRecipe.Count == 0);

        // -- 3. Files on disk against the registry, for both content types --
        Check($"every item file on disk registered an item ({inv.Catalogue.Count} of {FilesIn(GameConfig.ItemDataDir)})",
            FilesIn(GameConfig.ItemDataDir) > 0 && inv.Catalogue.Count == FilesIn(GameConfig.ItemDataDir));
        Check($"every recipe file on disk registered a recipe ({authored.Count} of {FilesIn(GameConfig.RecipeDataDir)})",
            FilesIn(GameConfig.RecipeDataDir) > 0 && authored.Count == FilesIn(GameConfig.RecipeDataDir));

        // -- 4. Only the agreed materials are yielded --
        string[] roster =
        {
            "herb_bitterroot", "mat_tallow", "herb_graveflower",
            "mat_heartwood", "mat_pitch", "mat_scrap_iron", "mat_cured_hide", "mat_cairnstone",
        };

        var missingRoster = roster.Where(id => inv.GetItem(id)?.Category != ItemCategory.Component).ToList();
        Check($"the eight named materials all exist as components{Listing(missingRoster)}",
            missingRoster.Count == 0);

        // Lore pages are the one exception.
        var offRoster = new List<string>();
        foreach (var (roomId, room) in rooms)
        {
            if (room.ChapterId is not ("ch1" or "ch2" or "ch3")) continue;
            foreach (var h in room.Hotspots ?? new Godot.Collections.Array<HotspotData>())
            {
                if (h is not { Kind: HotspotKind.Harvest or HotspotKind.Mend }) continue;
                if (string.IsNullOrEmpty(h.ItemId) || roster.Contains(h.ItemId)) continue;
                if (inv.GetItem(h.ItemId)?.Category == ItemCategory.Lore) continue;
                offRoster.Add($"{roomId}/{h.Id} -> {h.ItemId}");
            }
        }

        Check($"and no authored node pays out anything off the roster{Listing(offRoster)}",
            offRoster.Count == 0);

        // -- 5. Which categories take up a slot --
        var categories = System.Enum.GetValues<ItemCategory>();

        Check($"CountsAgainstSlots answers for all {categories.Length} categories",
            categories.All(c => InventoryCraftingManager.CountsAgainstSlots(c) ||
                                !InventoryCraftingManager.CountsAgainstSlots(c)));

        Check("and it separates a tally entry from a carried thing",
            !InventoryCraftingManager.CountsAgainstSlots(ItemCategory.Component) &&
            InventoryCraftingManager.CountsAgainstSlots(ItemCategory.Equipment));
        Check("a component is a tally entry, not a carried thing",
            !InventoryCraftingManager.CountsAgainstSlots(ItemCategory.Component));
        Check("but a salve you carry occupies something",
            InventoryCraftingManager.CountsAgainstSlots(ItemCategory.Salve));

        // -- 6. Stations and benches accept the right recipes --
        inv.ResetAll();
        world.ResetAll();
        inv.AddItem("mat_heartwood", 1);
        inv.AddItem("mat_scrap_iron", 1);
        inv.Discover("lore_craft_edges");

        nav.GoToRoom("verify_wilds");
        Check("a station recipe is refused where there is no station",
            inv.Inspect("recipe_tool_bill_hook") == CraftBlock.NotAtStation);

        nav.GoToRoom("ch2_forge_row");
        Check("and allowed at the anvil it names",
            inv.Inspect("recipe_tool_bill_hook") == CraftBlock.None);
        Check("while the mortar's work is not done at the anvil",
            InventoryCraftingManager.RoomHasStation(nav.CurrentRoom, "mortar") == false);

        nav.GoToRoom("verify_camp");
        Check("and the camp bench satisfies every station",
            inv.Inspect("recipe_tool_bill_hook") == CraftBlock.None);

        // -- 7. Crafting a tool opens its door --
        Check("the bramble is shut before the tool exists", !Reaches(rooms, "ch1_bramble"));
        Check("the tool is made", inv.Craft("recipe_tool_bill_hook"));
        Check("which sets the flag its door was authored against",
            world.GetFlag("learned.tool_bill_hook"));
        Check("and the bramble opens", Reaches(rooms, "ch1_bramble"));

        // -- 8. A tool cannot be crafted twice --
        Check("the same tool refuses a second forging",
            inv.Inspect("recipe_tool_bill_hook") == CraftBlock.AlreadyMade);
        Check("and the refusal survives losing the tool itself",
            inv.RemoveItem("tool_bill_hook", 1) &&
            inv.Inspect("recipe_tool_bill_hook") == CraftBlock.AlreadyMade);

        // -- 9. Tools need blueprints, and the blueprints can be found --
        inv.ResetAll();
        world.ResetAll();

        var toolRecipes = authored.Values
            .Where(r => r.SetsFlag.StartsWith("learned.tool_"))
            .ToList();

        Check($"all three access tools are authored as recipes ({toolRecipes.Count} of 3)",
            toolRecipes.Count == 3);
        Check("each names a blueprint",
            toolRecipes.All(r => r.NeedsBlueprint));

        var pagelessTools = toolRecipes
            .Where(r => inv.GetItem(r.RequiredBlueprintId)?.Category != ItemCategory.Lore)
            .Select(r => r.RequiredBlueprintId).ToList();
        Check($"and each has a page authored for it to be written on{Listing(pagelessTools)}",
            pagelessTools.Count == 0);

        var handedOver = PagesTheWorldHandsOver(rooms);
        var unlearnable = toolRecipes
            .Where(r => !handedOver.Contains(r.RequiredBlueprintId))
            .Select(r => r.RequiredBlueprintId).ToList();
        Check($"and something in the world hands each of them over"
            + $" ({handedOver.Count} pages reachable){Listing(unlearnable)}",
            unlearnable.Count == 0);

        Check("so every tool is unknown on a fresh game",
            toolRecipes.All(r => inv.Inspect(r.Id) == CraftBlock.Unknown));

        // The same as the F6 debug key.
        foreach (var r in toolRecipes) inv.Discover(r.RequiredBlueprintId);
        Check("learning every craft family makes all three known",
            toolRecipes.All(r => inv.Inspect(r.Id) != CraftBlock.Unknown));
        Check("the debug key it runs from is bound",
            InputMap.HasAction("debug_learn_all"));

        Check("and so is the one that spends what it learned",
            InputMap.HasAction("debug_craft_here"));

        Check("and the one that reaches the rig, which nothing else does",
            InputMap.HasAction("debug_rig_here"));

        // -- 10. Every station id agrees in both directions --
        var worldStations = new Dictionary<string, string>();
        foreach (var (roomId, room) in rooms)
            foreach (var h in room.Hotspots ?? new Godot.Collections.Array<HotspotData>())
                if (h != null && !string.IsNullOrEmpty(h.StationId))
                    worldStations[h.StationId] = $"{roomId}/{h.Id}";

        var namedByRecipe = authored.Values
            .Where(r => !string.IsNullOrEmpty(r.RequiresStation))
            .Select(r => r.RequiresStation)
            .ToHashSet();

        var unbuilt = namedByRecipe.Where(s => !worldStations.ContainsKey(s)).ToList();
        var unused = worldStations.Keys.Where(s => !namedByRecipe.Contains(s)).ToList();

        Check($"every station a recipe names exists in the world{Listing(unbuilt)}", unbuilt.Count == 0);
        Check($"and every station in the world is named by a recipe{Listing(unused)}", unused.Count == 0);

        // A station hotspot with no id appears in no list, so check for it separately.
        var namelessStations = new List<string>();
        foreach (var (roomId, room) in rooms)
            foreach (var h in room.Hotspots ?? new Godot.Collections.Array<HotspotData>())
                if (h is { Kind: HotspotKind.Station } && string.IsNullOrEmpty(h.StationId))
                    namelessStations.Add($"{roomId}/{h.Id}");

        Check($"and no station hotspot is nameless{Listing(namelessStations)}",
            namelessStations.Count == 0);

        // -- 11. With all three tools, every blight is reachable --
        foreach (var room in rooms.Values)
            foreach (var door in Doors(room))
                foreach (var flag in Gates(door))
                    if (!flag.StartsWith("learned.tool_"))
                        world.SetFlag(flag);

        var blightRooms = rooms
            .Where(pair => pair.Value.Hotspots?.Any(h => h is { Kind: HotspotKind.Mend }) == true)
            .Select(pair => pair.Key)
            .ToList();

        // Guards against the check below passing on an empty list.
        Check($"the twelve blights are all still here ({blightRooms.Count} of 12)",
            blightRooms.Count == 12);

        var beforeTools = blightRooms.Where(id => !Reaches(rooms, id)).OrderBy(id => id).ToList();
        Check($"three of them are still shut with progression alone{Listing(beforeTools)}",
            beforeTools.Count == 3);

        world.SetFlag("learned.tool_bill_hook");
        world.SetFlag("learned.tool_pry_bar");
        world.SetFlag("learned.tool_mine_pick");

        var unreachableBlights = blightRooms.Where(id => !Reaches(rooms, id)).OrderBy(id => id).ToList();
        Check($"and the three tools open the last of them{Listing(unreachableBlights)}",
            unreachableBlights.Count == 0);

        inv.ResetAll();
        world.ResetAll();
        nav.GoToRoom("verify_camp");
    }

    /// <summary>
    /// The items and recipes: equipment fields, damage types, traps, salves and blueprints.
    /// </summary>
    private static void GateRoster(Dictionary<string, RoomData> rooms)
    {
        Section("roster  the arsenal, the two hands that make it, and whether you can reach any of it");

        var inv = InventoryCraftingManager.Instance;
        var world = WorldStateManager.Instance;
        var nav = NavigationManager.Instance;

        var items = inv.Catalogue.Values.Where(i => i != null).ToList();

        var authored = inv.Recipes
            .Where(pair => !pair.Key.StartsWith("verify_") && pair.Value != null)
            .Select(pair => pair.Value)
            .ToList();

        // -- 1. The roster is not empty --
        var traps = items.Where(i => i.Category == ItemCategory.Trap).ToList();
        var equipment = items.Where(i => i.Category == ItemCategory.Equipment).ToList();
        var weapons = equipment.Where(i => i.Slot == EquipSlot.Weapon).ToList();
        var armours = equipment.Where(i => i.Slot == EquipSlot.Armour).ToList();

        Check($"the arsenal is all here ({weapons.Count} weapons, {armours.Count} armours, {traps.Count} traps)",
            weapons.Count == 2 && armours.Count == 3 && traps.Count == 6);

        // -- 2. Equipment category and slot agree --
        var slotless = equipment.Where(i => i.Slot == EquipSlot.None).Select(i => i.Id).ToList();
        Check($"every equippable names a slot{Listing(slotless)}", slotless.Count == 0);

        var wrongSlot = items
            .Where(i => i.Category != ItemCategory.Equipment && i.Slot != EquipSlot.None)
            .Select(i => $"{i.Id} is {i.Category} in the {i.Slot} slot").ToList();
        Check($"and nothing that is not equipment names one{Listing(wrongSlot)}", wrongSlot.Count == 0);

        var badWeapons = weapons
            .Where(i => i.Deals == DamageType.None || i.WardsAgainst != DamageType.None)
            .Select(i => $"{i.Id} deals {i.Deals} and wards {i.WardsAgainst}").ToList();
        Check($"a weapon deals a type and wards nothing{Listing(badWeapons)}", badWeapons.Count == 0);

        var badArmours = armours
            .Where(i => i.WardsAgainst == DamageType.None || i.Deals != DamageType.None)
            .Select(i => $"{i.Id} wards {i.WardsAgainst} and deals {i.Deals}").ToList();
        Check($"and armour wards a type and deals nothing{Listing(badArmours)}", badArmours.Count == 0);

        // -- 3. No weapon deals Fire or Caustic, and no armour wards Fire --
        var armedWithBrew = weapons
            .Where(i => i.Deals is DamageType.Fire or DamageType.Caustic)
            .Select(i => $"{i.Id} deals {i.Deals}").ToList();
        Check($"no weapon deals Fire or Caustic — those are what a trap is for{Listing(armedWithBrew)}",
            armedWithBrew.Count == 0);

        var fireproof = armours.Where(i => i.WardsAgainst == DamageType.Fire).Select(i => i.Id).ToList();
        Check($"and no coat wards Fire — the gap is deliberate{Listing(fireproof)}", fireproof.Count == 0);

        // Each coat wards a different type.
        var warded = armours.Select(i => i.WardsAgainst).Distinct().OrderBy(t => t).ToList();
        Check($"the three coats cover three different types ({string.Join(", ", warded)})",
            warded.Count == armours.Count &&
            warded.SequenceEqual(new[] { DamageType.Edge, DamageType.Blunt, DamageType.Caustic }));

        // -- 4. Weapons have no tiers --
        var potencies = weapons.Select(i => i.Potency).Distinct().OrderBy(p => p).ToList();
        Check($"both weapons hit for the same amount ({string.Join(", ", potencies)}), because weapons have no tiers",
            potencies.Count == 1 && potencies[0] > 0);

        var pricedArmour = armours.Where(i => i.Potency != 0).Select(i => $"{i.Id} = {i.Potency}").ToList();
        Check($"and a coat carries no magnitude — WardsAgainst halves, which needs none{Listing(pricedArmour)}",
            pricedArmour.Count == 0);

        // -- 5. Which traps trigger themselves --
        var wrongTrigger = traps
            .Where(i => i.TriggersItself == (i.Deals is DamageType.Fire or DamageType.Caustic))
            .Select(i => $"{i.Id} deals {i.Deals} and {(i.TriggersItself ? "triggers itself" : "needs lighting")}")
            .ToList();
        Check($"a Fused trap needs a second step and a Mechanical one does not{Listing(wrongTrigger)}",
            wrongTrigger.Count == 0);

        var fused = traps.Count(i => !i.TriggersItself);
        Check($"and the split is two against four ({fused} fused, {traps.Count - fused} mechanical)",
            fused == 2 && traps.Count - fused == 4);

        var stackedTraps = traps.Where(i => i.MaxStack != 1).Select(i => $"{i.Id} x{i.MaxStack}").ToList();
        Check($"a trap is an owned thing, count 0 or 1{Listing(stackedTraps)}",
            stackedTraps.Count == 0);

        // -- 5b. The armed traps cover every damage type --
        var trapTypes = traps.Where(i => i.Deals != DamageType.None)
            .Select(i => i.Deals).Distinct().OrderBy(t => t).ToList();
        Check($"the four armed traps cover four different types ({string.Join(", ", trapTypes)})",
            trapTypes.Count == traps.Count(i => i.Deals != DamageType.None) &&
            trapTypes.SequenceEqual(new[]
                { DamageType.Edge, DamageType.Blunt, DamageType.Fire, DamageType.Caustic }));

        // The two that deal no damage.
        string[] utilityTraps = { "trap_snare", "trap_chime" };

        var inert = traps.Where(i => i.Deals == DamageType.None).Select(i => i.Id).OrderBy(id => id).ToList();
        var inertDrift = inert.Where(id => !utilityTraps.Contains(id)).Select(id => $"unexpectedly inert {id}")
            .Concat(utilityTraps.Where(id => !inert.Contains(id)).Select(id => $"{id} now deals damage"))
            .ToList();
        Check($"and the two that deal nothing are the Snare and the Chime{Listing(inertDrift)}",
            inertDrift.Count == 0);

        // -- 6. Blueprint families --
        var families = authored
            .Where(r => r.NeedsBlueprint)
            .Select(r => r.RequiredBlueprintId)
            .Distinct()
            .ToList();

        var untracked = families
            .Where(f => !f.StartsWith("lore_craft_") && !f.StartsWith("lore_physick_")).ToList();
        Check($"every blueprint id says which hand it belongs to{Listing(untracked)}", untracked.Count == 0);

        // Hardcoded on purpose, so that a missing family is noticed.
        string[] expectedCraft =
        {
            "lore_craft_edges", "lore_craft_prying", "lore_craft_stoneworking",
            "lore_craft_mechanisms", "lore_craft_fusion", "lore_craft_forging", "lore_craft_leatherwork",
        };

        var craft = families.Where(f => f.StartsWith("lore_craft_")).ToList();
        var familyDrift = craft.Where(f => !expectedCraft.Contains(f)).Select(f => $"unexpected {f}")
            .Concat(expectedCraft.Where(f => !craft.Contains(f)).Select(f => $"missing {f}"))
            .ToList();

        Check($"his seven craft families are exactly the seven expected{Listing(familyDrift)}",
            familyDrift.Count == 0);
        Check($"which is eight pockets, less the unauthored engine ({craft.Count} + 1 of 8)",
            craft.Count + 1 == 8);

        var physick = families.Where(f => f.StartsWith("lore_physick_")).ToList();
        Check($"and hers are three pages of her notes rather than pockets ({physick.Count} of 3)",
            physick.Count == 3);

        // -- 7. Salves --
        var restorers = items.Where(i => i.VitalityRestore > 0f).ToList();
        var wrongRestorer = restorers
            .Where(i => i.Category != ItemCategory.Salve)
            .Select(i => $"{i.Id} is {i.Category} and restores {i.VitalityRestore}").ToList();
        Check($"only a salve closes a wound{Listing(wrongRestorer)}", wrongRestorer.Count == 0);

        var emptySalve = items
            .Where(i => i.Category == ItemCategory.Salve && i.VitalityRestore <= 0f)
            .Select(i => i.Id).ToList();
        Check($"and every salve closes one ({restorers.Count} of them){Listing(emptySalve)}",
            emptySalve.Count == 0 && restorers.Count == 2);

        var clearmind = inv.GetItem("salve_clearmind");
        var deepmend = inv.GetItem("salve_deepmend");
        var clearmindCost = MaterialUnits(inv.GetRecipe("recipe_salve_clearmind"));
        var deepmendCost = MaterialUnits(inv.GetRecipe("recipe_salve_deepmend"));

        Check($"Deepmend is the bigger salve ({deepmend?.VitalityRestore} against {clearmind?.VitalityRestore})",
            clearmind != null && deepmend != null && deepmend.VitalityRestore > clearmind.VitalityRestore);
        Check($"and it costs more to brew ({deepmendCost} units against {clearmindCost})",
            deepmendCost > clearmindCost && clearmindCost > 0);

        // The weaker salve has to stay the better deal per material.
        Check("but Clearmind heals more per unit of material, so neither salve dominates the other",
            clearmind != null && deepmend != null && clearmindCost > 0 && deepmendCost > 0 &&
            clearmind.VitalityRestore / clearmindCost > deepmend.VitalityRestore / deepmendCost);

        // -- 8. Which half of the journal --
        var wrongTrack = new List<string>();
        foreach (var i in items)
        {
            var expected = i.Category switch
            {
                ItemCategory.Salve => KnowledgeTrack.Physick,
                ItemCategory.Trap or ItemCategory.Equipment or ItemCategory.Relic => KnowledgeTrack.Craft,
                ItemCategory.Component when i.Id.StartsWith("brew_") => KnowledgeTrack.Physick,
                _ => i.Track,
            };

            if (i.Track != expected) wrongTrack.Add($"{i.Id} is filed under {i.Track}, should be {expected}");
        }

        Check($"every made thing is filed under the hand that makes it{Listing(wrongTrack)}",
            wrongTrack.Count == 0);
        Check("and both hands own something",
            items.Any(i => i.Track == KnowledgeTrack.Craft) &&
            items.Any(i => i.Track == KnowledgeTrack.Physick));

        // -- 9. Permanent items cannot be made twice --
        inv.ResetAll();
        world.ResetAll();
        nav.GoToRoom("verify_camp");

        inv.Discover("lore_craft_mechanisms");
        inv.Discover("lore_craft_leatherwork");
        inv.AddItem("mat_heartwood", 2);
        inv.AddItem("mat_pitch", 2);
        inv.AddItem("mat_cured_hide", 6);

        Check("a trap with no station named is built at the camp bench", inv.Craft("recipe_trap_snare"));
        Check("and refuses a second, because you already own the one",
            inv.Inspect("recipe_trap_snare") == CraftBlock.AlreadyMade);
        Check("with the materials for another still in the satchel, so the refusal is not poverty",
            inv.GetCount("mat_heartwood") == 1 && inv.GetCount("mat_pitch") == 1);

        Check("a coat is made", inv.Craft("recipe_armour_tanners_coat"));
        Check("and refuses a second, on the same terms as the trap",
            inv.Inspect("recipe_armour_tanners_coat") == CraftBlock.AlreadyMade);
        Check("with the hide for another still to hand, so that refusal is not poverty either",
            inv.GetCount("mat_cured_hide") >= 3);

        // Storing it in the cache must not get around that.
        Check("the snare goes into the cache", inv.Deposit("trap_snare") && inv.GetCount("trap_snare") == 0);
        Check("and the bench still refuses it — owning one anywhere is owning one",
            inv.Inspect("recipe_trap_snare") == CraftBlock.AlreadyMade);
        Check("a banked coat is refused the same way",
            inv.Deposit("armour_tanners_coat") &&
            inv.Inspect("recipe_armour_tanners_coat") == CraftBlock.AlreadyMade);
        // Stackable items can be made twice. Crafted for real, because an unlearned recipe would pass for
        // the wrong reason.
        inv.Discover("lore_physick_deepmend");
        inv.AddItem("herb_bitterroot", 6);
        inv.AddItem("mat_tallow", 4);
        Check("a salve is still repeatable, so permanence did not leak into the stackables",
            inv.Craft("recipe_salve_deepmend") && inv.Craft("recipe_salve_deepmend") &&
            inv.GetCount("salve_deepmend") == 2);

        // -- 10. Recipes that need both halves of the journal --
        var bothHands = authored.Where(r => r.RequiresBothTracks).Select(r => r.Id).OrderBy(id => id).ToList();
        Check($"the exorcism engine is the one recipe that needs both hands{Listing(bothHands)}",
            bothHands.Count == 1 && bothHands[0] == "recipe_repair_exorcism_engine");

        // Fused traps are priced in one of her brews instead of using the flag.
        var fusedRecipes = authored
            .Where(r => inv.GetItem(r.OutputItemId)?.Deals is DamageType.Fire or DamageType.Caustic)
            .ToList();
        var unfused = fusedRecipes
            .Where(r => !r.Inputs.Any(i => i != null && i.ItemId.StartsWith("brew_")))
            .Select(r => r.Id).ToList();
        Check($"each of the {fusedRecipes.Count} fused traps is priced in one of her brews instead{Listing(unfused)}",
            fusedRecipes.Count == 2 && unfused.Count == 0);

        // -- 11. Everything can be obtained --
        var obtainable = new HashSet<string>(GameConfig.StartingItems);
        foreach (var room in rooms.Values)
            foreach (var h in room.Hotspots ?? new Godot.Collections.Array<HotspotData>())
                if (h is { Kind: HotspotKind.Harvest or HotspotKind.Mend } && !string.IsNullOrEmpty(h.ItemId))
                    obtainable.Add(h.ItemId);

        // Pages come from pockets.
        foreach (var page in PagesTheWorldHandsOver(rooms))
            obtainable.Add(page);

        Check($"the ground pays out something to start from ({obtainable.Count} ids before any bench)",
            obtainable.Count > GameConfig.StartingItems.Length);

        // Repeat until nothing new can be made, because some recipes use crafted items.
        for (var grew = true; grew;)
        {
            grew = false;
            foreach (var r in authored)
            {
                if (r.RepairsWorld || string.IsNullOrEmpty(r.OutputItemId)) continue;
                if (obtainable.Contains(r.OutputItemId)) continue;
                if (r.Inputs.Any(i => i == null || !obtainable.Contains(i.ItemId))) continue;

                obtainable.Add(r.OutputItemId);
                grew = true;
            }
        }

        // The one known gap.
        string[] knownHoles = { "catalyst_ashincense" };

        // Pages are checked as a group.
        var pages = items.Where(i => i.Category == ItemCategory.Lore).ToList();

        var newHoles = items
            .Where(i => i.Category != ItemCategory.Lore)
            .Select(i => i.Id)
            .Where(id => !obtainable.Contains(id) && !knownHoles.Contains(id))
            .OrderBy(id => id).ToList();
        var closedHoles = knownHoles.Where(id => obtainable.Contains(id)).ToList();

        Check($"every item in the catalogue can be reached from the ground{Listing(newHoles)}",
            newHoles.Count == 0);
        Check($"and the only one that cannot is still the catalyst{Listing(closedHoles)}",
            closedHoles.Count == 0);

        var pagesFromPockets = (PocketManager.Instance?.Pockets.Values ?? new List<PocketData>())
            .Where(p => p != null && !string.IsNullOrEmpty(p.GrantsBlueprintId))
            .Select(p => p.GrantsBlueprintId)
            .ToHashSet();

        var unsourced = pages
            .Where(i => pagesFromPockets.Contains(i.Id) && !obtainable.Contains(i.Id))
            .Select(i => i.Id).OrderBy(id => id).ToList();
        Check($"every page a pocket grants is reachable from the ground, all {pagesFromPockets.Count} of them"
            + $"{Listing(unsourced)}",
            pagesFromPockets.Count > 0 && unsourced.Count == 0);

        var unpayable = authored
            .Where(r => r.Inputs.Any(i => i == null || !obtainable.Contains(i.ItemId)))
            .Select(r => r.Id).ToList();
        Check($"and every recipe is priced in things the world pays out{Listing(unpayable)}",
            unpayable.Count == 0);

        inv.ResetAll();
        world.ResetAll();
        nav.GoToRoom("verify_camp");
    }

    /// <summary>How many units of material a recipe costs, summed across its inputs.</summary>
    private static int MaterialUnits(RecipeData recipe) =>
        recipe?.Inputs == null ? 0 : recipe.Inputs.Where(i => i != null).Sum(i => i.Amount);

    /// <summary>
    /// Every blueprint page the player can get, from a knowledge pocket or lying in a room.
    /// </summary>
    internal static HashSet<string> PagesTheWorldHandsOver(Dictionary<string, RoomData> rooms)
    {
        var pages = new HashSet<string>();
        var inv = InventoryCraftingManager.Instance;
        if (inv == null) return pages;

        bool IsPage(string id) => inv.GetItem(id)?.Category == ItemCategory.Lore;

        foreach (var id in GameConfig.StartingItems)
            if (IsPage(id)) pages.Add(id);

        foreach (var (roomId, room) in rooms)
        {
            if (roomId.StartsWith("verify_") || room?.Hotspots == null) continue;

            foreach (var h in room.Hotspots)
                if (h is { Kind: HotspotKind.Harvest or HotspotKind.Mend } && IsPage(h.ItemId))
                    pages.Add(h.ItemId);
        }

        // Only pockets the player can open.
        var openablePockets = rooms
            .Where(kv => !kv.Key.StartsWith("verify_") && kv.Value?.Hotspots != null)
            .SelectMany(kv => kv.Value.Hotspots)
            .Where(h => h is { Kind: HotspotKind.CrossToDream })
            .Select(h => h.PocketId)
            .ToHashSet();

        foreach (var (pocketId, pocket) in PocketManager.Instance?.Pockets
                                          ?? new Dictionary<string, PocketData>())
        {
            if (pocketId.StartsWith("verify_") || pocket == null) continue;
            if (pocket.Kind != PocketKind.Knowledge) continue;

            if (!openablePockets.Contains(pocketId)) continue;

            // PocketManager.GrantPage uses the same id for the page and the blueprint.
            if (IsPage(pocket.GrantsBlueprintId)) pages.Add(pocket.GrantsBlueprintId);
        }

        return pages;
    }

    /// <summary>How many <c>.tres</c> files sit in a content directory.</summary>
    private static int FilesIn(string dir)
    {
        var count = 0;
        using var handle = DirAccess.Open(dir);
        if (handle == null) return 0;

        handle.ListDirBegin();
        for (var f = handle.GetNext(); f != ""; f = handle.GetNext())
            if (!handle.CurrentIsDir() && (f.EndsWith(".tres") || f.EndsWith(".tres.remap")))
                count++;

        return count;
    }

    /// <summary>
    /// Whether a room can be walked to from the starting room right now, honouring flag gates.
    /// </summary>
    private static bool Reaches(Dictionary<string, RoomData> rooms, string targetRoomId)
    {
        var seen = new HashSet<string> { GameConfig.StartingRoomId };
        var queue = new Queue<string>(seen);

        while (queue.Count > 0)
        {
            if (!rooms.TryGetValue(queue.Dequeue(), out var room)) continue;

            foreach (var door in Doors(room))
            {
                if (!World.InteractionService.IsAvailable(door)) continue;
                if (seen.Add(door.TargetRoomId)) queue.Enqueue(door.TargetRoomId);
            }
        }

        return seen.Contains(targetRoomId);
    }

    /// <summary>
    /// The map as a graph: every file loads, every door leads somewhere and back, and all three chapters
    /// are connected.
    /// </summary>
    private static void GateWorldGraph(Dictionary<string, RoomData> rooms)
    {
        Section("graph  the world as doors, not as rooms");

        // -- Every file on disk became a room --
        var onDisk = 0;
        using (var dir = DirAccess.Open(GameConfig.RoomDataDir))
        {
            if (dir != null)
            {
                dir.ListDirBegin();
                for (var f = dir.GetNext(); f != ""; f = dir.GetNext())
                    if (!dir.CurrentIsDir() && (f.EndsWith(".tres") || f.EndsWith(".tres.remap")))
                        onDisk++;
            }
        }

        Check($"every room file on disk registered a room ({rooms.Count} of {onDisk})",
            onDisk > 0 && rooms.Count == onDisk);

        // -- Doors that lead nowhere --
        var brokenDoor = new List<string>();
        foreach (var (roomId, room) in rooms)
            foreach (var h in Doors(room))
                if (!rooms.ContainsKey(h.TargetRoomId))
                    brokenDoor.Add($"{roomId}/{h.Id} -> {h.TargetRoomId}");

        Check($"every door names a room that exists{Listing(brokenDoor)}", brokenDoor.Count == 0);

        // -- Harvest nodes that share a flag --
        var seenHarvest = new Dictionary<string, string>();
        var collided = new List<string>();
        foreach (var (roomId, room) in rooms)
            foreach (var h in room.Hotspots)
            {
                if (h is not { Kind: HotspotKind.Harvest } || string.IsNullOrEmpty(h.Id)) continue;
                if (!seenHarvest.TryAdd(h.Id, roomId))
                    collided.Add($"{h.Id}: {seenHarvest[h.Id]} + {roomId}");
            }

        Check($"no two harvest nodes share an Id, and so a flag{Listing(collided)}",
            collided.Count == 0);

        // -- The three chapters --
        var spine = rooms
            .Where(kv => kv.Value?.ChapterId?.StartsWith("ch") == true)
            .ToDictionary(kv => kv.Key, kv => kv.Value);

        Check("the chapter spine is authored", spine.Count > 0);

        var offSpine = rooms.Keys.Where(k => !spine.ContainsKey(k)).OrderBy(k => k).ToList();
        Check($"and every authored room is on it, so the `ch*` sweeps skip nothing{Listing(offSpine)}",
            offSpine.Count == 0);

        // Every door can be walked back through.
        var oneWay = new List<string>();
        foreach (var (roomId, room) in spine)
            foreach (var h in Doors(room))
            {
                if (!spine.TryGetValue(h.TargetRoomId, out var target)) continue;
                if (!Doors(target).Any(back => back.TargetRoomId == roomId))
                    oneWay.Add($"{roomId} -> {h.TargetRoomId}");
            }

        Check($"every door in the spine can be walked back through{Listing(oneWay)}",
            oneWay.Count == 0);

        // One connected map across all three chapters.
        var start = spine.Keys.OrderBy(k => k, StringComparer.Ordinal).First();
        var reached = new HashSet<string> { start };
        var queue = new Queue<string>(reached);
        while (queue.Count > 0)
        {
            if (!spine.TryGetValue(queue.Dequeue(), out var room)) continue;
            foreach (var h in Doors(room))
                if (spine.ContainsKey(h.TargetRoomId) && reached.Add(h.TargetRoomId))
                    queue.Enqueue(h.TargetRoomId);
        }

        var stranded = spine.Keys.Where(k => !reached.Contains(k)).OrderBy(k => k).ToList();
        Check($"and the whole spine is one connected world{Listing(stranded)}", stranded.Count == 0);

        // -- Unwritten text must not reach a painted screen --
        var unwrittenOnArt = new List<string>();
        foreach (var (roomId, room) in rooms)
        {
            if (room?.WakingBackground == null) continue;
            foreach (var h in room.Hotspots)
                if (h != null && h.ExamineText.Contains(UnwrittenMark))
                    unwrittenOnArt.Add($"{roomId}/{h.Id}");
        }

        Check($"no painted screen still reads {UnwrittenMark}{Listing(unwrittenOnArt)}",
            unwrittenOnArt.Count == 0);
    }

    /// <summary>Marks Examine text that has not been written yet.</summary>
    private const string UnwrittenMark = "[unwritten]";

    /// <summary>A room's usable exits.</summary>
    private static IEnumerable<HotspotData> Doors(RoomData room) =>
        (room?.Hotspots ?? new Godot.Collections.Array<HotspotData>())
        .Where(h => h is { Kind: HotspotKind.Navigate } && !string.IsNullOrEmpty(h.TargetRoomId));

    /// <summary>Combat fields on items and creatures that contradict each other.</summary>
    private static void GateCombatShapes(Dictionary<string, RoomData> rooms)
    {
        var equipNoSlot = new List<string>();
        var slotNotEquip = new List<string>();
        var armedWithNothing = new List<string>();
        var wardNotArmour = new List<string>();

        foreach (var (id, item) in InventoryCraftingManager.Instance.Catalogue)
        {
            if (item == null) continue;

            // Equipment with no slot.
            if (item.Category == ItemCategory.Equipment && item.Slot == EquipSlot.None)
                equipNoSlot.Add(id);

            // A slot on something that is not equipment.
            if (item.Slot != EquipSlot.None && item.Category != ItemCategory.Equipment)
                slotNotEquip.Add(id);

            // A weapon with no damage type.
            if (item.Category == ItemCategory.Equipment && item.Slot == EquipSlot.Weapon &&
                item.Deals == DamageType.None)
                armedWithNothing.Add(id);

            // Warding on something that is not armour.
            if (item.WardsAgainst != DamageType.None && item.Slot != EquipSlot.Armour)
                wardNotArmour.Add(id);
        }

        Check($"no equipment is authored without a slot to wear it in{Listing(equipNoSlot)}",
            equipNoSlot.Count == 0);
        Check($"no non-equipment claims an equip slot{Listing(slotNotEquip)}",
            slotNotEquip.Count == 0);
        Check($"every weapon deals some kind of harm{Listing(armedWithNothing)}",
            armedWithNothing.Count == 0);
        Check($"nothing but armour wards against a damage type{Listing(wardNotArmour)}",
            wardNotArmour.Count == 0);

        // -- Creatures, found through their placements --
        var bothWays = new List<string>();
        var noAnswer = new List<string>();
        var wrongWordCount = new List<string>();
        var blankWord = new List<string>();
        var seen = new HashSet<string>();

        var rungs = Enum.GetValues<Condition>().Length;

        foreach (var (_, room) in rooms)
        {
            foreach (var placement in room.Entities)
            {
                var e = placement?.Entity;
                if (e == null || !seen.Add(e.Id)) continue;

                // Vulnerable and resistant to the same type.
                if (e.VulnerableTo != DamageType.None && e.VulnerableTo == e.ResistantTo)
                    bothWays.Add(e.Id);

                // It fights back but has no weakness.
                if (e.Deals != DamageType.None && e.VulnerableTo == DamageType.None)
                    noAnswer.Add(e.Id);

                // Empty means the shared words; anything else needs one word per band.
                var words = e.ConditionWords;
                if (words == null || words.Count == 0) continue;

                if (words.Count != rungs) wrongWordCount.Add($"{e.Id}({words.Count} of {rungs})");
                else if (words.Any(string.IsNullOrWhiteSpace)) blankWord.Add(e.Id);
            }
        }

        Check($"no creature is both vulnerable and resistant to the same type{Listing(bothWays)}",
            bothWays.Count == 0);
        Check($"every creature that hits back has something it is weak to{Listing(noAnswer)}",
            noAnswer.Count == 0);
        Check($"an overridden condition ladder has one word per rung{Listing(wrongWordCount)}",
            wrongWordCount.Count == 0);
        Check($"and none of those words is blank{Listing(blankWord)}", blankWord.Count == 0);
    }

    /// <summary>
    /// The creatures on the map: unique ids, one per screen, no repeats next door, and what each fight
    /// leaves behind.
    /// </summary>
    private static void GateFights(Dictionary<string, RoomData> rooms)
    {
        Section("fights  the bodies on the map, and what each one leaves behind");

        // -- Placements with no id or no entity --
        var blank = new List<string>();
        var noEntity = new List<string>();
        var collided = new List<string>();
        var placedIn = new Dictionary<string, string>();

        foreach (var (roomId, room) in rooms)
        {
            var placements = room?.Entities;
            if (placements == null) continue;

            for (var i = 0; i < placements.Count; i++)
            {
                var p = placements[i];
                if (p == null || string.IsNullOrEmpty(p.InstanceId)) { blank.Add($"{roomId}[{i}]"); continue; }
                if (p.Entity == null) noEntity.Add($"{roomId}/{p.InstanceId}");

                // State is keyed by instance id, so two placements sharing one would be the same creature.
                if (!placedIn.TryAdd(p.InstanceId, roomId))
                    collided.Add($"{p.InstanceId}: {placedIn[p.InstanceId]} + {roomId}");
            }
        }

        Check($"no placement is blank or missing an InstanceId{Listing(blank)}", blank.Count == 0);
        Check($"every placement names an entity{Listing(noEntity)}", noEntity.Count == 0);
        Check($"no two placements share an InstanceId, and so a state{Listing(collided)}",
            collided.Count == 0);

        // -- One creature per screen --
        var crowded = rooms
            .Where(kv => kv.Value?.Entities != null)
            .Select(kv => (Room: kv.Key, Bodies: kv.Value.Entities.Count(p => p != null)))
            .Where(t => t.Bodies > 1)
            .Select(t => $"{t.Room}: {t.Bodies}")
            .OrderBy(s => s).ToList();

        // Guards against passing on an empty map.
        var peopled = rooms.Count(kv => kv.Value?.Entities?.Any(p => p != null) == true);
        Check($"no room holds two creatures for a room-level verb to choose between "
            + $"({peopled} peopled screens){Listing(crowded)}",
            peopled > 0 && crowded.Count == 0);

        // -- No two regular creatures share a weakness and resistance pair --
        var pairs = new Dictionary<string, string>();
        var repeated = new List<string>();
        var bosses = new List<EntityData>();
        foreach (var e in PlacedEntities(rooms))
        {
            if (e.VulnerableTo == DamageType.None || e.ResistantTo == DamageType.None) continue;
            if (e.Id.StartsWith("beast_")) continue;
            if (e.Id.StartsWith("boss_")) { bosses.Add(e); continue; }

            var key = $"{e.VulnerableTo}/{e.ResistantTo}";
            if (!pairs.TryAdd(key, e.Id)) repeated.Add($"{key}: {pairs[key]} + {e.Id}");
        }

        Check($"no two regular creatures answer to the same pair of types{Listing(repeated)}",
            repeated.Count == 0);

        // The chapter each id is placed in.
        var chapterOf = new Dictionary<string, string>();
        foreach (var (_, room) in rooms)
        {
            if (room?.ChapterId?.StartsWith("ch") != true) continue;
            foreach (var p in room.Entities ?? new Godot.Collections.Array<EntityPlacement>())
                if (p?.Entity != null) chapterOf.TryAdd(p.Entity.Id, room.ChapterId);
        }

        var unechoed = new List<string>();
        foreach (var b in bosses)
        {
            var chapter = chapterOf.GetValueOrDefault(b.Id, "?");
            var echo = PlacedEntities(rooms).FirstOrDefault(e =>
                !e.Id.StartsWith("boss_") && !e.Id.StartsWith("beast_") &&
                e.VulnerableTo == b.VulnerableTo && e.ResistantTo == b.ResistantTo &&
                chapterOf.GetValueOrDefault(e.Id) == chapter);

            if (echo == null)
                unechoed.Add($"{b.Id} ({b.VulnerableTo}/{b.ResistantTo} in {chapter}) echoes nobody");
        }

        Check($"and each boss answers to a pair its own chapter already taught ({bosses.Count} placed)"
            + $"{Listing(unechoed)}",
            bosses.Count > 0 && unechoed.Count == 0);

        // -- Only bosses have an aura --
        var auras = PlacedEntities(rooms)
            .Where(e => !Mathf.IsZeroApprox(e.CorruptionAura))
            .Select(e => $"{e.Id}: {e.CorruptionAura:0.###}")
            .Distinct().OrderBy(s => s).ToList();

        var mistuned = PlacedEntities(rooms)
            .Where(e => e.CorruptionAura < 0f || e.CorruptionAura >= 0.5f)
            .Select(e => $"{e.Id}: {e.CorruptionAura:0.###}")
            .Distinct().OrderBy(s => s).ToList();

        var kinds = PlacedEntities(rooms).Select(e => e.Id).Distinct().Count();
        Check($"every authored aura is a fraction of a bar rather than a rout "
            + $"({auras.Count} of {kinds} creatures project one){Listing(mistuned)}",
            mistuned.Count == 0);

        // -- Every entity file is placed somewhere --
        var placedTypes = PlacedEntities(rooms).Select(e => e.Id).Distinct().Count();
        Check($"every entity file on disk is placed somewhere "
            + $"({placedTypes} of {FilesIn(GameConfig.EntityDataDir)})",
            FilesIn(GameConfig.EntityDataDir) > 0 &&
            placedTypes == FilesIn(GameConfig.EntityDataDir));

        // -- Never the same creature on two adjacent screens --
        var adjacent = new List<string>();
        var reported = new HashSet<string>();
        foreach (var (roomId, room) in rooms)
        {
            if (room?.ChapterId?.StartsWith("ch") != true) continue;

            foreach (var h in Doors(room))
            {
                if (!rooms.TryGetValue(h.TargetRoomId, out var target)) continue;
                if (target?.ChapterId?.StartsWith("ch") != true) continue;

                foreach (var here in Species(room))
                    if (Species(target).Contains(here))
                    {
                        // One report per pair of screens, whichever side it is found from.
                        var edge = string.CompareOrdinal(roomId, h.TargetRoomId) < 0
                            ? $"{here}: {roomId} + {h.TargetRoomId}"
                            : $"{here}: {h.TargetRoomId} + {roomId}";
                        if (reported.Add(edge)) adjacent.Add(edge);
                    }
            }
        }

        Check($"no creature stands on two adjoining screens{Listing(adjacent)}", adjacent.Count == 0);

        // -- What a fight leaves behind --
        var danglingFlag = new List<string>();
        foreach (var (roomId, room) in rooms)
            foreach (var h in room.Hotspots)
            {
                if (h == null) continue;
                foreach (var instance in AftermathOf(h))
                    if (!placedIn.ContainsKey(instance))
                        danglingFlag.Add($"{roomId}/{h.Id} -> {instance}");
            }

        Check($"every freed / defeated gate names a creature that is placed{Listing(danglingFlag)}",
            danglingFlag.Count == 0);

        // Every creature with a purified name needs a hotspot for the person it frees.
        var noOneToFree = new List<string>();
        foreach (var (roomId, room) in rooms)
        {
            if (room?.ChapterId?.StartsWith("ch") != true) continue;

            var freed = room.Hotspots
                .Where(h => h != null)
                .SelectMany(AftermathOf)
                .ToHashSet();

            foreach (var p in room.Entities)
            {
                if (p?.Entity == null || string.IsNullOrEmpty(p.InstanceId)) continue;
                if (string.IsNullOrEmpty(p.Entity.PurifiedName)) continue;
                if (!freed.Contains(p.InstanceId)) noOneToFree.Add($"{roomId}/{p.InstanceId}");
            }
        }

        Check($"every creature with someone inside it leaves them behind{Listing(noOneToFree)}",
            noOneToFree.Count == 0);

        // -- Creatures that bar a door --
        var blocksNothing = new List<string>();
        var guardedByAPasser = new List<string>();

        var wardens = new HashSet<string>();
        foreach (var (_, room) in rooms)
            foreach (var p in room.Entities)
                if (p?.Entity is { BlocksPath: true } && !string.IsNullOrEmpty(p.InstanceId))
                    wardens.Add(p.InstanceId);

        var guards = new HashSet<string>();
        foreach (var (roomId, room) in rooms)
            foreach (var h in room.Hotspots)
            {
                if (h == null || string.IsNullOrEmpty(h.BlockedByEntityId)) continue;
                guards.Add(h.BlockedByEntityId);

                if (!wardens.Contains(h.BlockedByEntityId))
                    guardedByAPasser.Add($"{roomId}/{h.Id} -> {h.BlockedByEntityId}");
            }

        foreach (var warden in wardens.Where(w => !guards.Contains(w)).OrderBy(w => w))
            blocksNothing.Add(warden);

        Check($"every creature that bars the path bars a door{Listing(blocksNothing)}",
            blocksNothing.Count == 0);
        Check($"and every barred door names a creature that bars it{Listing(guardedByAPasser)}",
            guardedByAPasser.Count == 0);

        // Printed, not asserted.
        var spine = rooms.Where(kv => kv.Value?.ChapterId?.StartsWith("ch") == true)
            .ToDictionary(kv => kv.Key, kv => kv.Value);

        var aftermath = spine
            .SelectMany(kv => kv.Value.Hotspots.Where(h => h != null))
            .SelectMany(Gates)
            .ToList();

        // -- The first fight is winnable with the starting kit --
        static Dictionary<string, int> Walk(Dictionary<string, RoomData> map, bool wardensBar, bool flagsBar)
        {
            var seen = new Dictionary<string, int> { [GameConfig.StartingRoomId] = 0 };
            var frontier = new Queue<string>(seen.Keys);

            while (frontier.Count > 0)
            {
                var from = frontier.Dequeue();
                if (!map.TryGetValue(from, out var room)) continue;

                foreach (var door in Doors(room))
                {
                    if (wardensBar && !string.IsNullOrEmpty(door.BlockedByEntityId)) continue;
                    if (flagsBar && door.RequiredFlags?.Length > 0) continue;
                    if (flagsBar && !string.IsNullOrEmpty(door.RequiredFlag) && door.RequiredFlagValue)
                        continue;

                    if (seen.TryAdd(door.TargetRoomId, seen[from] + 1)) frontier.Enqueue(door.TargetRoomId);
                }
            }

            return seen;
        }

        var fresh = Walk(rooms, wardensBar: true, flagsBar: true);
        var openMap = Walk(rooms, wardensBar: false, flagsBar: false);

        Check("a creature standing in a doorway shuts screens off from a fresh game",
            Walk(rooms, wardensBar: true, flagsBar: false).Count < openMap.Count);
        Check("and so does a door wanting a flag nobody has earned yet",
            Walk(rooms, wardensBar: false, flagsBar: true).Count < openMap.Count);
        Check("and a fresh game sees no more than either rule alone allows",
            fresh.Count <= Walk(rooms, wardensBar: true, flagsBar: false).Count
            && fresh.Count <= Walk(rooms, wardensBar: false, flagsBar: true).Count);

        // Only the nearest fight. Later ones may need better equipment, because fleeing always works.
        var withFights = fresh
            .Where(kv => rooms.TryGetValue(kv.Key, out var r) && r?.Entities?.Any(p => p?.Entity != null) == true)
            .ToList();

        Check($"a fresh game can walk into a fight at all "
            + $"({withFights.Count} of {fresh.Count} reachable screens hold one)",
            withFights.Count > 0);

        var doorsAway = withFights.Count == 0 ? 0 : withFights.Min(kv => kv.Value);
        var nearest = withFights
            .Where(kv => kv.Value == doorsAway)
            .OrderBy(kv => kv.Key)
            .SelectMany(kv => rooms[kv.Key].Entities
                .Where(p => p?.Entity != null && !string.IsNullOrEmpty(p.InstanceId))
                .Select(p => (Room: kv.Key, P: p)))
            .ToList();

        var kitWeapons = GameConfig.StartingItems
            .Select(id => InventoryCraftingManager.Instance?.GetItem(id))
            .Where(i => i is { Slot: EquipSlot.Weapon, Potency: > 0 } && i.Deals != DamageType.None)
            .ToList();

        Check($"and the boot kit arms them for it ({kitWeapons.Count} weapon(s) in "
            + $"{GameConfig.StartingItems.Length} starting item(s))",
            kitWeapons.Count > 0);

        // Rounded up, because part of a turn does nothing.
        static int TurnsToFell(EntityData e, DamageType type, int potency)
        {
            var perTurn = CombatManager.DamageAgainst(type, e, potency);
            return perTurn <= 0 ? int.MaxValue : Mathf.CeilToInt(e.Durability / (float)perTurn);
        }

        static int TurnsToFall(EntityData e) =>
            e.Deals == DamageType.None || e.Damage <= 0
                ? int.MaxValue
                : Mathf.CeilToInt(GameConfig.VitalityMax / e.Damage);

        var unwinnable = new List<string>();
        var noLesson = new List<string>();
        var punchable = new List<string>();

        foreach (var (roomId, p) in nearest)
        {
            var e = p.Entity;
            var fall = TurnsToFall(e);
            var armed = kitWeapons.Count == 0
                ? int.MaxValue
                : kitWeapons.Min(w => TurnsToFell(e, w.Deals, w.Potency));
            var fists = TurnsToFell(e, GameConfig.BareHandedType, GameConfig.BareHandedPotency);

            // Less than or equal, because the player acts first.
            if (armed > fall) unwinnable.Add($"{roomId}/{p.InstanceId}: {armed} to fell, {fall} to fall");

            // The starting weapon should be the right answer to it.
            if (kitWeapons.All(w => w.Deals != e.VulnerableTo)) noLesson.Add($"{roomId}/{p.InstanceId}");

            // Bare hands should not be enough.
            if (fists <= fall) punchable.Add($"{roomId}/{p.InstanceId}: {fists} to fell, {fall} to fall");
        }

        Check($"the nearest fight ({doorsAway} door(s) out) falls to the boot kit before it "
            + $"falls you{Listing(unwinnable)}",
            nearest.Count > 0 && unwinnable.Count == 0);
        Check($"and the kit is the thing it is weak to, which is what the fight teaches{Listing(noLesson)}",
            noLesson.Count == 0);
        Check($"and bare hands lose it, which is what makes that worth teaching{Listing(punchable)}",
            punchable.Count == 0);

        // -- The same, played on one authored screen --
        const string firstFight = "ch1.logger_01";
        Check("and the screen driven below is that nearest fight, not a screen chosen once and left",
            nearest.Any(f => f.P.InstanceId == firstFight));

        NavigationManager.Instance.GoToRoom("ch1_low_track");
        var onScreen = Live();

        var creature = onScreen.FirstOrDefault(h => h.EntityInstanceId == firstFight);
        Check("the first creature in the game is on screen", Blind || creature != null);
        Check("and it is labelled with the name it was authored with",
            Blind || creature?.Label == "The Logger");

        // The person it frees is drawn from the start, but locked.
        var person = Find(onScreen, "ch1_low_track_freed");
        Check("the person inside it is drawn but shut", Blind || person?.Locked == true);
        Check("and it names the flag that will free them",
            Blind || person?.LockedBy == Flags.Freed(firstFight));
        Check("drawing them did not make them available",
            !InteractionService.IsAvailable(person?.Data));

        var world = WorldStateManager.Instance;
        world.SetFlag(Flags.Freed(firstFight));
        var afterwards = Find(Live(), "ch1_low_track_freed");
        Check("winning the fight brings them out", Blind || afterwards?.Locked == false);
        Check("and they can be spoken to", InteractionService.IsAvailable(afterwards?.Data));
        world.SetFlag(Flags.Freed(firstFight), false);

        GD.Print($"       spine: {spine.Sum(kv => kv.Value.Entities.Count)} fights, "
            + $"{PlacedEntities(spine).Count()} creature types, "
            + $"{wardens.Count(w => spine.ContainsKey(placedIn[w]))} warden(s); aftermath "
            + $"{aftermath.Count(f => f.StartsWith("freed."))} freed / "
            + $"{aftermath.Count(f => f.StartsWith("defeated."))} defeated");
    }

    /// <summary>The twelve blights, the three major repairs, and the rule that finishes a screen.</summary>
    private static void GateMending(Dictionary<string, RoomData> rooms)
    {
        Section("mending  the twelve blights, and what finishes a screen");

        const string flower = "herb_graveflower";

        // -- How many there are --
        var blights = new List<(string RoomId, string Chapter, HotspotData Data)>();
        foreach (var (roomId, room) in rooms)
            foreach (var h in room.Hotspots)
                if (h is { Kind: HotspotKind.Mend })
                    blights.Add((roomId, room.ChapterId ?? "", h));

        var perChapter = new[] { "ch1", "ch2", "ch3" }
            .Select(c => blights.Count(b => b.Chapter == c))
            .ToArray();

        Check($"the world holds exactly 12 blights ({blights.Count})", blights.Count == 12);
        Check($"split 2 / 4 / 6 across the chapters "
            + $"({perChapter[0]} / {perChapter[1]} / {perChapter[2]})",
            perChapter[0] == 2 && perChapter[1] == 4 && perChapter[2] == 6);

        // None outside the three chapters.
        Check("and none of them is authored off the chapter spine",
            blights.Count == perChapter.Sum());

        // -- What they pay --
        Check("Graveflower is in the item catalogue",
            InventoryCraftingManager.Instance?.Catalogue.ContainsKey(flower) == true);

        var wrongYield = new List<string>();
        var flagCollision = new List<string>();
        var wouldRefill = new List<string>();
        var flags = new Dictionary<string, string>();

        foreach (var (roomId, _, h) in blights)
        {
            var where = $"{roomId}/{h.Id}";

            if (h.ItemId != flower || h.ItemAmount != 1)
                wrongYield.Add($"{where}: {h.ItemId} x{h.ItemAmount}");

            // Two blights with the same flag would be one blight.
            if (!flags.TryAdd(h.ResolvedMendedFlag, where))
                flagCollision.Add($"{h.ResolvedMendedFlag}: {flags[h.ResolvedMendedFlag]} + {where}");

            // A blight must never refill.
            if (h.RefillsAtMilestone) wouldRefill.Add(where);
        }

        Check($"every blight pays exactly 1 Graveflower{Listing(wrongYield)}", wrongYield.Count == 0);
        Check($"and no two share a mended flag{Listing(flagCollision)}", flagCollision.Count == 0);
        Check($"and none of them is marked to come back{Listing(wouldRefill)}", wouldRefill.Count == 0);

        // Graveflower has no other source.
        var otherSource = new List<string>();
        foreach (var (roomId, room) in rooms)
            foreach (var h in room.Hotspots)
            {
                if (h == null || h.Kind == HotspotKind.Mend) continue;
                if (h.ItemId == flower) otherSource.Add($"{roomId}/{h.Id} ({h.Kind})");
            }

        Check($"nothing but a mend yields Graveflower{Listing(otherSource)}", otherSource.Count == 0);

        // -- The boards --
        var noPuzzle = new List<string>();
        var noParts = new List<string>();
        var noSolution = new List<string>();
        var outOfRange = new List<string>();
        var repeatedStep = new List<string>();

        foreach (var (roomId, _, h) in blights)
        {
            var where = $"{roomId}/{h.Id}";
            var puzzle = h.MendPuzzle;

            if (puzzle == null) { noPuzzle.Add(where); continue; }
            if (puzzle.Parts == null || puzzle.Parts.Length == 0) { noParts.Add(where); continue; }
            if (puzzle.Solution == null || puzzle.Solution.Length == 0) { noSolution.Add(where); continue; }

            var steps = new HashSet<int>();
            foreach (var step in puzzle.Solution)
            {
                if (step < 0 || step >= puzzle.Parts.Length)
                    outOfRange.Add($"{where}: step {step} of {puzzle.Parts.Length} parts");
                else if (!steps.Add(step))
                    repeatedStep.Add($"{where}: step {step} twice");
            }
        }

        Check($"every blight carries a puzzle that loaded{Listing(noPuzzle)}", noPuzzle.Count == 0);
        Check($"every puzzle has parts to click{Listing(noParts)}", noParts.Count == 0);
        Check($"and a solution to click them in{Listing(noSolution)}", noSolution.Count == 0);
        Check($"no solution names a part that is never drawn{Listing(outOfRange)}",
            outOfRange.Count == 0);
        Check($"and no step is asked for twice{Listing(repeatedStep)}", repeatedStep.Count == 0);

        // -- Later blights cannot be reached early --
        var reached = new HashSet<string> { GameConfig.StartingRoomId };
        var queue = new Queue<string>(reached);
        while (queue.Count > 0)
        {
            if (!rooms.TryGetValue(queue.Dequeue(), out var room)) continue;
            foreach (var door in Doors(room))
            {
                if (Gates(door).Any(f => f.StartsWith("learned.tool_"))) continue;
                if (reached.Add(door.TargetRoomId)) queue.Enqueue(door.TargetRoomId);
            }
        }

        var behindATool = blights.Where(b => !reached.Contains(b.RoomId)).ToList();
        var toolRooms = behindATool.Select(b => b.RoomId).OrderBy(r => r).ToList();

        Check($"exactly 3 blights cannot be reached with no tool learned{Listing(toolRooms)}",
            behindATool.Count == 3);
        Check("one in each chapter, so no chapter's tool form arrives early",
            behindATool.Select(b => b.Chapter).Distinct().Count() == 3);

        // -- Mending, on a fixture --
        var world = WorldStateManager.Instance;
        var inv = InventoryCraftingManager.Instance;
        var states = EntityStateManager.Instance;
        var nav = NavigationManager.Instance;

        var fouled = nav.GetRoom("verify_blighted");
        var held = nav.GetRoom("verify_held");
        Check("the mending fixtures registered", fouled != null && held != null);
        if (fouled == null || held == null) return;

        var site = fouled.Hotspots[0];
        var before = inv?.GetCount(flower) ?? 0;

        world.SetFlag(site.ResolvedMendedFlag, false);
        world.SetFlag(Flags.Cleansed(fouled.Id), false);

        Check("an unmended blight leaves its screen fouled", MendManager.IsFouled(fouled));
        Check("and so the screen is not cleansed", !MendManager.IsCleansed(fouled));
        Check("a blight nobody has touched can be mended", MendManager.CanMend(site));

        Check("mending it reports success", MendManager.Mend(site));
        Check("the mended flag is set", world.GetFlag(site.ResolvedMendedFlag));
        Check("the flower is paid, once", (inv?.GetCount(flower) ?? 0) == before + 1);
        Check("the screen is no longer fouled", !MendManager.IsFouled(fouled));

        Check("and mending the last thing on it cleansed it", MendManager.IsCleansed(fouled));
        Check("with the flag to match", world.GetFlag(Flags.Cleansed(fouled.Id)));

        Check("mending it again is refused", !MendManager.Mend(site));
        Check("and pays nothing the second time", (inv?.GetCount(flower) ?? 0) == before + 1);
        Check("nor can it be mended", !MendManager.CanMend(site));

        // Arriving recalculates the flag, which corrects older saves.
        world.SetFlag(Flags.Cleansed(fouled.Id), false);
        nav.GoToRoom(fouled.Id);
        Check("walking onto a screen re-derives its verdict",
            world.GetFlag(Flags.Cleansed(fouled.Id)));

        // -- A mended screen with a creature left is not finished --
        var heldSite = held.Hotspots[0];
        world.SetFlag(heldSite.ResolvedMendedFlag, false);
        world.SetFlag(Flags.Cleansed(held.Id), false);
        states?.SetState(HeldCreature, EntityState.Corrupted);

        Check("a creature still standing holds its screen", MendManager.IsHeld(held));
        Check("mending the blight there does not cleanse it", MendManager.Mend(heldSite));
        Check("because the screen is still held", !MendManager.IsCleansed(held));
        Check("and the flag stayed shut", !world.GetFlag(Flags.Cleansed(held.Id)));

        states?.Purify(HeldCreature);
        Check("purifying it is what flips the screen", MendManager.Reevaluate(held));
        Check("and the flag follows", world.GetFlag(Flags.Cleansed(held.Id)));

        // Both directions, because the flag only caches the answer.
        states?.SetState(HeldCreature, EntityState.Severed);
        Check("a severed body still holds the screen", MendManager.IsHeld(held));
        Check("and re-deriving takes the flag back down", !MendManager.Reevaluate(held));
        Check("so the flag never outlives the verdict", !world.GetFlag(Flags.Cleansed(held.Id)));

        // -- One authored blight, through the panel --
        const string tutorial = "ch1_fern_gully";
        nav.GoToRoom(tutorial);

        var room1 = nav.GetRoom(tutorial);
        var blight = room1?.Hotspots.FirstOrDefault(h => h is { Kind: HotspotKind.Mend });
        Check("the first blight in the game is authored", blight != null);

        if (blight != null && _hud?.Mend != null)
        {
            // Make sure an earlier section did not already mend it.
            world.SetFlag(blight.ResolvedMendedFlag, false);
            var paidBefore = inv?.GetCount(flower) ?? 0;

            var drawn = Find(Live(), blight.Id);
            Check("it is on screen", Blind || drawn != null);
            Check("and drawn with its own cue", Blind || drawn?.ShowCue == true);
            Check("and not shut", Blind || drawn?.Locked == false);

            Check("clicking it is allowed", InteractionService.ActivateHotspot(blight));
            Check("the board came up", _hud.Mend.IsOpen);
            Check("showing that blight", _hud.Mend.BlightId == blight.Id);
            Check($"with its 5 parts on it ({_hud.Mend.PartCount})", _hud.Mend.PartCount == 5);

            // -- the board and the journal never open together --
            EventBus.Instance?.EmitCraftingRequested("verify_bench_over_a_board");
            Check("a bench click from under the board shuts the board",
                !_hud.Mend.IsOpen && _hud.Crafting?.IsOpen == true);
            Check("the blight takes a second click", InteractionService.ActivateHotspot(blight));
            Check("which shuts the book", _hud.Crafting?.IsOpen != true);
            Check("and has the board back, about the same blight",
                _hud.Mend.IsOpen && _hud.Mend.BlightId == blight.Id);

            Check("solving it closes the board", _hud.Mend.DebugSolve());
            Check("the blight is mended", world.GetFlag(blight.ResolvedMendedFlag));
            Check("and it paid a Graveflower", (inv?.GetCount(flower) ?? 0) == paidBefore + 1);

            // A corrupted creature is still on this screen.
            Check("but the screen is not cleansed, because something still stands on it",
                !world.GetFlag(Flags.Cleansed(tutorial)));

            world.SetFlag(blight.ResolvedMendedFlag, false);
            inv?.RemoveItem(flower, 1);
            MendManager.Reevaluate(room1);
        }
        else
        {
            Check("the mend panel reached the Hud", _hud?.Mend != null);
        }

        // -- The three major repairs --
        var repairs = new List<(string RoomId, HotspotData Data)>();
        foreach (var (roomId, room) in rooms)
            foreach (var h in room.Hotspots)
                if (h is { Kind: HotspotKind.Station } && h.MendPuzzle != null)
                    repairs.Add((roomId, h));

        Check($"three stations carry a board rather than a bench ({repairs.Count} of 3)",
            repairs.Count == 3);

        // Every repair recipe has a station, and every station a recipe.
        var authoredRepairs = InventoryCraftingManager.Instance.Recipes.Values
            .Where(r => r != null && !r.Id.StartsWith("verify_") && r.RepairsWorld)
            .ToList();

        var unpaired = repairs
            .Where(r => MendManager.RepairAt(r.Data.StationId) == null)
            .Select(r => $"{r.RoomId}/{r.Data.Id}").ToList();
        var boardless = authoredRepairs
            .Where(r => !repairs.Any(x => x.Data.StationId == r.RequiresStation))
            .Select(r => r.Id).ToList();

        Check($"three recipes rebuild the world instead of making a thing ({authoredRepairs.Count} of 3)",
            authoredRepairs.Count == 3);
        Check($"every board on a station has a repair that assembles it{Listing(unpaired)}",
            unpaired.Count == 0);
        Check($"and every world repair has a board that finishes it{Listing(boardless)}",
            boardless.Count == 0);

        var repairPays = repairs
            .Where(r => !string.IsNullOrEmpty(r.Data.ItemId))
            .Select(r => $"{r.RoomId}/{r.Data.Id} -> {r.Data.ItemId}").ToList();
        var repairFouls = repairs
            .Where(r => MendManager.IsFouled(nav.GetRoom(r.RoomId)) && !blights.Any(b => b.RoomId == r.RoomId))
            .Select(r => r.RoomId).ToList();

        Check($"no repair pays out an item, so twelve Graveflower stays twelve{Listing(repairPays)}",
            repairPays.Count == 0);
        Check($"and a broken bridge does not foul the screen it is on{Listing(repairFouls)}",
            repairFouls.Count == 0);

        // The same board checks for these three.
        var brokenRepairBoards = repairs
            .Where(r => r.Data.MendPuzzle?.IsSolvable() != true)
            .Select(r => $"{r.RoomId}/{r.Data.Id}").ToList();
        Check($"and all three boards are solvable{Listing(brokenRepairBoards)}",
            brokenRepairBoards.Count == 0);

        // A blank SetsFlag would leave the passage shut after the repair.
        var opensNothing = repairs
            .Where(r => string.IsNullOrEmpty(r.Data.SetsFlag))
            .Select(r => $"{r.RoomId}/{r.Data.Id}").ToList();
        Check($"and each one opens something when it is finished{Listing(opensNothing)}",
            opensNothing.Count == 0);

        // -- One repair, from crafting to opening --
        var open = repairs.FirstOrDefault();
        Check($"there is a repair to drive the two clicks through ({repairs.Count} placed)", open.Data != null);

        if (open.Data is { } station && _hud?.Mend != null && _hud?.Crafting != null)
        {
            var recipe = MendManager.RepairAt(station.StationId);
            var shut = Gates(station).ToList();
            world.SetFlag(recipe.SetsFlag, false);
            world.SetFlag(station.ResolvedMendedFlag, false);
            world.SetFlag(station.SetsFlag, false);
            foreach (var g in shut) world.SetFlag(g, false);

            nav.GoToRoom(open.RoomId);

            // Check the shut state first, because the lines below open it.
            var shutSpan = Find(Live(), station.Id);
            Check($"a repair whose boss still stands is drawn shut (held by {string.Join(", ", shut)})",
                shut.Count > 0 && (Blind || shutSpan?.Locked == true));
            Check("and a shut repair takes no clicks at all",
                Blind || shutSpan?.MouseFilter == Control.MouseFilterEnum.Ignore);
            Check("and it is not a board while it is shut", !MendManager.CanMend(station));

            // The hotspots are rebuilt when a flag changes, so fetch it again below.
            foreach (var g in shut) world.SetFlag(g);
            Check("dealing with the boss opens it", shut.All(f => world.GetFlag(f)));

            var drawnSpan = Find(Live(), station.Id);
            Check("the broken thing is on screen", Blind || drawnSpan != null);
            Check("and not shut", Blind || drawnSpan?.Locked == false);

            Check("an unassembled repair is not a board yet", !MendManager.CarriesABoard(station));
            Check("so it cannot be mended", !MendManager.CanMend(station));

            Check("clicking it is allowed", InteractionService.ActivateHotspot(station));
            Check("and it opens the book, not the board",
                _hud.Crafting.IsOpen && !_hud.Mend.IsOpen);
            Check("at its own station", _hud.Crafting.VenueStationId == station.StationId);
            Check("with the repair on the page",
                _hud.Crafting.RowRecipeIds.Contains(recipe.Id));

            Check("and looking at the bridge did not rebuild it", !world.GetFlag(station.SetsFlag));

            world.SetFlag(recipe.SetsFlag);
            Check("assembling the repair makes it a board", MendManager.CarriesABoard(station));
            Check("which can now be mended", MendManager.CanMend(station));

            Check("the second click is allowed too", InteractionService.ActivateHotspot(station));
            Check("and this time it is the board", _hud.Mend.IsOpen && !_hud.Crafting.IsOpen);
            Check("about that station", _hud.Mend.BlightId == station.Id);
            Check($"with every part on it ({_hud.Mend.PartCount} of {station.MendPuzzle.Parts.Length})",
                _hud.Mend.PartCount == station.MendPuzzle.Parts.Length);

            var flowersBefore = inv?.GetCount(flower) ?? 0;
            Check("solving it closes the board", _hud.Mend.DebugSolve());
            Check("the repair is recorded", world.GetFlag(station.ResolvedMendedFlag));
            Check("the passage it was authored against is open", world.GetFlag(station.SetsFlag));
            Check("and it paid no Graveflower", (inv?.GetCount(flower) ?? 0) == flowersBefore);
            Check("a repair cannot be done twice", !MendManager.Mend(station));

            world.SetFlag(recipe.SetsFlag, false);
            world.SetFlag(station.ResolvedMendedFlag, false);
            world.SetFlag(station.SetsFlag, false);

            // Shut the gates again.
            foreach (var g in shut) world.SetFlag(g, false);
            MendManager.Reevaluate(nav.GetRoom(open.RoomId));
        }

        // -- Each repair waits for its boss --
        string[][] bosses =
        {
            new[] { "ch1.lost_trapper", "ch1_trap_yard", "ch1_bridge_span" },
            new[] { "ch2.blacksmith", "ch2_smithy", "ch2_cart_road_cart" },
        };

        var ungatedRepair = new List<string>();
        var unplacedBoss = new List<string>();
        foreach (var pair in bosses)
        {
            var standing = rooms.Values
                .Where(r => r?.Entities?.Any(p => p?.InstanceId == pair[0]) == true)
                .Select(r => r.Id)
                .ToList();
            if (!standing.Contains(pair[1]))
                unplacedBoss.Add(standing.Count == 0
                    ? $"{pair[0]} is placed nowhere (wanted {pair[1]})"
                    : $"{pair[0]} stands in {string.Join(" + ", standing)}, not {pair[1]}");

            var hotspot = repairs.FirstOrDefault(r => r.Data.Id == pair[2]).Data;
            if (hotspot == null || !AftermathOf(hotspot).Contains(pair[0]))
                ungatedRepair.Add($"{pair[2]} does not wait on {pair[0]}");
        }

        Check($"both set-piece bosses stand on their authored screen{Listing(unplacedBoss)}",
            unplacedBoss.Count == 0);
        Check($"and each one holds the repair on the screen after it shut{Listing(ungatedRepair)}",
            ungatedRepair.Count == 0);

        // The engine is not in this table, because it waits on a Beast and not a boss.
        var engine = repairs.FirstOrDefault(r => r.Data.StationId == "exorcism_engine").Data;
        Check("and the engine waits on the thing at the portal",
            engine != null && AftermathOf(engine).Any(id => id.Contains("breach_thing")));

        // -- Clean up --
        world.SetFlag(site.ResolvedMendedFlag, false);
        world.SetFlag(heldSite.ResolvedMendedFlag, false);
        world.SetFlag(Flags.Cleansed(fouled.Id), false);
        world.SetFlag(Flags.Cleansed(held.Id), false);
        states?.SetState(HeldCreature, EntityState.Corrupted);

        var surplus = (inv?.GetCount(flower) ?? 0) - before;
        if (surplus > 0) inv?.RemoveItem(flower, surplus);

        var forms = blights.Count(b => b.Data.MendPuzzle?.IsOrdered == true);
        GD.Print($"       {blights.Count} blights: {blights.Count - forms} spot / {forms} ordered, "
            + $"{behindATool.Count} of them behind a tool; {blights.Count} Graveflower in the world, "
            + "and the engine costs 8");
    }

    /// <summary>Every distinct <see cref="EntityData"/> reachable through a placement.</summary>
    private static IEnumerable<EntityData> PlacedEntities(Dictionary<string, RoomData> rooms)
    {
        var seen = new HashSet<string>();
        foreach (var (_, room) in rooms)
            foreach (var p in room?.Entities ?? new Godot.Collections.Array<EntityPlacement>())
                if (p?.Entity is { } e && !string.IsNullOrEmpty(e.Id) && seen.Add(e.Id))
                    yield return e;
    }

    /// <summary>Which creature types stand on a screen.</summary>
    private static HashSet<string> Species(RoomData room) =>
        (room?.Entities ?? new Godot.Collections.Array<EntityPlacement>())
        .Where(p => p?.Entity != null && !string.IsNullOrEmpty(p.Entity.Id))
        .Select(p => p.Entity.Id)
        .ToHashSet();

    /// <summary>The instance id whose death a hotspot waits for, read from its gate.</summary>
    private static IEnumerable<string> AftermathOf(HotspotData h)
    {
        foreach (var flag in Gates(h))
        {
            if (flag.StartsWith("freed.")) yield return flag["freed.".Length..];
            else if (flag.StartsWith("defeated.")) yield return flag["defeated.".Length..];
        }
    }

    /// <summary>Every flag holding a hotspot shut, across both gating fields.</summary>
    private static IEnumerable<string> Gates(HotspotData h)
    {
        if (!string.IsNullOrEmpty(h.RequiredFlag)) yield return h.RequiredFlag;
        foreach (var f in h.RequiredFlags ?? Array.Empty<string>())
            if (!string.IsNullOrEmpty(f)) yield return f;
    }

    /// <summary>Appends the offenders to a check's description, so a failure says where to look.</summary>
    private static string Listing(List<string> offenders) =>
        offenders.Count == 0 ? "" : $"  [{string.Join(", ", offenders)}]";

    // ---- Placeholder cues ------------------------------------------------

    /// <summary>
    /// The placeholder cues: a colour for every kind, shown only on unpainted screens, with shut gates
    /// drawn but not clickable.
    /// </summary>
    private static void GatePlaceholderCues()
    {
        Section("cues  the placeholder readability layer");

        // -- Every kind has its own colour --
        var missing = new List<string>();
        var seen = new Dictionary<string, string>();
        var collisions = new List<string>();

        foreach (HotspotKind kind in Enum.GetValues<HotspotKind>())
        {
            if (!PlaceholderCues.KindColors.TryGetValue(kind, out var colour))
            {
                missing.Add(kind.ToString());
                continue;
            }

            var hex = colour.ToHtml(false);
            if (seen.TryGetValue(hex, out var other)) collisions.Add($"{kind}={other}");
            else seen[hex] = kind.ToString();
        }

        Check($"every hotspot kind has a placeholder colour{Listing(missing)}", missing.Count == 0);
        Check($"and no two kinds share one{Listing(collisions)}", collisions.Count == 0);
        Check("an unmapped kind would fall back to something obviously wrong",
            PlaceholderCues.ColorFor((HotspotKind)9999) == Colors.Magenta);

        // -- Cues on an unpainted screen --
        var world = WorldStateManager.Instance;
        world.SetFlag(CueShutFlag, false);
        world.SetFlag(CueSpentFlag, true);

        NavigationManager.Instance.GoToRoom("verify_cues");
        Check("the unpainted screen is cueing", _view == null || _view.CuesVisible);

        // -- The room card keeps out of the HUD's corner --
        const float NominalHeight = 1080f;
        const float PlateHeight = 200f;
        const float HudTopLeftBottom = 32f + 30f + 20f + 8f;  // position, room label, realm label, spacing
        var plateTop = RoomCard.PlateOrigin(NominalHeight, PlateHeight).Y;
        Check($"the room card's plate clears the HUD's top-left block "
            + $"(plate top {plateTop}, HUD block ends {HudTopLeftBottom})",
            plateTop > HudTopLeftBottom);
        Check($"and stays on screen rather than falling off the bottom (plate bottom "
            + $"{plateTop + PlateHeight} of {NominalHeight})",
            plateTop + PlateHeight < NominalHeight);

        var live = Live();
        Check("the open hotspot is on screen", Blind || Present(live, "verify_cues_open"));
        Check("and it is drawing its cue",
            Blind || Find(live, "verify_cues_open")?.ShowCue == true);
        Check("the door is on screen too", Blind || Present(live, "verify_cues_door"));

        // -- A shut gate is drawn, but cannot be clicked --
        var shut = Find(live, "verify_cues_shut");
        Check("a hotspot shut by a flag is still drawn", Blind || shut != null);
        Check("it is marked locked", Blind || shut?.Locked == true);
        Check("it names the flag holding it", Blind || shut?.LockedBy == CueShutFlag);
        Check("it does not take the mouse",
            Blind || shut?.MouseFilter == Control.MouseFilterEnum.Ignore);

        // Drawing it must not make it available.
        Check("and drawing it did not make it available",
            !InteractionService.IsAvailable(shut?.Data));

        // -- A harvested node is gone, not locked --
        Check("a harvest node already taken is not drawn at all",
            Blind || !Present(live, "verify_cues_spent"));

        // -- Opening the gate makes it clickable --
        world.SetFlag(CueShutFlag, true);
        live = Live();
        var opened = Find(live, "verify_cues_shut");
        Check("opening the flag leaves it on screen", Blind || opened != null);
        Check("no longer locked", Blind || opened?.Locked == false);
        Check("and it takes the mouse now",
            Blind || opened?.MouseFilter == Control.MouseFilterEnum.Stop);

        // -- A painted screen shows no cues --
        world.SetFlag(CueShutFlag, false);  // shut it again
        NavigationManager.Instance.GoToRoom("verify_cues_painted");
        Check("a painted screen is not cueing", _view == null || !_view.CuesVisible);

        var painted = Live();
        Check("its hotspots draw no cue",
            Blind || Find(painted, "verify_cues_painted_open")?.ShowCue == false);
        Check("and a shut hotspot is absent again, as it ships",
            Blind || !Present(painted, "verify_cues_painted_shut"));

        // -- The debug toggle shows cues on a painted screen --
        if (_view != null) _view.ShowHotspotOutlines = true;
        var forced = Live();
        Check("forcing outlines cues a painted screen", Blind || _view.CuesVisible);
        Check("and brings its shut hotspots back to look at",
            Blind || Present(forced, "verify_cues_painted_shut"));
        if (_view != null) _view.ShowHotspotOutlines = false;

        world.SetFlag(CueShutFlag, false);
        world.SetFlag(CueSpentFlag, false);
    }

    private static IReadOnlyList<Hotspot> Live() =>
        _view?.LiveHotspots ?? (IReadOnlyList<Hotspot>)Array.Empty<Hotspot>();

    private static Hotspot Find(IReadOnlyList<Hotspot> live, string hotspotId)
    {
        foreach (var h in live)
            if (h.Data?.Id == hotspotId) return h;
        return null;
    }

    private static bool Present(IReadOnlyList<Hotspot> live, string hotspotId) =>
        Find(live, hotspotId) != null;

    /// <summary>No view was passed in, so the view checks are skipped.</summary>
    private static bool Blind => _view == null;

    // ---- Helpers ---------------------------------------------------------

    private static void SetRealm(GameRealm realm) =>
        RealmTransitionManager.Instance.SetRealm(realm, force: true);

    /// <summary>Take the door from the current room to the named one.</summary>
    private static void Walk(string targetRoomId)
    {
        var room = NavigationManager.Instance.CurrentRoom;
        var door = room?.Hotspots.FirstOrDefault(
            h => h != null && h.Kind == HotspotKind.Navigate && h.TargetRoomId == targetRoomId);

        if (door == null)
        {
            Failures.Add($"[setup] no door from '{room?.Id}' to '{targetRoomId}'");
            return;
        }

        InteractionService.ActivateHotspot(door);
    }

    private static EntityPlacement Placement(string instanceId) =>
        NavigationManager.Instance.FindPlacement(instanceId);

    /// <summary>A door that opens only when all three knot pockets are cut.</summary>
    private static void GateMultiFlagGating()
    {
        Section("Multi-flag gating — the Snarl");

        var world = WorldStateManager.Instance;
        var knots = new[] { "verify.knot.a.cut", "verify.knot.b.cut", "verify.knot.c.cut" };
        foreach (var k in knots) world.SetFlag(k, false);

        var snarl = new HotspotData
        {
            Id = "verify_snarl",
            Kind = HotspotKind.Navigate,
            TargetRoomId = "verify_tear",
            RequiredFlags = knots,
        };

        Check("the Snarl is shut with no knots cut",
            !InteractionService.IsAvailable(snarl));

        world.SetFlag(knots[0]);
        Check("still shut with one cut", !InteractionService.IsAvailable(snarl));

        world.SetFlag(knots[1]);
        Check("still shut with two cut", !InteractionService.IsAvailable(snarl));

        world.SetFlag(knots[2]);
        Check("open with all three cut", InteractionService.IsAvailable(snarl));

        // Order must not matter.
        world.SetFlag(knots[1], false);
        Check("shut again when a middle knot is undone",
            !InteractionService.IsAvailable(snarl));
        world.SetFlag(knots[1]);

        world.SetFlag(knots[0], false);
        Check("shut again when the first knot is undone",
            !InteractionService.IsAvailable(snarl));
        world.SetFlag(knots[0]);

        // The single RequiredFlag still applies as well.
        snarl.RequiredFlag = "verify.mine_pick.known";
        Check("all three cut is not enough while the scalar gate is unmet",
            !InteractionService.IsAvailable(snarl));
        world.SetFlag("verify.mine_pick.known");
        Check("open once the scalar gate is met too",
            InteractionService.IsAvailable(snarl));

        // A blank entry keeps the gate shut.
        var halfAuthored = new HotspotData
        {
            Id = "verify_half",
            Kind = HotspotKind.Navigate,
            TargetRoomId = "verify_tear",
            RequiredFlags = new[] { knots[0], "" },
        };
        Check("a blank RequiredFlags entry holds the gate shut, not open",
            !InteractionService.IsAvailable(halfAuthored));

        // An empty array must not gate anything.
        var ungated = new HotspotData { Id = "verify_open", Kind = HotspotKind.Examine };
        Check("an empty RequiredFlags gates nothing",
            InteractionService.IsAvailable(ungated));

        foreach (var k in knots) world.SetFlag(k, false);
        world.SetFlag("verify.mine_pick.known", false);
    }

    /// <summary>The chapter refill of materials, and the line each knot plays when it is cut.</summary>
    private static void GateChapterSpine()
    {
        Section("Chapter spine — refill and knot beats");

        var world = WorldStateManager.Instance;

        RoomData NodeRoom(string id, string chapter, string nodeId, bool refills)
        {
            var room = new RoomData { Id = id, DisplayName = id, ChapterId = chapter };
            room.Hotspots.Add(new HotspotData
            {
                Id = nodeId,
                Kind = HotspotKind.Harvest,
                ItemId = "herb_bitterroot",
                RefillsAtMilestone = refills,
            });
            return room;
        }

        var common1 = NodeRoom("verify_ch1_room", "ch1", "verify_ch1_tallow", refills: true);
        var scarce1 = NodeRoom("verify_ch1_stone", "ch1", "verify_ch1_cairnstone", refills: false);
        var common2 = NodeRoom("verify_ch2_room", "ch2", "verify_ch2_pitch", refills: true);
        var common3 = NodeRoom("verify_ch3_room", "ch3", "verify_ch3_pitch", refills: true);
        var rooms = new[] { common1, scarce1, common2, common3 };

        string Node(RoomData r) => r.Hotspots[0].ResolvedHarvestedFlag;

        Check("a harvested flag is the published name",
            Node(common1) == Flags.Harvested("verify_ch1_tallow"));

        Check("a refill milestone is named per chapter",
            Flags.MaterialRefill("ch2") == "milestone.ch2.material_refill");

        foreach (var r in rooms) world.SetFlag(Node(r));

        Check("nothing refills before the milestone",
            world.RefillMaterialNodes(rooms) == 0);

        // One chapter's boss must leave the others alone.
        Check("the chapter 1 boss refills one node", world.RefillMaterialNodes(rooms, "ch1") == 1);
        Check("the ch1 common node is back", !world.GetFlag(Node(common1)));
        Check("the ch2 common node is untouched by the ch1 boss", world.GetFlag(Node(common2)));

        Check("the chapter 2 boss refills one node", world.RefillMaterialNodes(rooms, "ch2") == 1);
        Check("the ch2 common node is back", !world.GetFlag(Node(common2)));

        // Scarce nodes must never come back.
        Check("the scarce node stays taken", world.GetFlag(Node(scarce1)));
        Check("chapter 3 is terminal and does not refill", world.GetFlag(Node(common3)));

        Check("refilling twice restores nothing the second time",
            world.RefillMaterialNodes(rooms, "ch1", "ch2") == 0);

        // Only Harvest hotspots may be cleared by a refill.
        var oddity = new RoomData { Id = "verify_odd", DisplayName = "odd", ChapterId = "ch1" };
        oddity.Hotspots.Add(new HotspotData
        {
            Id = "verify_odd_door", Kind = HotspotKind.Navigate,
            TargetRoomId = "verify_ch1_room", RefillsAtMilestone = true,
        });
        world.SetFlag(oddity.Hotspots[0].ResolvedHarvestedFlag);
        Check("only Harvest nodes refill",
            world.RefillMaterialNodes(new[] { oddity }, "ch1") == 0);
        world.SetFlag(oddity.Hotspots[0].ResolvedHarvestedFlag, false);

        // ---- The knot lines ---------------------------------------------

        var knots = new[] { "verify_lit", "verify_high", "verify_far" };
        foreach (var k in knots) world.SetFlag(Flags.KnotCut(k), false);

        Check("no knots cut yet", world.CutKnotCount(knots) == 0);
        Check("the first cut plays beat 1", world.NextKnotBeatOrdinal(knots) == 1);

        // Cut them out of order.
        world.SetFlag(Flags.KnotCut("verify_far"));
        Check("cutting the last-listed knot first still leaves beat 2 next",
            world.NextKnotBeatOrdinal(knots) == 2);

        world.SetFlag(Flags.KnotCut("verify_lit"));
        Check("the third cut plays beat 3", world.NextKnotBeatOrdinal(knots) == 3);

        world.SetFlag(Flags.KnotCut("verify_high"));
        Check("all three are cut", world.CutKnotCount(knots) == 3);
        Check("there is no fourth beat", world.NextKnotBeatOrdinal(knots) == 0);

        Check("an empty knot list has no beat", world.NextKnotBeatOrdinal(System.Array.Empty<string>()) == 0);

        foreach (var k in knots) world.SetFlag(Flags.KnotCut(k), false);
        foreach (var r in rooms) world.SetFlag(Node(r), false);
    }

    private static HotspotData Hotspot(string hotspotId)
    {
        var room = NavigationManager.Instance.CurrentRoom;
        var found = room?.Hotspots.FirstOrDefault(h => h != null && h.Id == hotspotId);
        if (found == null)
            Failures.Add($"[setup] no hotspot '{hotspotId}' in room '{room?.Id}'");
        return found;
    }

    private static bool IsAvailable(string hotspotId)
    {
        var room = NavigationManager.Instance.CurrentRoom;
        var data = room?.Hotspots.FirstOrDefault(h => h != null && h.Id == hotspotId);
        return data != null && InteractionService.IsAvailable(data);
    }

    private static void Section(string title)
    {
        GD.Print("");
        GD.Print($"== {title} {new string('=', Math.Max(0, 58 - title.Length))}");
    }

    private static void Check(string description, bool condition)
    {
        _checks++;
        GD.Print($"  {(condition ? "ok  " : "FAIL")} {description}");
        if (!condition) Failures.Add(description);
    }
}
