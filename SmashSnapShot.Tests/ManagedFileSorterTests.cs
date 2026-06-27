using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.ViewModels;

namespace SmashSnapShot.Tests;

public class ManagedFileSorterTests
{
    private static ManagedFileViewModel Make(string name, long size, double durationSec, DateTime modified, string kind = "cut")
    {
        var vm = new ManagedFileViewModel(new ManagedFileEntry { Path = $@"C:\out\{name}", Kind = kind })
        {
            SizeBytes = size,
            DurationSeconds = durationSec,
            LastWriteTime = modified,
        };
        return vm;
    }

    private static List<ManagedFileViewModel> Sample() =>
    [
        Make("a.mp4", 100, 10, new DateTime(2026, 1, 1)),
        Make("b.mp4", 50, 30, new DateTime(2026, 2, 1)),
        Make("c.mp4", 200, 5, new DateTime(2026, 1, 15)),
    ];

    [Fact]
    public void Sort_by_size_ascending_and_descending()
    {
        var asc = ManagedFileSorter.Sort(Sample(), ManagedFileColumn.Size, ascending: true);
        Assert.Equal(["b.mp4", "a.mp4", "c.mp4"], asc.Select(v => v.FileName));

        var desc = ManagedFileSorter.Sort(Sample(), ManagedFileColumn.Size, ascending: false);
        Assert.Equal(["c.mp4", "a.mp4", "b.mp4"], desc.Select(v => v.FileName));
    }

    [Fact]
    public void Sort_by_name_ascending()
    {
        var asc = ManagedFileSorter.Sort(Sample(), ManagedFileColumn.Name, ascending: true);
        Assert.Equal(["a.mp4", "b.mp4", "c.mp4"], asc.Select(v => v.FileName));
    }

    [Fact]
    public void Sort_by_duration_ascending()
    {
        var asc = ManagedFileSorter.Sort(Sample(), ManagedFileColumn.Duration, ascending: true);
        Assert.Equal(["c.mp4", "a.mp4", "b.mp4"], asc.Select(v => v.FileName));
    }

    [Fact]
    public void Sort_by_modified_descending()
    {
        var desc = ManagedFileSorter.Sort(Sample(), ManagedFileColumn.Modified, ascending: false);
        Assert.Equal(["b.mp4", "c.mp4", "a.mp4"], desc.Select(v => v.FileName));
    }
}
