using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.Services;
using SmashSnapShot.Wpf.Views;

namespace SmashSnapShot.Wpf.ViewModels;

/// <summary>サムネイル表示サイズ（大中小）。</summary>
public enum ThumbnailSize
{
    Small,
    Medium,
    Large,
}

/// <summary>
/// ファイル管理画面（SCR-08）の ViewModel。作成ファイル登録（ENT-06）を読み、1 行 1 ファイルで一覧する。
/// 更新日・サイズは即時、動画時間・サムネはバックグラウンドで埋める。列ソートとサムネサイズ切替に対応。
/// </summary>
public partial class FileManagerViewModel : ObservableObject
{
    private readonly VideoCutterService _cutter = new();
    private readonly string _kind;
    private ManagedFileColumn _sortColumn = ManagedFileColumn.Modified;
    private bool _sortAscending;

    /// <param name="kind">表示する種別（<see cref="ManagedFileKinds.Cut"/> / <see cref="ManagedFileKinds.Short"/>）。</param>
    public FileManagerViewModel(string kind) => _kind = kind;

    /// <summary>画面タイトル（種別ごと）。</summary>
    public string Title => _kind == ManagedFileKinds.Short ? "ショート化動画" : "カット動画";

    /// <summary>この一覧がショート（アップロード済み列を出す）か。</summary>
    public bool IsShortList => _kind == ManagedFileKinds.Short;

    /// <summary>一覧（1 行＝1 ファイル）。</summary>
    public ObservableCollection<ManagedFileViewModel> Files { get; } = [];

    [ObservableProperty]
    private bool isEmpty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ThumbPixels))]
    private ThumbnailSize thumbnailSize = ThumbnailSize.Medium;

    /// <summary>サムネの表示ピクセル（大中小）。行高もこれに連動させる。</summary>
    public double ThumbPixels => ThumbnailSize switch
    {
        ThumbnailSize.Small => 48,
        ThumbnailSize.Large => 160,
        _ => 96,
    };

    /// <summary>一覧を読み込む。実体のある登録だけを対象にし、メタは順次埋める。</summary>
    public async Task LoadAsync()
    {
        Files.Clear();

        var loaded = new List<ManagedFileViewModel>();
        foreach (var entry in AppSettings.Instance.ManagedFiles.Where(e => e.Kind == _kind))
        {
            if (!File.Exists(entry.Path))
            {
                continue;
            }

            var vm = new ManagedFileViewModel(entry) { UploadedChanged = OnUploadedChanged };
            try
            {
                var info = new FileInfo(entry.Path);
                vm.SizeBytes = info.Length;
                vm.LastWriteTime = info.LastWriteTime;
            }
            catch
            {
                // 取得失敗は空表示のまま
            }

            loaded.Add(vm);
        }

        foreach (var vm in ManagedFileSorter.Sort(loaded, _sortColumn, _sortAscending))
        {
            Files.Add(vm);
        }

        IsEmpty = Files.Count == 0;

        // 動画時間・サムネは UI を塞がないよう別スレッドで（スカラープロパティ更新は WPF が UI へ反映）
        var targets = Files.ToList();
        await Task.Run(() => PopulateMetaAsync(targets));
    }

    private async Task PopulateMetaAsync(IReadOnlyList<ManagedFileViewModel> items)
    {
        var thumbDir = AppPaths.EnsureFileManagerThumbDir();
        foreach (var vm in items)
        {
            try
            {
                var duration = await _cutter.GetDurationAsync(vm.FilePath);
                if (duration > 0)
                {
                    vm.DurationSeconds = duration;
                }

                var ticks = File.GetLastWriteTimeUtc(vm.FilePath).Ticks;
                var thumb = Path.Combine(thumbDir, $"{StableKey(vm.FilePath, ticks)}.jpg");
                if (!File.Exists(thumb))
                {
                    var at = duration > 3 ? 3 : duration > 1 ? duration / 2 : 0;
                    await _cutter.ExtractFrameAsync(vm.FilePath, at, thumb, 360);
                }

                if (File.Exists(thumb))
                {
                    vm.ThumbnailPath = thumb;
                }
            }
            catch
            {
                // FFmpeg 不可・破損などは動画時間・サムネを省略して継続
            }
        }
    }

    /// <summary>列でソートする。同じ列の再指定で昇順⇄降順をトグルする。</summary>
    public void SortBy(ManagedFileColumn column)
    {
        if (_sortColumn == column)
        {
            _sortAscending = !_sortAscending;
        }
        else
        {
            _sortColumn = column;
            _sortAscending = true;
        }

        var sorted = ManagedFileSorter.Sort(Files, _sortColumn, _sortAscending);
        Files.Clear();
        foreach (var vm in sorted)
        {
            Files.Add(vm);
        }
    }

    [RelayCommand]
    private void SetThumbnailSize(string size) =>
        ThumbnailSize = size switch
        {
            "small" => ThumbnailSize.Small,
            "large" => ThumbnailSize.Large,
            _ => ThumbnailSize.Medium,
        };

    [RelayCommand]
    private Task Refresh() => LoadAsync();

    [RelayCommand]
    private void OpenFile(ManagedFileViewModel? file)
    {
        if (file is null || !File.Exists(file.FilePath))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(file.FilePath) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.Error("FileManager.OpenFile", ex);
        }
    }

    [RelayCommand]
    private void OpenShortForm(ManagedFileViewModel? file)
    {
        if (file is null || !File.Exists(file.FilePath))
        {
            return;
        }

        new ShortFormEditorWindow(file.FilePath).Show();
    }

    [RelayCommand]
    private void OpenContainingFolder(ManagedFileViewModel? file)
    {
        if (file is null || !File.Exists(file.FilePath))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{file.FilePath}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.Error("FileManager.OpenContainingFolder", ex);
        }
    }

    private static void OnUploadedChanged(ManagedFileViewModel file) =>
        AppSettings.Instance.SetUploaded(file.FilePath, file.Uploaded);

    // パス＋更新時刻から安定したキャッシュ名を作る（FNV-1a。実行をまたいで同じ名前になる）
    private static string StableKey(string path, long ticks)
    {
        const ulong offset = 14695981039346656037;
        const ulong prime = 1099511628211;
        var seed = $"{path.ToLowerInvariant()}|{ticks}";
        var hash = offset;
        foreach (var c in seed)
        {
            hash ^= c;
            hash *= prime;
        }

        return hash.ToString("x16");
    }
}
