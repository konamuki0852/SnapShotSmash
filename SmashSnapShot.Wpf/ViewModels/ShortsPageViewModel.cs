using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Data.Common;
using System.Diagnostics;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmashSnapShot.Wpf.Jobs;
using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Wpf.ViewModels;

/// <summary>ショート一覧の状態の絞り込み（SCR-18-I01）。</summary>
public enum ShortsFilter
{
    All,
    NotUploaded,
    Rendering,
    Uploaded,
}

/// <summary>ショート一覧の表示文言。純粋ロジック。</summary>
public static class ShortsDisplay
{
    /// <summary>ショートの名前（元の試合があれば「{相手キャラ}戦」、無ければファイル名）。</summary>
    public static string Name(ShortRecord record) =>
        record.MatchId is not null && record.OpponentFighter is { } opponent ? $"{opponent}戦" : Path.GetFileNameWithoutExtension(record.Path);
}

/// <summary>ショートのタイル（SCR-18-I02）。書き出し中のショートは DB にまだ無いので、ジョブから作る。</summary>
public sealed partial class ShortTileViewModel : ObservableObject
{
    private readonly FileExistenceCache _files = FileExistenceCache.Synchronous;

    /// <param name="record">DB のショート。</param>
    /// <param name="files">ファイルの有無の記憶（省略時はその場で確かめる）。</param>
    public ShortTileViewModel(ShortRecord record, FileExistenceCache? files = null)
    {
        _files = files ?? FileExistenceCache.Synchronous;
        Record = record;
        Name = ShortsDisplay.Name(record);
        IsFavorite = record.Favorite;
    }

    public ShortTileViewModel(Job rendering)
    {
        RenderingJob = rendering;
        Name = rendering.Target;
        rendering.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Job.Progress))
            {
                OnPropertyChanged(nameof(StateLabel));
                OnPropertyChanged(nameof(Progress));
            }
        };
    }

    /// <summary>DB のショート（書き出し中は null）。</summary>
    public ShortRecord? Record { get; }

    /// <summary>書き出し中のジョブ（書き出し中のときだけ）。</summary>
    public Job? RenderingJob { get; }

    public string Name { get; }

    public bool IsRendering => RenderingJob is not null;

    public bool IsUploaded => Record?.Uploaded == true;

    public double Progress => RenderingJob?.Progress?.Fraction ?? 0;

    public string StateLabel => IsRendering
        ? $"書き出し中 {JobDisplay.Percent(Progress)}%"
        : IsUploaded ? "投稿済み" : "未投稿";

    public string? ThumbPath => Record?.ThumbPath;

    /// <summary>サムネイルが無い（v1.x から取り込んだショート等）ので代わりの表示を出す。</summary>
    public bool ShowsPlaceholder => !IsRendering && ThumbPath is null;

    /// <summary>ショートのファイルがあるか（UI スレッドではディスクを読まず、分からないあいだは「あり」。PRC-22 (2)）。</summary>
    public bool FileExists => Record is not null && _files.ExistsOrAssume(Record.Path);

    public string AutomationName => $"{Name} {StateLabel}";

    [ObservableProperty]
    private bool isSelected;

    /// <summary>お気に入り（SCR-18-I05）。星を押すと替わる。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FavoriteGlyph), nameof(FavoriteActionText))]
    private bool isFavorite;

    /// <summary>星を出すか（書き出し中のタイルはまだ DB に無いので出さない）。</summary>
    public bool CanFavorite => Record is not null;

    /// <summary>星（☆＝お気に入りでない／★＝お気に入り）。</summary>
    public string FavoriteGlyph => FavoriteDisplay.Glyph(IsFavorite);

    /// <summary>星を押したときに起きること（読み上げ・ツールチップ）。</summary>
    public string FavoriteActionText => FavoriteDisplay.ActionText(IsFavorite);
}

/// <summary>
/// ショート一覧（SCR-18）の ViewModel。作ったショート（と書き出し中のもの）を状態で絞って並べ、選んだショートを投稿する・状態を直す・
/// 元の試合へ戻る・外す。
/// </summary>
public sealed partial class ShortsPageViewModel : ObservableObject
{
    private readonly AppHost _host;
    private readonly ShellViewModel _shell;
    private IReadOnlyList<ShortRecord> _records = [];

    public ShortsPageViewModel(AppHost host, ShellViewModel shell)
    {
        _host = host;
        _shell = shell;
        Loader = new StagedLoader(host.UiContext);
        RecycleFile = path => Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(path,
            Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
        host.Jobs.JobFinished += (_, job) =>
        {
            if (job.Kind is JobKind.Render or JobKind.Upload)
            {
                Refresh();
            }
        };
        host.Jobs.Active.CollectionChanged += (_, _) =>
        {
            if (_shown)
            {
                RebuildTiles();
            }
        };

        // 選んでいるショートのファイルの有無が後から分かった（PRC-22 (2)）: 操作の可否を直す
        host.Files.Changed += (_, path) =>
        {
            if (Selected?.Record is { } record && string.Equals(record.Path, path, StringComparison.OrdinalIgnoreCase))
            {
                OnPropertyChanged(nameof(CanUpload));
                UploadCommand.NotifyCanExecuteChanged();
                PlayCommand.NotifyCanExecuteChanged();
                OpenFolderCommand.NotifyCanExecuteChanged();
            }
        };
    }

    private bool _shown;

    /// <summary>ファイルをごみ箱へ移す（テストでは差し替える）。</summary>
    internal Action<string> RecycleFile { get; set; }

    [ObservableProperty]
    private ShortsFilter filter;

    partial void OnFilterChanged(ShortsFilter value) => RebuildTiles();

    /// <summary>お気に入りのショートだけにする（SCR-18-I06。状態の切替と組み合わせる）。</summary>
    [ObservableProperty]
    private bool favoritesOnly;

    partial void OnFavoritesOnlyChanged(bool value) => RebuildTiles();

    /// <summary>
    /// タイルの星（SCR-18-I05）: お気に入りを付け外しする。一覧は読み直さず、押したタイルの星だけを替える
    /// （お気に入りで絞っているときに外しても、読み直すまではその場に残る）。
    /// </summary>
    [RelayCommand]
    private void ToggleFavorite(ShortTileViewModel? tile)
    {
        if (tile?.Record is not { } record || _host.Shorts is null)
        {
            return;
        }

        try
        {
            var favorite = !tile.IsFavorite;
            _host.Shorts.SetFavorite(record.Id, favorite);
            tile.IsFavorite = favorite;
            _records = [.. _records.Select(r => r.Id == record.Id ? r with { Favorite = favorite } : r)];
        }
        catch (DbException ex)
        {
            ShowError(ex);
        }
    }

    public ObservableCollection<ShortTileViewModel> Tiles { get; } = [];

    // ---- 件数（SCR-18-I01） ----

    private IEnumerable<Job> RenderingJobs => _host.Jobs.Active.Where(j => j.Kind == JobKind.Render).ToList();

    public string AllText => $"すべて {_records.Count + RenderingJobs.Count()}";

    public string NotUploadedText => $"未投稿 {_records.Count(r => !r.Uploaded)}";

    public string RenderingText => $"書き出し中 {RenderingJobs.Count()}";

    public string UploadedText => $"投稿済み {_records.Count(r => r.Uploaded)}";

    /// <summary>ショートが 1 本も無い（スタジオへ誘導する）。</summary>
    public bool IsEmpty => _records.Count == 0 && !RenderingJobs.Any();

    /// <summary>絞り込みの結果が 0 件。</summary>
    public bool IsFilteredEmpty => !IsEmpty && Tiles.Count == 0;

    /// <summary>絞り込んで 0 件のときの案内。</summary>
    public string FilteredEmptyText => FavoritesOnly ? "この状態のお気に入りのショートはありません" : "この状態のショートはありません";

    // ---- 選択と操作帯（SCR-18-I03） ----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection), nameof(CanUpload), nameof(CanMarkUploaded), nameof(CanMarkNotUploaded), nameof(HasVideoUrl), nameof(HasMatch))]
    [NotifyCanExecuteChangedFor(nameof(UploadCommand), nameof(PlayCommand), nameof(OpenFolderCommand), nameof(OpenMatchCommand),
        nameof(SetUploadedCommand), nameof(OpenVideoUrlCommand), nameof(RemoveCommand))]
    private ShortTileViewModel? selected;

    public bool HasSelection => Selected?.Record is not null;

    public bool CanUpload => Selected is { Record.Uploaded: false, FileExists: true };

    public bool CanMarkUploaded => Selected?.Record is { Uploaded: false };

    public bool CanMarkNotUploaded => Selected?.Record is { Uploaded: true };

    public bool HasVideoUrl => !string.IsNullOrEmpty(Selected?.Record?.VideoUrl);

    public bool HasMatch => Selected?.Record?.MatchId is not null;

    /// <summary>開いている投稿ダイアログ。</summary>
    [ObservableProperty]
    private UploadDialogViewModel? uploadDialog;

    public void Select(ShortTileViewModel tile)
    {
        foreach (var t in Tiles)
        {
            t.IsSelected = t == tile;
        }

        Selected = tile.Record is null ? null : tile;
    }

    [RelayCommand]
    private void SelectTile(ShortTileViewModel tile) => Select(tile);

    /// <summary>YouTube に投稿（主）: 試合情報から下書きした投稿ダイアログを開く。</summary>
    [RelayCommand(CanExecute = nameof(CanUpload))]
    private void Upload()
    {
        if (Selected?.Record is not { } record)
        {
            return;
        }

        MatchRecord? match = null;
        try
        {
            match = record.MatchId is long id ? _host.Matches?.Get(id) : null;
        }
        catch (DbException ex)
        {
            AppLog.Error("Shorts.Upload", ex);
        }

        var dialog = new UploadDialogViewModel(_host, _shell, record, match);
        dialog.CloseRequested += (_, _) => UploadDialog = null;
        UploadDialog = dialog;
    }

    private bool CanUseFile => Selected is { FileExists: true };

    [RelayCommand(CanExecute = nameof(CanUseFile))]
    private void Play() => StartShell(Selected!.Record!.Path, null);

    [RelayCommand(CanExecute = nameof(CanUseFile))]
    private void OpenFolder() => StartShell("explorer.exe", $"/select,\"{Selected!.Record!.Path}\"");

    /// <summary>元の試合を開く: ライブラリでその試合を選んだ状態にする。</summary>
    [RelayCommand(CanExecute = nameof(HasMatch))]
    private void OpenMatch()
    {
        if (Selected?.Record?.MatchId is long id)
        {
            _shell.OpenLibraryMatch(id);
        }
    }

    /// <summary>投稿済みにする／未投稿に戻す（手で切り替える）。</summary>
    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void SetUploaded(bool uploaded)
    {
        if (Selected?.Record is not { } record || _host.Shorts is null)
        {
            return;
        }

        try
        {
            _host.Shorts.SetUploaded(record.Id, uploaded, uploaded ? DateTime.Now : null, uploaded ? record.VideoUrl : null);
        }
        catch (DbException ex)
        {
            ShowError(ex);
            return;
        }

        Refresh(keep: record.Id);
        _shell.RefreshCounts();
    }

    [RelayCommand(CanExecute = nameof(HasVideoUrl))]
    private void OpenVideoUrl() => StartShell(Selected!.Record!.VideoUrl!, null);

    /// <summary>一覧から外す（確認。ファイルをごみ箱へ移すかを選べる。元の試合のショート化済みは、他にショートが無ければ外れる）。</summary>
    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task RemoveAsync()
    {
        if (Selected?.Record is not { } record || _host.Shorts is null)
        {
            return;
        }

        var prompt = new Prompt(
            $"「{Selected.Name}」を一覧から外します",
            "ショートのファイルはそのまま残ります（下のチェックでごみ箱へ移せます）。YouTube に投稿した動画は消えません。",
            [new PromptChoice("remove", "外す", IsPrimary: true)],
            optionLabel: "ショートのファイルもごみ箱へ移す");
        Prompt = prompt;
        if (await prompt.Answer != "remove")
        {
            return;
        }

        try
        {
            _host.Shorts.Remove(record.Id);
        }
        catch (DbException ex)
        {
            ShowError(ex);
            return;
        }

        if (prompt.IsOptionChecked && File.Exists(record.Path))
        {
            try
            {
                RecycleFile(record.Path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
            {
                AppLog.Warn("Shorts.Recycle", $"{record.Path}: {ex.Message}");
                _shell.ShowToast(new ShellToast("一覧からは外しましたが、ファイルをごみ箱へ移せませんでした。", null, null, IsError: true));
            }
        }

        Refresh();
        _shell.RefreshCounts();
    }

    /// <summary>出力フォルダ（{保存ルート}\ショート）を開く。</summary>
    [RelayCommand]
    private void OpenOutputFolder()
    {
        if (string.IsNullOrWhiteSpace(_host.Settings.SaveRoot))
        {
            _shell.RequestSetup();
            return;
        }

        var folder = Path.Combine(_host.Settings.SaveRoot!, SavePathRule.ShortFolderName);
        Directory.CreateDirectory(folder);
        StartShell("explorer.exe", $"\"{folder}\"");
    }

    /// <summary>ライブラリ外の動画から作る: 動画を選んでスタジオを開く（試合情報の差し込みは空欄）。</summary>
    [RelayCommand]
    private void CreateFromFile()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "ショートにする動画を選ぶ",
            Filter = "動画|" + string.Join(";", VideoFileTypes.Extensions.Select(e => "*" + e)),
        };
        if (dialog.ShowDialog() == true)
        {
            _shell.OpenStudioForFile(dialog.FileName);
        }
    }

    [RelayCommand]
    private void GoLibrary() => _shell.NavigateCommand.Execute(ShellPage.Library);

    // ---- 確認 ----

    [ObservableProperty]
    private Prompt? prompt;

    [RelayCommand]
    private void AnswerPrompt(string? key)
    {
        var current = Prompt;
        Prompt = null;
        current?.Choose(key);
    }

    // ---- 読み直し ----

    public void OnShown()
    {
        _shown = true;
        Refresh();
    }

    // ---- 段階的表示（SCR-18・PRC-22 (4)） ----

    /// <summary>段階的表示の手伝い（テストでは差し替える）。</summary>
    internal StagedLoader Loader { get; set; }

    private int _loadVersion;

    /// <summary>タイル一覧（I02）を読み込み中（中央に「読み込み中…」）。</summary>
    [ObservableProperty]
    private bool isTilesLoading;

    /// <summary>DB からショートを読み直す（<paramref name="keep"/> のショートは選んだままにする）。読み込み中は「読み込み中…」を出す。</summary>
    public void Refresh(long? keep = null)
    {
        if (_host.Shorts is null)
        {
            return;
        }

        SafeAsync.Run(() => RefreshAsync(keep ?? Selected?.Record?.Id), "Shorts.Refresh");
    }

    private async Task RefreshAsync(long? keep)
    {
        var version = ++_loadVersion;
        IsTilesLoading = true;
        try
        {
            await Loader.PaintAsync(); // 「読み込み中」を先に描かせる
            if (version != _loadVersion)
            {
                return;
            }

            try
            {
                var records = await Loader.OffUiAsync(() => _host.Shorts!.List());
                if (version != _loadVersion)
                {
                    return;
                }

                _records = records;
            }
            catch (DbException ex)
            {
                ShowError(ex);
            }

            RebuildTiles(keep);
        }
        finally
        {
            if (version == _loadVersion)
            {
                IsTilesLoading = false;
            }
        }
    }

    private void RebuildTiles(long? keep = null)
    {
        keep ??= Selected?.Record?.Id;
        var tiles = new List<ShortTileViewModel>();
        // 書き出し中のショートはまだお気に入りにできないので、お気に入りで絞っているときは出さない
        if ((Filter is ShortsFilter.All or ShortsFilter.Rendering) && !FavoritesOnly)
        {
            tiles.AddRange(RenderingJobs.Select(j => new ShortTileViewModel(j)));
        }

        if (Filter != ShortsFilter.Rendering)
        {
            tiles.AddRange(_records
                .Where(r => Filter == ShortsFilter.All || r.Uploaded == (Filter == ShortsFilter.Uploaded))
                .Where(r => !FavoritesOnly || r.Favorite)
                .Select(r => new ShortTileViewModel(r, _host.Files)));
        }

        Tiles.Clear();
        foreach (var tile in tiles)
        {
            Tiles.Add(tile);
        }

        // 選んでいたショートが無いとき（keep が null）に、DB に無い書き出し中のタイル（Record?.Id も null）を選ばない
        Selected = keep is null ? null : Tiles.FirstOrDefault(t => t.Record?.Id == keep);
        if (Selected is not null)
        {
            Selected.IsSelected = true;
        }

        foreach (var name in new[] { nameof(AllText), nameof(NotUploadedText), nameof(RenderingText), nameof(UploadedText), nameof(IsEmpty), nameof(IsFilteredEmpty), nameof(FilteredEmptyText) })
        {
            OnPropertyChanged(name);
        }
    }

    private void ShowError(Exception ex)
    {
        AppLog.Error("Shorts", ex);
        var (summary, hint, _) = FriendlyError.Describe(ex);
        _shell.ShowToast(new ShellToast($"{summary} {hint}", null, null, IsError: true));
    }

    private void StartShell(string file, string? arguments)
    {
        try
        {
            Process.Start(new ProcessStartInfo(file, arguments ?? "") { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            AppLog.Warn("Shorts.Open", ex.Message);
            _shell.ShowToast(new ShellToast("開けませんでした。ファイルが移動・削除されていないか確認してください。", null, null, IsError: true));
        }
    }
}
