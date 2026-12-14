using RemoteBuddy.G9N9N.Core.Protocols;

namespace RemoteBuddy.G9N9N.Core.Tests;

public sealed class G9N9NDefaultMappingsTests
{
    [Theory]
    [InlineData("Power", "Backspace")]
    [InlineData("InputSource", "Media Play/Pause")]
    [InlineData("Home", "Win+Tab")]
    [InlineData("Back", "Escape")]
    [InlineData("YouTube", "Ctrl+R")]
    [InlineData("Netflix", "Ctrl+W")]
    public void ResolvesDocumentedSinglePressMappings(string button, string expected)
    {
        Assert.Equal(expected, G9N9NDefaultMappings.Resolve(button)?.DisplayName);
    }

    [Fact]
    public void RepeatSetContainsOnlyDocumentedLongHoldButtons()
    {
        Assert.Equal(8, G9N9NDefaultMappings.RepeatOnHold.Count);
        Assert.Contains("Select", G9N9NDefaultMappings.RepeatOnHold);
        Assert.DoesNotContain("Home", G9N9NDefaultMappings.RepeatOnHold);
    }
}
