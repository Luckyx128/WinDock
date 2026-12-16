using Xunit;
using WinDock.Services;

namespace WinDock.Tests;

public class FpsTests
{
    [Fact]
    public void Steady_frame_times_give_their_rate()
    {
        var frames = Enumerable.Repeat(1000.0 / 144, 500).ToList();
        Assert.Equal(144, FpsService.Average(frames)!.Value, 0);
    }

    [Fact]
    public void Only_the_newest_second_counts()
    {
        var frames = Enumerable.Repeat(1000.0 / 30, 100).Concat(Enumerable.Repeat(1000.0 / 60, 120)).ToList();
        Assert.Equal(60, FpsService.Average(frames)!.Value, 0);
    }

    [Fact]
    public void No_frames_means_no_rate() => Assert.Null(FpsService.Average(new List<double>()));
}
