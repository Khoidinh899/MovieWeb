using MovieWeb.Services.Interfaces;

namespace MovieWeb.Helpers;

/// <summary>
/// Cấu hình job SEO (dịch mô tả, viết giới thiệu, tự duyệt) quản lý trong /Admin/SeoContent.
/// Lưu ở bảng SiteSettings; chưa có dòng thì lấy mặc định từ appsettings/env.
/// </summary>
public sealed record SeoJobSettings(
    bool TranslateEnabled,
    bool IntroEnabled,
    bool AutoApproveEnabled,
    int AutoApproveMaxPerDay,
    int TranslatePerRun,
    int IntroPerRun)
{
    public const string KeyTranslateEnabled = "seo.jobs.translate.enabled";
    public const string KeyIntroEnabled = "seo.jobs.intro.enabled";
    public const string KeyAutoApproveEnabled = "seo.autoapprove.enabled";
    public const string KeyAutoApproveMaxPerDay = "seo.autoapprove.maxPerDay";
    public const string KeyTranslatePerRun = "seo.translate.perRun";
    public const string KeyIntroPerRun = "seo.intro.perRun";
    public const string KeyExcludedGenres = "seo.intro.excludedGenres";

    /// <summary>
    /// Thể loại bị nguồn VSMov gắn tràn lan/sai (thống kê production 06/12/2026: "Phim Nhạc" gắn cho 1.356 phim, phần lớn là
    /// phim hành động/hình sự như John Wick; "Tình Bạn" 681 phim, phần lớn là phim tình cảm như Titanic). Không đưa vào intro.
    /// </summary>
    public static readonly IReadOnlyList<string> DefaultExcludedGenres = ["Phim Nhạc", "Âm Nhạc", "Tình Bạn"];
    public const int ExcludedGenresMaxCount = 30, ExcludedGenreMaxLength = 100;

    /// <summary>Thể loại không gửi cho Gemini và không được nhắc trong intro (trừ khi mô tả nguồn có).</summary>
    public IReadOnlyList<string> ExcludedGenres { get; init; } = DefaultExcludedGenres;

    public const int MaxPerDayMin = 0, MaxPerDayMax = 200, MaxPerDayRecommended = 50;
    public const int TranslatePerRunMin = 1, TranslatePerRunMax = 200;
    public const int IntroPerRunMin = 1, IntroPerRunMax = 50;

    /// <summary>Tự duyệt thật sự hoạt động: bật và hạn mức ngày &gt; 0.</summary>
    public bool AutoApproveActive => AutoApproveEnabled && AutoApproveMaxPerDay > 0;

    public static SeoJobSettings Defaults(IConfiguration configuration)
    {
        var jobs = configuration.GetValue("FeatureFlags:SeoContentJobs", false);
        return new SeoJobSettings(
            TranslateEnabled: jobs,
            IntroEnabled: jobs,
            AutoApproveEnabled: configuration.GetValue("FeatureFlags:SeoIntroAutoApprove", false),
            AutoApproveMaxPerDay: Math.Clamp(configuration.GetValue("Seo:AutoApproveMaxPerDay", MaxPerDayRecommended), MaxPerDayMin, MaxPerDayMax),
            TranslatePerRun: TranslatePerRunMax,
            IntroPerRun: IntroPerRunMax);
    }

    public static async Task<SeoJobSettings> LoadAsync(ISiteSettingsService settings, IConfiguration configuration)
    {
        var d = Defaults(configuration);
        return new SeoJobSettings(
            TranslateEnabled: await settings.GetAsync<bool?>(KeyTranslateEnabled) ?? d.TranslateEnabled,
            IntroEnabled: await settings.GetAsync<bool?>(KeyIntroEnabled) ?? d.IntroEnabled,
            AutoApproveEnabled: await settings.GetAsync<bool?>(KeyAutoApproveEnabled) ?? d.AutoApproveEnabled,
            AutoApproveMaxPerDay: Math.Clamp(await settings.GetAsync<int?>(KeyAutoApproveMaxPerDay) ?? d.AutoApproveMaxPerDay, MaxPerDayMin, MaxPerDayMax),
            TranslatePerRun: Math.Clamp(await settings.GetAsync<int?>(KeyTranslatePerRun) ?? d.TranslatePerRun, TranslatePerRunMin, TranslatePerRunMax),
            IntroPerRun: Math.Clamp(await settings.GetAsync<int?>(KeyIntroPerRun) ?? d.IntroPerRun, IntroPerRunMin, IntroPerRunMax))
        {
            ExcludedGenres = NormalizeGenres(await settings.GetAsync<List<string>>(KeyExcludedGenres)) is { } stored
                ? stored
                : DefaultExcludedGenres
        };
    }

    /// <summary>Tách chuỗi admin nhập (phân cách bằng dấu phẩy hoặc xuống dòng) thành danh sách thể loại.</summary>
    public static List<string> ParseGenres(string? input) =>
        NormalizeGenres((input ?? string.Empty).Split([',', '\n', '\r', ';'], StringSplitOptions.RemoveEmptyEntries)) ?? [];

    private static List<string>? NormalizeGenres(IEnumerable<string>? genres)
    {
        if (genres == null) return null;
        return genres
            .Select(g => (g ?? string.Empty).Trim())
            .Where(g => g.Length > 0 && g.Length <= ExcludedGenreMaxLength)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(ExcludedGenresMaxCount)
            .ToList();
    }

    /// <summary>Kiểm giá trị từ form (không tin client). Trả về thông báo lỗi tiếng Việt, hoặc null nếu hợp lệ.</summary>
    public static string? Validate(int autoApproveMaxPerDay, int translatePerRun, int introPerRun)
    {
        if (autoApproveMaxPerDay < MaxPerDayMin || autoApproveMaxPerDay > MaxPerDayMax)
            return $"Số bài tự duyệt mỗi ngày phải từ {MaxPerDayMin} đến {MaxPerDayMax}.";
        if (translatePerRun < TranslatePerRunMin || translatePerRun > TranslatePerRunMax)
            return $"Số phim dịch mỗi lượt phải từ {TranslatePerRunMin} đến {TranslatePerRunMax}.";
        if (introPerRun < IntroPerRunMin || introPerRun > IntroPerRunMax)
            return $"Số phim viết giới thiệu mỗi lượt phải từ {IntroPerRunMin} đến {IntroPerRunMax}.";
        return null;
    }

    public async Task SaveAsync(ISiteSettingsService settings)
    {
        await settings.SetAsync(KeyTranslateEnabled, TranslateEnabled);
        await settings.SetAsync(KeyIntroEnabled, IntroEnabled);
        await settings.SetAsync(KeyAutoApproveEnabled, AutoApproveEnabled);
        await settings.SetAsync(KeyAutoApproveMaxPerDay, AutoApproveMaxPerDay);
        await settings.SetAsync(KeyTranslatePerRun, TranslatePerRun);
        await settings.SetAsync(KeyIntroPerRun, IntroPerRun);
        await settings.SetAsync(KeyExcludedGenres, ExcludedGenres.ToList());
    }

    public string Describe() =>
        $"dịch={(TranslateEnabled ? "bật" : "tắt")}, viết={(IntroEnabled ? "bật" : "tắt")}, tự duyệt={(AutoApproveEnabled ? "bật" : "tắt")}, " +
        $"tự duyệt/ngày={AutoApproveMaxPerDay}, dịch/lượt={TranslatePerRun}, viết/lượt={IntroPerRun}, " +
        $"thể loại loại khỏi intro=[{string.Join(", ", ExcludedGenres)}]";
}
