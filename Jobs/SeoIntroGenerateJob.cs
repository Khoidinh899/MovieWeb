using System.Diagnostics;
using System.Net;
using System.Text.Encodings.Web;
using System.Text.Json;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using MovieWeb.Data;
using MovieWeb.Helpers;
using MovieWeb.Models.Entities;
using MovieWeb.Services;
using MovieWeb.Services.Interfaces;

namespace MovieWeb.Jobs;

public sealed record SeoIntroJobRunResult(
    int PrioritySlugsLoaded,
    int MissingInDb,
    int Processed,
    int Generated,
    int Skipped,
    int Errors,
    bool StoppedEarly,
    int AutoApproved = 0,
    int AutoRejected = 0,
    int KeptDraft = 0);

public sealed class SeoIntroGenerateJob
{
    public const string RecurringJobId = "seo-generate-priority-intros";
    public const string AutoApproveAction = "AUTO_APPROVE_SEO_INTRO";
    public const string AutoRejectAction = "AUTO_REJECT_SEO_INTRO";
    public const int DefaultAutoApproveMaxPerDay = 50;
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
    private readonly IMemoryCache _cache;
    private readonly ISiteSettingsService _siteSettings;

    public SeoIntroGenerateJob(
        MovieWebDbContext context,
        IGeminiService geminiService,
        IConfiguration configuration,
        IWebHostEnvironment env,
        ILogger<SeoIntroGenerateJob> logger,
        IMemoryCache cache,
        ISiteSettingsService siteSettings)
    {
        _siteSettings = siteSettings;
        _context = context;
        _geminiService = geminiService;
        _configuration = configuration;
        _env = env;
        _logger = logger;
        _cache = cache;
    }

    /// <summary>Trạng thái tự duyệt trong một lượt chạy: hạn mức theo ngày giờ Việt Nam.</summary>
    public sealed class AutoApproveState
    {
        public bool Enabled { get; init; }
        public int MaxPerDay { get; init; }
        public int UsedToday { get; set; }
        public int? SystemAdminId { get; init; }
        public bool HasQuota => Enabled && UsedToday < MaxPerDay;
    }

    public static DateTime VietnamDayStartLocal(DateTime utcNow)
    {
        var vnTz = TimeZoneInfo.FindSystemTimeZoneById(OperatingSystem.IsWindows() ? "SE Asia Standard Time" : "Asia/Bangkok");
        var vnNow = TimeZoneInfo.ConvertTimeFromUtc(utcNow, vnTz);
        var startUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(vnNow.Date, DateTimeKind.Unspecified), vnTz);
        return TimeZoneInfo.ConvertTimeFromUtc(startUtc, TimeZoneInfo.Local);
    }

    /// <summary>Số bài job đã tự duyệt từ đầu ngày (giờ Việt Nam) tới giờ, đếm qua AdminLogs.</summary>
    public static Task<int> CountAutoApprovedTodayAsync(MovieWebDbContext context, CancellationToken cancellationToken = default)
    {
        var dayStart = VietnamDayStartLocal(DateTime.UtcNow);
        return context.AdminLogs.AsNoTracking()
            .CountAsync(l => l.Action == AutoApproveAction && l.CreatedAt >= dayStart, cancellationToken);
    }

    public async Task<AutoApproveState> LoadAutoApproveStateAsync(SeoJobSettings settings, CancellationToken cancellationToken)
    {
        var enabled = settings.AutoApproveActive;
        var max = settings.AutoApproveMaxPerDay;
        if (!enabled) return new AutoApproveState { Enabled = false, MaxPerDay = max };

        // AdminLogs cần AdminId: dùng tài khoản admin có Id nhỏ nhất làm "người thực hiện hệ thống" (UserAgent ghi rõ là job).
        var adminId = await _context.Users.AsNoTracking()
            .Where(u => u.RoleId == 1)
            .OrderBy(u => u.Id)
            .Select(u => (int?)u.Id)
            .FirstOrDefaultAsync(cancellationToken);

        var dayStart = VietnamDayStartLocal(DateTime.UtcNow);
        var used = adminId.HasValue
            ? await CountAutoApprovedTodayAsync(_context, cancellationToken)
            // Không có admin để ghi AdminLogs: đếm bảo thủ mọi intro được duyệt trong ngày.
            : await _context.Movies.AsNoTracking()
                .CountAsync(m => m.SeoIntroStatus == "approved" && m.SeoIntroUpdatedAt >= dayStart, cancellationToken);

        return new AutoApproveState { Enabled = true, MaxPerDay = max, UsedToday = used, SystemAdminId = adminId };
    }

    private void AddSystemLog(AutoApproveState state, string action, Movie movie, string? oldStatus, string? newStatus, string description)
    {
        if (!state.SystemAdminId.HasValue) return;
        _context.AdminLogs.Add(new AdminLog
        {
            AdminId = state.SystemAdminId.Value,
            Action = action,
            Description = description,
            TargetId = movie.MovieId.ToString(),
            TableName = "Movies",
            RecordId = movie.MovieId,
            OldValue = oldStatus,
            NewValue = newStatus,
            UserAgent = "system:SeoIntroGenerateJob",
            CreatedAt = DateTime.Now
        });
    }

    private async Task AutoApproveAsync(Movie movie, AutoApproveState state, string? oldStatus, string origin, CancellationToken cancellationToken)
    {
        movie.SeoIntroStatus = "approved";
        movie.SeoIntroUpdatedAt = DateTime.Now;
        AddSystemLog(state, AutoApproveAction, movie, oldStatus, "approved",
            $"Tự duyệt intro SEO bởi job ({origin}) cho phim {movie.Name}");
        await _context.SaveChangesAsync(cancellationToken);
        state.UsedToday++;
        _cache.Remove($"movie_detail_{movie.Slug}");
        _logger.LogInformation("[SEO Intro] AUTO-APPROVED {MovieId} {Slug} ({Origin}, {Used}/{Max} trong ngày)",
            movie.MovieId, movie.Slug, origin, state.UsedToday, state.MaxPerDay);
    }

    /// <summary>Tăng khi bộ lọc intro đổi theo hướng chặt hơn, để job kiểm lại các bài đã tự duyệt một lần.</summary>
    public const int IntroFilterVersion = 2;
    public const string KeyFilterSignature = "seo.intro.filterSignature";

    public static string FilterSignature(IReadOnlyCollection<string> excludedGenres) =>
        $"v{IntroFilterVersion}|" + string.Join(",", excludedGenres
            .Select(g => g.Trim().ToLowerInvariant())
            .OrderBy(g => g, StringComparer.Ordinal));

    /// <summary>
    /// Khi bộ lọc (phiên bản hoặc danh sách thể loại bị loại) khác lần kiểm trước: kiểm lại các intro đang "approved" do
    /// chính job tự duyệt (có AdminLogs AUTO_APPROVE_SEO_INTRO). Bài không còn đạt → rejected để job viết lại, ghi AdminLogs,
    /// xóa cache trang phim. Bài admin duyệt tay không bị đụng tới. Không gọi Gemini.
    /// </summary>
    public async Task<int> RecheckAutoApprovedAsync(SeoJobSettings settings, CancellationToken cancellationToken)
    {
        var signature = FilterSignature(settings.ExcludedGenres);
        var stored = await _siteSettings.GetAsync<string>(KeyFilterSignature);
        if (string.Equals(stored, signature, StringComparison.Ordinal)) return 0;

        var adminId = await _context.Users.AsNoTracking()
            .Where(u => u.RoleId == 1).OrderBy(u => u.Id).Select(u => (int?)u.Id)
            .FirstOrDefaultAsync(cancellationToken);
        var logState = new AutoApproveState { Enabled = false, MaxPerDay = 0, SystemAdminId = adminId };

        var autoApprovedIds = await _context.AdminLogs.AsNoTracking()
            .Where(l => l.Action == AutoApproveAction && l.RecordId != null)
            .Select(l => l.RecordId!.Value)
            .Distinct()
            .ToListAsync(cancellationToken);
        var ids = await _context.Movies.AsNoTracking()
            .Where(m => m.SeoIntroStatus == "approved" && autoApprovedIds.Contains(m.MovieId))
            .Select(m => m.MovieId)
            .ToListAsync(cancellationToken);

        int rejected = 0;
        foreach (var id in ids)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var movie = await _context.Movies
                .Include(m => m.Categories).Include(m => m.Countries).Include(m => m.Directors)
                .Include(m => m.Actors).Include(m => m.Episodes)
                .FirstOrDefaultAsync(m => m.MovieId == id, cancellationToken);
            if (movie == null || movie.SeoIntroStatus != "approved") continue;

            var (_, sourceDescription, corpusText) = BuildFactPayload(movie, settings.ExcludedGenres);
            var directors = movie.Directors.Select(d => d.Name).Where(n => !string.IsNullOrWhiteSpace(n)).ToList();
            var valid = SeoTextHelper.ValidateSeoIntro(movie.SeoIntro, sourceDescription, corpusText, null,
                out _, out var reason, out _, directors, settings.ExcludedGenres);
            if (valid) continue;

            movie.SeoIntroStatus = "rejected";
            movie.SeoIntroUpdatedAt = DateTime.Now;
            AddSystemLog(logState, AutoRejectAction, movie, "approved", "rejected", $"Kiểm lại bài đã tự duyệt (bộ lọc {signature}): {reason}");
            await _context.SaveChangesAsync(cancellationToken);
            _cache.Remove($"movie_detail_{movie.Slug}");
            rejected++;
            _logger.LogInformation("[SEO Intro] RECHECK-REJECTED {MovieId} {Slug}: {Reason}", movie.MovieId, movie.Slug, reason);
        }

        await _siteSettings.SetAsync(KeyFilterSignature, signature);
        _logger.LogInformation("[SEO Intro] Kiểm lại bài đã tự duyệt theo bộ lọc mới ({Signature}): kiểm {Checked}, đưa về rejected {Rejected}.",
            signature, ids.Count, rejected);
        return rejected;
    }

    /// <summary>
    /// Kiểm lại các intro draft (kể cả bản sinh bằng prompt cũ) bằng bộ lọc hiện tại:
    /// đạt → tự duyệt trong hạn mức ngày (hết hạn mức thì giữ draft); không đạt → rejected để job viết lại.
    /// </summary>
    public async Task<(int Approved, int Rejected, int Kept)> ReviewDraftsAsync(AutoApproveState state, CancellationToken cancellationToken, IReadOnlyCollection<string>? excludedGenres = null)
    {
        if (!state.Enabled) return (0, 0, 0);

        var draftIds = await _context.Movies.AsNoTracking()
            .Where(m => m.SeoIntroStatus == "draft" && m.SeoIntro != null && m.SeoIntro != "")
            .OrderBy(m => m.SeoIntroUpdatedAt)
            .Select(m => m.MovieId)
            .ToListAsync(cancellationToken);

        int approved = 0, rejected = 0, kept = 0;
        foreach (var id in draftIds)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var movie = await _context.Movies
                .Include(m => m.Categories).Include(m => m.Countries).Include(m => m.Directors)
                .Include(m => m.Actors).Include(m => m.Episodes)
                .FirstOrDefaultAsync(m => m.MovieId == id, cancellationToken);
            if (movie == null || movie.SeoIntroStatus != "draft") continue;

            var (_, sourceDescription, corpusText) = BuildFactPayload(movie, excludedGenres);
            var directors = movie.Directors.Select(d => d.Name).Where(n => !string.IsNullOrWhiteSpace(n)).ToList();
            var valid = SeoTextHelper.ValidateSeoIntro(movie.SeoIntro, sourceDescription, corpusText, null,
                out _, out var reason, out _, directors, excludedGenres);

            if (!valid)
            {
                movie.SeoIntroStatus = "rejected";
                movie.SeoIntroUpdatedAt = DateTime.Now;
                AddSystemLog(state, AutoRejectAction, movie, "draft", "rejected", $"Tự từ chối intro SEO (bộ lọc mới): {reason}");
                await _context.SaveChangesAsync(cancellationToken);
                rejected++;
                _logger.LogInformation("[SEO Intro] AUTO-REJECTED {MovieId} {Slug}: {Reason}", movie.MovieId, movie.Slug, reason);
                continue;
            }

            if (state.HasQuota)
            {
                await AutoApproveAsync(movie, state, "draft", "draft cũ", cancellationToken);
                approved++;
            }
            else
            {
                kept++;
            }
        }

        if (draftIds.Count > 0)
        {
            _logger.LogInformation("[SEO Intro] Kiểm lại draft: tự duyệt={Approved}, từ chối={Rejected}, giữ draft (hết hạn mức)={Kept}.",
                approved, rejected, kept);
        }
        return (approved, rejected, kept);
    }

    // Lượt theo giờ: đọc cấu hình trong /Admin/SeoContent (SiteSettings); đang tắt thì thoát ngay, không gọi Gemini.
    // ignoreFeatureFlag = true: nút "Chạy ngay" của admin.
    [AutomaticRetry(Attempts = 0)]
    public async Task ExecuteAsync(bool ignoreFeatureFlag = false)
    {
        var settings = await SeoJobSettings.LoadAsync(_siteSettings, _configuration);
        await RunBatchAsync(ignoreFeatureFlag, settings.IntroPerRun, CancellationToken.None, settings);
    }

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

    public async Task<SeoIntroJobRunResult> RunBatchAsync(bool ignoreFeatureFlag, int maxMovies, CancellationToken cancellationToken = default, SeoJobSettings? settings = null)
    {
        settings ??= await SeoJobSettings.LoadAsync(_siteSettings, _configuration);
        if (!ignoreFeatureFlag && !settings.IntroEnabled)
        {
            _logger.LogInformation("[SEO Intro] Bỏ qua vì công tắc \"Viết giới thiệu\" trong /Admin/SeoContent đang tắt.");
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

            // 0. Tự duyệt (sau cờ FeatureFlags:SeoIntroAutoApprove): kiểm lại draft cũ trước khi chọn phim cần viết,
            //    để bản bị từ chối được viết lại ngay trong lượt này.
            var autoState = await LoadAutoApproveStateAsync(settings, cancellationToken);
            var excludedGenres = settings.ExcludedGenres;
            var recheckRejected = await RecheckAutoApprovedAsync(settings, cancellationToken);
            var review = await ReviewDraftsAsync(autoState, cancellationToken, excludedGenres);
            int autoApproved = review.Approved, autoRejected = review.Rejected + recheckRejected, keptDraft = review.Kept;

            var prioritySlugs = LoadPrioritySlugs(PriorityTopLimit);
            if (prioritySlugs.Count == 0)
            {
                return new SeoIntroJobRunResult(0, 0, 0, 0, 0, 0, false, autoApproved, autoRejected, keptDraft);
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

                var (factJson, sourceDescription, corpusText) = BuildFactPayload(movie, excludedGenres);
                var directorNames = movie.Directors.Select(d => d.Name).Where(n => !string.IsNullOrWhiteSpace(n)).ToList();

                try
                {
                    await WaitRateLimitAsync();
                    var candidate = await _geminiService.GenerateMovieSeoIntroAsync(factJson, null, cancellationToken);

                    var valid = SeoTextHelper.ValidateSeoIntro(
                        candidate, sourceDescription, corpusText, existingOpenings,
                        out var cleaned, out var reason, out var isDuplicateOpening, directorNames, excludedGenres);

                    if (!valid && isDuplicateOpening)
                    {
                        var dupOpening = SeoTextHelper.OpeningSignature(cleaned, 8);
                        _logger.LogInformation("[SEO Intro] Trùng câu mở đầu cho phim {MovieId} ({Slug}), gọi lại 1 lần để đổi cách mở đầu.", movie.MovieId, movie.Slug);
                        await WaitRateLimitAsync();
                        candidate = await _geminiService.GenerateMovieSeoIntroAsync(factJson, dupOpening, cancellationToken);
                        valid = SeoTextHelper.ValidateSeoIntro(
                            candidate, sourceDescription, corpusText, existingOpenings,
                            out cleaned, out reason, out _, directorNames, excludedGenres);
                    }

                    if (!valid)
                    {
                        skipped++;
                        _logger.LogWarning("[SEO Intro] Bỏ qua phim {MovieId} ({Slug}): {Reason}", movie.MovieId, movie.Slug, reason);
                        continue;
                    }

                    var previousStatus = movie.SeoIntroStatus;
                    movie.SeoIntro = cleaned;
                    movie.SeoIntroStatus = "draft";
                    movie.SeoIntroUpdatedAt = DateTime.Now;
                    if (autoState.HasQuota)
                    {
                        await AutoApproveAsync(movie, autoState, previousStatus, "bài mới", cancellationToken);
                        autoApproved++;
                    }
                    else
                    {
                        await _context.SaveChangesAsync(cancellationToken);
                        if (autoState.Enabled) keptDraft++;
                    }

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

            _logger.LogInformation("[SEO Intro] Kết thúc: đã viết={Generated}, bỏ qua={Skipped}, lỗi={Errors}, dừng sớm={StoppedEarly}, tự duyệt={AutoApproved}, tự từ chối={AutoRejected}, giữ draft={KeptDraft}, đã duyệt hôm nay={Used}/{Max}.",
                generated, skipped, errors, stoppedEarly, autoApproved, autoRejected, keptDraft, autoState.UsedToday, autoState.MaxPerDay);

            return new SeoIntroJobRunResult(prioritySlugs.Count, missingCount, generated + skipped + errors, generated, skipped, errors, stoppedEarly,
                autoApproved, autoRejected, keptDraft);
        }
        finally
        {
            RunGate.Release();
        }
    }

    public static (string FactJson, string SourceDescription, string CorpusText) BuildFactPayload(Movie movie, IReadOnlyCollection<string>? excludedGenres = null)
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
        // Bỏ thể loại không tin cậy (nguồn gắn tràn lan) để Gemini không đưa vào intro.
        var genres = movie.Categories.Select(c => c.Name)
            .Where(n => !string.IsNullOrWhiteSpace(n) && !SeoTextHelper.IsExcludedGenre(n, excludedGenres))
            .ToList();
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
