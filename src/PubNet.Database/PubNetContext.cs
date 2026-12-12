using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PubNet.Database.Models;

namespace PubNet.Database;

public class PubNetContext : DbContext, IDesignTimeDbContextFactory<PubNetContext>
{
	public PubNetContext()
	{
	}

	public PubNetContext(DbContextOptions<PubNetContext> options) : base(options)
	{
	}

	public static async Task RunMigrations(IServiceProvider serviceProvider,
		CancellationToken cancellationToken = default)
	{
		var logger = serviceProvider.GetRequiredService<ILogger<PubNetContext>>();

		logger.LogDebug("Checking for pending database migrations");

		using var startupScope = serviceProvider.GetRequiredService<IServiceScopeFactory>().CreateScope();

		var context = startupScope.ServiceProvider.GetRequiredService<PubNetContext>();

		IReadOnlyCollection<string> pending = [.. await context.Database.GetPendingMigrationsAsync(cancellationToken)];
		if (pending.Count == 0)
		{
			logger.LogInformation("No pending database migrations");

			return;
		}

		logger.LogInformation("Migrating database…");

		if (logger.IsEnabled(LogLevel.Debug))
		{
			foreach (var migration in pending)
				logger.LogDebug("Found pending migration: {PendingMigration}", migration);
		}

		await context.Database.MigrateAsync(cancellationToken);

		logger.LogInformation("Done migrating database");
	}

	public DbSet<Package> Packages { get; set; } = null!;

	public DbSet<PackageVersion> PackageVersions { get; set; } = null!;

	public DbSet<LocalPatchPackage> LocalPatchPackages { get; set; } = null!;

	public DbSet<Author> Authors { get; set; } = null!;

	public DbSet<PendingArchive> PendingArchives { get; set; } = null!;

	public DbSet<PackageVersionAnalysis> PackageVersionAnalyses { get; set; } = null!;

	public DbSet<Setting> Settings { get; set; } = null!;

	public DbSet<PasswordResetToken> PasswordResetTokens { get; set; } = null!;

	/// <inheritdoc />
	public PubNetContext CreateDbContext(string[] args)
	{
		var optionsBuilder = new DbContextOptionsBuilder<PubNetContext>();
		optionsBuilder
			.UseNpgsql("Host=localhost;Database=pubnet;Username=pubnet;Password=pubnet")
			.ConfigureWarnings(w => w.Throw(RelationalEventId.MultipleCollectionIncludeWarning))
			;

		return new(optionsBuilder.Options);
	}

	/// <inheritdoc />
	protected override void OnModelCreating(ModelBuilder modelBuilder)
	{
		base.OnModelCreating(modelBuilder);

		modelBuilder.Entity<Author>()
			.HasIndex(a => a.Email)
			.IsUnique();

		modelBuilder.Entity<Author>()
			.HasIndex(a => a.UserName)
			.IsUnique();

		modelBuilder.Entity<Package>()
			.HasOne<Author>(nameof(Package.Author))
			.WithMany(a => a.Packages);

		modelBuilder.Entity<Package>()
			.HasIndex(p => p.Name)
			.IsUnique();

		modelBuilder.Entity<Package>()
			.Navigation(p => p.Latest)
			.AutoInclude();

		modelBuilder.Entity<PackageVersion>()
			.HasIndex(p => p.PublishedAtUtc)
			.IsDescending();

		modelBuilder.Entity<PackageVersion>()
			.HasOne<PackageVersionAnalysis>(p => p.Analysis)
			.WithOne(a => a.Version)
			.HasForeignKey<PackageVersionAnalysis>(a => a.VersionId)
			.IsRequired(false);

		modelBuilder.Entity<PackageVersion>()
			.HasIndex(p => p.Version);

		modelBuilder.Entity<PackageVersion>()
			.Property(v => v.PubSpec)
			.HasColumnType("json");

		modelBuilder.Entity<PackageVersionAnalysis>()
			.HasOne<PackageVersion>(a => a.Version)
			.WithOne(p => p.Analysis)
			.IsRequired();

		modelBuilder.Entity<PackageVersionAnalysis>()
			.Navigation(a => a.Version)
			.AutoInclude();

		modelBuilder.Entity<PendingArchive>()
			.Navigation(p => p.Uploader)
			.AutoInclude();

		modelBuilder.Entity<PasswordResetToken>()
			.HasIndex(t => t.TokenHash)
			.IsUnique();

		modelBuilder.Entity<PasswordResetToken>()
			.HasOne(t => t.Author)
			.WithMany()
			.HasForeignKey(t => t.AuthorId)
			.OnDelete(DeleteBehavior.Cascade);
	}
}
