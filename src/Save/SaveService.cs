using System.Text.Json;
using Godot;
using Unrendered.Core;
using Unrendered.Managers;

namespace Unrendered.Save;

/// <summary>Gathers state from the managers into a <see cref="SaveGame"/> and back.</summary>
public static class SaveService
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static bool Save(string path = GameConfig.SaveFilePath)
    {
        var data = new SaveGame
        {
            CurrentRoomId = NavigationManager.Instance?.CurrentRoomId ?? "",
            CurrentRealm = (int)(RealmTransitionManager.Instance?.CurrentRealm ?? GameRealm.Waking),
            Resolve = ResolveManager.Instance?.Current ?? GameConfig.ResolveMax,
            ResolveMax = ResolveManager.Instance?.Max ?? GameConfig.ResolveMax,
            Vitality = VitalityManager.Instance?.Current ?? GameConfig.VitalityMax,
            Flags = WorldStateManager.Instance?.ExportFlags() ?? new(),
            EntityStates = EntityStateManager.Instance?.ExportStates() ?? new(),
            Inventory = InventoryCraftingManager.Instance?.ExportStacks() ?? new(),
            Stash = InventoryCraftingManager.Instance?.ExportStash() ?? new(),
            DiscoveredBlueprints = InventoryCraftingManager.Instance?.ExportDiscovered() ?? new(),
            ReturnCampRoomId = CampManager.Instance?.ReturnCampRoomId ?? "",
            Wounds = CombatManager.Instance?.ExportWounds() ?? new(),
            Equipped = InventoryCraftingManager.Instance?.ExportEquipped() ?? new(),
            Rigs = EncounterManager.Instance?.ExportRigs() ?? new(),
        };

        using var file = FileAccess.Open(path, FileAccess.ModeFlags.Write);
        if (file == null)
        {
            GD.PushError($"[Save] Could not open {path} for writing: {FileAccess.GetOpenError()}");
            return false;
        }

        file.StoreString(JsonSerializer.Serialize(data, Options));
        GD.Print($"[Save] Wrote {path}");
        return true;
    }

    public static bool Load(string path = GameConfig.SaveFilePath)
    {
        if (!FileAccess.FileExists(path))
        {
            EventBus.Instance?.EmitNotify("No save file.");
            return false;
        }

        using var file = FileAccess.Open(path, FileAccess.ModeFlags.Read);
        if (file == null)
        {
            GD.PushError($"[Save] Could not open {path}: {FileAccess.GetOpenError()}");
            return false;
        }

        SaveGame data;
        try
        {
            data = JsonSerializer.Deserialize<SaveGame>(file.GetAsText());
        }
        catch (JsonException e)
        {
            GD.PushError($"[Save] Corrupt save file: {e.Message}");
            EventBus.Instance?.EmitNotify("Save file is unreadable.");
            return false;
        }

        if (data == null) return false;

        // A pocket does not survive a load.
        PocketManager.Instance?.ForceClear();

        // Restore state before navigating, so the room renders against the loaded world.
        WorldStateManager.Instance?.ImportState(data.Flags);
        EntityStateManager.Instance?.ImportStates(data.EntityStates);

        // After the states above: a wound only means something against a body that is already severed.
        CombatManager.Instance?.ImportWounds(data.Wounds);

        InventoryCraftingManager.Instance?.ImportStacks(data.Inventory);
        InventoryCraftingManager.Instance?.ImportStash(data.Stash);
        InventoryCraftingManager.Instance?.ImportDiscovered(data.DiscoveredBlueprints);

        // After ImportStacks, because equipping needs the item to be held.
        InventoryCraftingManager.Instance?.ImportEquipped(data.Equipped);
        EncounterManager.Instance?.ImportRigs(data.Rigs);

        // Before the navigation below, so that arriving in a camp does not overwrite the loaded return
        // point.
        CampManager.Instance?.ImportReturnCamp(data.ReturnCampRoomId);

        // The ceiling before the value, because SetTo clamps to Max.
        ResolveManager.Instance?.ImportMax(data.ResolveMax);
        ResolveManager.Instance?.SetTo(data.Resolve);
        VitalityManager.Instance?.Import(data.Vitality);

        var roomId = data.CurrentRoomId;
        var realm = (GameRealm)data.CurrentRealm;

        RealmTransitionManager.Instance?.SetRealm(realm, force: true);

        if (!string.IsNullOrEmpty(roomId))
            NavigationManager.Instance?.GoToRoom(roomId);

        GD.Print($"[Save] Loaded {path}");
        return true;
    }

    public static void DeleteSave(string path = GameConfig.SaveFilePath)
    {
        if (!FileAccess.FileExists(path)) return;

        using var dir = DirAccess.Open("user://");
        dir?.Remove(path);
    }
}
