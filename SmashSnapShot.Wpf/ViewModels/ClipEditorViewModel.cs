using System.Diagnostics;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Wpf.ViewModels;

/// <summary>X共有用カット編集（動画ごとに1ウィンドウ）</summary>
public partial class ClipEditorViewModel : ObservableObject
{
    // Xの無料アカウントは動画140秒（2分20秒）まで
    public const double XFreeLimitSec = 140;

    private readonly VideoCutterService _cutter = new();

    public ClipEditorViewModel(string filePath)
    {
        FilePath = filePath;
        UpdateRange();
    }

    public string FilePath { get; }
    public string FileName => Path.GetFileName(FilePath);

    [ObservableProperty]
    private double startSec;

    [ObservableProperty]
    private double? endSec;

    [ObservableProperty]
    private string startLabel = "開始: 0:00.0";

    [ObservableProperty]
    private string endLabel = "終了: --:--";

    [ObservableProperty]
    private string rangeInfo = "";

    [ObservableProperty]
    private bool isOverLimit;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateClipCommand))]
    private bool canCut;

    [ObservableProperty]
    private bool isCutting;

    [ObservableProperty]
    private string? resultMessage;

    [ObservableProperty]
    private string? resultPath;

    public void SetStart(double sec)
    {
        StartSec = Math.Max(0, sec);
        if (EndSec.HasValue && EndSec.Value <= StartSec)
            EndSec = null;
        UpdateRange();
    }

    public void SetEnd(double sec)
    {
        EndSec = Math.Max(0, sec);
        UpdateRange();
    }

    private static string Fmt(double sec)
    {
        var m = (int)(sec / 60);
        var s = sec % 60;
        return $"{m}:{s:00.0}";
    }

    private void UpdateRange()
    {
        StartLabel = $"開始: {Fmt(StartSec)}";
        EndLabel = EndSec is null ? "終了: --:--" : $"終了: {Fmt(EndSec.Value)}";

        if (EndSec is null || EndSec.Value <= StartSec)
        {
            RangeInfo = "再生しながら開始点と終了点を指定してください。";
            IsOverLimit = false;
            CanCut = false;
            return;
        }

        var dur = EndSec.Value - StartSec;
        RangeInfo = $"選択範囲: {Fmt(dur)}（{dur:F1}秒）";
        IsOverLimit = dur > XFreeLimitSec;
        CanCut = !IsOverLimit;
    }

    private bool CanCreateClip() => CanCut && !IsCutting;

    [RelayCommand(CanExecute = nameof(CanCreateClip))]
    private async Task CreateClipAsync()
    {
        if (EndSec is null) return;

        var baseName = Path.GetFileNameWithoutExtension(FilePath);
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "クリップの保存先",
            Filter = "MP4動画|*.mp4",
            FileName = $"{baseName}_clip.mp4",
            // クリップ保存先は試合動画の保存先とも別に記憶する
            InitialDirectory = AppSettings.ExistingOrNull(AppSettings.Instance.LastClipFolder)
                               ?? Path.GetDirectoryName(FilePath) ?? ""
        };
        if (dialog.ShowDialog() != true) return;

        var clipDir = Path.GetDirectoryName(dialog.FileName);
        if (!string.IsNullOrEmpty(clipDir))
        {
            AppSettings.Instance.LastClipFolder = clipDir;
            AppSettings.Instance.Save();
        }

        IsCutting = true;
        ResultMessage = "カット処理中...";
        ResultPath = null;
        try
        {
            await _cutter.CutClipAsync(FilePath, dialog.FileName, StartSec, EndSec.Value);

            var sizeMB = new FileInfo(dialog.FileName).Length / 1048576.0;
            var dur = EndSec.Value - StartSec;
            ResultMessage = $"クリップ完成！ 約{dur:F1}秒 / {sizeMB:F1} MB";
            ResultPath = dialog.FileName;
        }
        catch (Exception ex)
        {
            AppLog.Error("ClipCut", ex);
            ResultMessage = $"カットに失敗しました: {ex.Message}";
        }
        finally
        {
            IsCutting = false;
        }
    }

    [RelayCommand]
    private void OpenResultFolder()
    {
        if (ResultPath is null || !File.Exists(ResultPath)) return;
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{ResultPath}\"") { UseShellExecute = true });
    }

    [RelayCommand]
    private void OpenXCompose()
    {
        Process.Start(new ProcessStartInfo("https://x.com/compose/post") { UseShellExecute = true });
    }
}
