using System.Linq;
using Godot;

namespace Unrendered.Core;

/// <summary>
/// First scene loaded. Reads the command-line switches, then hands over to Main. A main menu or save picker
/// would go here.
/// </summary>
public partial class Boot : Node
{
    private const string MainScene = "res://scenes/Main.tscn";

    /// <summary>Set from the command line; Main runs the automated slice pass and exits.</summary>
    public static bool VerifySlice { get; private set; }

    /// <summary>Set from the command line; Main walks the slice capturing frames, then exits.</summary>
    public static bool CaptureShots { get; private set; }

    /// <summary>
    /// Set from the command line; Main prints the content report and exits. It always exits 0, because it
    /// is a report and not a test.
    /// </summary>
    public static bool VerifyContent { get; private set; }

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();

        // godot --headless --path . -- --verify-slice
        VerifySlice = args.Contains("--verify-slice");

        // godot --path . -- --shots   (needs a real window; headless renders nothing)
        CaptureShots = args.Contains("--shots");

        // godot --headless --path . -- --verify-content
        VerifyContent = args.Contains("--verify-content");

        CallDeferred(nameof(EnterMain));
    }

    private void EnterMain()
    {
        var error = GetTree().ChangeSceneToFile(MainScene);
        if (error != Error.Ok)
            GD.PushError($"[Boot] Could not load {MainScene}: {error}");
    }
}
