namespace DocumentManagementSystem;
using DAL;
using Microsoft.EntityFrameworkCore;
using Extensions;
using DocumentManagementSystem.Services;
using Minio;

public partial class Program
{
    public static async Task Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        var minioClient = new MinioClient()
            .WithEndpoint(builder.Configuration["MINIO_ENDPOINT"] ?? "minio:9000")
            .WithCredentials(
                builder.Configuration["MINIO_ACCESS_KEY"] ?? "minioadmin",
                builder.Configuration["MINIO_SECRET_KEY"] ?? "minioadmin")
            .WithSSL(false)
            .Build();

        builder.Services.AddSingleton(minioClient);

        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddSwaggerGen();
        builder.Services.AddControllers();

        builder.Services.AddScoped<IRabbitMqPublisher, RabbitMqPublisher>();
        builder.Services.AddScoped<IMinioService, MinioService>();

        builder.Services.AddDbContext<AppDbContext>(options => options.UseNpgsql(builder.Configuration.GetConnectionString("Default")));
        
        //builder.Services.AddSingleton<RabbitMqPublisher>();
        
        //builder.Services.AddSingleton<MinioService>();
        
        var app = builder.Build();
        
        app.UseCors(options => options.AllowAnyHeader().AllowAnyMethod().AllowAnyOrigin());
        app.UseRouting();
        
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseSwagger();
        app.UseSwaggerUI(c =>
        {
            c.SwaggerEndpoint("/swagger/v1/swagger.json", "DocumentManagementSystem.API v1");
        });
        MigrationExtension.MigrationApplication(app);
        app.MapControllers();
        //await RabbitMq.CreateEnvironment();

        app.Run();
    }
}