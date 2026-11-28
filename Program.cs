using EDDiscoverySystemsDB;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

var builder = Host.CreateApplicationBuilder();

builder.Configuration.AddJsonFile("appsettings.json", optional: true);

builder.Logging.AddConsole();
builder.Logging.AddDebug();

builder.Services.AddHttpClient();

builder.Services.AddOptions<SystemsDBSettings>()
    .Bind(builder.Configuration.GetSection("SystemsDB"))
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services.AddSingleton<SystemsDB>();

using var host = builder.Build();

var sysdb = host.Services.GetRequiredService<SystemsDB>();
sysdb.Run();

