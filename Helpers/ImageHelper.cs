using System;
using System.Linq;

namespace MovieWeb.Helpers
{
    public static class ImageHelper
    {
        // ✅ Domain ảnh của VSMov
        private static readonly string ApiImageBaseUrl = "https://vsmov.com/storage/images/";

        public static string GetPoster(string? posterFileName)
        {
            if (string.IsNullOrWhiteSpace(posterFileName))
                return "/images/default-poster.jpg";

            if (posterFileName.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                posterFileName.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                return posterFileName;
            }

            return $"{ApiImageBaseUrl}{posterFileName.TrimStart('/')}";
        }

        /// <summary>
        /// Lấy URL đầy đủ cho thumbnail phim
        /// </summary>
        public static string GetThumb(string? thumbFileName)
        {
            if (string.IsNullOrWhiteSpace(thumbFileName))
                return "/images/default-poster.jpg";

            if (thumbFileName.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                thumbFileName.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                return thumbFileName;
            }

            return $"{ApiImageBaseUrl}{thumbFileName.TrimStart('/')}";
        }

        // Nguồn VSMov: thumb_url (ThumbUrl) là ảnh DỌC, poster_url (PosterUrl) là ảnh NGANG (16:9).
        // V2 dùng hai hàm này thay vì đoán theo tên cột.

        /// <summary>Ảnh dọc 2:3 cho thẻ phim / poster.</summary>
        public static string Portrait(string? thumbUrl, string? posterUrl)
            => GetThumb(!string.IsNullOrWhiteSpace(thumbUrl) ? thumbUrl : posterUrl);

        /// <summary>Ảnh ngang 16:9 cho banner / nền.</summary>
        public static string Landscape(string? posterUrl, string? thumbUrl, string? backdrop = null)
            => GetPoster(!string.IsNullOrWhiteSpace(backdrop) ? backdrop
                : !string.IsNullOrWhiteSpace(posterUrl) ? posterUrl : thumbUrl);

        // ===== Trạm ảnh WebP nội bộ (ImageProxyController): /img/w{width}/{đường dẫn nguồn}.webp =====
        private static readonly System.Text.RegularExpressions.Regex ProxyablePath =
            new(@"^[A-Za-z0-9_\-./]+\.(jpg|jpeg|png|webp|gif)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

        /// <summary>Từ bề rộng này trở lên dùng ảnh gốc như V1: poster/thẻ phim/ảnh nền thu nhỏ bị mờ trên màn scale 125–200%.</summary>
        private const int OriginalFromWidth = 400;

        /// <summary>
        /// Đổi URL ảnh VSMov (https://vsmov.com/storage/images/...) sang ảnh WebP đã thu nhỏ của chính server — chỉ cho ảnh rất nhỏ
        /// (width &lt; 400: ảnh thu nhỏ trong danh sách, lớp nền làm mờ). Từ 400 trở lên trả ảnh gốc để ảnh nét như V1.
        /// URL thuộc nguồn khác hoặc ký tự lạ giữ nguyên.
        /// </summary>
        public static string Webp(string? url, int width)
        {
            if (string.IsNullOrEmpty(url)) return url ?? "";
            if (width >= OriginalFromWidth) return url;
            if (!url.StartsWith(ApiImageBaseUrl, StringComparison.OrdinalIgnoreCase)) return url;
            var rest = url.Substring(ApiImageBaseUrl.Length);
            return ProxyablePath.IsMatch(rest) ? $"/img/w{width}/{rest}.webp" : url;
        }

        /// <summary>Bề rộng các bản WebP đưa vào srcset. Không dùng 200 (thu nhỏ quá → mờ khi phóng lên).</summary>
        private static readonly int[] SrcSetWidths = { 400, 800, 1280 };

        /// <summary>Bề rộng khai báo cho ảnh gốc VSMov trong srcset (ảnh gốc thường 2000–3840px).</summary>
        private const int OriginalDescriptorWidth = 2000;

        /// <summary>
        /// srcset gồm bản WebP 400/800/1280 của trạm ảnh và ảnh gốc ở cuối. Trình duyệt tự chọn theo <c>sizes</c> × mật độ điểm ảnh:
        /// điện thoại lấy bản 800/1280 (vài trăm KB thay vì 1–2 MB), màn lớn hoặc scale 200% vẫn lấy được bản đủ nét hoặc ảnh gốc,
        /// nên không còn cảnh phóng to bản 200/400 bị mờ như trước. Tham số widths giữ để tương thích lời gọi cũ.
        /// Rỗng nếu URL không qua được trạm ảnh (khi đó trình duyệt dùng src).
        /// </summary>
        public static string WebpSrcSet(string? url, params int[] widths)
        {
            if (string.IsNullOrEmpty(url) || !url.StartsWith(ApiImageBaseUrl, StringComparison.OrdinalIgnoreCase)) return "";
            var rest = url.Substring(ApiImageBaseUrl.Length);
            if (!ProxyablePath.IsMatch(rest)) return "";
            var parts = SrcSetWidths.Select(w => $"/img/w{w}/{rest}.webp {w}w").Append($"{url} {OriginalDescriptorWidth}w");
            return string.Join(", ", parts);
        }
    }
}

