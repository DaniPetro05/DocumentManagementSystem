using ConversionWorker;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddHostedService<ConversionWorkerService>();

var host = builder.Build();
await host.RunAsync();