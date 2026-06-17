using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmashSnapShot.Wpf.Models.ShortForm;

namespace SmashSnapShot.Wpf.ViewModels;

// 残す範囲（頭/末尾トリミング）と中間カット、戻る/やり直し、書き出し後の長さ計算。
public partial class ShortFormEditorViewModel
{
    // ===== 中間カット =====
    public ObservableCollection<RemoveRange> RemoveRanges { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ResultDurationText))]
    private double totalDuration;

    // 残す範囲（頭/末尾トリミング）。TrimRangeBarのドラッグで変更される
    [ObservableProperty] private double trimStart;
    [ObservableProperty] private double trimEnd; // 0 は「末尾まで」を意味する（Init後に総尺へ設定）

    partial void OnTrimStartChanged(double value) => RecomputeDuration();
    partial void OnTrimEndChanged(double value) => RecomputeDuration();

    /// <summary>有効な残す範囲の下限/上限（クランプ済み）</summary>
    private (double Lo, double Hi) EffectiveBounds()
    {
        var total = TotalDuration;
        if (total <= 0) return (0, 0);
        var lo = Math.Clamp(TrimStart, 0, total);
        var hi = TrimEnd <= 0 ? total : Math.Clamp(TrimEnd, 0, total);
        if (hi < lo) (lo, hi) = (hi, lo);
        return (lo, hi);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ResultDurationText))]
    [NotifyPropertyChangedFor(nameof(OverLimit))]
    [NotifyPropertyChangedFor(nameof(OverLimitText))]
    private double resultDuration;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PendingText))]
    private double? pendingStart;

    public string PendingText => PendingStart is double s
        ? $"削除開始: {(int)s / 60}:{s % 60:00.0} → 「ここまで削除」で即トリミング"
        : "「削除開始」で起点を指定 → 終了位置で「ここまで削除」";

    public bool OverLimit => ResultDuration > MaxDurationSec;
    public string OverLimitText =>
        $"⚠ {SelectedPreset.DisplayName}の上限 {MaxDurationSec:F0}秒 を超えています（現在 {ResultDuration:F0}秒）。中間カットで短くしてください。";

    public string ResultDurationText =>
        $"書き出し後の長さ: {(int)ResultDuration / 60}分{(int)ResultDuration % 60:00}秒（{ResultDuration:F1}秒）";

    private void RangeChanged(object? sender, PropertyChangedEventArgs e) => RecomputeDuration();

    // 中間カットのundo/redo（戻る/やり直し）
    private readonly Stack<List<(double, double)>> _undo = new();
    private readonly Stack<List<(double, double)>> _redo = new();

    private List<(double, double)> Snapshot() => RemoveRanges.Select(r => (r.Start, r.End)).ToList();

    private void Restore(List<(double, double)> snap)
    {
        RemoveRanges.Clear();
        foreach (var (s, e) in snap) RemoveRanges.Add(new RemoveRange(s, e));
    }

    private void PushUndo()
    {
        _undo.Push(Snapshot());
        _redo.Clear();
        UndoCommand.NotifyCanExecuteChanged();
        RedoCommand.NotifyCanExecuteChanged();
    }

    /// <summary>削除区間の起点を現在位置に設定する</summary>
    public void MarkRemoveStart(double sec) => PendingStart = sec;

    /// <summary>
    /// 現在位置を終点として削除区間を即座に確定する（他画面のカットと同様、即トリミング）。
    /// 起点未設定なら何もしない。
    /// </summary>
    public void MarkRemoveEndAndApply(double sec)
    {
        if (PendingStart is not double s) return;
        var lo = Math.Min(s, sec);
        var hi = Math.Max(s, sec);
        PendingStart = null;
        if (hi - lo < 0.1) return;
        PushUndo();
        RemoveRanges.Add(new RemoveRange(lo, hi)); // 追加で即 ResultDuration とシークバー表示が更新される
    }

    [RelayCommand]
    private void DeleteRange(RemoveRange range)
    {
        PushUndo();
        RemoveRanges.Remove(range);
    }

    private bool CanUndo() => _undo.Count > 0;
    private bool CanRedo() => _redo.Count > 0;

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private void Undo()
    {
        _redo.Push(Snapshot());
        Restore(_undo.Pop());
        UndoCommand.NotifyCanExecuteChanged();
        RedoCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanRedo))]
    private void Redo()
    {
        _undo.Push(Snapshot());
        Restore(_redo.Pop());
        UndoCommand.NotifyCanExecuteChanged();
        RedoCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// プレビュー再生位置の補正先を返す（残す範囲のみ連続再生するため）。
    /// 残す範囲内なら null（そのまま再生）、手前のギャップなら次の残す範囲の先頭、
    /// 最後の残す範囲を越えたら double.PositiveInfinity（再生終了）。
    /// </summary>
    public double? ResolvePlaybackPosition(double pos)
    {
        var keep = ComputeKeepRanges();
        if (keep.Count == 0) return null;
        const double eps = 0.02;
        foreach (var (s, e) in keep)
        {
            if (pos < s - eps) return s;     // 手前のギャップ → この残す範囲の先頭へ
            if (pos <= e + eps) return null; // 残す範囲内 → そのまま再生
        }
        return double.PositiveInfinity;      // 末尾を越えた → 終了
    }

    private List<(double Start, double End)> ComputeKeepRanges()
    {
        var (lo, hi) = EffectiveBounds();
        if (hi - lo <= 0.05) return new() { (lo, lo) };

        // 中間カット(除去区間)を残す範囲[lo,hi]内にクランプ
        var removes = RemoveRanges
            .Select(r => (Start: Math.Clamp(Math.Min(r.Start, r.End), lo, hi),
                          End: Math.Clamp(Math.Max(r.Start, r.End), lo, hi)))
            .Where(r => r.End - r.Start > 0.05)
            .OrderBy(r => r.Start)
            .ToList();

        // 重なりをマージ
        var merged = new List<(double Start, double End)>();
        foreach (var r in removes)
        {
            if (merged.Count > 0 && r.Start <= merged[^1].End)
                merged[^1] = (merged[^1].Start, Math.Max(merged[^1].End, r.End));
            else
                merged.Add(r);
        }

        // [lo,hi] から除去区間を引いた補集合 = 残す区間
        var keep = new List<(double, double)>();
        double cursor = lo;
        foreach (var r in merged)
        {
            if (r.Start - cursor > 0.05) keep.Add((cursor, r.Start));
            cursor = r.End;
        }
        if (hi - cursor > 0.05) keep.Add((cursor, hi));
        if (keep.Count == 0) keep.Add((lo, hi));
        return keep;
    }

    private void RecomputeDuration() =>
        ResultDuration = ComputeKeepRanges().Sum(r => r.Item2 - r.Item1);
}
