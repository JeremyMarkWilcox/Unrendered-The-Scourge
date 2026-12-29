namespace Unrendered.Core;

/// <summary>
/// Every world-flag name the game uses, built in one place so that a typo cannot leave a gate shut
/// unnoticed. Names follow <c>domain.subject.state</c>.
/// </summary>
public static class Flags
{
    // ---- World ------------------------------------------------------------

    /// <summary>
    /// A material node already taken, so it cannot be farmed twice. Must match
    /// <c>HotspotData.ResolvedHarvestedFlag</c>.
    /// </summary>
    public static string Harvested(string hotspotId) => $"harvested.{hotspotId}";

    /// <summary>A story milestone.</summary>
    public static string Milestone(string id) => $"milestone.{id}";

    /// <summary>
    /// A camp the player has stood in, which makes it a return-to-camp destination. Set by
    /// <c>CampManager</c> on arrival.
    /// </summary>
    public static string CampFound(string roomId) => $"camp.{roomId}.found";

    /// <summary>Re-arms a chapter's material nodes once that chapter's boss is defeated.</summary>
    public static string MaterialRefill(string chapterId) => $"milestone.{chapterId}.material_refill";

    // ---- Progress ---------------------------------------------------------

    /// <summary>A Dream pocket entered and finished, whatever it granted.</summary>
    public static string PocketCleared(string pocketId) => $"pocket.{pocketId}.cleared";

    /// <summary>One of the three knots behind the Snarl, cut.</summary>
    public static string KnotCut(string pocketId) => $"knot.{pocketId}.cut";

    /// <summary>A blight mended, which pays its one Graveflower.</summary>
    public static string Mended(string blightId) => $"blight.{blightId}.mended";

    /// <summary>
    /// A screen with nothing left to fight or mend. Switches the room to
    /// <c>RoomData.WakingBackgroundPurified</c>.
    /// </summary>
    public static string Cleansed(string roomId) => $"screen.{roomId}.cleansed";

    /// <summary>A person freed by winning their fight. 24 of the 30 regular fights set one.</summary>
    public static string Freed(string instanceId) => $"freed.{instanceId}";

    /// <summary>A creature put down that frees nobody: the six Beast sightings and the bosses.</summary>
    public static string Defeated(string instanceId) => $"defeated.{instanceId}";

    /// <summary>A recipe known, or a tool crafted. Tool-gated doors check this.</summary>
    public static string Learned(string recipeId) => $"learned.{recipeId}";

    /// <summary>One of his wife's four scattered notes, read.</summary>
    public static string NoteRead(string noteId) => $"note.{noteId}.read";

    /// <summary>
    /// A Dream verb learned by pulling the anchor in a boss pocket. <see cref="DreamVerb.Suppress"/> is
    /// known from the start, so it has no flag.
    /// </summary>
    public static string VerbLearned(DreamVerb verb) => $"verb.{verb}.learned";
}
