namespace SmashSnapShot.Tests;

/// <summary>
/// 実際の録画と FFmpeg・OCR を使う結合テスト。環境変数 <c>SMASHSNAPSHOT_SAMPLE_VIDEO</c> に録画のパスを入れたときだけ実行する
/// （CI と通常の <c>dotnet test</c> では飛ばす）。実データの値はテストコードに書かない。
/// </summary>
public sealed class RealVideoFactAttribute : FactAttribute
{
    public const string VariableName = "SMASHSNAPSHOT_SAMPLE_VIDEO";

    public RealVideoFactAttribute()
    {
        var path = Environment.GetEnvironmentVariable(VariableName);
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            Skip = $"{VariableName} に録画のパスを設定したときだけ実行する結合テスト";
        }
    }

    /// <summary>設定された録画のパス。</summary>
    public static string SamplePath => Environment.GetEnvironmentVariable(VariableName)!;
}
