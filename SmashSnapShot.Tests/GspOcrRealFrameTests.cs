using System.Globalization;
using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Tests;

/// <summary>
/// 実フレームでの世界戦闘力・総合世界戦闘力の読み取り（TC-13e）。READY to FIGHT のパネルが写ったフレーム画像のパスを
/// <c>SMASHSNAPSHOT_GSP_FRAME</c> に、読めるべき値を <c>SMASHSNAPSHOT_GSP_FRAME_EXPECTED</c>（「世界戦闘力,総合」の数字）に入れたときだけ実行する。
/// 実データの値はテストコードに書かない。
/// </summary>
public sealed class GspOcrRealFrameTests
{
    [GspFrameFact]
    public async Task Reads_fighter_gsp_and_total_from_their_own_rows()
    {
        var expected = Environment.GetEnvironmentVariable(GspFrameFactAttribute.ExpectedVariable)!
            .Split(',')
            .Select(v => long.Parse(v.Trim(), CultureInfo.InvariantCulture))
            .ToArray();

        var (values, raw) = await new GspOcrService().ReadAsync(GspFrameFactAttribute.FramePath);

        Assert.True(values == new GspValues(expected[0], expected[1]), $"読めた値 {values}（{raw}）");
    }
}

/// <summary>実フレームの画像と期待値が環境変数で渡されたときだけ実行する。</summary>
public sealed class GspFrameFactAttribute : FactAttribute
{
    public const string FrameVariable = "SMASHSNAPSHOT_GSP_FRAME";
    public const string ExpectedVariable = "SMASHSNAPSHOT_GSP_FRAME_EXPECTED";

    public GspFrameFactAttribute()
    {
        var path = Environment.GetEnvironmentVariable(FrameVariable);
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)
            || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ExpectedVariable)))
        {
            Skip = $"{FrameVariable} と {ExpectedVariable} を設定したときだけ実行する結合テスト";
        }
    }

    /// <summary>設定されたフレーム画像のパス。</summary>
    public static string FramePath => Environment.GetEnvironmentVariable(FrameVariable)!;
}
