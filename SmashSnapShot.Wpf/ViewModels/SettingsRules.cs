using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.Models.ShortForm;

namespace SmashSnapShot.Wpf.ViewModels;

/// <summary>ファイル名規則の部品 1 つ（設定 SCR-19-I04 の並び）。</summary>
/// <param name="Token">規則に書く語（<c>{録画名}</c> など）。</param>
/// <param name="IsIncluded">名前に入れるか。</param>
public sealed record FileNamePartSetting(string Token, bool IsIncluded);

/// <summary>ファイル名規則を部品の並びと有無で扱う（SCR-19-I04。純粋ロジック）。</summary>
public static class FileNameParts
{
    /// <summary>規則で使える部品（既定の並び）。</summary>
    public static IReadOnlyList<string> Tokens { get; } =
        [FileNameBuilder.RecordingToken, FileNameBuilder.NumberToken, FileNameBuilder.GspToken, FileNameBuilder.OutcomeToken];

    /// <summary>外せない部品（無いと同じ録画の試合が同じ名前になる）。</summary>
    public static bool IsRequired(string token) => token is FileNameBuilder.RecordingToken or FileNameBuilder.NumberToken;

    /// <summary>画面に出す部品の名前。</summary>
    public static string Label(string token) => token.Trim('{', '}');

    /// <summary>
    /// 規則を部品の並びにする。規則にある部品をその順で入れ、無い部品は外した状態で後ろに足す。
    /// 部品以外の文字（固定の語）は扱わない。規則が使えなければ既定の規則で読む。
    /// </summary>
    public static IReadOnlyList<FileNamePartSetting> Parse(string? pattern)
    {
        var used = (FileNameBuilder.IsValidPattern(pattern) ? pattern! : FileNameBuilder.DefaultPattern)
            .Split('_')
            .Where(Tokens.Contains)
            .Distinct()
            .ToList();
        return [.. used.Select(t => new FileNamePartSetting(t, true)), .. Tokens.Except(used).Select(t => new FileNamePartSetting(t, false))];
    }

    /// <summary>部品の並びから規則を作る（外した部品は書かない。外せない部品は常に入れる）。</summary>
    public static string Compose(IEnumerable<FileNamePartSetting> parts) =>
        string.Join("_", parts.Where(p => p.IsIncluded || IsRequired(p.Token)).Select(p => p.Token));

    /// <summary>規則で作る名前の例（世界戦闘力・勝敗のある勝ち試合）。</summary>
    public static string Example(string pattern) =>
        FileNameBuilder.Build(pattern, "2026-10-10 17-17-41", 52, 16_358_470, MatchOutcome.Win);
}

/// <summary>ショートの既定（SCR-19-I06）の読み書き（純粋ロジック）。値はスタジオの初期値になる。</summary>
public static class ShortDefaults
{
    /// <summary>まだ一度もスタジオを使っていない（既定が無い）なら、スタジオが最初に使う値で埋める。</summary>
    public static void Ensure(ShortFormSettings settings)
    {
        if (settings.HasData)
        {
            return;
        }

        ApplyPreset(settings, ShortFormPreset.YouTubeShorts);
        settings.TitleLines = [new TextLine()];
        settings.CommentLines = [new TextLine { FontSize = 44 }];
        settings.CommentEnabled = true;
        settings.HasData = true;
    }

    /// <summary>出力先（プラットフォーム）を変え、帯の高さをその既定に戻す（スタジオでプリセットを選んだときと同じ）。</summary>
    public static void ApplyPreset(ShortFormSettings settings, ShortFormPreset preset)
    {
        var definition = PresetCatalog.Get(preset);
        settings.Preset = preset;
        settings.StatusBarH = definition.StatusBarH;
        settings.TopControlsH = definition.TopControlsH;
        settings.TitleH = definition.TitleH;
        settings.BottomControlsH = definition.BottomControlsH;
    }

    /// <summary>タイトルの既定文（1 行＝タイトルの 1 行）。</summary>
    public static string TitleText(ShortFormSettings settings) => string.Join("\n", settings.TitleLines.Select(l => l.Text));

    /// <summary>
    /// タイトルの既定文を変える。行の文字だけを置き換え、増えた行は最後の行の見た目を引き継ぐ。最低 1 行は残す。
    /// </summary>
    public static void SetTitleText(ShortFormSettings settings, string text)
    {
        var lines = text.Replace("\r", "", StringComparison.Ordinal).Split('\n');
        if (settings.TitleLines.Count == 0)
        {
            settings.TitleLines.Add(new TextLine());
        }

        for (var i = 0; i < lines.Length; i++)
        {
            if (i >= settings.TitleLines.Count)
            {
                settings.TitleLines.Add(CopyStyle(settings.TitleLines[^1]));
            }

            settings.TitleLines[i].Text = lines[i];
        }

        settings.TitleLines.RemoveRange(lines.Length, settings.TitleLines.Count - lines.Length);
    }

    private static TextLine CopyStyle(TextLine line) => new()
    {
        FontFamily = line.FontFamily, FontSize = line.FontSize, Color = line.Color,
        StrokeColor = line.StrokeColor, StrokeThickness = line.StrokeThickness,
        Stroke2Color = line.Stroke2Color, Stroke2Thickness = line.Stroke2Thickness,
        OffsetX = line.OffsetX, OffsetY = line.OffsetY,
    };
}

/// <summary>投稿テンプレートの固定タグの入力（SCR-19-I07。純粋ロジック）。</summary>
public static class TagListText
{
    private static readonly char[] Separators = [',', '、', '，', '\n', '\r'];

    /// <summary>カンマ（読点・改行）区切りの文字列をタグにする。先頭の # を外し、空と重複（大文字小文字を区別しない）を除く。</summary>
    public static List<string> Parse(string? text) =>
        [.. (text ?? "").Split(Separators, StringSplitOptions.RemoveEmptyEntries)
            .Select(t => t.Trim().TrimStart('#', '＃').Trim())
            .Where(t => t.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <summary>タグを入力欄の文字列にする。</summary>
    public static string Format(IEnumerable<string> tags) => string.Join(", ", tags);
}
