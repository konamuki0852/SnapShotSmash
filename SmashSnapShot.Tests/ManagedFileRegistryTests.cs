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

    // TC-13c: GSP リネームで Path が変わり、フラグ（Uploaded/Shorted）は維持され Gsp が設定される
    [Fact]
    public void Rename_updates_path_and_gsp_keeping_flags()
    {
        var list = new List<ManagedFileEntry>
        {
            new() { Path = @"C:\out\a.mp4", Kind = ManagedFileKinds.Cut, Uploaded = true, Shorted = true },
        };

        ManagedFileRegistry.Rename(list, @"c:\OUT\A.MP4", @"C:\out\a_GSP8980527.mp4", 8_980_527);

        Assert.Single(list);
        Assert.Equal(@"C:\out\a_GSP8980527.mp4", list[0].Path);
        Assert.True(list[0].Uploaded);
        Assert.True(list[0].Shorted);
        Assert.Equal(8_980_527, list[0].Gsp);
    }

    [Fact]
    public void Rename_adds_entry_when_old_path_not_registered()
    {
        var list = new List<ManagedFileEntry>();

        ManagedFileRegistry.Rename(list, @"C:\out\a.mp4", @"C:\out\a_GSP123.mp4", 1_234_567);

        Assert.Single(list);
        Assert.Equal(@"C:\out\a_GSP123.mp4", list[0].Path);
        Assert.Equal(ManagedFileKinds.Cut, list[0].Kind);
        Assert.Equal(1_234_567, list[0].Gsp);
    }

    [Fact]
    public void Rename_keeps_existing_gsp_when_null()
    {
        var list = new List<ManagedFileEntry>
        {
            new() { Path = @"C:\out\a.mp4", Kind = ManagedFileKinds.Cut, Gsp = 7_654_321 },
        };

        ManagedFileRegistry.Rename(list, @"C:\out\a.mp4", @"C:\out\b.mp4", null);

        Assert.Equal(@"C:\out\b.mp4", list[0].Path);
        Assert.Equal(7_654_321, list[0].Gsp);
    }
}
