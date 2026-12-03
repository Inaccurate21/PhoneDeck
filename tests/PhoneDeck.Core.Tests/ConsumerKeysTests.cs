using PhoneDeck.Core;
using Xunit;

namespace PhoneDeck.Core.Tests;

public sealed class ConsumerKeysTests
{
    private const int MediaNextTrack = 0xB0;
    private const int MediaPlayPause = 0xB3;
    private const int VolumeUp = 0xAF;

    [Theory]
    [InlineData(0xAD, 0x00E2)]
    [InlineData(0xAE, 0x00EA)]
    [InlineData(0xAF, 0x00E9)]
    [InlineData(0xB0, 0x00B5)]
    [InlineData(0xB1, 0x00B6)]
    [InlineData(0xB2, 0x00B7)]
    [InlineData(0xB3, 0x00CD)]
    public void Media_and_volume_keys_map_to_consumer_usages(int virtualKey, int expected)
    {
        Assert.True(ConsumerKeyMap.TryGetUsage(virtualKey, out var usage));
        Assert.Equal((ushort)expected, usage);
    }

    [Theory]
    [InlineData(0x41)]
    [InlineData(0x78)] // F9
    public void Ordinary_keys_are_not_consumer_keys(int virtualKey) =>
        Assert.False(ConsumerKeyMap.TryGetUsage(virtualKey, out _));

    [Fact]
    public void Consumer_report_is_one_little_endian_usage()
    {
        Assert.Equal(new byte[] { 0xCD, 0x00 }, HidReports.Consumer(0x00CD));
        Assert.Equal(HidReports.ConsumerReportLength, HidReports.Consumer(0).Length);
    }

    [Fact]
    public void Report_map_declares_the_consumer_report_id_on_the_consumer_page()
    {
        var map = HidDescriptors.ReportMapValue;
        var id = IndexOfPair(map, 0x85, HidDescriptors.ConsumerReportId);
        Assert.True(id >= 0, "consumer report ID missing");
        Assert.True(IndexOfPair(map, 0x05, 0x0C) is >= 0 and var page && page < id, "consumer page missing");
    }

    [Fact]
    public void Media_key_sends_press_then_release_and_never_a_keyboard_report()
    {
        using var capture = new InputCapture();
        var consumer = new List<ushort>();
        var keyboard = 0;
        capture.ConsumerReport += consumer.Add;
        capture.KeyboardReport += (_, _) => keyboard++;

        Assert.True(capture.HandleKeyboardEvent(MediaNextTrack, true));
        Assert.True(capture.HandleKeyboardEvent(MediaNextTrack, true)); // auto-repeat
        Assert.True(capture.HandleKeyboardEvent(MediaNextTrack, false));

        Assert.Equal(new ushort[] { 0x00B5, 0 }, consumer);
        Assert.Equal(0, keyboard);
    }

    [Fact]
    public void Media_keys_stay_on_this_pc_in_pass_through()
    {
        using var capture = new InputCapture();
        var consumer = 0;
        capture.ConsumerReport += _ => consumer++;
        capture.SetPassThrough(true);

        Assert.False(capture.HandleKeyboardEvent(VolumeUp, true));
        Assert.False(capture.HandleKeyboardEvent(VolumeUp, false));
        Assert.Equal(0, consumer);
    }

    [Fact]
    public void A_held_media_key_is_released_when_input_returns_to_this_pc()
    {
        using var capture = new InputCapture();
        var consumer = new List<ushort>();
        capture.ConsumerReport += consumer.Add;

        capture.HandleKeyboardEvent(MediaPlayPause, true);
        // Ctrl+Alt+Q, the default way back, while play/pause is still down.
        capture.HandleKeyboardEvent(0xA2, true);
        capture.HandleKeyboardEvent(0xA4, true);
        capture.HandleKeyboardEvent(0x51, true);

        Assert.Equal(new ushort[] { 0x00CD, 0 }, consumer);
    }

    private static int IndexOfPair(byte[] data, byte first, byte second)
    {
        for (var i = 0; i < data.Length - 1; i++)
            if (data[i] == first && data[i + 1] == second) return i;
        return -1;
    }
}
