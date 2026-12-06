using System.Net;
using System.Text.RegularExpressions;

namespace MovieWeb.Helpers;

public static partial class SeoTextHelper
{
    public const double VietnameseAccentThreshold = 0.03;

    private static readonly string[] BannedAiPhrases =
    [
        "là một ai",
        "tôi là ai",
        "với tư cách là một",
        "as an ai",
        "trí tuệ nhân tạo",
        "mô hình ngôn ngữ"
    ];

    public static string StripHtml(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var decoded = WebUtility.HtmlDecode(HtmlTagRegex().Replace(raw, " "));
        return MultiSpaceRegex().Replace(decoded, " ").Trim();
    }

    public static string GetSourceDescription(string? description, string? content)
    {
        var primary = StripHtml(description);
        return primary.Length > 0 ? primary : StripHtml(content);
    }

    public static bool HasVietnameseAccents(string? text) =>
        !string.IsNullOrWhiteSpace(text) && VietnameseAccentRegex().IsMatch(text);

    public static double VietnameseAccentRatio(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0;
        var totalLetters = 0;
        foreach (var ch in text)
        {
            if (char.IsLetter(ch)) totalLetters++;
        }
        if (totalLetters == 0) return 0;
        var accented = VietnameseAccentRegex().Matches(text).Count;
        return (double)accented / totalLetters;
    }

    public static bool IsVietnamese(string? text) =>
        !string.IsNullOrWhiteSpace(text) && VietnameseAccentRatio(text) >= VietnameseAccentThreshold;

    public static bool NeedsTranslation(string? description, string? content)
    {
        var source = GetSourceDescription(description, content);
        if (source.Length < 5) return false;
        var totalLetters = source.Count(char.IsLetter);
        return totalLetters > 0 && VietnameseAccentRatio(source) < VietnameseAccentThreshold;
    }

    public static bool ContainsEmoji(string? text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        foreach (var ch in text)
        {
            if (char.IsSurrogate(ch)) return true;
            if (ch is >= '\u2600' and <= '\u27BF' or '\uFE0F') return true;
        }
        return false;
    }

    public static bool ValidateTranslation(string sourcePlain, string? translated, out string cleaned, out string reason)
    {
        cleaned = string.Empty;
        if (string.IsNullOrWhiteSpace(translated))
        {
            reason = "Kết quả dịch rỗng.";
            return false;
        }

        cleaned = MultiSpaceRegex().Replace(translated, " ").Trim();
        if (!HasVietnameseAccents(cleaned) || VietnameseAccentRatio(cleaned) < VietnameseAccentThreshold)
        {
            reason = "Bản dịch không có đủ dấu tiếng Việt.";
            return false;
        }

        var minLen = (int)Math.Floor(sourcePlain.Length * 0.5);
        var maxLen = (int)Math.Ceiling(sourcePlain.Length * 2.0);
        if (cleaned.Length < minLen || cleaned.Length > maxLen)
        {
            reason = $"Độ dài bản dịch ({cleaned.Length}) ngoài khoảng 50–200% bản gốc ({sourcePlain.Length}).";
            return false;
        }

        if (cleaned.Contains("http", StringComparison.OrdinalIgnoreCase)
            || cleaned.Contains('<')
            || cleaned.Contains('>'))
        {
            reason = "Bản dịch chứa URL hoặc thẻ HTML.";
            return false;
        }

        if (cleaned.Contains("moonphim", StringComparison.OrdinalIgnoreCase))
        {
            reason = "Bản dịch nhắc tên thương hiệu MoonPhim.";
            return false;
        }

        if (ContainsEmoji(cleaned))
        {
            reason = "Bản dịch chứa emoji.";
            return false;
        }

        foreach (var phrase in BannedAiPhrases)
        {
            if (cleaned.Contains(phrase, StringComparison.OrdinalIgnoreCase))
            {
                reason = $"Bản dịch chứa cụm từ máy móc: '{phrase}'.";
                return false;
            }
        }

        reason = string.Empty;
        return true;
    }

    [GeneratedRegex(@"[àáạảãâầấậẩẫăằắặẳẵèéẹẻẽêềếệểễìíịỉĩòóọỏõôồốộổỗơờớợởỡùúụủũưừứựửữỳýỵỷỹđ]", RegexOptions.IgnoreCase)]
    private static partial Regex VietnameseAccentRegex();

    [GeneratedRegex(@"<[^>]*>")]
    private static partial Regex HtmlTagRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex MultiSpaceRegex();
}
