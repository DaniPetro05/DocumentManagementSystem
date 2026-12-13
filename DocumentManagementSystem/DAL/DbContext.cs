using Microsoft.EntityFrameworkCore;
using DocumentManagementSystem.Models;
namespace DocumentManagementSystem.DAL;

public class AppDbContext : DbContext //Inheritance
{
    protected readonly IConfiguration Configuration;
    public AppDbContext(IConfiguration configuration)
    {
        Configuration = configuration;
    }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        //optionsBuilder.UseNpgsql(Configuration.GetConnectionString("DefaultConnection"));
        optionsBuilder.UseNpgsql(Configuration.GetConnectionString("Default"));
    }
    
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