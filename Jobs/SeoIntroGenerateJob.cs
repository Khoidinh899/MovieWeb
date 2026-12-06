using System.Diagnostics;
using System.Net;
using System.Text.Encodings.Web;
using System.Text.Json;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using MovieWeb.Data;
using MovieWeb.Helpers;
using MovieWeb.Models.Entities;
using MovieWeb.Services;

namespace MovieWeb.Jobs;

public sealed record SeoIntroJobRunResult(
    int PrioritySlugsLoaded,
    int MissingInDb,
    int Processed,
    int Generated,
    int Skipped,
    int Errors,
    bool StoppedEarly);

public sealed class SeoIntroGenerateJob
{
    public const string RecurringJobId = "seo-generate-priority-intros";
    public const int PriorityTopLimit = 500;
    public const int DefaultMaxMoviesPerRun = 50;
    private static readonly TimeSpan MinRequestInterval = TimeSpan.FromSeconds(6); // tối đa 10 request/phút
    private static readonly SemaphoreSlim RunGate = new(1, 1);
    private static readonly JsonSerializerOptions PromptJsonOptions = new()
    {
        WriteIndented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly MovieWebDbContext _context;
    private readonly IGeminiService _geminiService;
    private readonly IConfiguration _configuration;
    private readonly IWebHostEnvironment _env;
    private readonly ILogger<SeoIntroGenerateJob> _logger;

    public SeoIntroGenerateJob(
        MovieWebDbContext context,
        IGeminiService geminiService,
        IConfiguration configuration,
        IWebHostEnvironment env,
        ILogger<SeoIntroGenerateJob> logger)
    {
        _context = context;
        _geminiService = geminiService;
        _configuration = configuration;
        _env = env;
        _logger = logger;
    }

    [AutomaticRetry(Attempts = 0)]
    public Task ExecuteAsync(bool ignoreFeatureFlag = false) =>
        RunBatchAsync(ignoreFeatureFlag, DefaultMaxMoviesPerRun, CancellationToken.None);

    public List<string> LoadPrioritySlugs(int topCount = PriorityTopLimit)
    {
        var csvPath = Path.Combine(_env.ContentRootPath, "App_Data", "seo", "seo_priority_movies.csv");
        if (!File.Exists(csvPath))
        {
            _logger.LogError("[SEO Intro] Không tìm thấy file danh sách ưu tiên tại {Path}", csvPath);
            return [];
        }

        var slugs = new List<string>();
        foreach (var line in File.ReadLines(csvPath).Skip(1))
        {
            if (slugs.Count >= topCount) break;
            if (string.IsNullOrWhiteSpace(line)) continue;
            var comma = line.IndexOf(',');
            var slug = (comma >= 0 ? line[..comma] : line).Trim();
            if (slug.Length > 0) slugs.Add(slug);
        }
        return slugs;
    }

    public async Task<SeoIntroJobRunResult> RunBatchAsync(bool ignoreFeatureFlag, int maxMovies, CancellationToken cancellationToken = default)
    {
        if (!ignoreFeatureFlag && !_configuration.GetValue("FeatureFlags:SeoContentJobs", false))
        {
            _logger.LogInformation("[SEO Intro] Bỏ qua vì FeatureFlags:SeoContentJobs đang tắt.");
            return new SeoIntroJobRunResult(0, 0, 0, 0, 0, 0, false);
        }

        if (!await RunGate.WaitAsync(0, cancellationToken))
        {
            _logger.LogWarning("[SEO Intro] Một lượt sinh giới thiệu khác đang chạy, bỏ qua lượt này.");
            return new SeoIntroJobRunResult(0, 0, 0, 0, 0, 0, false);
        }

        try
        {
            var limit = Math.Clamp(maxMovies, 1, DefaultMaxMoviesPerRun);
            var prioritySlugs = LoadPrioritySlugs(PriorityTopLimit);
            if (prioritySlugs.Count == 0)
            {
                return new SeoIntroJobRunResult(0, 0, 0, 0, 0, 0, false);
            }

            // 1. Tra cứu đúng theo thứ tự: Movies.Slug -> MovieSlugRedirects.OldSlug -> bỏ qua + log (không tự đoán)
            var slugLookup = await _context.Movies.AsNoTracking()
                .Where(m => m.IsActive == true && prioritySlugs.Contains(m.Slug))
                .Select(m => new { m.MovieId, m.Slug, m.SeoIntro, m.SeoIntroStatus })
                .ToDictionaryAsync(m => m.Slug, StringComparer.Ordinal, cancellationToken);

            var unresolvedSlugs = prioritySlugs.Where(s => !slugLookup.ContainsKey(s)).Distinct(StringComparer.Ordinal).ToList();
            var redirectLookup = unresolvedSlugs.Count == 0
                ? new Dictionary<string, (int MovieId, string? SeoIntro, string? SeoIntroStatus)>(StringComparer.Ordinal)
                : (await _context.MovieSlugRedirects.AsNoTracking()
                    .Where(r => unresolvedSlugs.Contains(r.OldSlug) && r.Movie.IsActive == true)
                    .Select(r => new { r.OldSlug, r.Movie.MovieId, r.Movie.SeoIntro, r.Movie.SeoIntroStatus })
                    .ToListAsync(cancellationToken))
                    .ToDictionary(x => x.OldSlug, x => (x.MovieId, x.SeoIntro, x.SeoIntroStatus), StringComparer.Ordinal);

            var targetMovieIds = new List<int>();
            var seenMovieIds = new HashSet<int>();
            var missingCount = 0;

            foreach (var slug in prioritySlugs)
            {
                int movieId;
                string? seoIntro;
                string? seoIntroStatus;

                if (slugLookup.TryGetValue(slug, out var direct))
                {
                    movieId = direct.MovieId;
                    seoIntro = direct.SeoIntro;
                    seoIntroStatus = direct.SeoIntroStatus;
                }
                else if (redirectLookup.TryGetValue(slug, out var redirected))
                {
                    movieId = redirected.MovieId;
                    seoIntro = redirected.SeoIntro;
                    seoIntroStatus = redirected.SeoIntroStatus;
                }
                else
                {
                    missingCount++;
                    _logger.LogInformation("[SEO Intro] Không tìm thấy phim trong DB cho slug ưu tiên: {Slug}", slug);
                    continue;
                }

                if (!seenMovieIds.Add(movieId)) continue;

                var needsIntro = string.IsNullOrWhiteSpace(seoIntro)
                    || string.Equals(seoIntroStatus, "rejected", StringComparison.OrdinalIgnoreCase);
                if (needsIntro)
                {
                    targetMovieIds.Add(movieId);
                    if (targetMovieIds.Count >= limit) break;
                }
            }

            // Nạp tập câu mở đầu (8 từ đầu) đã tồn tại để chống rập khuôn
            var existingIntros = await _context.Movies.AsNoTracking()
                .Where(m => m.SeoIntro != null && m.SeoIntro != "" && m.SeoIntroStatus != "rejected")
                .Select(m => m.SeoIntro!)
                .ToListAsync(cancellationToken);

            var existingOpenings = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var existing in existingIntros)
            {
                var sig = SeoTextHelper.OpeningSignature(existing, 8);
                if (sig.Length > 0) existingOpenings.Add(sig);
            }

            _logger.LogInformation("[SEO Intro] Bắt đầu: {Priority} slug ưu tiên, {Missing} không tìm thấy, {Targets} phim cần viết (giới hạn {Limit}).",
                prioritySlugs.Count, missingCount, targetMovieIds.Count, limit);

            int generated = 0, skipped = 0, errors = 0;
            bool stoppedEarly = false;
            var lastRequestAt = Stopwatch.StartNew();
            var hasCalledApi = false;

            async Task WaitRateLimitAsync()
            {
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
            }

            foreach (var movieId in targetMovieIds)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var movie = await _context.Movies
                    .Include(m => m.Categories)
                    .Include(m => m.Countries)
                    .Include(m => m.Directors)
                    .Include(m => m.Actors)
                    .Include(m => m.Episodes)
                    .FirstOrDefaultAsync(m => m.MovieId == movieId, cancellationToken);

                if (movie == null)
                {
                    skipped++;
                    continue;
                }

                var (factJson, sourceDescription, corpusText) = BuildFactPayload(movie);

                try
                {
                    await WaitRateLimitAsync();
                    var candidate = await _geminiService.GenerateMovieSeoIntroAsync(factJson, null, cancellationToken);

                    var valid = SeoTextHelper.ValidateSeoIntro(
                        candidate, sourceDescription, corpusText, existingOpenings,
                        out var cleaned, out var reason, out var isDuplicateOpening);

                    if (!valid && isDuplicateOpening)
                    {
                        var dupOpening = SeoTextHelper.OpeningSignature(cleaned, 8);
                        _logger.LogInformation("[SEO Intro] Trùng câu mở đầu cho phim {MovieId} ({Slug}), gọi lại 1 lần để đổi cách mở đầu.", movie.MovieId, movie.Slug);
                        await WaitRateLimitAsync();
                        candidate = await _geminiService.GenerateMovieSeoIntroAsync(factJson, dupOpening, cancellationToken);
                        valid = SeoTextHelper.ValidateSeoIntro(
                            candidate, sourceDescription, corpusText, existingOpenings,
                            out cleaned, out reason, out _);
                    }

                    if (!valid)
                    {
                        skipped++;
                        _logger.LogWarning("[SEO Intro] Bỏ qua phim {MovieId} ({Slug}): {Reason}", movie.MovieId, movie.Slug, reason);
                        continue;
                    }

                    movie.SeoIntro = cleaned;
                    movie.SeoIntroStatus = "draft";
                    movie.SeoIntroUpdatedAt = DateTime.Now;
                    await _context.SaveChangesAsync(cancellationToken);

                    var newOpening = SeoTextHelper.OpeningSignature(cleaned, 8);
                    if (newOpening.Length > 0) existingOpenings.Add(newOpening);
                    generated++;
                }
                catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.TooManyRequests || (ex.StatusCode.HasValue && (int)ex.StatusCode >= 500))
                {
                    errors++;
                    stoppedEarly = true;
                    _logger.LogWarning("[SEO Intro] Gặp HTTP {StatusCode} từ Gemini tại phim {MovieId} ({Slug}); dừng lượt chạy.",
                        (int?)ex.StatusCode, movie.MovieId, movie.Slug);
                    break;
                }
                catch (InvalidOperationException ex)
                {
                    errors++;
                    stoppedEarly = true;
                    _logger.LogError(ex, "[SEO Intro] Thiếu cấu hình Gemini API; dừng lượt chạy.");
                    break;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    errors++;
                    _logger.LogError(ex, "[SEO Intro] Lỗi sinh giới thiệu cho phim {MovieId} ({Slug}).", movie.MovieId, movie.Slug);
                }
            }

            _logger.LogInformation("[SEO Intro] Kết thúc: đã viết={Generated}, bỏ qua={Skipped}, lỗi={Errors}, dừng sớm={StoppedEarly}.",
                generated, skipped, errors, stoppedEarly);

            return new SeoIntroJobRunResult(prioritySlugs.Count, missingCount, generated + skipped + errors, generated, skipped, errors, stoppedEarly);
        }
        finally
        {
            RunGate.Release();
        }
    }

    public static (string FactJson, string SourceDescription, string CorpusText) BuildFactPayload(Movie movie)
    {
        var sourceDescription = !string.IsNullOrWhiteSpace(movie.DescriptionVi)
            ? SeoTextHelper.StripHtml(movie.DescriptionVi)
            : SeoTextHelper.GetSourceDescription(movie.Description, movie.Content);

        var playableEpisodes = movie.Episodes
            .Where(e => VSMovSource.IsPlayable(e.LinkM3u8, e.ServerName))
            .ToList();
        var availableEpisodes = playableEpisodes
            .Select(e => SeoUrlHelper.NormalizeEpisodeSlug(e.Slug))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();

        var serverNames = playableEpisodes
            .Select(e => e.ServerName ?? string.Empty)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .ToList();
        var languages = MovieSeoContentBuilder.AvailableLanguages(serverNames);
        if (languages.Count == 0 && !string.IsNullOrWhiteSpace(movie.Language))
        {
            languages.Add(movie.Language.Trim());
        }

        var kind = movie.Type?.ToLowerInvariant() switch
        {
            "single" => "phim lẻ",
            "hoathinh" or "animation" => "phim hoạt hình",
            "tvshows" => "chương trình truyền hình",
            _ => "phim bộ"
        };

        var statusLabel = movie.Status?.ToLowerInvariant() switch
        {
            "completed" => "hoàn tất",
            "ongoing" => "đang phát sóng",
            "trailer" => "trailer",
            _ => movie.Status ?? string.Empty
        };

        var countries = movie.Countries.Select(c => c.Name).Where(n => !string.IsNullOrWhiteSpace(n)).ToList();
        var genres = movie.Categories.Select(c => c.Name).Where(n => !string.IsNullOrWhiteSpace(n)).ToList();
        var directors = movie.Directors.Select(d => d.Name).Where(n => !string.IsNullOrWhiteSpace(n)).ToList();
        var actors = movie.Actors.Select(a => a.Name).Where(n => !string.IsNullOrWhiteSpace(n)).Take(6).ToList();

        var payload = new
        {
            name = movie.Name,
            original_name = movie.OriginalName,
            year = movie.Year,
            type = kind,
            countries,
            genres,
            episodes_available = availableEpisodes,
            episode_current = movie.EpisodeCurrent,
            episode_total = movie.EpisodeTotal,
            status = statusLabel,
            duration = movie.Time,
            quality = movie.Quality,
            language = movie.Language,
            available_languages = languages,
            directors,
            actors,
            source_description = sourceDescription
        };

        var json = JsonSerializer.Serialize(payload, PromptJsonOptions);
        var corpusParts = new List<string?>
        {
            movie.Name,
            movie.OriginalName,
            kind,
            statusLabel,
            movie.Time,
            movie.Quality,
            movie.Language,
            movie.EpisodeCurrent,
            movie.EpisodeTotal,
            sourceDescription
        };
        corpusParts.AddRange(countries);
        corpusParts.AddRange(genres);
        corpusParts.AddRange(languages);
        corpusParts.AddRange(directors);
        corpusParts.AddRange(actors);

        var corpusText = string.Join(" | ", corpusParts.Where(s => !string.IsNullOrWhiteSpace(s)));
        return (json, sourceDescription, corpusText);
    }
}
