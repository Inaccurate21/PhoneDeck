namespace PhoneDeck.Core;

/// <summary>
/// Media and volume keys. Windows reports them to the keyboard hook as virtual keys, but a HID
/// keyboard carries them on the Consumer page, which hosts such as Android act on directly.
/// </summary>
public static class ConsumerKeyMap
{
    public static bool TryGetUsage(int virtualKey, out ushort usage)
    {
        usage = virtualKey switch
        {
            0xAD => 0x00E2, // VK_VOLUME_MUTE      -> Mute
            0xAE => 0x00EA, // VK_VOLUME_DOWN      -> Volume Decrement
            0xAF => 0x00E9, // VK_VOLUME_UP        -> Volume Increment
            0xB0 => 0x00B5, // VK_MEDIA_NEXT_TRACK -> Scan Next Track
            0xB1 => 0x00B6, // VK_MEDIA_PREV_TRACK -> Scan Previous Track
            0xB2 => 0x00B7, // VK_MEDIA_STOP       -> Stop
            0xB3 => 0x00CD, // VK_MEDIA_PLAY_PAUSE -> Play/Pause
            _ => 0
        };
        return usage != 0;
    }
}
