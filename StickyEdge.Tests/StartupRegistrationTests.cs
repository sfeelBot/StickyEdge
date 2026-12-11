using Xunit;

namespace StickyEdge.Tests
{
    public sealed class StartupRegistrationTests
    {
        [Theory]
        [InlineData(null, null)]
        [InlineData("\"C:\\Sticky Edge\\StickyEdge.exe\"", null)]
        [InlineData("C:\\Sticky Edge\\StickyEdge.exe", "\"C:\\Sticky Edge\\StickyEdge.exe\"")]
        [InlineData("\"C:\\old\\StickyEdge.exe\"", "\"C:\\Sticky Edge\\StickyEdge.exe\"")]
        public void RefreshOnlyRewritesAnExistingRegistrationThatDiffers(string? registeredValue, string? expected)
        {
            Assert.Equal(expected, StartupRegistration.UpdatedCommand(registeredValue, @"C:\Sticky Edge\StickyEdge.exe"));
        }
    }
}
