using DocumentManagementSystem;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace IntegrationTests;

public class TestWebApplicationFactory : WebApplicationFactory<Program>
{
    static TestWebApplicationFactory()
    {
        Environment.SetEnvironmentVariable("ConnectionStrings__Default",
            "Host=localhost;Database=documentsystem;Username=postgres;Password=root");
        Environment.SetEnvironmentVariable("RABBITMQ_HOST", "localhost");
        Environment.SetEnvironmentVariable("RABBITMQ_USER", "admin");
        Environment.SetEnvironmentVariable("RABBITMQ_PASS", "secure_password");
        Environment.SetEnvironmentVariable("MINIO_ENDPOINT", "localhost:9000");
        Environment.SetEnvironmentVariable("MINIO_ACCESS_KEY", "minioadmin");
        Environment.SetEnvironmentVariable("MINIO_SECRET_KEY", "minioadmin");
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
    }
}   