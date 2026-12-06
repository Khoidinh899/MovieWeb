using System.Diagnostics;
using System.Net;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using MovieWeb.Data;
using MovieWeb.Helpers;
using MovieWeb.Services;
using MovieWeb.Services.Interfaces;

namespace MovieWeb.Jobs;

public sealed record SeoJobRunResult(int Processed, int Succeeded, int Skipped, int Errors, bool StoppedEarly);

public sealed class SeoTranslateDescriptionJob
{
    public const string RecurringJobId = "seo-translate-descriptions";
    public const int DefaultMaxMoviesPerRun = 200;
    private static readonly TimeSpan MinRequestInterval = TimeSpan.FromSeconds(6); // tối đa 10 request/phút
    private static readonly SemaphoreSlim RunGate = new(1, 1);

    private readonly MovieWebDbContext _context;
    private readonly IGeminiService _geminiService;
    private readonly IConfiguration _configuration;
    private readonly IMemoryCache _cache;
    private readonly ILogger<SeoTranslateDescriptionJob> _logger;
    private readonly ISiteSettingsService _siteSettings;

    public SeoTranslateDescriptionJob(
        MovieWebDbContext context,
        IGeminiService geminiService,
        IConfiguration configuration,
        IMemoryCache cache,
        ILogger<SeoTranslateDescriptionJob> logger,
        ISiteSettingsService siteSettings)
    {
        _context = context;
        _geminiService = geminiService;
        _configuration = configuration;
        _cache = cache;
        _logger = logger;
        _siteSettings = siteSettings;
    }

    // Lượt theo giờ: đọc cấu hình trong /Admin/SeoContent (SiteSettings); đang tắt thì thoát ngay, không gọi Gemini.
    // ignoreFeatureFlag = true: nút "Chạy ngay" của admin.
    [AutomaticRetry(Attempts = 0)]
    public async Task ExecuteAsync(bool ignoreFeatureFlag = false)
    {
        var settings = await SeoJobSettings.LoadAsync(_siteSettings, _configuration);
        await RunBatchAsync(ignoreFeatureFlag, settings.TranslatePerRun, CancellationToken.None, settings);
    }

    public async Task<SeoJobRunResult> RunBatchAsync(bool ignoreFeatureFlag, int maxMovies, CancellationToken cancellationToken = default, SeoJobSettings? settings = null)
    {
        settings ??= await SeoJobSettings.LoadAsync(_siteSettings, _configuration);
        if (!ignoreFeatureFlag && !settings.TranslateEnabled)
        {
            _logger.LogInformation("[SEO Translate] Bỏ qua vì công tắc \"Dịch mô tả\" trong /Admin/SeoContent đang tắt.");
            return new SeoJobRunResult(0, 0, 0, 0, false);
        }

        if (!await RunGate.WaitAsync(0, cancellationToken))
        {
            _logger.LogWarning("[SEO Translate] Một lượt dịch khác đang chạy, bỏ qua lượt này.");
            return new SeoJobRunResult(0, 0, 0, 0, false);
        }

        try
        {
            var limit = Math.Clamp(maxMovies, 1, DefaultMaxMoviesPerRun);
            var rows = await _context.Movies.AsNoTracking()
                .Where(m => m.IsActive == true
                    && (m.DescriptionVi == null || m.DescriptionVi == "")
                    && ((m.Description != null && m.Description != "") || (m.Content != null && m.Content != "")))
                .OrderByDescending(m => m.ViewCount ?? 0)
                .ThenBy(m => m.MovieId)
                .Select(m => new { m.MovieId, m.Slug, m.Name, m.OriginalName, m.Description, m.Content })
                .ToListAsync(cancellationToken);

            var candidates = rows
                .Select(m => new { m.MovieId, m.Slug, m.Name, m.OriginalName, Source = SeoTextHelper.GetSourceDescription(m.Description, m.Content) })
                .Where(m => SeoTextHelper.NeedsTranslation(m.Source, null))
                .Take(limit)
                .ToList();

            _logger.LogInformation("[SEO Translate] Bắt đầu lượt dịch: {Count} phim cần dịch (giới hạn {Limit}).", candidates.Count, limit);

            int translated = 0, skipped = 0, errors = 0;
            bool stoppedEarly = false;
            var lastRequestAt = Stopwatch.StartNew();
            var hasCalledApi = false;

            foreach (var item in candidates)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (hasCalledApi)
                {
                    var wait = MinRequestInterval - lastRequestAt.Elapsed;
                    if (wait > TimeSpan.Zero)
                    {
                        await Task.Delay(wait, cancellationToken);
                    }
                }

                lastRequestAt.Restart();
                hasCalledApi = true;

                try
                {
                    var output = await _geminiService.TranslateMovieDescriptionAsync(
                        item.Name, item.OriginalName, item.Source, cancellationToken);

                    if (!SeoTextHelper.ValidateTranslation(item.Source, output, out var cleaned, out var reason))
                    {
                        skipped++;
                        _logger.LogWarning("[SEO Translate] Bỏ qua phim {MovieId} ({Slug}): {Reason}", item.MovieId, item.Slug, reason);
                        continue;
                    }

                    var movie = await _context.Movies.FirstOrDefaultAsync(m => m.MovieId == item.MovieId, cancellationToken);
                    if (movie == null)
                    {
                        skipped++;
                        continue;
                    }

                    movie.DescriptionVi = cleaned;
                    await _context.SaveChangesAsync(cancellationToken);
                    _cache.Remove($"movie_detail_{item.Slug}");
                    translated++;
                }
                catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.TooManyRequests || (ex.StatusCode.HasValue && (int)ex.StatusCode >= 500))
                {
                    errors++;
                    stoppedEarly = true;
                    _logger.LogWarning("[SEO Translate] Gặp HTTP {StatusCode} từ Gemini tại phim {MovieId} ({Slug}); dừng lượt chạy, đợi lượt sau.",
                        (int?)ex.StatusCode, item.MovieId, item.Slug);
                    break;
                }
                catch (InvalidOperationException ex)
                {
                    errors++;
                    stoppedEarly = true;
                    _logger.LogError(ex, "[SEO Translate] Thiếu cấu hình Gemini API; dừng lượt chạy.");
                    break;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    errors++;
                    _logger.LogError(ex, "[SEO Translate] Lỗi dịch phim {MovieId} ({Slug}).", item.MovieId, item.Slug);
                }
            }

            _logger.LogInformation("[SEO Translate] Kết thúc: đã dịch={Translated}, bỏ qua={Skipped}, lỗi={Errors}, dừng sớm={StoppedEarly}.",
                translated, skipped, errors, stoppedEarly);

            return new SeoJobRunResult(translated + skipped + errors, translated, skipped, errors, stoppedEarly);
        }
        finally
        {
            RunGate.Release();
        }
    }
}
