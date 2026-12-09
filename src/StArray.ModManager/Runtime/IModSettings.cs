namespace StArray.ModManager.Runtime;

/// <summary>Optional settings panel for a Mod.</summary>
public interface IModSettings
{
    /// <summary>Emit settings widgets in the host's active ImGui window and frame.</summary>
    /// <remarks>Balance ImGui scopes and leave host lifecycle and settings I/O to the caller.</remarks>
    void OnGui();
}

/// <summary>Optional persistence for settings edited through <see cref="IModSettings"/>.</summary>
public interface IPersistentModSettings : IModSettings
{
    /// <summary>Read settings before OnLoad. The host owns the stream.</summary>
    void LoadSettings(Stream input);

    /// <summary>Write settings when the user requests a save. The host owns the stream.</summary>
    void SaveSettings(Stream output);
}
