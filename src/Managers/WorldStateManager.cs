using System.Collections.Generic;
using System.Linq;
using Godot;
using Unrendered.Core;

namespace Unrendered.Managers;

/// <summary>
/// The record of what has happened, as boolean world flags. Most of the save file comes from here.
/// </summary>
public partial class WorldStateManager : Node
{
    public static WorldStateManager Instance { get; private set; }

    private readonly Dictionary<string, bool> _flags = new();

    public override void _EnterTree() => Instance = this;

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
    }

    // ---- Flags -----------------------------------------------------------

    public bool GetFlag(string flag, bool fallback = false)
    {
        if (string.IsNullOrEmpty(flag)) return fallback;
        return _flags.TryGetValue(flag, out var v) ? v : fallback;
    }

    public void SetFlag(string flag, bool value = true)
    {
        if (string.IsNullOrEmpty(flag)) return;
        if (_flags.TryGetValue(flag, out var existing) && existing == value) return;

        _flags[flag] = value;
        EventBus.Instance?.EmitWorldFlagChanged(flag, value);
    }

    // ---- Material refill ---------------------------------------------------

    /// <summary>
    /// Re-arms every material node marked to come back, in the chapters named. Returns how many were
    /// restored.
    /// </summary>
    public int RefillMaterialNodes(IEnumerable<Data.RoomData> rooms, params string[] chapterIds)
    {
        if (rooms == null || chapterIds == null || chapterIds.Length == 0) return 0;

        var wanted = new HashSet<string>(chapterIds);
        var restored = 0;

        foreach (var room in rooms)
        {
            if (room?.Hotspots == null || !wanted.Contains(room.ChapterId)) continue;

            foreach (var h in room.Hotspots)
            {
                if (h == null || !h.RefillsAtMilestone) continue;
                if (h.Kind != HotspotKind.Harvest) continue;

                var flag = h.ResolvedHarvestedFlag;
                if (!GetFlag(flag)) continue;

                SetFlag(flag, false);
                restored++;
            }
        }

        return restored;
    }

    // ---- Knots -------------------------------------------------------------

    /// <summary>How many of the given knot pockets have been cut.</summary>
    public int CutKnotCount(IEnumerable<string> knotPocketIds) =>
        knotPocketIds?.Count(id => !string.IsNullOrEmpty(id) && GetFlag(Flags.KnotCut(id))) ?? 0;

    /// <summary>
    /// Which line the next knot cut plays, counted from 1 by how many have been cut. Returns 0 once all of
    /// them are.
    /// </summary>
    public int NextKnotBeatOrdinal(IEnumerable<string> knotPocketIds)
    {
        var ids = knotPocketIds?.Where(id => !string.IsNullOrEmpty(id)).ToList();
        if (ids == null || ids.Count == 0) return 0;

        var cut = CutKnotCount(ids);
        return cut >= ids.Count ? 0 : cut + 1;
    }

    // ---- Persistence -----------------------------------------------------

    public Dictionary<string, bool> ExportFlags() => new(_flags);

    /// <summary>Replace every flag with the saved ones.</summary>
    public void ImportState(Dictionary<string, bool> flags)
    {
        _flags.Clear();

        if (flags != null)
            foreach (var kv in flags) _flags[kv.Key] = kv.Value;

        // Rebroadcast so every live view resyncs without a reload.
        foreach (var kv in _flags) EventBus.Instance?.EmitWorldFlagChanged(kv.Key, kv.Value);
    }

    public void ResetAll() => _flags.Clear();
}
