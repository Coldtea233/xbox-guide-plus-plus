namespace SteamGuide;

internal sealed class ControllerInput
{
    internal sealed record Reading(string Id, string Profile, string Name, string[] Buttons);

    private readonly NativeControllers native = new();

    public IReadOnlyList<Reading> Poll(bool readButtons) => native.Poll(readButtons);
}
