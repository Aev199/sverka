using SectionApp;
using Xunit;

public class StartupMarkerTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(@"C:\share\marker.txt")]
    [InlineData(@"\\server\share")]
    [InlineData(@"\\server\share\")]
    [InlineData(@"\\server\share\..\marker.txt")]
    [InlineData(@"\\server\share\.\marker.txt")]
    [InlineData(@"\\?\UNC\server\share\marker.txt")]
    [InlineData(@"\\.\server\share\marker.txt")]
    public void InvalidMarkerNeverTouchesFileSystem(string? marker)
    {
        Assert.False(Program.CanStart(marker, true, _ => throw new InvalidOperationException()));
    }

    [Fact]
    public void NonWindowsNeverTouchesFileSystem()
    {
        Assert.False(Program.CanStart(@"\\server\share\marker.txt", false,
            _ => throw new InvalidOperationException()));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ValidUncMarkerRequiresFileToExist(bool exists)
    {
        const string marker = @"\\server\share\folder\marker.txt";
        int calls = 0;
        Assert.Equal(exists, Program.CanStart(marker, true, path =>
        {
            Assert.Equal(marker, path);
            calls++;
            return exists;
        }));
        Assert.Equal(1, calls);
    }

    [Fact]
    public void ActualGuardRejectsMissingMarker()
    {
        Assert.False(Program.CanStart(null));
    }
}
