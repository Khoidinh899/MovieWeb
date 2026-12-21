using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;

namespace MovieWeb.Helpers;

public static partial class SeoMetadata
{
    public const string BaseUrl = "https://moonphim.me";

    public static string Canonical(HttpRequest request)
    {
        var path = request.Path.ToUriComponent();
        if (string.IsNullOrEmpty(path)) path = "/";
        // Một trang chỉ có một URL chuẩn: bỏ "/" cuối, gộp các route MVC mặc định về route công khai.
        if (path.Length > 1) path = path.TrimEnd('/');
        path = AliasPath(path) ?? path;
        // SEO v3: mỗi phim chỉ một URL chính tắc. Trang tập /phim/{slug}/tap-... (để xem phim) trỏ canonical về /phim/{slug}.
        if (path.StartsWith("/phim/", StringComparison.OrdinalIgnoreCase))
        {
            var slugEnd = path.IndexOf('/', "/phim/".Length);
            if (slugEnd > 0) path = path[..slugEnd];
            return BaseUrl + path;
        }
        var url = BaseUrl + path;
        // Chỉ tham số phân trang tạo trang riêng; mọi tham số khác (bộ lọc, sắp xếp, ?url=, tracking…) không phải URL chính tắc.
        var pageValue = request.Query["page"].ToString();
        if (int.TryParse(pageValue, out var page) && page > 1)
            url = QueryHelpers.AddQueryString(url, "page", page.ToString(CultureInfo.InvariantCulture));
        return url;
    }

    /// <summary>
    /// Đường dẫn MVC mặc định trùng nội dung với route công khai (vd /TrangChu = /trang-chu, /Home/Index = /).
    /// Trả về URL chuẩn, hoặc null nếu không phải alias.
    /// </summary>
    public static string? AliasPath(string path) => path.TrimEnd('/').ToLowerInvariant() switch
    {
        "/home" or "/home/index" => "/",
        // Trang chủ thật ở "/"; /trang-chu (URL cũ) và /TrangChu gộp về "/" bằng 301.
        "/trang-chu" or "/trangchu" or "/trangchu/index" or "/trangchu/trangchu" => "/",
        "/phim-moi" or "/the-loai/phim-moi" => "/the-loai/phim-moi-cap-nhat",
        "/the-loai/phim-trending" => "/phim-trending",
        _ => null
    };

    public static bool NoIndex(HttpRequest request)
    {
        var path = request.Path;
        if (new[] { "/tim-kiem", "/user", "/auth", "/account", "/admin", "/payment", "/hangfire", "/watchparty", "/home/error" }
            .Any(prefix => path.StartsWithSegments(prefix, StringComparison.OrdinalIgnoreCase))) return true;
        // Keep paginated catalogs indexable; arbitrary filter combinations are not landing pages.
        var catalog = path.StartsWithSegments("/the-loai") || path.StartsWithSegments("/quoc-gia");
        return catalog && request.Query.Any(q => !IsTracking(q.Key)
            && !q.Key.Equals("page", StringComparison.OrdinalIgnoreCase));
    }

    public const int MaxMovieTitleLength = 65;

    public static string MovieTitle(string name, string? originalName, int? year, string? language, string? episodeName = null)
    {
        const string brand = " | MoonPhim";
        var cleanName = Spaces().Replace((name ?? "Phim").Trim(), " ");
        if (cleanName.Length == 0) cleanName = "Phim";

        var baseName = cleanName.StartsWith("Phim ", StringComparison.OrdinalIgnoreCase)
            ? cleanName
            : $"Phim {cleanName}";

        var yearPart = year is > 1900 ? $" ({year})" : "";

        var epClean = Spaces().Replace((episodeName ?? "").Trim(), " ");
        if (epClean.StartsWith("Tập ", StringComparison.OrdinalIgnoreCase))
            epClean = epClean[4..].Trim();
        var epPart = epClean.Length > 0 ? $" – Tập {epClean}" : "";

        var hasDub = !string.IsNullOrWhiteSpace(language)
            && (language.Contains("thuyết minh", StringComparison.OrdinalIgnoreCase)
                || language.Contains("thuyet minh", StringComparison.OrdinalIgnoreCase));

        // 1. Đầy đủ: Phim {Tên} ({Năm}) [– Tập N] Vietsub [Thuyết Minh] | MoonPhim
        if (hasDub)
        {
            var fullDub = $"{baseName}{yearPart}{epPart} Vietsub Thuyết Minh{brand}";
            if (fullDub.Length <= MaxMovieTitleLength) return fullDub;
        }

        // 2. Bỏ " Thuyết Minh"
        var withYear = $"{baseName}{yearPart}{epPart} Vietsub{brand}";
        if (withYear.Length <= MaxMovieTitleLength) return withYear;

        // 3. Bỏ năm
        var withoutYear = $"{baseName}{epPart} Vietsub{brand}";
        if (withoutYear.Length <= MaxMovieTitleLength) return withoutYear;

        // 4. Cắt tên phim ở ranh giới từ + "…"
        var suffix = $"{epPart} Vietsub{brand}";
        if (suffix.Length >= MaxMovieTitleLength - 4)
        {
            suffix = $"{epPart}{brand}";
            if (suffix.Length >= MaxMovieTitleLength - 4)
                suffix = brand;
        }

        var budget = MaxMovieTitleLength - suffix.Length;
        var truncatedName = TruncateAtWord(baseName, budget);
        return $"{truncatedName}{suffix}";
    }

    /// <summary>
    /// Meta description cho trang phim theo thứ tự ưu tiên:
    /// 1. SeoIntro (khi approved) → 2. DescriptionVi → 3. Description → 4. Content.
    /// Mở đầu bằng "Xem phim {Tên} ({Năm}): " khi còn chỗ; độ dài mục tiêu 140–160 ký tự, cắt ở ranh giới từ.
    /// Nếu mô tả gốc chưa có dấu tiếng Việt (tiếng Anh chưa kịp dịch), dùng tóm tắt tiếng Việt từ dữ liệu thật của phim.
    /// </summary>
    public static string MovieDescription(
        string? seoIntro,
        string? seoIntroStatus,
        string? descriptionVi,
        string? description,
        string? content,
        string name,
        int? year,
        string fallbackVi)
    {
        var approvedIntro = string.Equals(seoIntroStatus, "approved", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(seoIntro)
            ? SeoTextHelper.StripHtml(seoIntro)
            : string.Empty;

        string chosen;
        if (approvedIntro.Length > 0)
        {
            chosen = approvedIntro;
        }
        else
        {
            var vi = SeoTextHelper.StripHtml(descriptionVi);
            if (vi.Length > 0)
            {
                chosen = vi;
            }
            else
            {
                var raw = SeoTextHelper.GetSourceDescription(description, content);
                chosen = raw.Length > 0 && SeoTextHelper.IsVietnamese(raw)
                    ? raw
                    : SeoTextHelper.StripHtml(fallbackVi);
            }
        }

        var cleanName = Spaces().Replace((name ?? "Phim").Trim(), " ");
        var prefix = $"Xem phim {cleanName}{(year is > 1900 ? $" ({year})" : "")}";

        var text = chosen;
        if (text.Length == 0)
        {
            text = SeoTextHelper.StripHtml(fallbackVi);
        }

        if (!text.StartsWith("Xem phim ", StringComparison.OrdinalIgnoreCase) && prefix.Length + 2 <= 65)
        {
            text = $"{prefix}: {text}";
        }

        // Bảo đảm mô tả không quá ngắn (< 105 ký tự) bằng thông tin tiếng Việt từ dữ liệu phim
        if (text.Length < 105)
        {
            var cleanFallback = SeoTextHelper.StripHtml(fallbackVi);
            if (cleanFallback.Length > 0 && !text.Contains(cleanFallback, StringComparison.OrdinalIgnoreCase))
            {
                text = $"{text.TrimEnd('.', ' ')} — {cleanFallback}";
            }
        }

        if (text.Length <= 160) return text;
        return TruncateAtWord(text, 160, minWordBreak: 139);
    }

    public static string Description(string? description, string? content, string fallback)
    {
        var source = string.IsNullOrWhiteSpace(description) ? content : description;
        var text = WebUtility.HtmlDecode(Tags().Replace(source ?? "", " "));
        text = Spaces().Replace(text, " ").Trim();
        if (string.IsNullOrEmpty(text)) text = fallback;
        if (text.Length <= 180) return text;
        var end = text.LastIndexOf(' ', 177);
        return text[..(end > 100 ? end : 177)].TrimEnd() + "…";
    }

    private static string TruncateAtWord(string text, int maxLength, int? minWordBreak = null)
    {
        if (text.Length <= maxLength) return text;
        var limit = Math.Max(1, maxLength - 1);
        var cut = text.LastIndexOf(' ', limit);
        var minCut = minWordBreak ?? Math.Max(1, limit / 2);
        var end = cut >= minCut ? cut : limit;
        return text[..end].TrimEnd(' ', ',', ';', ':', '-', '–', '.') + "…";
    }

    public static bool IsTrailer(string? source) => Uri.TryCreate(source, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && string.IsNullOrEmpty(uri.UserInfo)
        && new[] { "youtube.com", "www.youtube.com", "youtu.be", "vimeo.com", "www.vimeo.com" }
            .Contains(uri.Host, StringComparer.OrdinalIgnoreCase)
        && uri.AbsolutePath != "/";

    private static bool IsTracking(string key) => key.StartsWith("utm_", StringComparison.OrdinalIgnoreCase)
        || new[] { "gclid", "fbclid", "msclkid" }.Contains(key, StringComparer.OrdinalIgnoreCase);

    [GeneratedRegex(@"<[^>]*>")]
    private static partial Regex Tags();
    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
