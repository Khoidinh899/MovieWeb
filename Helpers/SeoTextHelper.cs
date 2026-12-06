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
        "với tư cách là một ai",
        "với tư cách là một trợ lý",
        "as an ai",
        "mô hình ngôn ngữ"
    ];

    public static int CountWords(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0;
        return text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
    }

    public static string NormalizeIntroParagraphs(string raw)
    {
        var normalized = raw.Replace("\r\n", "\n").Replace('\r', '\n');
        var paragraphs = normalized
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => MultiSpaceRegex().Replace(p, " ").Trim())
            .Where(p => p.Length > 0);
        return string.Join("\n\n", paragraphs);
    }

    public static List<string> TokenizeWords(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];
        var list = new List<string>();
        foreach (Match m in WordTokenRegex().Matches(text.ToLowerInvariant()))
        {
            list.Add(m.Value);
        }
        return list;
    }

    public static string OpeningSignature(string? text, int wordCount = 8)
    {
        var tokens = TokenizeWords(text);
        if (tokens.Count == 0) return string.Empty;
        return string.Join(" ", tokens.Take(wordCount));
    }

    public static bool HasConsecutiveOverlap(string intro, string? sourceDescription, int ngramSize = 12)
    {
        if (string.IsNullOrWhiteSpace(sourceDescription)) return false;
        var sourceTokens = TokenizeWords(sourceDescription);
        var introTokens = TokenizeWords(intro);
        if (sourceTokens.Count < ngramSize || introTokens.Count < ngramSize) return false;

        var sourceGrams = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i <= sourceTokens.Count - ngramSize; i++)
        {
            sourceGrams.Add(string.Join(" ", sourceTokens.GetRange(i, ngramSize)));
        }

        for (var i = 0; i <= introTokens.Count - ngramSize; i++)
        {
            var gram = string.Join(" ", introTokens.GetRange(i, ngramSize));
            if (sourceGrams.Contains(gram)) return true;
        }
        return false;
    }

    /// <summary>
    /// Tìm các cụm từ viết hoa liền nhau từ 2 chữ trở lên không xuất hiện trong dữ liệu JSON nguồn
    /// để chặn AI bịa tên diễn viên, đạo diễn, giải thưởng hay địa danh.
    /// </summary>
    public static List<string> FindUnrecognizedCapitalizedPhrases(string intro, string jsonCorpus)
    {
        var unrecognized = new List<string>();
        if (string.IsNullOrWhiteSpace(intro)) return unrecognized;

        var normalizedCorpus = MultiSpaceRegex().Replace(jsonCorpus + " MoonPhim", " ");

        // Tách thành từng câu theo dấu kết thúc câu / xuống dòng để phân biệt chữ đầu câu.
        var sentences = SentenceSplitRegex().Split(intro);
        foreach (var rawSentence in sentences)
        {
            var sentence = rawSentence.Trim();
            if (sentence.Length == 0) continue;

            // Tách tiếp theo dấu ngắt vế câu (phẩy, chấm phẩy, hai chấm, ngoặc, gạch ngang dài)
            var clauses = ClauseSplitRegex().Split(sentence);
            for (var clauseIdx = 0; clauseIdx < clauses.Length; clauseIdx++)
            {
                var words = clauses[clauseIdx].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                var run = new List<string>();
                var runStartsSentence = false;

                void FlushRun()
                {
                    if (run.Count >= 2 && !IsCapitalizedRunRecognized(run, runStartsSentence, normalizedCorpus))
                    {
                        unrecognized.Add(string.Join(" ", run));
                    }
                    run.Clear();
                    runStartsSentence = false;
                }

                for (var i = 0; i < words.Length; i++)
                {
                    var cleaned = words[i].Trim('"', '\'', '“', '”', '‘', '’', '(', ')', '[', ']', ',', '.', ';', ':', '!', '?');
                    var isCap = cleaned.Length > 0 && char.IsLetter(cleaned[0]) && char.IsUpper(cleaned[0]);
                    if (isCap)
                    {
                        if (run.Count == 0)
                        {
                            runStartsSentence = clauseIdx == 0 && i == 0;
                        }
                        run.Add(cleaned);
                    }
                    else
                    {
                        FlushRun();
                    }
                }
                FlushRun();
            }
        }

        return unrecognized;
    }

    private static bool IsCapitalizedRunRecognized(List<string> run, bool runStartsSentence, string normalizedCorpus)
    {
        var n = run.Count;
        var full = string.Join(" ", run);
        if (normalizedCorpus.Contains(full, StringComparison.OrdinalIgnoreCase)) return true;

        // Cho phép tách cụm thành các thực thể hợp lệ đứng cạnh nhau trong JSON (vd: "Âu Mỹ" + "Ám Ảnh"),
        // hoặc bỏ từ đầu câu (vd: "Trong" + "Titanic").
        var canCover = new bool[n + 1];
        canCover[0] = true;
        if (runStartsSentence) canCover[1] = true;

        for (var i = 0; i < n; i++)
        {
            if (!canCover[i]) continue;
            for (var len = 1; i + len <= n; len++)
            {
                var segment = len == 1 ? run[i] : string.Join(" ", run.GetRange(i, len));
                var matched = len >= 2
                    ? normalizedCorpus.Contains(segment, StringComparison.OrdinalIgnoreCase)
                    : ContainsWholeWord(normalizedCorpus, segment);
                if (matched) canCover[i + len] = true;
            }
        }
        return canCover[n];
    }

    private static bool ContainsWholeWord(string corpus, string word)
    {
        var idx = 0;
        while ((idx = corpus.IndexOf(word, idx, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            var leftOk = idx == 0 || !char.IsLetterOrDigit(corpus[idx - 1]);
            var rightPos = idx + word.Length;
            var rightOk = rightPos >= corpus.Length || !char.IsLetterOrDigit(corpus[rightPos]);
            if (leftOk && rightOk) return true;
            idx += word.Length;
        }
        return false;
    }

    public static bool ValidateSeoIntro(
        string? intro,
        string? sourceDescription,
        string jsonCorpus,
        ISet<string>? existingOpenings,
        out string cleaned,
        out string reason,
        out bool isDuplicateOpening)
    {
        cleaned = string.Empty;
        isDuplicateOpening = false;

        if (string.IsNullOrWhiteSpace(intro))
        {
            reason = "Nội dung giới thiệu rỗng.";
            return false;
        }

        cleaned = NormalizeIntroParagraphs(intro);

        if (!HasVietnameseAccents(cleaned) || VietnameseAccentRatio(cleaned) < VietnameseAccentThreshold)
        {
            reason = "Nội dung không có đủ dấu tiếng Việt.";
            return false;
        }

        var wordCount = CountWords(cleaned);
        if (wordCount < 100 || wordCount > 250)
        {
            reason = $"Số chữ ({wordCount}) ngoài khoảng cho phép 100–250.";
            return false;
        }

        if (cleaned.Contains("http", StringComparison.OrdinalIgnoreCase)
            || cleaned.Contains('<')
            || cleaned.Contains('>'))
        {
            reason = "Chứa URL hoặc thẻ HTML.";
            return false;
        }

        if (ContainsEmoji(cleaned))
        {
            reason = "Chứa emoji.";
            return false;
        }

        if (cleaned.Contains("xem phim miễn phí", StringComparison.OrdinalIgnoreCase))
        {
            reason = "Chứa cụm từ quảng cáo 'xem phim miễn phí'.";
            return false;
        }

        foreach (var phrase in BannedAiPhrases)
        {
            if (cleaned.Contains(phrase, StringComparison.OrdinalIgnoreCase))
            {
                reason = $"Chứa cụm từ AI máy móc: '{phrase}'.";
                return false;
            }
        }

        var src = sourceDescription ?? string.Empty;
        if (cleaned.Contains("imdb", StringComparison.OrdinalIgnoreCase)
            && !src.Contains("imdb", StringComparison.OrdinalIgnoreCase))
        {
            reason = "Nhắc tới IMDb dù không có trong mô tả nguồn.";
            return false;
        }

        if (cleaned.Contains("oscar", StringComparison.OrdinalIgnoreCase)
            && !src.Contains("oscar", StringComparison.OrdinalIgnoreCase))
        {
            reason = "Nhắc tới Oscar dù không có trong mô tả nguồn.";
            return false;
        }

        var unknownCaps = FindUnrecognizedCapitalizedPhrases(cleaned, jsonCorpus);
        if (unknownCaps.Count > 0)
        {
            reason = $"Có cụm viết hoa nghi không thuộc dữ liệu nguồn: {string.Join(", ", unknownCaps.Take(5))}.";
            return false;
        }

        if (HasConsecutiveOverlap(cleaned, src, 12))
        {
            reason = "Trùng chuỗi từ 12 từ liên tiếp trở lên với mô tả nguồn.";
            return false;
        }

        if (existingOpenings != null)
        {
            var opening = OpeningSignature(cleaned, 8);
            if (opening.Length > 0 && existingOpenings.Contains(opening))
            {
                isDuplicateOpening = true;
                reason = $"Câu mở đầu (8 từ đầu) bị trùng: '{opening}'.";
                return false;
            }
        }

        reason = string.Empty;
        return true;
    }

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

    [GeneratedRegex(@"[\p{L}\p{N}]+")]
    private static partial Regex WordTokenRegex();

    [GeneratedRegex(@"[.!?\n]+")]
    private static partial Regex SentenceSplitRegex();

    [GeneratedRegex(@"[,;:()\[\]—–/]+")]
    private static partial Regex ClauseSplitRegex();
}
