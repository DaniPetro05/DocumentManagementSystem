using GenAiWorker;
using Microsoft.Extensions.DependencyInjection;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddHostedService<GenAiWorkerService>();
var host = builder.Build();
host.Run();