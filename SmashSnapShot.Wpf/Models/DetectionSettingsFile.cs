using System.Globalization;
using System.IO;
using System.Xml;
using System.Xml.Linq;

namespace SmashSnapShot.Wpf.Models;

/// <summary>設定ファイル（setting.xml）から読み込んだ検出の設定。</summary>
public sealed record DetectionSettings(DetectionProfile Profile, DetectionParameters Custom);

/// <summary>設定ファイルを読み込めなかった（壊れている・値が範囲外など）。<see cref="Exception.Message"/> は利用者向けの理由。</summary>
public sealed class DetectionSettingsFileException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// 検出の設定（プロファイルと詳細パラメータ）を設定ファイル（XML）に書き出し・読み込む（SCR-19。純粋ロジック）。
/// 他の PC への持ち出しや控えに使う。読み込みは全項目を確かめてから返し、1 つでも不正なら何も返さない（部分的に変えない）。
/// 書かれていない項目は標準の値にする。
/// </summary>
public static class DetectionSettingsFile
{
    /// <summary>既定のファイル名。</summary>
    public const string DefaultFileName = "setting.xml";

    // 画面のスライダーと同じ範囲（設定画面の詳細パラメータ）
    private static readonly (string Name, string Label, int Min, int Max)[] Ranges =
    [
        (nameof(DetectionParameters.SilenceThresholdDb), "無音とみなす音量", -90, -20),
        (nameof(DetectionParameters.SilenceHoldMs), "無音の最短継続", 0, 2000),
        (nameof(DetectionParameters.BlackScanSeconds), "試合冒頭の走査", 5, 120),
        (nameof(DetectionParameters.BlackHoldMs), "暗転の最短継続", 10, 1000),
        (nameof(DetectionParameters.BattleMinSeconds), "試合とみなす長さ", 5, 120),
    ];

    private const string RootName = "SmashSnapShotSettings";
    private const string DetectionName = "Detection";
    private const string ProfileName = "Profile";
    private const int FormatVersion = 1;

    // 設定ファイルとしてありえない大きさは読まない
    private const long MaxFileBytes = 64 * 1024;

    /// <summary>XML の文字列にする。</summary>
    public static string ToXml(DetectionProfile profile, DetectionParameters custom)
    {
        var p = custom;
        var document = new XDocument(
            new XDeclaration("1.0", "utf-8", null),
            new XComment(" SmashSnapShot の検出の設定。設定 › 検出 の「読み込む…」で読み込めます。 "),
            new XElement(RootName, new XAttribute("version", FormatVersion),
                new XElement(DetectionName,
                    new XElement(ProfileName, DetectionProfiles.ToToken(profile)),
                    Element(nameof(p.SilenceEnabled), p.SilenceEnabled),
                    Element(nameof(p.SilenceThresholdDb), p.SilenceThresholdDb),
                    Element(nameof(p.SilenceHoldMs), p.SilenceHoldMs),
                    Element(nameof(p.BlackEnabled), p.BlackEnabled),
                    Element(nameof(p.BlackScanSeconds), p.BlackScanSeconds),
                    Element(nameof(p.BlackHoldMs), p.BlackHoldMs),
                    Element(nameof(p.BattleMinSeconds), p.BattleMinSeconds))));
        return document.Declaration + Environment.NewLine + document;
    }

    /// <summary>ファイルに書き出す（UTF-8）。</summary>
    public static void Write(string path, DetectionProfile profile, DetectionParameters custom) =>
        File.WriteAllText(path, ToXml(profile, custom), new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

    /// <summary>ファイルから読み込む。読めない・不正なら <see cref="DetectionSettingsFileException"/>。</summary>
    public static DetectionSettings Read(string path)
    {
        try
        {
            if (new FileInfo(path).Length > MaxFileBytes)
            {
                throw new DetectionSettingsFileException("設定ファイルが大きすぎます。SmashSnapShot で書き出した setting.xml を選んでください。");
            }

            return Parse(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new DetectionSettingsFileException("設定ファイルを開けませんでした。ほかのアプリで開いていないか確かめてください。", ex);
        }
    }

    /// <summary>XML の文字列を読む。不正なら <see cref="DetectionSettingsFileException"/>。</summary>
    public static DetectionSettings Parse(string xml)
    {
        XDocument document;
        try
        {
            // 外部の定義（DTD）は読まない
            using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            document = XDocument.Load(reader);
        }
        catch (XmlException ex)
        {
            throw new DetectionSettingsFileException("設定ファイルの形式が正しくありません（XML として読めません）。", ex);
        }

        var detection = document.Root is { Name.LocalName: RootName } root ? root.Element(DetectionName) : null;
        if (detection is null)
        {
            throw new DetectionSettingsFileException("SmashSnapShot の設定ファイルではありません（検出の設定が見つかりません）。");
        }

        var defaults = DetectionProfiles.Defaults;
        var profileText = detection.Element(ProfileName)?.Value.Trim();
        var profile = profileText is null ? DetectionProfile.Standard
            : DetectionProfiles.FromToken(profileText)
              ?? throw new DetectionSettingsFileException($"検出プロファイル「{profileText}」は使えません（standard・silence_only・black_only・custom のどれか）。");

        var custom = new DetectionParameters(
            Bool(detection, nameof(defaults.SilenceEnabled), defaults.SilenceEnabled),
            Int(detection, nameof(defaults.SilenceThresholdDb), defaults.SilenceThresholdDb),
            Int(detection, nameof(defaults.SilenceHoldMs), defaults.SilenceHoldMs),
            Bool(detection, nameof(defaults.BlackEnabled), defaults.BlackEnabled),
            Int(detection, nameof(defaults.BlackScanSeconds), defaults.BlackScanSeconds),
            Int(detection, nameof(defaults.BlackHoldMs), defaults.BlackHoldMs),
            Int(detection, nameof(defaults.BattleMinSeconds), defaults.BattleMinSeconds));
        if (!custom.SilenceEnabled && !custom.BlackEnabled)
        {
            throw new DetectionSettingsFileException("無音と暗転の両方がオフになっています。少なくとも一方をオンにしてください。");
        }

        return new DetectionSettings(profile, custom);
    }

    private static XElement Element(string name, bool value) => new(name, value ? "true" : "false");

    private static XElement Element(string name, int value) => new(name, value.ToString(CultureInfo.InvariantCulture));

    private static bool Bool(XElement parent, string name, bool fallback)
    {
        var text = parent.Element(name)?.Value.Trim();
        return text switch
        {
            null => fallback,
            "true" or "True" or "1" => true,
            "false" or "False" or "0" => false,
            _ => throw new DetectionSettingsFileException($"{name} の値「{text}」は使えません（true か false）。"),
        };
    }

    private static int Int(XElement parent, string name, int fallback)
    {
        var text = parent.Element(name)?.Value.Trim();
        if (text is null)
        {
            return fallback;
        }

        var (_, label, min, max) = Ranges.Single(r => r.Name == name);
        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) || value < min || value > max)
        {
            throw new DetectionSettingsFileException($"{label}（{name}）の値「{text}」は使えません（{min}〜{max} の整数）。");
        }

        return value;
    }
}
