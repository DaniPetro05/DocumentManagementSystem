using DocumentManagementSystem;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;

namespace IntegrationTests;

public class TestWebApplicationFactory : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");

        builder.ConfigureAppConfiguration((context, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Default"] = "Host=localhost;Database=documentsystem;Username=postgres;Password=root",
                ["RABBITMQ_HOST"] = "localhost",
                ["RABBITMQ_USER"] = "admin",
                ["RABBITMQ_PASS"] = "secure_password",
                ["MINIO_ENDPOINT"] = "localhost:9000",
                ["MINIO_ACCESS_KEY"] = "minioadmin",
                ["MINIO_SECRET_KEY"] = "minioadmin"
            });
        });
    }
}