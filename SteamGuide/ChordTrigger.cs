namespace SteamGuide;

internal struct ChordTrigger
{
    private bool armed;
    private long? pressedAt;

    public bool Update(bool pressed, bool released, long now, int delayMs)
    {
        if (!pressed)
        {
            pressedAt = null;
            if (released) armed = true;
            return false;
        }

        if (!armed) return false;
        pressedAt ??= now;
        if (now - pressedAt.Value < delayMs) return false;

        armed = false;
        return true;
    }
}
