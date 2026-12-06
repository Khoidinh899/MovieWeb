using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.AspNetCore.Hosting;
using System.IO;
using System.Collections.Generic;

namespace MovieWeb.Services
{
    public interface IGeminiService
    {
        Task<GeminiResponse> AnalyzeMovieRequestAsync(string userMessage, string conversationHistory = "", string mode = "by_name");
        Task<GeminiRecommendationResponse> AnalyzeRecommendationRequestAsync(string userMessage, string conversationHistory = "");
        Task<string?> TranslateMovieDescriptionAsync(string name, string? originalName, string text, CancellationToken cancellationToken = default);
        Task<string?> GenerateMovieSeoIntroAsync(string movieFactJson, string? avoidOpening = null, CancellationToken cancellationToken = default);
    }

    public class GeminiService : IGeminiService
    {
        private readonly HttpClient _httpClient;
        private readonly ILogger<GeminiService> _logger;
        private readonly string _apiKey;
        private readonly string _model;
        private readonly string _systemPrompt;
        private readonly string _recommendationPrompt; // THÊM PROMPT MỚI

        public GeminiService(
            HttpClient httpClient,
            IConfiguration configuration,
            ILogger<GeminiService> logger,
            IWebHostEnvironment env)
        {
            _httpClient = httpClient;
            _logger = logger;

            _apiKey = Environment.GetEnvironmentVariable("GEMINI_API_KEY")
                      ?? configuration["Gemini:ApiKey"]
                      ?? throw new Exception("GEMINI_API_KEY not found");

            _model = configuration["Gemini:Model"] ?? "gemini-2.5-flash";

            _httpClient.BaseAddress = new Uri("https://generativelanguage.googleapis.com");

            // Đọc prompt cho movie request
            try
            {
                var rootPath = env.ContentRootPath;
                var promptFilePath = Path.Combine(rootPath, "AIPrompts", "ChatbotSystemPrompt.txt");
                _systemPrompt = File.ReadAllText(promptFilePath);
                _logger.LogInformation("Nạp System Prompt từ file thành công.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "LỖI: Không thể đọc file ChatbotSystemPrompt.txt");
                _systemPrompt = "Bạn là một trợ lý AI.";
            }

            // Đọc prompt cho recommendation
            try
            {
                var rootPath = env.ContentRootPath;
                var promptFilePath = Path.Combine(rootPath, "AIPrompts", "RecommendationPrompt.txt");
                _recommendationPrompt = File.ReadAllText(promptFilePath);
                _logger.LogInformation("Nạp Recommendation Prompt từ file thành công.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "LỖI: Không thể đọc file RecommendationPrompt.txt");
                _recommendationPrompt = "Bạn là trợ lý gợi ý phim.";
            }
        }

        // ===== METHOD CŨ (CẬP NHẬT NHẬN THAM SỐ MODE) =====
        public async Task<GeminiResponse> AnalyzeMovieRequestAsync(string userMessage, string conversationHistory = "", string mode = "by_name")
        {
            try
            {
                // Thêm thông tin mode vào prompt
                var modeInstruction = mode == "by_description" 
                    ? "\n\n[QUAN TRỌNG: User đang MÔ TẢ nội dung phim. Hãy SUY LUẬN ra tên phim chính thức từ mô tả đó.]"
                    : "\n\n[User đang YÊU CẦU phim theo TÊN. Hãy trích xuất tên phim từ tin nhắn.]";

                var fullPrompt = $"{_systemPrompt}{modeInstruction}\n\nUser: {userMessage}";

                var contents = new List<object>
                {
                    new { parts = new[] { new { text = fullPrompt } } }
                };

                var safetySettings = new[]
                {
                    new { category = "HARM_CATEGORY_SEXUALLY_EXPLICIT", threshold = "BLOCK_NONE" },
                    new { category = "HARM_CATEGORY_HATE_SPEECH", threshold = "BLOCK_NONE" },
                    new { category = "HARM_CATEGORY_HARASSMENT", threshold = "BLOCK_NONE" },
                    new { category = "HARM_CATEGORY_DANGEROUS_CONTENT", threshold = "BLOCK_NONE" }
                };

                var requestBody = new
                {
                    contents = contents,
                    safetySettings = safetySettings
                };

                var endpoint = $"/v1/models/{_model}:generateContent?key={_apiKey}";

                var jsonRequest = JsonSerializer.Serialize(requestBody);
                var content = new StringContent(jsonRequest, Encoding.UTF8, "application/json");

                _logger.LogInformation("Calling Gemini API (mode: {Mode})", mode);

                var response = await _httpClient.PostAsync(endpoint, content);

                if (!response.IsSuccessStatusCode)
                {
                    var error = await response.Content.ReadAsStringAsync();
                    _logger.LogError($"Gemini API Error: {response.StatusCode} - {error}");
                    return new GeminiResponse
                    {
                        Success = false, 
                        AiMessage = "Xin lỗi, AI đang tạm thời không hoạt động 😔"
                    };
                }

                var jsonResponse = await response.Content.ReadAsStringAsync();
                _logger.LogInformation("Gemini Raw JSON Response: {jsonResponse}", jsonResponse);

                var deserializeOptions = new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                };
                var geminiResult = JsonSerializer.Deserialize<GeminiApiResponse>(jsonResponse, deserializeOptions);

                if (geminiResult?.Candidates == null || geminiResult.Candidates.Count == 0)
                {
                    if (jsonResponse.Contains("finishReason") && jsonResponse.Contains("SAFETY"))
                    {
                        _logger.LogWarning("Gemini returned empty response due to safety");
                        return new GeminiResponse
                        {
                            Success = false,
                            AiMessage = "Rất tiếc, AI không thể xử lý yêu cầu này (vi phạm an toàn) 😥"
                        };
                    }

                    _logger.LogWarning("Gemini returned empty response");
                    return new GeminiResponse
                    {
                        Success = false,
                        AiMessage = "Rất tiếc, AI không thể xử lý yêu cầu này 😥"
                    };
                }

                var aiText = geminiResult.Candidates[0].Content.Parts[0].Text;
                var firstBrace = aiText.IndexOf('{');
                var lastBrace = aiText.LastIndexOf('}');

                if (firstBrace == -1 || lastBrace == -1 || lastBrace < firstBrace)
                {
                    _logger.LogWarning("Không tìm thấy JSON hợp lệ trong phản hồi của AI: {aiText}", aiText);
                    return new GeminiResponse 
                    { 
                        Success = false, 
                        AiMessage = "Xin lỗi, AI đã trả về một định dạng không hợp lệ 😥"
                    };
                }

                var cleanJson = aiText.Substring(firstBrace, lastBrace - firstBrace + 1);

                _logger.LogInformation("Cleaned JSON for parsing: {cleanJson}", cleanJson);

                var parsedResponse = JsonSerializer.Deserialize<GeminiMovieAnalysis>(cleanJson, deserializeOptions);

                return new GeminiResponse
                {
                    Success = true,
                    MovieTitle = parsedResponse?.MovieTitle,
                    MovieYear = parsedResponse?.MovieYear,
                    Confidence = parsedResponse?.Confidence ?? "low",
                    NeedMoreInfo = parsedResponse?.NeedMoreInfo ?? false,
                    FollowUpQuestion = parsedResponse?.FollowUpQuestion,
                    AiMessage = parsedResponse?.AiMessage ?? "Xin lỗi, tôi không hiểu yêu cầu của bạn. 😊",
                    RawAiResponse = aiText
                };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Lỗi khi parse JSON từ Gemini");
                return new GeminiResponse
                {
                    Success = false,
                    AiMessage = $"Lỗi hệ thống AI: {ex.Message} 😵"
                };
            }
        }

        // ===== METHOD MỚI: PHÂN TÍCH YÊU CẦU GỢI Ý PHIM =====
        public async Task<GeminiRecommendationResponse> AnalyzeRecommendationRequestAsync(string userMessage, string conversationHistory = "")
        {
            try
            {
                var fullPrompt = $"{_recommendationPrompt}\n\nConversation History:\n{conversationHistory}\n\nUser: {userMessage}";

                var contents = new List<object>
                {
                    new { parts = new[] { new { text = fullPrompt } } }
                };

                var safetySettings = new[]
                {
                    new { category = "HARM_CATEGORY_SEXUALLY_EXPLICIT", threshold = "BLOCK_NONE" },
                    new { category = "HARM_CATEGORY_HATE_SPEECH", threshold = "BLOCK_NONE" },
                    new { category = "HARM_CATEGORY_HARASSMENT", threshold = "BLOCK_NONE" },
                    new { category = "HARM_CATEGORY_DANGEROUS_CONTENT", threshold = "BLOCK_NONE" }
                };

                var requestBody = new
                {
                    contents = contents,
                    safetySettings = safetySettings
                };

                var endpoint = $"/v1/models/{_model}:generateContent?key={_apiKey}";

                var jsonRequest = JsonSerializer.Serialize(requestBody);
                var content = new StringContent(jsonRequest, Encoding.UTF8, "application/json");

                _logger.LogInformation("Calling Gemini API for recommendation");

                var response = await _httpClient.PostAsync(endpoint, content);

                if (!response.IsSuccessStatusCode)
                {
                    var error = await response.Content.ReadAsStringAsync();
                    _logger.LogError($"Gemini API Error: {response.StatusCode} - {error}");
                    return new GeminiRecommendationResponse
                    {
                        Success = false, 
                        AiMessage = "Xin lỗi, AI đang tạm thời không hoạt động 😔"
                    };
                }

                var jsonResponse = await response.Content.ReadAsStringAsync();
                _logger.LogInformation("Gemini Recommendation Response: {jsonResponse}", jsonResponse);

                var deserializeOptions = new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                };
                var geminiResult = JsonSerializer.Deserialize<GeminiApiResponse>(jsonResponse, deserializeOptions);

                if (geminiResult?.Candidates == null || geminiResult.Candidates.Count == 0)
                {
                    _logger.LogWarning("Gemini returned empty response");
                    return new GeminiRecommendationResponse
                    {
                        Success = false,
                        AiMessage = "Rất tiếc, AI không thể xử lý yêu cầu này 😥"
                    };
                }

                var aiText = geminiResult.Candidates[0].Content.Parts[0].Text;
                var firstBrace = aiText.IndexOf('{');
                var lastBrace = aiText.LastIndexOf('}');

                if (firstBrace == -1 || lastBrace == -1 || lastBrace < firstBrace)
                {
                    _logger.LogWarning("Không tìm thấy JSON hợp lệ: {aiText}", aiText);
                    return new GeminiRecommendationResponse 
                    { 
                        Success = false, 
                        AiMessage = "Xin lỗi, AI đã trả về một định dạng không hợp lệ 😥"
                    };
                }

                var cleanJson = aiText.Substring(firstBrace, lastBrace - firstBrace + 1);

                _logger.LogInformation("Cleaned JSON for parsing: {cleanJson}", cleanJson);

                var parsedResponse = JsonSerializer.Deserialize<GeminiRecommendationAnalysis>(cleanJson, deserializeOptions);

                return new GeminiRecommendationResponse
                {
                    Success = true,
                    NeedMoreInfo = parsedResponse?.NeedMoreInfo ?? false,
                    AiMessage = parsedResponse?.AiMessage ?? "Xin lỗi, tôi không hiểu yêu cầu của bạn. 😊",
                    Genre = parsedResponse?.Genre,
                    Country = parsedResponse?.Country,
                    Type = parsedResponse?.Type,
                    Year = parsedResponse?.Year,
                    RawAiResponse = aiText
                };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Lỗi khi parse JSON recommendation từ Gemini");
                return new GeminiRecommendationResponse
                {
                    Success = false,
                    AiMessage = $"Lỗi hệ thống AI: {ex.Message} 😵"
                };
            }
        }

        // ===== SEO ĐỢT A: DỊCH MÔ TẢ PHIM SANG TIẾNG VIỆT =====
        public async Task<string?> TranslateMovieDescriptionAsync(string name, string? originalName, string text, CancellationToken cancellationToken = default)
        {
            var titleContext = string.IsNullOrWhiteSpace(originalName) || originalName.Equals(name, StringComparison.OrdinalIgnoreCase)
                ? $"\"{name}\""
                : $"\"{name}\" (tên gốc: \"{originalName}\")";

            var prompt =
                $"Hãy dịch đoạn mô tả phim sau sang tiếng Việt tự nhiên, mạch lạc.\n" +
                $"Phim tham chiếu: {titleContext}.\n" +
                $"Yêu cầu bắt buộc:\n" +
                $"- Dịch trung thực ý gốc, giữ nguyên tên riêng khi phù hợp.\n" +
                $"- KHÔNG thêm thông tin mới, KHÔNG suy đoán hay bịa tình tiết.\n" +
                $"- Không viết quảng cáo, không nhắc MoonPhim, không dùng emoji, không thẻ HTML, không markdown.\n" +
                $"- Chỉ trả về đúng văn bản thuần đã dịch, không lời mở đầu hay giải thích.\n\n" +
                $"Đoạn mô tả gốc:\n{text}";

            return await GenerateRawTextAsync(prompt, temperature: 0.2, cancellationToken);
        }

        // ===== SEO ĐỢT A: VIẾT ĐOẠN GIỚI THIỆU RIÊNG CHO PHIM ƯU TIÊN =====
        public async Task<string?> GenerateMovieSeoIntroAsync(string movieFactJson, string? avoidOpening = null, CancellationToken cancellationToken = default)
        {
            var retryRule = string.IsNullOrWhiteSpace(avoidOpening)
                ? string.Empty
                : $"\n- ĐẶC BIỆT: Không được mở đầu giống hoặc gần giống cụm \"{avoidOpening}\". Hãy chọn một cách mở đầu hoàn toàn khác.";

            var prompt =
                "Bạn là biên tập viên điện ảnh viết đoạn giới thiệu phim tiếng Việt cho trang chi tiết phim.\n" +
                "Yêu cầu bắt buộc:\n" +
                "- Độ dài: 120–220 chữ, chia thành 2–3 đoạn ngắn, giọng giới thiệu phim tự nhiên, giàu thông tin.\n" +
                "- CHỈ sử dụng các sự thật có trong JSON dữ liệu phim bên dưới. TUYỆT ĐỐI không bịa diễn viên, đạo diễn, giải thưởng, Oscar, doanh thu, điểm IMDb, cái kết phim hay tình tiết không có trong source_description.\n" +
                "- KHÔNG chép lại câu của source_description (không được trùng chuỗi từ dài). Hãy diễn đạt lại hoàn toàn và bổ sung góc nhìn hữu ích từ dữ liệu có sẵn: thể loại và không khí tác phẩm, phim bộ có bao nhiêu tập/trạng thái, có bản Vietsub hay thuyết minh không, cùng điểm nhấn về đạo diễn/diễn viên có trong JSON.\n" +
                "- Không tiết lộ (spoil) phần kết. Không nhồi từ khóa (tên phim xuất hiện tối đa 2 lần).\n" +
                "- Không viết \"xem phim miễn phí\", không emoji, không thẻ HTML, không URL, không lời kêu gọi kiểu quảng cáo.\n" +
                "- Đa dạng cấu trúc bài: KHÔNG mở bài bằng \"Tác phẩm\" hay \"Được\"; KHÔNG kết bài bằng câu kiểu \"phim phù hợp với ai/khán giả nào\". Có thể mở bằng bối cảnh, nhân vật, xung đột chính, đạo diễn hoặc thể loại.\n" +
                "- Dùng đúng vai trò từ JSON: đạo diễn là người dàn dựng/đạo diễn, KHÔNG dùng \"chắp bút\" cho đạo diễn; không suy đoán biên kịch nếu JSON không ghi.\n" +
                "- KHÔNG dùng cụm sáo rỗng: \"là lựa chọn đáng cân nhắc\", \"là lựa chọn phù hợp\", \"là lựa chọn đáng chú ý\", \"là lựa chọn giải trí\", \"không thể bỏ lỡ\", \"hứa hẹn mang đến\", \"mãn nhãn\".\n" +
                "- KHÔNG dùng từ cường điệu hoặc không kiểm chứng được (trừ khi có nguyên văn trong source_description): \"đình đám\", \"gây bão\", \"bom tấn\", \"siêu phẩm\", \"kinh điển\", \"huyền thoại\", \"kỷ lục\", \"vừa chính thức ra mắt\", \"crush\".\n" +
                "- Chỉ viết hoa đầu câu và đúng các tên riêng có trong JSON; không viết hoa tùy tiện danh từ chung giữa câu." +
                retryRule + "\n" +
                "- CHỈ trả về đúng một JSON object hợp lệ dạng {\"intro\": \"...\"}, không bọc markdown hay chữ nào khác ngoài JSON.\n\n" +
                "Dữ liệu phim (JSON):\n" +
                movieFactJson;

            var raw = await GenerateRawTextAsync(prompt, temperature: 0.55, cancellationToken);
            if (string.IsNullOrWhiteSpace(raw)) return null;

            var firstBrace = raw.IndexOf('{');
            var lastBrace = raw.LastIndexOf('}');
            if (firstBrace < 0 || lastBrace <= firstBrace)
            {
                _logger.LogWarning("Gemini SEO intro không trả về JSON hợp lệ.");
                return null;
            }

            var cleanJson = raw.Substring(firstBrace, lastBrace - firstBrace + 1);
            try
            {
                var parsed = JsonSerializer.Deserialize<GeminiSeoIntroPayload>(cleanJson, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });
                return string.IsNullOrWhiteSpace(parsed?.Intro) ? null : parsed.Intro.Trim();
            }
            catch (JsonException ex)
            {
                _logger.LogWarning(ex, "Không parse được JSON intro từ Gemini.");
                return null;
            }
        }

        private sealed class GeminiSeoIntroPayload
        {
            public string? Intro { get; set; }
        }

        protected async Task<string?> GenerateRawTextAsync(string prompt, double temperature, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(_apiKey))
            {
                throw new InvalidOperationException("GEMINI_API_KEY chưa được cấu hình.");
            }

            var requestBody = new
            {
                contents = new[]
                {
                    new { parts = new[] { new { text = prompt } } }
                },
                generationConfig = new
                {
                    temperature = temperature
                },
                safetySettings = new[]
                {
                    new { category = "HARM_CATEGORY_SEXUALLY_EXPLICIT", threshold = "BLOCK_NONE" },
                    new { category = "HARM_CATEGORY_HATE_SPEECH", threshold = "BLOCK_NONE" },
                    new { category = "HARM_CATEGORY_HARASSMENT", threshold = "BLOCK_NONE" },
                    new { category = "HARM_CATEGORY_DANGEROUS_CONTENT", threshold = "BLOCK_NONE" }
                }
            };

            var endpoint = $"/v1/models/{_model}:generateContent?key={_apiKey}";
            using var content = new StringContent(JsonSerializer.Serialize(requestBody), Encoding.UTF8, "application/json");
            using var response = await _httpClient.PostAsync(endpoint, content, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var statusCode = response.StatusCode;
                _logger.LogWarning("Gemini SEO API returned HTTP {StatusCode}", (int)statusCode);
                if (statusCode == HttpStatusCode.TooManyRequests || (int)statusCode >= 500)
                {
                    throw new HttpRequestException($"Gemini API transient error HTTP {(int)statusCode}", null, statusCode);
                }
                return null;
            }

            var jsonResponse = await response.Content.ReadAsStringAsync(cancellationToken);
            var geminiResult = JsonSerializer.Deserialize<GeminiApiResponse>(jsonResponse, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            });

            var parts = geminiResult?.Candidates?.FirstOrDefault()?.Content?.Parts;
            if (parts == null || parts.Count == 0)
            {
                return null;
            }

            var combined = string.Join("\n", parts.Select(p => p.Text).Where(t => !string.IsNullOrWhiteSpace(t))).Trim();
            return string.IsNullOrWhiteSpace(combined) ? null : combined;
        }
    }

    // ===== RESPONSE MODELS =====

    public class GeminiResponse
    {
        public bool Success { get; set; }
        public string? MovieTitle { get; set; }
        public int? MovieYear { get; set; }
        public string Confidence { get; set; } = "low";
        public bool NeedMoreInfo { get; set; }
        public string? FollowUpQuestion { get; set; }
        public string AiMessage { get; set; } = "";
        public string? Error { get; set; }
        public string? RawAiResponse { get; set; }
        public string? MovieUrl { get; set; } // Thêm để trả về URL phim
    }

    public class GeminiMovieAnalysis
    {
        public string? MovieTitle { get; set; }
        public int? MovieYear { get; set; }
        public string Confidence { get; set; } = "low";
        public bool NeedMoreInfo { get; set; }
        public string? FollowUpQuestion { get; set; }
        public string AiMessage { get; set; } = "";
    }

    // ===== RECOMMENDATION MODELS (MỚI) =====

    public class GeminiRecommendationResponse
    {
        public bool Success { get; set; }
        public bool NeedMoreInfo { get; set; }
        public string AiMessage { get; set; } = "";
        public string? Genre { get; set; }
        public string? Country { get; set; }
        public string? Type { get; set; }
        public int? Year { get; set; }
        public string? RawAiResponse { get; set; }
    }

    public class GeminiRecommendationAnalysis
    {
        public bool NeedMoreInfo { get; set; }
        public string AiMessage { get; set; } = "";
        public string? Genre { get; set; }
        public string? Country { get; set; }
        public string? Type { get; set; }
        public int? Year { get; set; }
    }

    // ===== GEMINI API RESPONSE MODELS =====

    public class GeminiApiResponse
    {
        public List<GeminiCandidate> Candidates { get; set; } = new();
    }

    public class GeminiCandidate
    {
        public GeminiContent Content { get; set; } = new();
    }

    public class GeminiContent
    {
        public List<GeminiPart> Parts { get; set; } = new();
    }

    public class GeminiPart
    {
        public string Text { get; set; } = "";
    }
}