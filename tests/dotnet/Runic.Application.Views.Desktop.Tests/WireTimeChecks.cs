using System.Text.Json;
using TUnit.Core;

// The wire's times have hours 00 to 23 (values.dates-and-times.local-time-hour-24). This suite also runs on net11.0,
// whose TimeOnly and DateTime parsers read 24:00:00 as the next midnight (#1460).
internal sealed class WireTimeChecks
{
    [Test]
    public void HourTwentyFourIsNotATime()
    {
        Check(BridgeWire.ReadTimeOnly(Json("23:59:59.9999999")) == new TimeOnly(23, 59, 59).Add(TimeSpan.FromTicks(9_999_999)),
            "23:59:59.9999999 was not read as a time.");
        foreach (var (read, text) in new (Action<JsonElement> Read, string Text)[]
        {
            (value => BridgeWire.ReadTimeOnly(value), "24:00:00"),
            (value => BridgeWire.ReadTimeOnly(value), "24:00:00.0"),
            (value => BridgeWire.ReadDateTime(value), "2026-12-07T24:00:00"),
            (value => BridgeWire.ReadDateTimeOffset(value), "2026-12-07T24:00:00Z"),
        })
        {
            try
            {
                read(Json(text));
                throw new InvalidOperationException($"{text} was read on .NET {Environment.Version}.");
            }
            catch (FormatException) { }
        }
    }

    private static JsonElement Json(string text) => JsonElement.Parse(JsonSerializer.Serialize(text));

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
