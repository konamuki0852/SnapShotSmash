using SmashSnapShot.Wpf.Models;

namespace SmashSnapShot.Tests;

public class ManagedFileRegistryTests
{
    [Fact]
    public void Upsert_adds_new_entry()
    {
        var list = new List<ManagedFileEntry>();

        ManagedFileRegistry.Upsert(list, @"C:\out\a.mp4", ManagedFileKinds.Cut);

        Assert.Single(list);
        Assert.Equal(@"C:\out\a.mp4", list[0].Path);
        Assert.Equal(ManagedFileKinds.Cut, list[0].Kind);
        Assert.False(list[0].Uploaded);
    }

    [Fact]
    public void Upsert_same_path_does_not_duplicate_and_updates_kind()
    {
        var list = new List<ManagedFileEntry>();
        ManagedFileRegistry.Upsert(list, @"C:\out\a.mp4", ManagedFileKinds.Cut);

        ManagedFileRegistry.Upsert(list, @"c:\OUT\A.MP4", ManagedFileKinds.Short); // 大文字小文字違い＝同一

        Assert.Single(list);
        Assert.Equal(ManagedFileKinds.Short, list[0].Kind);
    }

    [Fact]
    public void Upsert_keeps_uploaded_flag_on_reregister()
    {
        var list = new List<ManagedFileEntry> { new() { Path = @"C:\s\v.mp4", Kind = ManagedFileKinds.Short, Uploaded = true } };

        ManagedFileRegistry.Upsert(list, @"C:\s\v.mp4", ManagedFileKinds.Short);

        Assert.Single(list);
        Assert.True(list[0].Uploaded);
    }

    [Fact]
    public void Upsert_ignores_blank_path()
    {
        var list = new List<ManagedFileEntry>();

        ManagedFileRegistry.Upsert(list, "", ManagedFileKinds.Cut);
        ManagedFileRegistry.Upsert(list, "   ", ManagedFileKinds.Cut);

        Assert.Empty(list);
    }
}
