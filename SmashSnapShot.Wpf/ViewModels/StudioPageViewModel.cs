using System.Collections.Specialized;
using System.ComponentModel;
using System.Data.Common;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmashSnapShot.Wpf.Jobs;
using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.Models.ShortForm;
using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Wpf.ViewModels;

/// <summary>ショートスタジオの手順（任意の順に開ける）。</summary>
public enum StudioStep
{
    Range,
    Text,
    Matchup,
    Bgm,
    Export,
}

/// <summary>
/// ショートスタジオ（SCR-17）の ViewModel。v1.x のショート編集（<see cref="ShortFormEditorViewModel"/>）を土台に、
/// 試合の文脈（差し込みの値・キャラ・保存先・続けて次の勝ち試合へ）と 5 段の手順を足し、書き出しをジョブにする（PRC-07・08）。
/// </summary>
public sealed partial class StudioPageViewModel : ShortFormEditorViewModel
{
    private readonly AppHost _host;
    private readonly ShellViewModel _shell;
    private bool _closed;

    /// <param name="host">アプリ全体で共有するもの。</param>
    /// <param name="shell">シェル（移動・通知）。</param>
    /// <param name="match">元の試合（ライブラリ外の動画なら null）。</param>
    /// <param name="filePath">編集する動画。</param>
    public StudioPageViewModel(AppHost host, ShellViewModel shell, MatchRecord? match, string filePath)
        : base(filePath, detectFighters: match?.Info.OpponentFighter is null || match.Info.MyFighter is null)
    {
        _host = host;
        _shell = shell;
        Match = match;
        opponentFighter = match?.Info.OpponentFighter;
        myFighter = match?.Info.MyFighter;
        Tokens = match is null ? new TokenValues() : TokenResolver.From(match);
        if (match is not null)
        {
            ApplyMatchComments();
            if (match.Info.OpponentFighter is not null && match.Info.MyFighter is not null)
            {
                TweetTags = StudioRules.Tags(match.Info.MyFighter, match.Info.OpponentFighter);
            }
        }

        var recordedAt = match?.RecordedAt ?? RecordingDateResolver.Resolve(
            File.GetCreationTime(filePath), File.GetLastWriteTime(filePath), Path.GetFileName(filePath)).Value;
        OutputFolder = string.IsNullOrWhiteSpace(host.Settings.SaveRoot) ? "" : StudioRules.OutputFolder(host.Settings.SaveRoot!, recordedAt);

        PropertyChanged += OnOwnPropertyChanged;
        TitleLines.CollectionChanged += OnLinesChanged;
        CommentLines.CollectionChanged += OnLinesChanged;
        foreach (var line in TitleLines.Concat(CommentLines))
        {
            line.PropertyChanged += OnLineChanged;
        }

        RefreshNext();
    }

    /// <summary>元の試合（ライブラリ外の動画は null）。</summary>
    public MatchRecord? Match { get; private set; }

    // ---- 見出し（SCR-17-I01） ----

    public string HeaderTitle => Match is null ? FileName : $"{OpponentFighter ?? "相手不明"}戦";

    public string? OutcomeLabel => Match?.Info.Outcome switch
    {
        MatchOutcome.Win => "勝ち",
        MatchOutcome.Lose => "負け",
        MatchOutcome.Unknown => "判定不可",
        _ => null,
    };

    public string? GspText => Match?.Info.Gsp is long gsp ? GspParsing.Format(gsp) : null;

    // ---- 手順（SCR-17-I03） ----

    [ObservableProperty]
    private StudioStep currentStep = StudioStep.Range;

    [RelayCommand]
    private void SelectStep(StudioStep step) => CurrentStep = step;

    [RelayCommand]
    private void NextStep() => CurrentStep = (StudioStep)Math.Min((int)CurrentStep + 1, (int)StudioStep.Export);

    [RelayCommand]
    private void PreviousStep() => CurrentStep = (StudioStep)Math.Max((int)CurrentStep - 1, 0);

    public string RangeSummary => $"{StudioRules.Time(TrimStart)}〜{StudioRules.Time(TrimEnd)}（{StudioRules.Time(ResultDuration)}）";

    public string TextSummary
    {
        get
        {
            var first = TitleLines.Select(l => TokenResolver.Resolve(l.Text, Tokens ?? new TokenValues())).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t));
            return first ?? "タイトル・コメント";
        }
    }

    /// <summary>試合の値が入ったコメント（「シーク戦 ・ 世界戦闘力: 16,240,037」。② の案内に出す）。</summary>
    public string ResolvedCommentText => string.Join(" ・ ", CommentLines
        .Select(l => TokenResolver.Resolve(l.Text, Tokens ?? new TokenValues()))
        .Where(t => !string.IsNullOrWhiteSpace(t)));

    public string MatchupSummary => MatchupEnabled ? $"あり（{OpponentFighter ?? "相手不明"}）" : "なし";

    public string BgmSummary => BgmEnabled ? BgmFileName : "なし";

    public string ExportSummary => $"1080×1920 ・ {Fps}fps";

    // ---- ③ 対戦カード・サムネのキャラ（SCR-17-I09） ----

    /// <summary>相手キャラ（試合情報から。直すと差し込みの値とタグに反映する）。</summary>
    [ObservableProperty]
    private string? opponentFighter;

    [ObservableProperty]
    private string? myFighter;

    /// <summary>キャラ名の候補（正式名）。</summary>
    public IReadOnlyList<string> FighterChoices => _fighterChoices ??=
        [.. FighterNames.GetEffectiveEntries().Select(e => e.Value).Distinct().Order(StringComparer.CurrentCulture)];

    private IReadOnlyList<string>? _fighterChoices;

    /// <summary>差し込みのチップに並べる語。</summary>
    public IReadOnlyList<string> InsertableTokens => TokenResolver.InsertableTokens;

    partial void OnOpponentFighterChanged(string? value) => FightersEdited();

    partial void OnMyFighterChanged(string? value) => FightersEdited();

    private void FightersEdited()
    {
        Tokens = (Tokens ?? new TokenValues()) with { OpponentFighter = Blank(OpponentFighter), MyFighter = Blank(MyFighter) };
        TweetTags = StudioRules.Tags(MyFighter, OpponentFighter);
        OnPropertyChanged(nameof(HeaderTitle));
        OnPropertyChanged(nameof(MatchupSummary));
    }

    private bool FightersChangedFromMatch => Match is { } m
        && (Blank(OpponentFighter) != m.Info.OpponentFighter || Blank(MyFighter) != m.Info.MyFighter);

    // ---- ⑤ 書き出し（SCR-17-I11・I12） ----

    /// <summary>出力先（録画日から決まる。表示のみ）。保存ルートが未設定なら空。</summary>
    public string OutputFolder { get; }

    /// <summary>手で直した出力ファイル名（直していなければ null＝既定の名前）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OutputFileName))]
    private string? customFileName;

    /// <summary>出力ファイル名（既定は {元名}_{プラットフォーム}_{タグ}.mp4）。</summary>
    public string OutputFileName
    {
        get => CustomFileName ?? ExportFileNamePreview;
        set => CustomFileName = string.IsNullOrWhiteSpace(value) || value == ExportFileNamePreview ? null : value;
    }

    /// <summary>この画面で書き出しを始めた。</summary>
    [ObservableProperty]
    private bool hasExported;

    /// <summary>「書き出す」: 残す範囲を確かめ、キャラを直していれば試合情報も直すか聞き、書き出しジョブを投入する。</summary>
    [RelayCommand]
    private async Task ExportAsync()
    {
        if (ResultDuration < 1)
        {
            _shell.ShowToast(new ShellToast("残す範囲が 1 秒以上になるようにしてください。", null, null, IsError: true));
            CurrentStep = StudioStep.Range;
            return;
        }

        if (_host.NeedsSaveRoot || _host.Shorts is null || string.IsNullOrEmpty(OutputFolder))
        {
            _shell.RequestSetup();
            return;
        }

        if (FightersChangedFromMatch && !await UpdateMatchFightersAsync())
        {
            return;
        }

        var path = SavePathRule.Unique(Path.Combine(OutputFolder, StudioRules.NormalizeFileName(OutputFileName)),
            p => File.Exists(p) || _host.Jobs.IsBusy(p));
        var render = BuildRenderInput(path);
        if (render is null)
        {
            return; // オーバーレイを作れなかった（トーストで通知済み）
        }

        var job = new RenderShortJob(render.Request, render.ThumbnailTime, render.OwnedTempFiles, Match?.Id, _host.Shorts);
        try
        {
            _host.Jobs.Enqueue(JobKind.Render, "ショート書き出し", Match is null ? Path.GetFileNameWithoutExtension(path) : HeaderTitle, [path], job.RunAsync);
        }
        catch (JobConflictException)
        {
            _shell.ShowToast(new ShellToast("同じ名前のショートを書き出し中です。ファイル名を変えてください。", null, null, IsError: true));
            return;
        }

        HasExported = true;
        if (Match is not null)
        {
            _shell.StudioStarted.Add(Match.Id);
        }

        RefreshNext();
        _shell.ShowToast(new ShellToast($"書き出しを始めました（{Path.GetFileName(path)}）。終わるのを待たずに次を作れます。", null, null, IsError: false));
    }

    // キャラを直したとき、試合情報（ライブラリ）も直すかを聞く。取り消したら false。
    private async Task<bool> UpdateMatchFightersAsync()
    {
        var answer = await AskAsync(new Prompt(
            "キャラを直しました",
            "試合の情報（② 試合のライブラリ）も同じように直しますか？",
            [new PromptChoice("short", "このショートだけに使う"), new PromptChoice("match", "試合情報も直す", IsPrimary: true)]));
        if (answer is null)
        {
            return false;
        }

        if (answer == "match" && Match is { } match && _host.Matches is not null)
        {
            try
            {
                var info = match.Info with
                {
                    OpponentFighter = Blank(OpponentFighter),
                    MyFighter = Blank(MyFighter),
                    FighterSource = InfoSource.Manual,
                };
                Match = new MatchInfoUpdater(_host.Matches).Update(match, info, DateTime.Now);
            }
            catch (Exception ex) when (ex is MatchFileRenameException or DbException)
            {
                var (summary, hint, _) = FriendlyError.Describe(ex);
                _shell.ShowToast(new ShellToast($"{summary} {hint}", null, null, IsError: true));
            }
        }

        return true;
    }

    // ---- 書き出しのあと（SCR-17-I13） ----

    /// <summary>続けて作れる次の勝ち試合（同じ録画のショート未作成。無ければ null）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNext), nameof(NextText))]
    private MatchRecord? nextCandidate;

    public bool HasNext => NextCandidate is not null;

    public string NextText => NextCandidate is { } next ? $"{StudioRules.MatchLabel(next)} ・ 同じタイトル・BGM・レイアウトを引き継ぐ" : "";

    /// <summary>「続けて次の勝ち試合のショートを作る」（文字・BGM・レイアウトは引き継ぎ、差し込みの値は次の試合になる）。</summary>
    [RelayCommand]
    private void ContinueNext()
    {
        if (NextCandidate is { } next)
        {
            _shell.OpenStudio(next);
        }
    }

    [RelayCommand]
    private void BackToLibrary() => _shell.NavigateCommand.Execute(ShellPage.Library);

    private void RefreshNext()
    {
        if (Match is not { } match || _host.Matches is null)
        {
            NextCandidate = null;
            return;
        }

        try
        {
            var candidates = _host.Matches.List(new MatchQuery
            {
                RecordingId = match.RecordingId,
                Outcome = OutcomeFilter.Win,
                Short = ShortFilter.NotMade,
                Sort = MatchSort.OldestFirst,
            });
            NextCandidate = StudioRules.NextCandidate(candidates, match, _shell.StudioStarted, File.Exists);
        }
        catch (DbException ex)
        {
            AppLog.Error("Studio.Next", ex);
            NextCandidate = null;
        }
    }

    // ---- 戻る・閉じる ----

    /// <summary>パンくず「③ ショート」: 書き出していなければ閉じてよいか確かめる。</summary>
    [RelayCommand]
    private async Task BackToShortsAsync()
    {
        if (!HasExported)
        {
            var answer = await AskAsync(new Prompt(
                "編集中のショートを閉じますか？",
                "書き出していない内容は消えます（文字・BGM・レイアウトの設定は次に引き継がれます）。",
                [new PromptChoice("close", "閉じる", IsPrimary: true)]));
            if (answer is null)
            {
                return;
            }
        }

        _shell.NavigateCommand.Execute(ShellPage.Shorts);
    }

    /// <summary>スタジオを離れる: 設定（時間トリミング以外）を次へ引き継ぐよう保存し、一時画像を片付ける。</summary>
    public void Close()
    {
        if (_closed)
        {
            return;
        }

        _closed = true;
        SaveSettings();
        CleanupTemp();
    }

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

    private Task<string?> AskAsync(Prompt value)
    {
        Prompt = value;
        return value.Answer;
    }

    // ---- 内部 ----

    // 試合から開いたときのコメント: 文の体裁（フォント・色・位置）は前回のまま、文は試合の値が入る差し込みの語にする。
    private void ApplyMatchComments()
    {
        var templates = StudioRules.MatchCommentTemplates;
        while (CommentLines.Count < templates.Count)
        {
            var style = CommentLines.Count > 0 ? CommentLines[^1] : new TextLine { FontSize = 44 };
            CommentLines.Add(new TextLine
            {
                FontFamily = style.FontFamily, FontSize = style.FontSize, Color = style.Color, StrokeColor = style.StrokeColor,
                StrokeThickness = style.StrokeThickness, Stroke2Color = style.Stroke2Color, Stroke2Thickness = style.Stroke2Thickness,
                OffsetX = style.OffsetX, OffsetY = style.OffsetY,
            });
        }

        while (CommentLines.Count > templates.Count)
        {
            CommentLines.RemoveAt(CommentLines.Count - 1);
        }

        for (var i = 0; i < templates.Count; i++)
        {
            CommentLines[i].Text = templates[i];
        }

        if (!AppSettings.Instance.ShortForm.HasData)
        {
            CommentEnabled = true;
        }
    }

    private void OnOwnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(TrimStart) or nameof(TrimEnd) or nameof(ResultDuration):
                OnPropertyChanged(nameof(RangeSummary));
                break;
            case nameof(MatchupEnabled):
                OnPropertyChanged(nameof(MatchupSummary));
                break;
            case nameof(BgmPath):
                OnPropertyChanged(nameof(BgmSummary));
                break;
            case nameof(Fps):
                OnPropertyChanged(nameof(ExportSummary));
                break;
            case nameof(Tokens):
                OnPropertyChanged(nameof(TextSummary));
                OnPropertyChanged(nameof(ResolvedCommentText));
                break;
            case nameof(ExportFileNamePreview):
                OnPropertyChanged(nameof(OutputFileName));
                break;
        }
    }

    private void OnLinesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        foreach (TextLine line in e.NewItems ?? Array.Empty<TextLine>())
        {
            line.PropertyChanged += OnLineChanged;
        }

        OnPropertyChanged(nameof(TextSummary));
        OnPropertyChanged(nameof(ResolvedCommentText));
    }

    private void OnLineChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TextLine.Text))
        {
            OnPropertyChanged(nameof(TextSummary));
            OnPropertyChanged(nameof(ResolvedCommentText));
        }
    }

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
