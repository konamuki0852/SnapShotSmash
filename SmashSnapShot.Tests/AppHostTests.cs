using System.IO;
using Microsoft.Data.Sqlite;
using SmashSnapShot.Wpf.Data;
using SmashSnapShot.Wpf.Jobs;
using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Tests;

/// <summary>起動処理（PRC-21）の検証: DB の準備・v1.x 取り込みの投入・保存ルートの判定と設定（TC-21c）。</summary>
public sealed class AppHostTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "SmashSnapShotTests", Guid.NewGuid().ToString("N"));
    private int _saves;

    public AppHostTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        TestFolders.Delete(_dir);
    }

    private string DbPath => Path.Combine(_dir, "library.db");

    private AppHost Start(AppSettings settings) => AppHost.Start(settings, () => _saves++, DbPath, uiContext: null);

    // v2.0 で保存済みの設定（検出プロファイルが決まっている）
    private static AppSettings V2Settings() => new() { DetectionProfileToken = DetectionProfiles.ToToken(DetectionProfile.Standard) };

    [Fact]
    public void Start_creates_library_db()
    {
        using var host = Start(V2Settings());

        Assert.NotNull(host.Db);
        Assert.Null(host.DbError);
        Assert.NotNull(host.Matches);
        Assert.True(File.Exists(DbPath));
        Assert.Equal(0, _saves);
    }

    [Fact]
    public void Start_persists_profile_decided_from_v1_settings()
    {
        var settings = new AppSettings { DetectionProfileToken = null, SilenceThresholdDb = -60 };

        using var host = Start(settings);

        Assert.Equal(DetectionProfiles.ToToken(DetectionProfile.Custom), settings.DetectionProfileToken);
        Assert.Equal(1, _saves);
    }

    [Fact]
    public void Start_keeps_running_when_db_cannot_be_opened()
    {
        File.WriteAllText(DbPath, "これは SQLite のファイルではない");

        using var host = Start(V2Settings());

        Assert.Null(host.Db);
        Assert.Null(host.Matches);
        Assert.NotNull(host.DbError);
        Assert.Null(host.StartV1ImportIfNeeded());
    }

    [Fact]
    public async Task StartV1ImportIfNeeded_imports_once_per_db()
    {
        var settings = V2Settings();
        settings.ManagedFiles = [Cut("rec_001_12345678_W.mp4"), Cut("rec_002.mp4")];
        using var host = Start(settings);

        var job = host.StartV1ImportIfNeeded();
        Assert.NotNull(job);
        await WaitFinishedAsync(host, job);

        Assert.Equal(JobState.Completed, job.State);
        Assert.Equal(2, Assert.IsType<V1ImportSummary>(job.Result).Matches);
        Assert.Null(host.StartV1ImportIfNeeded());

        host.Dispose();
        SqliteConnection.ClearAllPools();
        using var restarted = Start(settings);
        Assert.Null(restarted.StartV1ImportIfNeeded());
    }

    [Fact]
    public async Task StartRebuild_sets_an_unreadable_db_aside_and_makes_a_new_one()
    {
        File.WriteAllText(DbPath, "これは SQLite のファイルではない");
        var settings = V2Settings();
        settings.SaveRoot = _dir;
        var cut = Path.Combine(_dir, SavePathRule.CutFolderName, "2026", "10", "10");
        Directory.CreateDirectory(cut);
        File.WriteAllText(Path.Combine(cut, "2026-10-10 17-17-41_001_16358470_W.mp4"), "");
        using var host = Start(settings);

        var job = host.StartRebuild();
        Assert.NotNull(job);
        await WaitFinishedAsync(host, job);

        Assert.Equal(JobState.Completed, job.State);
        Assert.Equal(1, Assert.IsType<V1ImportSummary>(job.Result).Matches);
        Assert.Single(Directory.GetFiles(_dir, "library.db.broken-*"));
        SqliteConnection.ClearAllPools();
        using var restarted = Start(settings);
        Assert.Equal(1, restarted.Matches!.Count());
    }

    [Fact]
    public void StartV1ImportIfNeeded_does_nothing_without_v1_entries()
    {
        using var host = Start(V2Settings());

        Assert.Null(host.StartV1ImportIfNeeded());
    }

    [Fact]
    public void NeedsSaveRoot_until_an_existing_folder_is_set()
    {
        var settings = V2Settings();
        using var host = Start(settings);
        Assert.True(host.NeedsSaveRoot);

        settings.SaveRoot = Path.Combine(_dir, "見つからない");
        Assert.True(host.NeedsSaveRoot);

        var root = Path.Combine(_dir, "保存先");
        host.SetSaveRoot(root);

        Assert.False(host.NeedsSaveRoot);
        Assert.Equal(root, settings.SaveRoot);
        Assert.True(Directory.Exists(root));
        Assert.Empty(Directory.GetFiles(root));
        Assert.Equal(1, _saves);
    }

    [Fact]
    public void SetSaveRoot_rejects_unwritable_folder()
    {
        var settings = V2Settings();
        using var host = Start(settings);
        var file = Path.Combine(_dir, "ファイル");
        File.WriteAllText(file, "");

        Assert.Throws<SaveRootUnavailableException>(() => host.SetSaveRoot(Path.Combine(file, "下")));
        Assert.Null(settings.SaveRoot);
        Assert.Equal(0, _saves);
    }

    private ManagedFileEntry Cut(string name)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, "");
        return new ManagedFileEntry { Path = path, Kind = ManagedFileKinds.Cut };
    }

    private static async Task WaitFinishedAsync(AppHost host, Job job)
    {
        var finished = new TaskCompletionSource();
        host.Jobs.JobFinished += (_, j) =>
        {
            if (j == job)
            {
                finished.TrySetResult();
            }
        };
        if (job.IsFinished)
        {
            return;
        }

        await finished.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }
}
