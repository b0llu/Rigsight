namespace Rigsight.Core.Settings;

/// <summary>
/// The Close-ups page's shortcuts (issue #20): one starts and stops a close-up from anywhere, games included, and one
/// marks a moment while it records. Changed in Settings, Shortcuts; empty turns one off. Nothing else changes them, an
/// update included (see rigsight-settings-survive-updates).
/// </summary>
public sealed class CloseUpSettings
{
    public const string DefaultShortcut = "Ctrl+Shift+F10", DefaultMarkShortcut = "Ctrl+Shift+F9";

    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? Unknown { get; set; }

    /// <summary>Starts a close-up, and stops it while one records.</summary>
    public string? Shortcut { get; set; } = DefaultShortcut;

    /// <summary>Marks a moment while a close-up records (it does nothing otherwise).</summary>
    public string? MarkShortcut { get; set; } = DefaultMarkShortcut;
}
