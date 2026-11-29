using EDDiscoverySystemsDB;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddHttpClient();

builder.Services.AddOptions<SystemsDBSettings>()
    .Bind(builder.Configuration.GetSection("SystemsDB"))
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services.AddSingleton<SystemsDB>();

using var host = builder.Build();

var sysdb = host.Services.GetRequiredService<SystemsDB>();
sysdb.Run();

