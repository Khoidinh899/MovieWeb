namespace MovieWeb.Models.ViewModels;

public sealed class AdminSeoContentItemViewModel
{
    public int MovieId { get; set; }
    public string Slug { get; set; } = "";
    public string Name { get; set; } = "";
    public string? OriginalName { get; set; }
    public int? Year { get; set; }
    public string SourceDescription { get; set; } = "";
    public string? DescriptionVi { get; set; }
    public string SeoIntro { get; set; } = "";
    public string SeoIntroStatus { get; set; } = "draft";
    public DateTime? SeoIntroUpdatedAt { get; set; }
    public int WordCount { get; set; }
}

public sealed class AdminSeoContentViewModel
{
    public string SelectedStatus { get; set; } = "draft";
    public string? Search { get; set; }
    public int DraftCount { get; set; }
    public int ApprovedCount { get; set; }
    public int RejectedCount { get; set; }
    public int TranslatedCount { get; set; }
    public int TotalMatching { get; set; }
    public int CurrentPage { get; set; } = 1;
    public int TotalPages { get; set; } = 1;
    public bool SeoContentJobsEnabled { get; set; }
    public MovieWeb.Helpers.SeoJobSettings JobSettings { get; set; } = new(false, false, false, 50, 200, 50);
    public int AutoApprovedToday { get; set; }
    public List<AdminSeoContentItemViewModel> Items { get; set; } = [];
}
