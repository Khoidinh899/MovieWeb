using Hangfire;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MovieWeb.Helpers;
using MovieWeb.Jobs;
using MovieWeb.Models.ViewModels;

namespace MovieWeb.Controllers
{
    public partial class AdminController : Controller
    {
        private static string? NormalizeSeoStatus(string? status)
        {
            var normalized = (status ?? string.Empty).Trim().ToLowerInvariant();
            return normalized is "draft" or "approved" or "rejected" ? normalized : null;
        }

        // GET: /Admin/SeoContent
        [HttpGet]
        public async Task<IActionResult> SeoContent(string status = "draft", string? search = null, int page = 1)
        {
            if (!await IsAdminAsync())
            {
                return Forbid();
            }

            var selectedStatus = (status ?? "draft").Trim().ToLowerInvariant();
            if (selectedStatus is not ("draft" or "approved" or "rejected" or "all"))
            {
                selectedStatus = "draft";
            }

            var baseQuery = _context.Movies.AsNoTracking()
                .Where(m => m.SeoIntro != null && m.SeoIntro != "");

            var draftCount = await baseQuery.CountAsync(m => m.SeoIntroStatus == "draft" || m.SeoIntroStatus == null);
            var approvedCount = await baseQuery.CountAsync(m => m.SeoIntroStatus == "approved");
            var rejectedCount = await baseQuery.CountAsync(m => m.SeoIntroStatus == "rejected");
            var translatedCount = await _context.Movies.AsNoTracking()
                .CountAsync(m => m.DescriptionVi != null && m.DescriptionVi != "");

            var filtered = baseQuery;
            if (selectedStatus == "draft")
            {
                filtered = filtered.Where(m => m.SeoIntroStatus == "draft" || m.SeoIntroStatus == null);
            }
            else if (selectedStatus is "approved" or "rejected")
            {
                filtered = filtered.Where(m => m.SeoIntroStatus == selectedStatus);
            }

            if (!string.IsNullOrWhiteSpace(search))
            {
                var q = search.Trim();
                filtered = filtered.Where(m =>
                    EF.Functions.ILike(m.Name, $"%{q}%") ||
                    (m.OriginalName != null && EF.Functions.ILike(m.OriginalName, $"%{q}%")) ||
                    EF.Functions.ILike(m.Slug, $"%{q}%"));
            }

            const int pageSize = 20;
            var totalMatching = await filtered.CountAsync();
            var totalPages = Math.Max(1, (int)Math.Ceiling(totalMatching / (double)pageSize));
            page = Math.Clamp(page, 1, totalPages);

            var rows = await filtered
                .OrderByDescending(m => m.SeoIntroUpdatedAt ?? m.UpdatedAt)
                .ThenBy(m => m.MovieId)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(m => new
                {
                    m.MovieId,
                    m.Slug,
                    m.Name,
                    m.OriginalName,
                    m.Year,
                    m.Description,
                    m.Content,
                    m.DescriptionVi,
                    m.SeoIntro,
                    m.SeoIntroStatus,
                    m.SeoIntroUpdatedAt
                })
                .ToListAsync();

            var items = rows.Select(m => new AdminSeoContentItemViewModel
            {
                MovieId = m.MovieId,
                Slug = m.Slug,
                Name = m.Name,
                OriginalName = m.OriginalName,
                Year = m.Year,
                SourceDescription = SeoTextHelper.GetSourceDescription(m.Description, m.Content),
                DescriptionVi = m.DescriptionVi,
                SeoIntro = m.SeoIntro ?? string.Empty,
                SeoIntroStatus = string.IsNullOrWhiteSpace(m.SeoIntroStatus) ? "draft" : m.SeoIntroStatus,
                SeoIntroUpdatedAt = m.SeoIntroUpdatedAt,
                WordCount = SeoTextHelper.CountWords(m.SeoIntro)
            }).ToList();

            var config = HttpContext.RequestServices.GetRequiredService<IConfiguration>();
            var jobSettings = await SeoJobSettings.LoadAsync(_siteSettingsService, config);
            var viewModel = new AdminSeoContentViewModel
            {
                JobSettings = jobSettings,
                AutoApprovedToday = await SeoIntroGenerateJob.CountAutoApprovedTodayAsync(_context),
                SelectedStatus = selectedStatus,
                Search = search,
                DraftCount = draftCount,
                ApprovedCount = approvedCount,
                RejectedCount = rejectedCount,
                TranslatedCount = translatedCount,
                TotalMatching = totalMatching,
                CurrentPage = page,
                TotalPages = totalPages,
                SeoContentJobsEnabled = jobSettings.TranslateEnabled || jobSettings.IntroEnabled,
                Items = items
            };

            return View("SeoContent", viewModel);
        }

        // POST: /Admin/UpdateSeoJobSettings — công tắc & hạn mức job SEO (lưu SiteSettings, có hiệu lực từ lượt chạy kế tiếp)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UpdateSeoJobSettings(
            [FromForm] bool translateEnabled,
            [FromForm] bool introEnabled,
            [FromForm] bool autoApproveEnabled,
            [FromForm] int? autoApproveMaxPerDay,
            [FromForm] int? translatePerRun,
            [FromForm] int? introPerRun,
            [FromForm] string? excludedGenres)
        {
            if (!await IsAdminAsync())
            {
                return Forbid();
            }

            if (autoApproveMaxPerDay is null || translatePerRun is null || introPerRun is null)
            {
                TempData["ErrorMessage"] = "Vui lòng nhập đủ các ô số.";
                return RedirectToAction(nameof(SeoContent));
            }

            var error = SeoJobSettings.Validate(autoApproveMaxPerDay.Value, translatePerRun.Value, introPerRun.Value);
            if (error != null)
            {
                TempData["ErrorMessage"] = "Chưa lưu: " + error;
                return RedirectToAction(nameof(SeoContent));
            }

            var config = HttpContext.RequestServices.GetRequiredService<IConfiguration>();
            var oldSettings = await SeoJobSettings.LoadAsync(_siteSettingsService, config);
            var newSettings = new SeoJobSettings(translateEnabled, introEnabled, autoApproveEnabled,
                autoApproveMaxPerDay.Value, translatePerRun.Value, introPerRun.Value)
            {
                // Form cũ không gửi ô này (null) thì giữ danh sách đang có.
                ExcludedGenres = excludedGenres == null ? oldSettings.ExcludedGenres : SeoJobSettings.ParseGenres(excludedGenres)
            };
            await newSettings.SaveAsync(_siteSettingsService);

            await LogAdminActionAsync("UPDATE_SEO_JOB_SETTINGS",
                $"Cấu hình job SEO: {oldSettings.Describe()} → {newSettings.Describe()}");
            _logger.LogInformation("Admin cập nhật cấu hình job SEO: {Old} → {New}", oldSettings.Describe(), newSettings.Describe());

            TempData["SuccessMessage"] = "Đã lưu cấu hình. Thay đổi có hiệu lực từ lượt chạy kế tiếp (job chạy mỗi giờ, phút :00 dịch, phút :30 viết giới thiệu).";
            return RedirectToAction(nameof(SeoContent));
        }

        // POST: /Admin/UpdateSeoContent
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UpdateSeoContent(
            [FromForm] int movieId,
            [FromForm] string? descriptionVi,
            [FromForm] string? seoIntro,
            [FromForm] string? status,
            [FromForm] bool updateTexts = true)
        {
            if (!await IsAdminAsync())
            {
                return Json(new { success = false, message = "Không có quyền truy cập" });
            }

            var movie = await _context.Movies.FirstOrDefaultAsync(m => m.MovieId == movieId);
            if (movie == null)
            {
                return Json(new { success = false, message = "Không tìm thấy phim" });
            }

            if (updateTexts)
            {
                movie.DescriptionVi = string.IsNullOrWhiteSpace(descriptionVi) ? null : descriptionVi.Trim();
                movie.SeoIntro = string.IsNullOrWhiteSpace(seoIntro) ? null : SeoTextHelper.NormalizeIntroParagraphs(seoIntro);
            }

            var targetStatus = NormalizeSeoStatus(status);
            if (!string.IsNullOrWhiteSpace(status) && targetStatus == null)
            {
                return Json(new { success = false, message = "Trạng thái SEO không hợp lệ." });
            }

            if (targetStatus == "approved" && string.IsNullOrWhiteSpace(movie.SeoIntro))
            {
                return Json(new { success = false, message = "Không thể duyệt khi đoạn giới thiệu đang trống." });
            }

            if (string.IsNullOrWhiteSpace(movie.SeoIntro))
            {
                movie.SeoIntroStatus = null;
            }
            else if (targetStatus != null)
            {
                movie.SeoIntroStatus = targetStatus;
            }
            else if (string.IsNullOrWhiteSpace(movie.SeoIntroStatus))
            {
                movie.SeoIntroStatus = "draft";
            }

            movie.SeoIntroUpdatedAt = DateTime.Now;
            await _context.SaveChangesAsync();
            _cache.Remove($"movie_detail_{movie.Slug}");

            var actionCode = targetStatus switch
            {
                "approved" => "APPROVE_SEO_INTRO",
                "rejected" => "REJECT_SEO_INTRO",
                _ => "EDIT_SEO_CONTENT"
            };
            await LogAdminActionAsync(
                actionCode,
                $"Cập nhật SEO phim '{movie.Name}' ({movie.Slug}) -> trạng thái: {movie.SeoIntroStatus ?? "none"}",
                movie.MovieId.ToString());

            return Json(new
            {
                success = true,
                status = movie.SeoIntroStatus ?? "",
                updatedAt = movie.SeoIntroUpdatedAt?.ToString("dd/MM/yyyy HH:mm") ?? "",
                wordCount = SeoTextHelper.CountWords(movie.SeoIntro),
                message = targetStatus switch
                {
                    "approved" => $"Đã duyệt nội dung SEO cho phim '{movie.Name}'.",
                    "rejected" => $"Đã từ chối nội dung SEO cho phim '{movie.Name}'.",
                    _ => $"Đã lưu nội dung SEO cho phim '{movie.Name}'."
                }
            });
        }

        // POST: /Admin/BulkUpdateSeoStatus
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> BulkUpdateSeoStatus(
            [FromForm] List<int>? movieIds,
            [FromForm] string targetStatus,
            [FromForm] string? returnStatus = "draft")
        {
            if (!await IsAdminAsync())
            {
                return Forbid();
            }

            var normalized = NormalizeSeoStatus(targetStatus);
            if (normalized is not ("approved" or "rejected"))
            {
                TempData["ErrorMessage"] = "Trạng thái duyệt hàng loạt không hợp lệ.";
                return RedirectToAction(nameof(SeoContent), new { status = returnStatus });
            }

            var ids = (movieIds ?? []).Distinct().ToList();
            if (ids.Count == 0)
            {
                TempData["ErrorMessage"] = "Vui lòng chọn ít nhất một phim.";
                return RedirectToAction(nameof(SeoContent), new { status = returnStatus });
            }

            var movies = await _context.Movies
                .Where(m => ids.Contains(m.MovieId) && m.SeoIntro != null && m.SeoIntro != "")
                .ToListAsync();

            if (movies.Count == 0)
            {
                TempData["ErrorMessage"] = "Không có phim hợp lệ nào có nội dung giới thiệu để cập nhật.";
                return RedirectToAction(nameof(SeoContent), new { status = returnStatus });
            }

            var now = DateTime.Now;
            foreach (var movie in movies)
            {
                movie.SeoIntroStatus = normalized;
                movie.SeoIntroUpdatedAt = now;
                _cache.Remove($"movie_detail_{movie.Slug}");
            }

            await _context.SaveChangesAsync();

            await LogAdminActionAsync(
                normalized == "approved" ? "BULK_APPROVE_SEO_INTRO" : "BULK_REJECT_SEO_INTRO",
                $"Cập nhật hàng loạt {movies.Count} phim sang trạng thái '{normalized}'.",
                string.Join(",", movies.Select(m => m.MovieId)));

            TempData["SuccessMessage"] = normalized == "approved"
                ? $"Đã duyệt hàng loạt {movies.Count} phim."
                : $"Đã từ chối hàng loạt {movies.Count} phim.";

            return RedirectToAction(nameof(SeoContent), new { status = returnStatus });
        }

        // POST: /Admin/TriggerSeoTranslateJob
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> TriggerSeoTranslateJob([FromForm] string? returnStatus = "draft")
        {
            if (!await IsAdminAsync())
            {
                return Forbid();
            }

            // Admin bấm tay → bỏ qua feature flag SeoContentJobs
            var jobId = _backgroundJobClient.Enqueue<SeoTranslateDescriptionJob>(job => job.ExecuteAsync(true));
            await LogAdminActionAsync("TRIGGER_SEO_TRANSLATE_JOB", $"Kích hoạt thủ công job dịch mô tả tiếng Anh (Hangfire #{jobId})", jobId);
            TempData["SuccessMessage"] = $"Đã đưa job dịch mô tả tiếng Anh vào hàng đợi Hangfire (Job #{jobId}).";

            return RedirectToAction(nameof(SeoContent), new { status = returnStatus });
        }

        // POST: /Admin/TriggerSeoIntroJob
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> TriggerSeoIntroJob([FromForm] string? returnStatus = "draft")
        {
            if (!await IsAdminAsync())
            {
                return Forbid();
            }

            // Admin bấm tay → bỏ qua feature flag SeoContentJobs
            var jobId = _backgroundJobClient.Enqueue<SeoIntroGenerateJob>(job => job.ExecuteAsync(true));
            await LogAdminActionAsync("TRIGGER_SEO_INTRO_JOB", $"Kích hoạt thủ công job viết giới thiệu 500 phim ưu tiên (Hangfire #{jobId})", jobId);
            TempData["SuccessMessage"] = $"Đã đưa job viết giới thiệu SEO vào hàng đợi Hangfire (Job #{jobId}).";

            return RedirectToAction(nameof(SeoContent), new { status = returnStatus });
        }
    }
}
