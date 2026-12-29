using System.Text.RegularExpressions;
using JimmCL.Desktop.Game;

namespace JimmCL.Desktop.Social;

// UI-thread only. A launch has its own identity even when two processes use the
// same profile. The newest live process wins, irrespective of exit order.
internal sealed partial class GamePresence
{
    readonly List<(LaunchRun Run, string Label)> games = [];
    internal int Count => games.Count;
    internal LaunchRun? CurrentRun => games.Count == 0 ? null : games[^1].Run;
    internal string Current => games.Count == 0 ? "" : games[^1].Label;

    internal bool Started(LaunchRun run)
    {
        var previous = Current;
        var (version, loader) = run.StartedGame;
        games.Add((run,Label(version,loader)));
        return previous != Current;
    }

    internal bool Exited(LaunchRun run)
    {
        var previous = Current;
        games.RemoveAll(game => game.Run == run);
        return previous != Current;
    }

    internal static string Label(string version,string loader)
    {
        string label = $"{(loader.Length == 0 ? "Minecraft" : loader)} {version}";
        return IsValid(label) ? label : "Minecraft";
    }

    // Describe can fall back to an instance ID. Never extract partial matches
    // from a custom name, or pass through arbitrary text from a peer.
    internal static bool IsValid(string? label) =>
        label is "" or "Minecraft" || label is { Length: <= 48 } && GameLabel().IsMatch(label);

    [GeneratedRegex(@"\A(?:Minecraft|Fabric|Quilt|Forge|NeoForge|LiteLoader|OptiFine) " +
        @"(?:(?:1\.[0-9]{1,2}|[2-9][0-9]\.[1-9])(?:\.[0-9]{1,2})?(?:-(?:pre-?|rc-?|snapshot-)[0-9]{1,2})?|[0-9]{2}w[0-9]{2}[a-z])\z")]
    private static partial Regex GameLabel();
}
