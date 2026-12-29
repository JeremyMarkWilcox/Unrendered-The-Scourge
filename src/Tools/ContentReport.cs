using System.Collections.Generic;
using System.Linq;
using Godot;
using Unrendered.Core;
using Unrendered.Data;
using Unrendered.Managers;

namespace Unrendered.Tools;

/// <summary>
/// Compares what is authored in <c>data/</c> with the planned amount of content. It always exits 0, because
/// it is a to-do list and not a test. Run with <c>godot --headless --path . -- --verify-content</c>.
/// </summary>
public static class ContentReport
{
    private static int _todo;
    private static int _wrong;

    public static int Run()
    {
        _todo = 0;
        _wrong = 0;

        var rooms = NavigationManager.Instance?.Rooms
            .Where(kv => !kv.Key.StartsWith("verify_"))
            .ToDictionary(kv => kv.Key, kv => kv.Value)
            ?? new Dictionary<string, RoomData>();

        Header("content  what is planned, against what is on disk");
        Screens(rooms);
        Creatures(rooms);
        Pockets();
        Mending(rooms);
        Materials(rooms);
        Arsenal(rooms);
        OptionalFights(rooms);

        Header("not checked  these need a person to judge");
        Unfalsifiable();

        Header("covered by --verify-slice");
        AlreadyGated();

        GD.Print("");
        GD.Print(new string('-', 78));
        GD.Print($"  CONTENT REPORT — {_todo} row(s) still to author, {_wrong} over the plan");
        GD.Print("  This never fails. It is a to-do list.");
        GD.Print(new string('-', 78));

        // Always 0.
        return 0;
    }

    // ---- The report ------------------------------------------------------

    private static void Screens(Dictionary<string, RoomData> rooms)
    {
        // Listed per chapter, because a total would hide a chapter with nothing in it.
        foreach (var (chapter, want) in new[] { ("ch1", 16), ("ch2", 19), ("ch3", 23) })
            Row($"{chapter} Waking screens", rooms.Values.Count(r => r.ChapterId == chapter), want,
                approximate: true);

        Row("camps (one per chapter)", rooms.Values.Count(CampManager.IsCamp), 3);

        // Hotspots that cannot be clicked because another one covers them.
        var stacked = new List<string>();
        foreach (var (roomId, room) in rooms)
        {
            var spots = (room?.Hotspots ?? new Godot.Collections.Array<HotspotData>())
                .Where(h => h != null).ToList();

            for (var i = 0; i < spots.Count; i++)
            for (var j = i + 1; j < spots.Count; j++)
            {
                var (a, b) = (spots[i], spots[j]);
                if (!a.Region.Intersects(b.Region)) continue;
                if (!string.IsNullOrEmpty(a.RequiredFlag) &&
                    a.RequiredFlag == b.RequiredFlag &&
                    a.RequiredFlagValue != b.RequiredFlagValue) continue;
                stacked.Add($"{roomId}: {a.Id} / {b.Id}");
            }
        }

        Note(stacked.Count == 0
            ? $"no two hotspots overlap, so nothing is unclickable ({rooms.Count} screens swept)"
            : $"overlapping hotspot regions, so the lower one cannot be clicked: {stacked.Count} "
              + $"({string.Join("; ", stacked.Take(6))}{(stacked.Count > 6 ? "; …" : "")})", false);
    }

    private static void Creatures(Dictionary<string, RoomData> rooms)
    {
        var placements = rooms.Values.SelectMany(r => r.Entities).Where(p => p?.Entity != null).ToList();

        // Bosses have their own row.
        Row("creature and beast files on disk", FilesIn(GameConfig.EntityDataDir, "boss_", excluding: true), 11);

        Row("— boss files", FilesIn(GameConfig.EntityDataDir, "boss_"), 3);
        Row("fights placed", placements.Count, 33);

        // 33 fights: 30 regular ones and 3 bosses. Six Beasts and the three bosses free nobody.
        var neverHuman = placements.Count(p => string.IsNullOrEmpty(p.Entity.PurifiedName));
        Row("— of those, bodies that free nobody (Beasts + bosses)", neverHuman, 9);

        Row("people freed (flag-gated NPC hotspots)",
            rooms.Values.SelectMany(r => r.Hotspots)
                .Count(h => h is { Kind: HotspotKind.Examine } &&
                            h.RequiredFlag.StartsWith("freed.")), 24);

        Row("her scattered notes", rooms.Values.SelectMany(r => r.Hotspots)
            .Count(h => h != null && h.SetsFlag.StartsWith("note.")), 4);
    }

    /// <summary>The reference pocket, left out of the counts by name.</summary>
    internal const string ReferencePocketId = "dream_probe";

    private static void Pockets()
    {
        var pockets = PocketManager.Instance?.Pockets
            .Where(kv => !kv.Key.StartsWith("verify_") && kv.Key != ReferencePocketId)
            .Select(kv => kv.Value)
            .ToList() ?? new List<PocketData>();

        // Counted from the registry, so that the reference pocket can be left out.
        Row("pocket files on disk", pockets.Count, 14);
        Row("— knowledge pockets", pockets.Count(p => p.Kind == PocketKind.Knowledge), 8);
        Row("— knot pockets", pockets.Count(p => p.Kind == PocketKind.Knot), 3);
        Row("— boss pockets", pockets.Count(p => p.Kind == PocketKind.Boss), 3);

        // Pockets without a 3D scene grant their reward when clicked.
        Row("— of those, with a 3D scene built (the rest grant on click)",
            pockets.Count(p => p.HasScene), 14);

        // A boss pocket needs a target once its boss is placed.
        var bossPockets = pockets.Where(p => p.Kind == PocketKind.Boss).ToList();
        var severing = bossPockets.Count(p => !string.IsNullOrEmpty(p.TargetEntityId));
        Row("— boss pockets that sever somebody (blank until that boss is placed)",
            severing, bossPockets.Count);

        // Exactly one upgrade per knowledge pocket.
        Row("max-Resolve grants (one per knowledge pocket)",
            pockets.Sum(p => p.GrantsMaxResolve), 8);

        // Two ways to go over budget: the wrong kind of pocket granting a point, or one pocket granting
        // more than one. A knowledge pocket that grants nothing is unfinished, not wrong.
        var overBudget = pockets
            .Where(p => p.Kind != PocketKind.Knowledge && p.GrantsMaxResolve > 0)
            .Select(p => p.Id)
            .ToList();
        var overGranting = pockets.Where(p => p.GrantsMaxResolve > 1).Select(p => p.Id).ToList();
        var offenders = overBudget.Concat(overGranting).Distinct().ToList();

        Note(offenders.Count == 0
            ? $"no pocket grants a Resolve point it should not ({pockets.Count} checked — a knowledge "
              + "pocket granting none is unfinished, not wrong)"
            : $"Resolve points granted where they should not be: {string.Join(", ", offenders)}", offenders.Count > 0);

        // Exactly two verbs are granted, by the first two boss pockets.
        var verbGrants = pockets.Where(p => p.GrantsAbility != DreamVerb.None).ToList();
        Row("Dream verbs granted (Float and Flare, from boss anchors)", verbGrants.Count, 2);

        // Things a count cannot see: a non-boss pocket teaching a verb, or two pockets teaching the same
        // one.
        var verbOffenders = verbGrants.Where(p => p.Kind != PocketKind.Boss).Select(p => p.Id)
            .Concat(verbGrants.GroupBy(p => p.GrantsAbility).Where(g => g.Count() > 1)
                .SelectMany(g => g.Select(p => p.Id)))
            .Concat(verbGrants.Where(p => p.GrantsAbility == DreamVerb.Suppress).Select(p => p.Id))
            .Distinct()
            .ToList();
        Note(verbOffenders.Count == 0
            ? $"verbs: each granted once, by a boss pocket, and never Suppress ({verbGrants.Count} checked)"
            : $"verbs granted where they should not be: {string.Join(", ", verbOffenders)}", verbOffenders.Count > 0);

        // Counts pockets that have an entrance, so that two doors to one pocket do not hide a missing one.
        var doorsTo = NavigationManager.Instance?.Rooms
            .Where(kv => !kv.Key.StartsWith("verify_"))
            .SelectMany(kv => kv.Value.Hotspots)
            .Where(h => h is { Kind: HotspotKind.CrossToDream })
            .Select(h => h.PocketId)
            .ToHashSet() ?? new HashSet<string>();

        Row("pockets with an entrance on a Waking screen", pockets.Count(p => doorsTo.Contains(p.Id)), 14);
    }

    /// <summary>Reports optional fights that pay nothing.</summary>
    private static void OptionalFights(Dictionary<string, RoomData> rooms)
    {
        var unpaid = OptionalFightsPayingNothing(rooms, out var optional, out var boards);

        Note(optional < 0
                ? "no chapter 3 boss is placed, so there is no finale to measure 'optional' against"
                : unpaid.Count == 0
                    ? $"every optional fight pays something ({optional} optional, {boards} of them a board)"
                    : $"{optional} optional fights, {boards} carrying a board, but "
                      + $"{string.Join(", ", unpaid)} pays nothing but the person it frees",
            unpaid.Count > 0);
    }

    /// <summary>
    /// Optional fights on screens that pay nothing: no blight, station, pocket or harvest node. Shared with
    /// <see cref="SliceVerifier"/>.
    /// </summary>
    internal static List<string> OptionalFightsPayingNothing(
        Dictionary<string, RoomData> rooms, out int optional, out int boards)
    {
        optional = -1;
        boards = 0;

        var finale = rooms
            .Where(kv => kv.Value?.ChapterId == "ch3")
            .Where(kv => kv.Value.Entities.Any(p => p?.Entity is { CorruptionAura: > 0f }))
            .Select(kv => kv.Key)
            .OrderBy(id => id)
            .FirstOrDefault();

        if (finale == null) return new List<string>();

        var doors = rooms.ToDictionary(
            kv => kv.Key,
            kv => kv.Value.Hotspots
                .Where(h => h is { Kind: HotspotKind.Navigate } && !string.IsNullOrEmpty(h.TargetRoomId))
                .Select(h => h.TargetRoomId)
                .ToList());

        // Flag gates are ignored, because this asks whether the map forces the player through a screen.
        HashSet<string> ReachableWithout(string missing)
        {
            var seen = new HashSet<string> { GameConfig.StartingRoomId };
            var queue = new Queue<string>(seen);
            while (queue.Count > 0)
            {
                if (!doors.TryGetValue(queue.Dequeue(), out var exits)) continue;
                foreach (var next in exits)
                    if (next != missing && seen.Add(next)) queue.Enqueue(next);
            }
            return seen;
        }

        var peopled = rooms
            .Where(kv => kv.Value.Entities.Any(p => p?.Entity != null))
            .Select(kv => kv.Key)
            .OrderBy(id => id)
            .ToList();

        var optionalRooms = peopled
            .Where(id => id != finale && ReachableWithout(id).Contains(finale))
            .ToList();

        // What counts as payment.
        bool Pays(string id) => rooms[id].Hotspots.Any(h => h is
        {
            Kind: HotspotKind.Mend or HotspotKind.Station or HotspotKind.CrossToDream or HotspotKind.Harvest,
        });

        optional = optionalRooms.Count;
        boards = optionalRooms.Count(id => rooms[id].Hotspots.Any(h =>
            h is { Kind: HotspotKind.Mend or HotspotKind.Station }));

        return optionalRooms.Where(id => !Pays(id)).ToList();
    }

    private static void Mending(Dictionary<string, RoomData> rooms)
    {
        var blights = rooms.Values.SelectMany(r => r.Hotspots)
            .Where(h => h is { Kind: HotspotKind.Mend }).ToList();

        // Counts every hotspot with a board, because the three major repairs hang theirs on a Station.
        var boards = rooms.Values.SelectMany(r => r.Hotspots)
            .Where(h => h?.MendPuzzle != null).ToList();

        Row("blights", blights.Count, 12);
        Row("jigsaws (12 blights + 3 major repairs)", boards.Count, 15);

        foreach (var (chapter, want) in new[] { ("ch1", 2), ("ch2", 4), ("ch3", 6) })
            Row($"— {chapter}", rooms.Where(kv => kv.Value.ChapterId == chapter)
                .SelectMany(kv => kv.Value.Hotspots)
                .Count(h => h is { Kind: HotspotKind.Mend }), want);
    }

    private static void Materials(Dictionary<string, RoomData> rooms)
    {
        var nodes = rooms.Values.SelectMany(r => r.Hotspots)
            .Where(h => h is { Kind: HotspotKind.Harvest }).ToList();

        // The two scarce materials. Both are finite.
        Row("Cairnstone spots (scarce, never refills)",
            nodes.Count(h => h.ItemId == "mat_cairnstone"), 6);
        Row("Graveflower yielded by mending (scarce, never refills)",
            rooms.Values.SelectMany(r => r.Hotspots)
                .Where(h => h is { Kind: HotspotKind.Mend })
                .Sum(h => h.ItemId == "herb_graveflower" ? h.ItemAmount : 0), 12);

        Row("Beast carcass harvests", nodes.Count(h => h.ItemId == "mat_tallow" &&
            h.RequiredFlag.StartsWith("defeated.")), 6);

        // Compares the Cairnstone on the map with the recipes that use it.
        var cairnDemand = InventoryCraftingManager.Instance?.Recipes.Values
            .Where(r => r != null)
            .Sum(r => r.Inputs.Count(i => i.ItemId == "mat_cairnstone")) ?? 0;
        Note($"{nodes.Count(h => h.ItemId == "mat_cairnstone")} Cairnstone in the world against "
            + $"{cairnDemand} recipe(s) that use it",
            false);
    }

    private static void Arsenal(Dictionary<string, RoomData> rooms)
    {
        var inv = InventoryCraftingManager.Instance;

        Row("items", FilesIn(GameConfig.ItemDataDir), 38);

        Row("recipes", FilesIn(GameConfig.RecipeDataDir), 20);

        // Only salves may restore Vitality.
        var consumables = inv?.Catalogue.Values
            .Where(i => i != null && i.Category != ItemCategory.Salve && i.VitalityRestore > 0f)
            .Select(i => i.Id).ToList() ?? new List<string>();
        Note(consumables.Count == 0
            ? $"nothing but a salve restores Vitality ({inv?.Catalogue.Count ?? 0} items checked)"
            : $"items that restore Vitality but are not salves: {string.Join(", ", consumables)}", consumables.Count > 0);

        // Recipes whose blueprint no pocket or room hands over yet.
        var pagesHandedOver = SliceVerifier.PagesTheWorldHandsOver(rooms);
        var unreachable = inv?.Recipes.Values
            .Where(r => r != null && r.NeedsBlueprint && !pagesHandedOver.Contains(r.RequiredBlueprintId))
            .Select(r => r.Id).OrderBy(id => id).ToList() ?? new List<string>();

        // Work still to do and not a contradiction, so it does not count as wrong.
        Note(unreachable.Count == 0
            ? $"every blueprint-gated recipe has an in-world source ({inv?.Recipes.Values.Count(r => r?.NeedsBlueprint == true) ?? 0} checked)"
            : $"blueprint-gated recipes with no in-world source: {unreachable.Count} "
              + $"({string.Join(", ", unreachable)}) — only the F6 debug key opens these", false);
    }

    // ---- What this report does not check ---------------------------------

    private static void Unfalsifiable()
    {
        // These need a person to judge them.
        Note("does every creature on the main path have a counter the player can make? "
            + "A judgement about level design; no field encodes 'critical path'", false);
        Note("are chapter 1's pockets flat? That depends on the 3D scenes", false);
        Note("is the finale winnable with only the materials on the main path? "
            + "Needs a solver over the whole graph, and the engine's optional route makes it a judgement", false);
        Note("nothing respawns and every fight happens once. "
            + "Covered by the encounters section of --verify-slice, because it cannot be counted here", false);
    }

    private static void AlreadyGated()
    {
        // Listed so that nothing looks unchecked.
        Note("one creature per screen, never the same type next door → `fights` section", false);
        Note("no screen is bare → `content` section", false);
        Note("every screen can be cleansed → `mending` section", false);
        Note("fights are 1v1 → `encounters` section", false);
        Note("fifteen mends, with no way to skip one → `mending` section", false);
    }

    // ---- Helpers ---------------------------------------------------------

    /// <summary>One line of the report.</summary>
    private static void Row(string label, int have, int want, bool approximate = false)
    {
        // Approximate rows may be off by one or two.
        const int Slack = 2;

        string status;
        if (have == want) status = "ok  ";
        else if (approximate && System.Math.Abs(have - want) <= Slack) status = "~   ";
        else if (have < want) { status = "todo"; _todo++; }

        // Only going over the target counts as wrong. Being under just means there is more to build.
        else { status = "!!  "; _wrong++; }

        GD.Print($"  {status} {label,-58} {have,3} / {want,-3}");
    }

    /// <summary>A statement instead of a count.</summary>
    private static void Note(string text, bool wrong)
    {
        if (wrong) _wrong++;
        GD.Print($"  {(wrong ? "!!  " : "--  ")} {text}");
    }

    private static void Header(string title)
    {
        GD.Print("");
        GD.Print($"== {title} ".PadRight(78, '='));
    }

    /// <summary>Count <c>.tres</c> files in a directory on disk, without asking any registry.</summary>
    private static int FilesIn(string dir, string prefix = "", bool excluding = false)
    {
        var count = 0;
        using var handle = DirAccess.Open(dir);
        if (handle == null) return 0;

        handle.ListDirBegin();
        for (var f = handle.GetNext(); f != ""; f = handle.GetNext())
        {
            if (handle.CurrentIsDir()) continue;
            if (!f.EndsWith(".tres") && !f.EndsWith(".tres.remap")) continue;
            if (prefix.Length > 0 && f.StartsWith(prefix) == excluding) continue;

            count++;
        }

        return count;
    }
}
