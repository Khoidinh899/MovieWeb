using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using MovieWeb.Models.Entities;

namespace MovieWeb.Data;

public partial class MovieWebDbContext : IdentityDbContext<User, Role, int,
    IdentityUserClaim<int>, IdentityUserRole<int>, IdentityUserLogin<int>,
    IdentityRoleClaim<int>, IdentityUserToken<int>>
{
    public MovieWebDbContext()
    {
    }

    public MovieWebDbContext(DbContextOptions<MovieWebDbContext> options)
        : base(options)
    {
    }

    public virtual DbSet<Actor> Actors { get; set; }
    public virtual DbSet<AdminLog> AdminLogs { get; set; }
    public virtual DbSet<Category> Categories { get; set; }
    public virtual DbSet<Comment> Comments { get; set; }
    public virtual DbSet<Country> Countries { get; set; }
    public virtual DbSet<Director> Directors { get; set; }
    public virtual DbSet<Favorite> Favorites { get; set; }
    public virtual DbSet<Movie> Movies { get; set; }
    public virtual DbSet<MovieSlugRedirect> MovieSlugRedirects { get; set; }
    public virtual DbSet<Episode> Episodes { get; set; }
    public virtual DbSet<Notification> Notifications { get; set; }
    
    // ===== THÊM MỚI: MOVIE REQUEST TABLES =====
    public virtual DbSet<RequestsMovie> RequestsMovies { get; set; }
    public virtual DbSet<UserRequestMovie> UserRequestMovies { get; set; }
    
    public virtual DbSet<Rating> Ratings { get; set; }
    public virtual DbSet<WatchHistory> WatchHistories { get; set; }

    // ===== SUBSCRIPTION TABLES =====
    public virtual DbSet<SubscriptionPlan> SubscriptionPlans { get; set; }
    public virtual DbSet<UserSubscription> UserSubscriptions { get; set; }
    public virtual DbSet<Transaction> Transactions { get; set; }
    public virtual DbSet<Advertisement> Advertisements { get; set; }
    public virtual DbSet<CopyrightReport> CopyrightReports { get; set; }

    // ===== WATCH PARTY TABLES =====
    public virtual DbSet<WatchPartyRoom> WatchPartyRooms { get; set; }
    public virtual DbSet<WatchPartyMember> WatchPartyMembers { get; set; }

    // ===== Đợt 6: giao diện theo user + thông báo admin =====
    public virtual DbSet<SiteSetting> SiteSettings { get; set; }
    public virtual DbSet<UserUiPreference> UserUiPreferences { get; set; }
    public virtual DbSet<WebPushSubscription> WebPushSubscriptions { get; set; }
    public virtual DbSet<UiFeedback> UiFeedbacks { get; set; }
    public virtual DbSet<NotificationTemplate> NotificationTemplates { get; set; }
    public virtual DbSet<AdminBroadcast> AdminBroadcasts { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // ===== USERS =====
        modelBuilder.Entity<User>(entity =>
        {
            entity.ToTable("Users");
            entity.HasKey(e => e.Id).HasName("PK__Users__1788CC4C");

            entity.Property(e => e.Id).HasColumnName("UserId");
            entity.Property(e => e.UserName).HasColumnName("Username").HasMaxLength(50);
            entity.Property(e => e.NormalizedUserName).HasColumnName("NormalizedUserName").HasMaxLength(256);
            entity.Property(e => e.Email).HasMaxLength(100);
            entity.Property(e => e.NormalizedEmail).HasColumnName("NormalizedEmail").HasMaxLength(256);
            entity.Property(e => e.EmailConfirmed).HasColumnName("IsEmailConfirmed").HasDefaultValue(false);
            entity.Property(e => e.PasswordHash).HasMaxLength(255);

            entity.HasIndex(e => e.Email, "IX_Users_Email");
            entity.HasIndex(e => e.UserName, "IX_Users_Username");
            entity.HasIndex(e => e.UserName, "UQ__Users__Username").IsUnique();
            entity.HasIndex(e => e.Email, "UQ__Users__Email").IsUnique();
            entity.HasIndex(e => e.StripeCustomerId, "IX_Users_StripeCustomerId");

            entity.Property(e => e.Avatar).HasMaxLength(500);
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("now()");
            entity.Property(e => e.EmailConfirmToken).HasMaxLength(255);
            entity.Property(e => e.FirstName).HasMaxLength(50);
            entity.Property(e => e.IsActive).HasDefaultValue(true);
            entity.Property(e => e.LastName).HasMaxLength(50);
            entity.Property(e => e.PasswordResetToken).HasMaxLength(255);
            entity.Property(e => e.RoleId).HasDefaultValue(2);
            entity.Property(e => e.UpdatedAt).HasDefaultValueSql("now()");

            entity.Property(e => e.SubscriptionType).HasMaxLength(20).HasDefaultValue("free");
            entity.Property(e => e.StripeCustomerId).HasMaxLength(100);
            entity.Property(e => e.StudentEmail).HasMaxLength(100);
            entity.Property(e => e.IsStudentVerified).HasDefaultValue(false);
            entity.Property(e => e.FcmToken).HasMaxLength(500);
            entity.Property(e => e.NotifySystem).HasDefaultValue(true);
            entity.Property(e => e.NotifyPayment).HasDefaultValue(true);
            entity.Property(e => e.NotifyMovie).HasDefaultValue(true);

            entity.HasOne(d => d.Role).WithMany(p => p.Users)
                .HasForeignKey(d => d.RoleId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK__Users__RoleId");
        });

        // ===== THÊM MỚI: REQUESTS MOVIE =====
        modelBuilder.Entity<RequestsMovie>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("PK__RequestsMovie");

            entity.HasIndex(e => e.Status, "IX_RequestsMovie_Status");
            entity.HasIndex(e => e.CreatedAt, "IX_RequestsMovie_CreatedAt");
            entity.HasIndex(e => e.SourceSlug, "IX_RequestsMovie_Slug");

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.MovieTitle).HasColumnName("movie_title").HasMaxLength(255);
            entity.Property(e => e.MovieYear).HasColumnName("movie_year");
            entity.Property(e => e.SourceSlug).HasColumnName("ophim_slug").HasMaxLength(255);
            entity.Property(e => e.RequestCount).HasColumnName("request_count").HasDefaultValue(1);
            entity.Property(e => e.Status).HasColumnName("status").IsRequired().HasMaxLength(50).HasDefaultValue("Chờ đồng bộ");
            entity.Property(e => e.ConversationLog).HasColumnName("conversation_log").HasColumnType("text");
            entity.Property(e => e.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
            entity.Property(e => e.CompletedAt).HasColumnName("completed_at");
            entity.Property(e => e.AdminNote).HasColumnName("admin_note").HasMaxLength(500);
        });

        // ===== THÊM MỚI: USER REQUEST MOVIE =====
        modelBuilder.Entity<UserRequestMovie>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("PK__UserRequestMovie");

            entity.HasIndex(e => e.UserId, "IX_UserRequestMovie_UserId");
            entity.HasIndex(e => e.RequestId, "IX_UserRequestMovie_RequestId");
            entity.HasIndex(e => new { e.UserId, e.RequestId }, "UQ_UserRequestMovie").IsUnique();

            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.UserId).HasColumnName("user_id").IsRequired();
            entity.Property(e => e.RequestId).HasColumnName("request_id").IsRequired();
            entity.Property(e => e.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");

            entity.HasOne(d => d.User)
                .WithMany()
                .HasForeignKey(d => d.UserId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("FK_UserRequestMovie_Users");

            entity.HasOne(d => d.Request)
                .WithMany(r => r.UserRequests)
                .HasForeignKey(d => d.RequestId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("FK_UserRequestMovie_RequestsMovie");
        });

        // ===== SUBSCRIPTION PLANS =====
        modelBuilder.Entity<SubscriptionPlan>(entity =>
        {
            entity.HasKey(e => e.PlanId).HasName("PK__SubscriptionPlans");

            entity.HasIndex(e => new { e.PlanType, e.DurationMonths }, "IX_Plans_Type_Duration");
            entity.HasIndex(e => e.StripePriceId, "IX_Plans_StripePriceId");

            entity.Property(e => e.PlanName).IsRequired().HasMaxLength(50);
            entity.Property(e => e.DisplayName).IsRequired().HasMaxLength(100);
            entity.Property(e => e.Description).HasMaxLength(500);
            entity.Property(e => e.PriceVND).HasColumnType("decimal(18,0)").IsRequired();
            entity.Property(e => e.PriceUSD).HasColumnType("decimal(18,2)").IsRequired();
            entity.Property(e => e.DurationMonths).IsRequired();
            entity.Property(e => e.ActualMonths).IsRequired();
            entity.Property(e => e.BonusMonths).HasDefaultValue(0);
            entity.Property(e => e.PlanType).IsRequired().HasMaxLength(20);
            entity.Property(e => e.StripePriceId).HasMaxLength(100);
            entity.Property(e => e.StripeProductId).HasMaxLength(100);
            entity.Property(e => e.IsActive).HasDefaultValue(true);
            entity.Property(e => e.IsPopular).HasDefaultValue(false);
            entity.Property(e => e.DisplayOrder).HasDefaultValue(0);
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("now()");
        });

        // ===== USER SUBSCRIPTIONS =====
        modelBuilder.Entity<UserSubscription>(entity =>
        {
            entity.ToTable("UserSubscriptions");

            entity.HasKey(e => e.SubscriptionId).HasName("PK__UserSubscriptions");

            entity.HasIndex(e => e.UserId, "IX_UserSubscriptions_UserId");
            entity.HasIndex(e => e.StripeSubscriptionId, "IX_UserSubscriptions_StripeId");
            entity.HasIndex(e => new { e.UserId, e.Status }, "IX_UserSubscriptions_User_Status");

            entity.Property(e => e.StripeSubscriptionId).HasMaxLength(100);
            entity.Property(e => e.StripeCustomerId).HasMaxLength(100);
            entity.Property(e => e.Status).IsRequired().HasMaxLength(20).HasDefaultValue("active");
            entity.Property(e => e.StartDate).IsRequired();
            entity.Property(e => e.EndDate).IsRequired();
            entity.Property(e => e.AutoRenew).HasDefaultValue(true);
            entity.Property(e => e.CancellationReason).HasMaxLength(500);
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("now()");

            entity.HasOne(d => d.User).WithMany(p => p.UserSubscriptions)
                .HasForeignKey(d => d.UserId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("FK__UserSubscriptions__UserId");

            entity.HasOne(d => d.SubscriptionPlan).WithMany(p => p.UserSubscriptions)
                .HasForeignKey(d => d.PlanId)
                .OnDelete(DeleteBehavior.Restrict)
                .HasConstraintName("FK__UserSubscriptions__PlanId");
        });

        // ===== TRANSACTIONS =====
        modelBuilder.Entity<Transaction>(entity =>
        {
            entity.HasKey(e => e.TransactionId).HasName("PK__Transactions");

            entity.HasIndex(e => e.UserId, "IX_Transactions_UserId");
            entity.HasIndex(e => e.TransactionCode, "IX_Transactions_Code").IsUnique();
            entity.HasIndex(e => e.StripePaymentIntentId, "IX_Transactions_StripePaymentIntentId");
            entity.HasIndex(e => new { e.UserId, e.Status }, "IX_Transactions_User_Status");
            entity.HasIndex(e => e.CreatedAt, "IX_Transactions_CreatedAt");

            entity.Property(e => e.TransactionCode).IsRequired().HasMaxLength(100);
            entity.Property(e => e.StripePaymentIntentId).HasMaxLength(100);
            entity.Property(e => e.StripeChargeId).HasMaxLength(100);
            entity.Property(e => e.Amount).HasColumnType("decimal(18,2)").IsRequired();
            entity.Property(e => e.AmountVND).HasColumnType("decimal(18,0)").IsRequired();
            entity.Property(e => e.Currency).IsRequired().HasMaxLength(10).HasDefaultValue("USD");
            entity.Property(e => e.PaymentMethod).IsRequired().HasMaxLength(50).HasDefaultValue("stripe");
            entity.Property(e => e.Status).IsRequired().HasMaxLength(20).HasDefaultValue("pending");
            entity.Property(e => e.Description).HasMaxLength(500);
            entity.Property(e => e.PaymentDetails).HasMaxLength(1000);
            entity.Property(e => e.FailureReason).HasMaxLength(500);
            entity.Property(e => e.IpAddress).HasMaxLength(50);
            entity.Property(e => e.UserAgent).HasMaxLength(500);
            entity.Property(e => e.RefundAmount).HasColumnType("decimal(18,2)");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("now()");

            entity.HasOne(d => d.User).WithMany(p => p.Transactions)
                .HasForeignKey(d => d.UserId)
                .OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("FK__Transactions__UserId");

            entity.HasOne(d => d.SubscriptionPlan).WithMany(p => p.Transactions)
                .HasForeignKey(d => d.PlanId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("FK__Transactions__PlanId");

            entity.HasOne(d => d.UserSubscription).WithMany()
                .HasForeignKey(d => d.SubscriptionId)
                .OnDelete(DeleteBehavior.SetNull)
                .HasConstraintName("FK__Transactions__SubscriptionId");
        });

        // ===== ROLES =====
        modelBuilder.Entity<Role>(entity =>
        {
            entity.ToTable("Roles");
            entity.HasKey(e => e.Id).HasName("PK__Roles__RoleId");

            entity.Property(e => e.Id).HasColumnName("RoleId");
            entity.Property(e => e.Name).HasColumnName("RoleName").HasMaxLength(50);

            entity.HasIndex(e => e.Name, "UQ__Roles__RoleName").IsUnique();

            entity.Property(e => e.CreatedAt).HasDefaultValueSql("now()");
            entity.Property(e => e.Description).HasMaxLength(255);

            entity.Ignore(r => r.NormalizedName);
            entity.Ignore(r => r.ConcurrencyStamp);
        });

        modelBuilder.Entity<IdentityUserClaim<int>>().ToTable("AspNetUserClaims");
        modelBuilder.Entity<IdentityUserLogin<int>>().ToTable("AspNetUserLogins");
        modelBuilder.Entity<IdentityUserToken<int>>().ToTable("AspNetUserTokens");
        modelBuilder.Entity<IdentityRoleClaim<int>>().ToTable("AspNetRoleClaims");
        modelBuilder.Entity<IdentityUserRole<int>>().ToTable("AspNetUserRoles");

        // ===== ACTORS =====
        modelBuilder.Entity<Actor>(entity =>
        {
            entity.HasKey(e => e.ActorId).HasName("PK__Actors__57B3EA4B1F26927F");
            entity.HasIndex(e => e.Slug, "UQ__Actors__BC7B5FB688EA0EF4").IsUnique();
            entity.Property(e => e.Avatar).HasMaxLength(500);
            entity.Property(e => e.Biography).HasColumnType("text");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("now()");
            entity.Property(e => e.IsActive).HasDefaultValue(true);
            entity.Property(e => e.Name).HasMaxLength(100);
            entity.Property(e => e.Slug).HasMaxLength(100);
        });

        // ===== ADMIN LOGS =====
        modelBuilder.Entity<AdminLog>(entity =>
        {
            entity.HasKey(e => e.LogId).HasName("PK__AdminLog__5E5486482B3552F5");
            entity.Property(e => e.Action).HasMaxLength(100);
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("now()");
            entity.Property(e => e.Description).HasMaxLength(500);
            entity.Property(e => e.IpAddress).HasMaxLength(50);
            entity.Property(e => e.NewValue).HasColumnType("text");
            entity.Property(e => e.OldValue).HasColumnType("text");
            entity.Property(e => e.TableName).HasMaxLength(50);
            entity.Property(e => e.UserAgent).HasMaxLength(500);

            entity.HasOne(d => d.Admin).WithMany(p => p.AdminLogs)
                .HasForeignKey(d => d.AdminId)
                .OnDelete(DeleteBehavior.ClientSetNull)
                .HasConstraintName("FK__AdminLogs__Admin__17036CC0");
        });

        // ===== CATEGORIES =====
        modelBuilder.Entity<Category>(entity =>
        {
            entity.HasKey(e => e.CategoryId).HasName("PK__Categori__19093A0BE8B0B1CA");
            entity.HasIndex(e => e.Slug, "UQ__Categori__BC7B5FB63CACE86B").IsUnique();
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("now()");
            entity.Property(e => e.Description).HasMaxLength(500);
            entity.Property(e => e.IsActive).HasDefaultValue(true);
            entity.Property(e => e.Name).HasMaxLength(100);
            entity.Property(e => e.Slug).HasMaxLength(100);
        });

        // ===== COMMENTS =====
        modelBuilder.Entity<Comment>(entity =>
        {
            entity.HasKey(e => e.CommentId).HasName("PK__Comments__C3B4DFCADA06B684");
            entity.HasIndex(e => e.MovieId, "IX_Comments_MovieId");
            entity.Property(e => e.Content).HasColumnType("text");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("now()");
            entity.Property(e => e.IsActive).HasDefaultValue(true);
            entity.Property(e => e.UpdatedAt).HasDefaultValueSql("now()");

            entity.HasOne(d => d.Movie).WithMany(p => p.Comments)
                .HasForeignKey(d => d.MovieId)
                .HasConstraintName("FK__Comments__MovieI__02FC7413");

            entity.HasOne(d => d.ParentComment).WithMany(p => p.InverseParentComment)
                .HasForeignKey(d => d.ParentCommentId)
                .HasConstraintName("FK__Comments__Parent__03F0984C");

            entity.HasOne(d => d.User).WithMany(p => p.Comments)
                .HasForeignKey(d => d.UserId)
                .HasConstraintName("FK__Comments__UserId__02084FDA");
        });

        // ===== COUNTRIES =====
        modelBuilder.Entity<Country>(entity =>
        {
            entity.HasKey(e => e.CountryId).HasName("PK__Countrie__10D1609F99BB0BFD");
            entity.HasIndex(e => e.Slug, "UQ__Countrie__BC7B5FB6D85F4721").IsUnique();
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("now()");
            entity.Property(e => e.IsActive).HasDefaultValue(true);
            entity.Property(e => e.Name).HasMaxLength(100);
            entity.Property(e => e.Slug).HasMaxLength(100);
        });

        // ===== DIRECTORS =====
        modelBuilder.Entity<Director>(entity =>
        {
            entity.HasKey(e => e.DirectorId).HasName("PK__Director__26C69E467ECC4538");
            entity.HasIndex(e => e.Slug, "UQ__Director__BC7B5FB6E39C98C0").IsUnique();
            entity.Property(e => e.Avatar).HasMaxLength(500);
            entity.Property(e => e.Biography).HasColumnType("text");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("now()");
            entity.Property(e => e.IsActive).HasDefaultValue(true);
            entity.Property(e => e.Name).HasMaxLength(100);
            entity.Property(e => e.Slug).HasMaxLength(100);
        });

        // ===== FAVORITES =====
        modelBuilder.Entity<Favorite>(entity =>
        {
            entity.HasKey(e => e.FavoriteId).HasName("PK__Favorite__CE74FAD59B321046");
            entity.HasIndex(e => e.UserId, "IX_Favorites_UserId");
            entity.HasIndex(e => new { e.UserId, e.MovieId }, "UQ__Favorite__A335E50C0B1A2B81").IsUnique();
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("now()");

            entity.HasOne(d => d.Movie).WithMany(p => p.Favorites)
                .HasForeignKey(d => d.MovieId)
                .HasConstraintName("FK__Favorites__Movie__74AE54BC");

            entity.HasOne(d => d.User).WithMany(p => p.Favorites)
                .HasForeignKey(d => d.UserId)
                .HasConstraintName("FK__Favorites__UserI__73BA3083");
        });

        // ===== MOVIES =====
        modelBuilder.Entity<Movie>(entity =>
        {
            entity.HasKey(e => e.MovieId).HasName("PK__Movies__4BD2941AB82DFE56");
            entity.HasIndex(e => e.Rating, "IX_Movies_Rating").IsDescending();
            entity.HasIndex(e => e.Slug, "IX_Movies_Slug");
            entity.Property(e => e.SourceSlug).HasMaxLength(255);
            entity.HasIndex(e => e.SourceSlug, "IX_Movies_SourceSlug");
            entity.HasIndex(e => e.Type, "IX_Movies_Type");
            entity.HasIndex(e => e.ViewCount, "IX_Movies_ViewCount").IsDescending();
            entity.HasIndex(e => e.Year, "IX_Movies_Year");
            entity.HasIndex(e => e.Slug, "UQ__Movies__BC7B5FB6B116A7B6").IsUnique();

            entity.Property(e => e.ApiId).HasMaxLength(50);
            entity.Property(e => e.Content).HasColumnType("text");
            entity.Property(e => e.DescriptionVi).HasColumnType("text");
            entity.Property(e => e.SeoIntro).HasColumnType("text");
            entity.Property(e => e.SeoIntroStatus).HasMaxLength(16);
            entity.Property(e => e.SeoIntroUpdatedAt).HasColumnType("timestamp without time zone");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("now()");
            entity.Property(e => e.EpisodeCurrent).HasMaxLength(50);
            entity.Property(e => e.EpisodeTotal).HasMaxLength(50);
            entity.Property(e => e.IsActive).HasDefaultValue(true);
            entity.Property(e => e.IsCopyright).HasDefaultValue(false);
            entity.Property(e => e.IsRecommended).HasDefaultValue(false);
            entity.Property(e => e.Language).HasMaxLength(50);
            entity.Property(e => e.Name).HasMaxLength(255);
            entity.Property(e => e.OriginalName).HasMaxLength(255);
            entity.Property(e => e.PosterUrl).HasMaxLength(500);
            entity.Property(e => e.Quality).HasMaxLength(50);
            entity.Property(e => e.Rating).HasDefaultValue(0m).HasColumnType("decimal(3, 1)");
            entity.Property(e => e.RatingCount).HasDefaultValue(0);
            entity.Property(e => e.Slug).HasMaxLength(200);
            entity.Property(e => e.Status).HasMaxLength(50);
            entity.Property(e => e.ThumbUrl).HasMaxLength(500);
            entity.Property(e => e.Time).HasMaxLength(50);
            entity.Property(e => e.TrailerUrl).HasMaxLength(500);
            entity.Property(e => e.Type).HasMaxLength(50);
            entity.Property(e => e.UpdatedAt).HasDefaultValueSql("now()");
            entity.Property(e => e.ViewCount).HasDefaultValue(0);

            entity.HasMany(d => d.Actors).WithMany(p => p.Movies)
                .UsingEntity<Dictionary<string, object>>(
                    "MovieActor",
                    r => r.HasOne<Actor>().WithMany().HasForeignKey("ActorId").HasConstraintName("FK__MovieActo__Actor__6B24EA82"),
                    l => l.HasOne<Movie>().WithMany().HasForeignKey("MovieId").HasConstraintName("FK__MovieActo__Movie__6A30C649"),
                    j => { j.HasKey("MovieId", "ActorId").HasName("PK__MovieAct__EEA9AABE4EA61940"); j.ToTable("MovieActors"); });

            entity.HasMany(d => d.Categories).WithMany(p => p.Movies)
                .UsingEntity<Dictionary<string, object>>(
                    "MovieCategory",
                    r => r.HasOne<Category>().WithMany().HasForeignKey("CategoryId").HasConstraintName("FK__MovieCate__Categ__59FA5E80"),
                    l => l.HasOne<Movie>().WithMany().HasForeignKey("MovieId").HasConstraintName("FK__MovieCate__Movie__59063A47"),
                    j => { j.HasKey("MovieId", "CategoryId").HasName("PK__MovieCat__EA4207BAA3EAFAAD"); j.ToTable("MovieCategories"); });

            entity.HasMany(d => d.Countries).WithMany(p => p.Movies)
                .UsingEntity<Dictionary<string, object>>(
                    "MovieCountry",
                    r => r.HasOne<Country>().WithMany().HasForeignKey("CountryId").HasConstraintName("FK__MovieCoun__Count__5DCAEF64"),
                    l => l.HasOne<Movie>().WithMany().HasForeignKey("MovieId").HasConstraintName("FK__MovieCoun__Movie__5CD6CB2B"),
                    j => { j.HasKey("MovieId", "CountryId").HasName("PK__MovieCou__AADF82134A71A76F"); j.ToTable("MovieCountries"); });

            entity.HasMany(d => d.Directors).WithMany(p => p.Movies)
                .UsingEntity<Dictionary<string, object>>(
                    "MovieDirector",
                    r => r.HasOne<Director>().WithMany().HasForeignKey("DirectorId").HasConstraintName("FK__MovieDire__Direc__6EF57B66"),
                    l => l.HasOne<Movie>().WithMany().HasForeignKey("MovieId").HasConstraintName("FK__MovieDire__Movie__6E01572D"),
                    j => { j.HasKey("MovieId", "DirectorId").HasName("PK__MovieDir__39BEFDFE237775CE"); j.ToTable("MovieDirectors"); });
        });

        // ===== NOTIFICATIONS =====
        modelBuilder.Entity<Notification>(entity =>
        {
            entity.HasKey(e => e.NotificationId).HasName("PK__Notifica__20CF2E1229953B40");
            entity.HasIndex(e => e.UserId, "IX_Notifications_UserId");
            entity.Property(e => e.Content).HasColumnType("text");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("now()");
            entity.Property(e => e.IsRead).HasDefaultValue(false);
            entity.Property(e => e.Title).HasMaxLength(255);
            entity.Property(e => e.Type).HasMaxLength(50).HasDefaultValue("info");
            entity.Property(e => e.Url).HasMaxLength(500);

            entity.HasOne(d => d.User).WithMany(p => p.Notifications)
                .HasForeignKey(d => d.UserId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("FK__Notificat__UserI__1332DBDC");

            entity.HasIndex(e => e.BroadcastId, "IX_Notifications_BroadcastId");
            entity.HasOne(d => d.Broadcast).WithMany(p => p.Notifications)
                .HasForeignKey(d => d.BroadcastId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        // ===== RATINGS =====
        modelBuilder.Entity<Rating>(entity =>
        {
            entity.HasKey(e => e.RatingId).HasName("PK__Ratings__FCCDF87CCCFCF95A");
            entity.HasIndex(e => new { e.UserId, e.MovieId }, "UQ__Ratings__A335E50C987AA62A").IsUnique();
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("now()");
            entity.Property(e => e.Rating1).HasColumnName("Rating");
            entity.Property(e => e.UpdatedAt).HasDefaultValueSql("now()");

            entity.HasOne(d => d.Movie).WithMany(p => p.Ratings)
                .HasForeignKey(d => d.MovieId)
                .HasConstraintName("FK__Ratings__MovieId__7C4F7684");

            entity.HasOne(d => d.User).WithMany(p => p.Ratings)
                .HasForeignKey(d => d.UserId)
                .HasConstraintName("FK__Ratings__UserId__7B5B524B");
        });
        // ===== WATCH HISTORIES =====
        modelBuilder.Entity<WatchHistory>(entity =>
        {
            entity.HasKey(e => e.HistoryId).HasName("PK__WatchHis__4D7B4ABD26257E5D");

            entity.ToTable("WatchHistory");

            entity.HasIndex(e => e.UserId, "IX_WatchHistory_UserId");

            entity.HasIndex(e => new { e.UserId, e.MovieId, e.EpisodeNumber }, "UQ__WatchHis__8B23F7CD32F4524D").IsUnique();

            entity.Property(e => e.EpisodeNumber).HasDefaultValue(1);
            entity.Property(e => e.IsCompleted).HasDefaultValue(false);
            entity.Property(e => e.LastWatchedAt).HasDefaultValueSql("now()");
            entity.Property(e => e.TotalDuration).HasDefaultValue(0);
            entity.Property(e => e.WatchedDuration).HasDefaultValue(0);

            entity.HasOne(d => d.Movie).WithMany(p => p.WatchHistories)
                .HasForeignKey(d => d.MovieId)
                .HasConstraintName("FK__WatchHist__Movie__0D7A0286");

            entity.HasOne(d => d.User).WithMany(p => p.WatchHistories)
                .HasForeignKey(d => d.UserId)
                .HasConstraintName("FK__WatchHist__UserI__0C85DE4D");
        });

        // ===== IGNORE API MODELS =====
        modelBuilder.Ignore<MovieWeb.Models.API.ApiMovie>();
        modelBuilder.Ignore<MovieWeb.Models.API.Category>();
        modelBuilder.Ignore<MovieWeb.Models.API.Country>();

        // ===== ADVERTISEMENTS =====
        modelBuilder.Entity<Advertisement>(entity =>
        {
            entity.HasKey(e => e.AdId).HasName("PK__Advertisements");

            entity.Property(e => e.AdName).IsRequired().HasMaxLength(200);
            entity.Property(e => e.Placement).IsRequired().HasMaxLength(50);
            entity.Property(e => e.AdContentUrl).IsRequired().HasMaxLength(1000);
            entity.Property(e => e.ClickUrl).HasMaxLength(1000);
            entity.Property(e => e.Description).HasMaxLength(500);
            entity.Property(e => e.IsActive).HasDefaultValue(true);
            entity.Property(e => e.DisplayOrder).HasDefaultValue(0);
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("now()");

            entity.HasIndex(e => e.Placement, "IX_Advertisements_Placement");
            entity.HasIndex(e => e.IsActive, "IX_Advertisements_IsActive");
        });

        // ===== WATCH PARTY ROOMS =====
        modelBuilder.Entity<WatchPartyRoom>(entity =>
        {
            entity.ToTable("WatchPartyRooms");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.RoomCode).IsRequired().HasMaxLength(10);
            entity.Property(e => e.Title).IsRequired().HasMaxLength(200);
            entity.Property(e => e.ShareToken).HasMaxLength(64);
            entity.Property(e => e.MovieSlug).HasMaxLength(255);
            entity.Property(e => e.ServerName).HasMaxLength(50);
            entity.Property(e => e.PinCode).HasMaxLength(20);
            entity.Property(e => e.MaxMembers).HasDefaultValue(20);
            entity.Property(e => e.OnlyHostControl).HasDefaultValue(true);
            entity.Property(e => e.IsActive).HasDefaultValue(true);
            entity.Property(e => e.IsPrivate).HasDefaultValue(false);
            entity.Property(e => e.IsPlaying).HasDefaultValue(false);
            entity.Property(e => e.CurrentTime).HasDefaultValue(0);
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("now()");
            entity.Property(e => e.UpdatedAt).HasDefaultValueSql("now()");

            entity.HasIndex(e => e.RoomCode, "IX_WatchPartyRooms_RoomCode").IsUnique();
            entity.HasIndex(e => e.ShareToken, "IX_WatchPartyRooms_ShareToken").IsUnique();
            entity.HasIndex(e => e.HostUserId, "IX_WatchPartyRooms_HostUserId");
            entity.HasIndex(e => e.MovieId, "IX_WatchPartyRooms_MovieId");
            entity.HasIndex(e => e.IsActive, "IX_WatchPartyRooms_IsActive");
            entity.HasIndex(e => e.IsPrivate, "IX_WatchPartyRooms_IsPrivate");

            entity.HasOne(d => d.Movie)
                .WithMany()
                .HasForeignKey(d => d.MovieId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(d => d.HostUser)
                .WithMany()
                .HasForeignKey(d => d.HostUserId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(d => d.Episode)
                .WithMany()
                .HasForeignKey(d => d.EpisodeId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        // ===== WATCH PARTY MEMBERS =====
        modelBuilder.Entity<WatchPartyMember>(entity =>
        {
            entity.ToTable("WatchPartyMembers");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.UserName).IsRequired().HasMaxLength(100);
            entity.Property(e => e.AvatarUrl).HasMaxLength(500);
            entity.Property(e => e.ConnectionId).HasMaxLength(100);
            entity.Property(e => e.IsHost).HasDefaultValue(false);
            entity.Property(e => e.IsActive).HasDefaultValue(true);
            entity.Property(e => e.JoinedAt).HasDefaultValueSql("now()");

            entity.HasIndex(e => e.RoomId, "IX_WatchPartyMembers_RoomId");
            entity.HasIndex(e => e.UserId, "IX_WatchPartyMembers_UserId");
            entity.HasIndex(e => e.ConnectionId, "IX_WatchPartyMembers_ConnectionId");

            entity.HasOne(d => d.Room)
                .WithMany(p => p.Members)
                .HasForeignKey(d => d.RoomId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(d => d.User)
                .WithMany()
                .HasForeignKey(d => d.UserId)
                .OnDelete(DeleteBehavior.SetNull);
        });
        
        // ===== Đợt 6: SITE SETTINGS =====
        modelBuilder.Entity<SiteSetting>(entity =>
        {
            entity.ToTable("SiteSettings");
            entity.HasKey(e => e.Key);
            entity.Property(e => e.Key).HasMaxLength(100);
            entity.Property(e => e.Value).HasColumnType("text");
            entity.Property(e => e.UpdatedAt).HasDefaultValueSql("now()");
        });

        // ===== Đợt 6: USER UI PREFERENCES =====
        modelBuilder.Entity<MovieSlugRedirect>(entity =>
        {
            entity.ToTable("MovieSlugRedirects");
            entity.HasKey(e => e.OldSlug);
            entity.Property(e => e.OldSlug).HasMaxLength(255);
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("now()");
            entity.HasIndex(e => e.MovieId);
            entity.HasOne(d => d.Movie).WithMany()
                .HasForeignKey(d => d.MovieId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<WebPushSubscription>(entity =>
        {
            entity.ToTable("WebPushSubscriptions");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Endpoint).IsRequired().HasMaxLength(1000);
            entity.Property(e => e.P256dh).IsRequired().HasMaxLength(200);
            entity.Property(e => e.Auth).IsRequired().HasMaxLength(100);
            entity.Property(e => e.UserAgent).HasMaxLength(300);
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("now()");
            entity.HasIndex(e => e.Endpoint).IsUnique();
            entity.HasIndex(e => e.UserId);

            entity.HasOne(d => d.User).WithMany()
                .HasForeignKey(d => d.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<UserUiPreference>(entity =>
        {
            entity.ToTable("UserUiPreferences");
            entity.HasKey(e => e.UserId);
            entity.Property(e => e.UserId).ValueGeneratedNever();
            entity.Property(e => e.Ui).IsRequired().HasMaxLength(4);
            entity.Property(e => e.SwitchCount).HasDefaultValue(0);
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("now()");
            entity.Property(e => e.UpdatedAt).HasDefaultValueSql("now()");

            entity.HasOne(d => d.User).WithOne()
                .HasForeignKey<UserUiPreference>(d => d.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // ===== Đợt 6: UI FEEDBACKS =====
        modelBuilder.Entity<UiFeedback>(entity =>
        {
            entity.ToTable("UiFeedbacks");
            entity.HasKey(e => e.UserId);
            entity.Property(e => e.UserId).ValueGeneratedNever();
            entity.Property(e => e.Choice).IsRequired().HasMaxLength(10);
            entity.Property(e => e.Comment).HasMaxLength(1000);
            entity.Property(e => e.UiAtVote).IsRequired().HasMaxLength(4);
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("now()");
            entity.Property(e => e.UpdatedAt).HasDefaultValueSql("now()");

            entity.HasOne(d => d.User).WithOne()
                .HasForeignKey<UiFeedback>(d => d.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // ===== Đợt 6: NOTIFICATION TEMPLATES =====
        modelBuilder.Entity<NotificationTemplate>(entity =>
        {
            entity.ToTable("NotificationTemplates");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Name).IsRequired().HasMaxLength(100);
            entity.Property(e => e.Title).IsRequired().HasMaxLength(150);
            entity.Property(e => e.Content).IsRequired().HasMaxLength(1000);
            entity.Property(e => e.StyleJson).HasColumnType("text");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("now()");
            entity.Property(e => e.UpdatedAt).HasDefaultValueSql("now()");
        });

        // ===== Đợt 6: ADMIN BROADCASTS =====
        modelBuilder.Entity<AdminBroadcast>(entity =>
        {
            entity.ToTable("AdminBroadcasts");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Title).IsRequired().HasMaxLength(150);
            entity.Property(e => e.Content).IsRequired().HasMaxLength(1000);
            entity.Property(e => e.StyleJson).HasColumnType("text");
            entity.Property(e => e.Url).HasMaxLength(500);
            entity.Property(e => e.TargetType).IsRequired().HasMaxLength(10);
            entity.Property(e => e.Status).IsRequired().HasMaxLength(10);
            entity.Property(e => e.RecipientCount).HasDefaultValue(0);
            entity.Property(e => e.SendPush).HasDefaultValue(false);
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("now()");
            entity.HasIndex(e => e.CreatedAt, "IX_AdminBroadcasts_CreatedAt");
        });

        OnModelCreatingPartial(modelBuilder);
    }

    partial void OnModelCreatingPartial(ModelBuilder modelBuilder);
}