using Microsoft.EntityFrameworkCore;
using DocumentManagementSystem.Models;
namespace DocumentManagementSystem.DAL;

public class AppDbContext : DbContext
{
    /*protected readonly IConfiguration Configuration;
    public AppDbContext(IConfiguration configuration)
    {
        Configuration = configuration;
    }*/

    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    /*protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        //optionsBuilder.UseNpgsql(Configuration.GetConnectionString("Default"));
        if (!optionsBuilder.IsConfigured && Configuration != null)
        {
            optionsBuilder.UseNpgsql(Configuration.GetConnectionString("Default"));
        }
    }*/
    
    public DbSet<Document> Documents { get; set; }
    public DbSet<ConvertedDocument> ConvertedDocuments { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ConvertedDocument>()
            .HasOne(c => c.Document)
            .WithMany(d => d.ConvertedDocuments)
            .HasForeignKey(c => c.DocumentId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}