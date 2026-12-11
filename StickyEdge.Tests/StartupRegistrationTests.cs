using System.IO;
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

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void RefreshKeepsAValidRegistrationWhenRunningAnotherCopy(bool quoted)
        {
            string path = Path.GetTempFileName();
            try
            {
                Assert.Null(StartupRegistration.UpdatedCommand(quoted ? $"\"{path}\"" : path, @"C:\Downloads\StickyEdge.exe"));
            }
            finally { File.Delete(path); }
        }

        [Theory]
        [InlineData(null, true)]
        [InlineData(0x02, true)]
        [InlineData(0x03, false)]
        [InlineData(0x07, false)]
        [InlineData(0x06, true)]
        public void ApprovalUsesTheFirstByteOfTheRunApproval(int? firstByte, bool enabled)
        {
            byte[]? approval = firstByte == null ? null : [(byte)firstByte.Value, 0, 0];
            Assert.Equal(enabled, StartupRegistration.IsEnabled("StickyEdge.exe", approval));
            Assert.False(StartupRegistration.IsEnabled(null, approval));
        }
    }
}
