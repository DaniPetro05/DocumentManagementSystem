using BatchProcessor;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddHostedService<BatchProcessorService>();

var host = builder.Build();
await host.RunAsync();