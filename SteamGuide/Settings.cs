using System.Text.Json;

namespace SteamGuide;

[Flags]
internal enum Mods : uint
{
    None = 0, Alt = 1, Ctrl = 2, Shift = 4, Win = 8
}

internal sealed record KeyChord(Mods Modifiers, ushort Key)
{
    public static readonly KeyChord DefaultHotkey = new(Mods.Ctrl | Mods.Alt, 0x7A);
    public static readonly KeyChord BigPictureMenu = new(Mods.Ctrl, 0x31);
    public static readonly KeyChord DefaultOverlay = new(Mods.Shift, 0x09);

    public string Label => string.Join(" + ", new[]
    {
        Modifiers.HasFlag(Mods.Ctrl) ? "Ctrl" : null,
        Modifiers.HasFlag(Mods.Alt) ? "Alt" : null,
        Modifiers.HasFlag(Mods.Shift) ? "Shift" : null,
        Modifiers.HasFlag(Mods.Win) ? "Win" : null,
        Native.KeyName(Key)
    }.OfType<string>());

    public bool IsValid(bool isHotkey) => Key is > 0 and < 0x100 &&
        ((uint)Modifiers & ~15u) == 0 &&
        Key is not (0x10 or 0x11 or 0x12 or 0x5B or 0x5C or >= 0xA0 and <= 0xA5 or >= 0xC3 and <= 0xDA) &&
        (!isHotkey || (Modifiers != Mods.None && this != BigPictureMenu));
}

internal sealed record PadChord(string Profile, string[] Buttons)
{
    public bool IsValid => !string.IsNullOrWhiteSpace(Profile) &&
        Buttons is { Length: >= 2 and <= 16 } && Buttons.All(b => !string.IsNullOrWhiteSpace(b)) &&
        Buttons.Distinct().Count() == Buttons.Length;
    public string Label => string.Join(" + ", Buttons);
}

internal sealed record Settings
{
    public bool Enabled { get; init; } = true;
    public bool RequireHold { get; init; }
    public KeyChord? Keyboard { get; init; } = KeyChord.DefaultHotkey;
    public PadChord? Controller { get; init; }
    public bool UseGuide { get; init; }
    public KeyChord Overlay { get; init; } = KeyChord.DefaultOverlay;

    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SteamGuide", "settings.json");

    public static Settings Load(out bool recovered)
    {
        recovered = false;
        try
        {
            if (!File.Exists(FilePath)) return new();
            var saved = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath));
            if (saved == null || saved.Overlay is null || !saved.Overlay.IsValid(false) ||
                (saved.Keyboard != null && (!saved.Keyboard.IsValid(true) || saved.Keyboard == saved.Overlay)) ||
                (saved.Controller != null && !saved.Controller.IsValid))
                throw new JsonException();
            return saved;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            recovered = true;
            return new();
        }
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var temporary = FilePath + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temporary, FilePath, overwrite: true);
    }
}
