using Granary.Api.Models.DatabaseModels;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Granary.Api.Models
{
    public class GranaryDbContext : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>
    {
        public GranaryDbContext(DbContextOptions<GranaryDbContext> options) : base(options)
        {
        }

        public GranaryDbContext() { }

        public DbSet<Category> Categories { get; set; }
        public DbSet<Product> Products { get; set; }
        public DbSet<PantryItem> PantryItems { get; set; }
        public DbSet<Recipe> Recipes { get; set; }
        public DbSet<RecipeIngredient> RecipeIngredients { get; set; }
        public DbSet<ShoppingList> ShoppingLists { get; set; }
        public DbSet<ShoppingListItem> ShoppingListItems { get; set; }
        public DbSet<UserRecipeInteraction> UserRecipeInteractions { get; set; }
        public DbSet<Language> Languages { get; set; }
        public DbSet<UiTranslation> UiTranslations { get; set; }
        public DbSet<ProductTranslation> ProductTranslations { get; set; }
        public DbSet<RecipeTranslation> RecipeTranslations { get; set; }
        public DbSet<CategoryTranslation> CategoryTranslations { get; set; }
        public DbSet<Notification> Notifications { get; set; }
        public DbSet<DevicePushSubscription> DevicePushSubscriptions { get; set; }
        public DbSet<Diet> Diets { get; set; } = null!;
        public DbSet<DietTranslation> DietTranslations { get; set; } = null!;
        public DbSet<RecipeDiet> RecipeDiets { get; set; } = null!;
        public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);

            builder.Entity<ApplicationUser>()
                .Property(u => u.CreatedAtUtc)
                .HasDefaultValueSql("NOW()");

            builder.HasPostgresExtension("pg_trgm");

            // Indeksy trigramowe przyspieszają wyszukiwanie "zawiera" (ILIKE '%tekst%'),
            // którego zwykły indeks B-tree nie obsługuje.
            builder.Entity<Product>()
                .HasIndex(p => p.Name)
                .HasDatabaseName("IX_Products_Name_trgm")
                .HasMethod("gin")
                .HasOperators("gin_trgm_ops");
            builder.Entity<ProductTranslation>()
                .HasIndex(pt => pt.Name)
                .HasDatabaseName("IX_ProductTranslations_Name_trgm")
                .HasMethod("gin")
                .HasOperators("gin_trgm_ops");
            builder.Entity<Recipe>()
                .HasIndex(r => r.Title)
                .HasDatabaseName("IX_Recipes_Title_trgm")
                .HasMethod("gin")
                .HasOperators("gin_trgm_ops");
            builder.Entity<RecipeTranslation>()
                .HasIndex(rt => rt.Title)
                .HasDatabaseName("IX_RecipeTranslations_Title_trgm")
                .HasMethod("gin")
                .HasOperators("gin_trgm_ops");

            builder.Entity<PantryItem>()
                .HasIndex(p => new { p.UserId, p.ExpirationDate });
            builder.Entity<PantryItem>()
                .Property(p => p.StorageLocation)
                .HasConversion<string>();

            builder.Entity<PantryItem>()
                .Property(p => p.Status)
                .HasConversion<string>();

            builder.Entity<UserRecipeInteraction>()
                .HasKey(x => new { x.UserId, x.RecipeId });

            builder.Entity<UserRecipeInteraction>()
                .HasOne(x => x.Recipe)
                .WithMany()
                .HasForeignKey(x => x.RecipeId)
                .OnDelete(DeleteBehavior.Cascade);

            // Unikalność kodu języka (np. tylko jedno "pl")
            builder.Entity<Language>()
                .HasIndex(l => l.Code)
                .IsUnique();

            // Klucz tłumaczenia + Język muszą być unikalne
            builder.Entity<UiTranslation>()
                .HasIndex(t => new { t.Key, t.LanguageId })
                .IsUnique();

            // Unikalność tłumaczenia produktu dla konkretnego języka
            builder.Entity<ProductTranslation>()
                .HasIndex(pt => new { pt.ProductId, pt.LanguageId })
                .IsUnique();

            // Unikalność tłumaczenia przepisu dla konkretnego języka
            builder.Entity<RecipeTranslation>()
                .HasIndex(rt => new { rt.RecipeId, rt.LanguageId })
                .IsUnique();

            builder.Entity<CategoryTranslation>()
                .HasIndex(ct => new { ct.CategoryId, ct.LanguageId })
                .IsUnique();

            builder.Entity<PantryItem>()
                .HasIndex(p => new { p.UserId, p.ResolvedAt });

            builder.Entity<RecipeDiet>()
                .HasKey(rd => new { rd.RecipeId, rd.DietId });

            builder.Entity<RecipeDiet>()
                .HasOne(rd => rd.Recipe)
                .WithMany(r => r.RecipeDiets)
                .HasForeignKey(rd => rd.RecipeId);

            builder.Entity<RecipeDiet>()
                .HasOne(rd => rd.Diet)
                .WithMany(d => d.RecipeDiets)
                .HasForeignKey(rd => rd.DietId);

            builder.Entity<DietTranslation>()
                .HasKey(dt => new { dt.DietId, dt.LanguageId });

            builder.Entity<RefreshToken>(b =>
            {
                b.HasKey(r => r.Id);
                b.HasIndex(r => r.Token).IsUnique();
                b.HasOne(r => r.User)
                 .WithMany()
                 .HasForeignKey(r => r.UserId)
                 .OnDelete(DeleteBehavior.Cascade);
            });
        }
    }
}