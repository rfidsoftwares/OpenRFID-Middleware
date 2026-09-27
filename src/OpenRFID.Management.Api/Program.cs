using OpenRFID.Core.Abstractions;
using OpenRFID.Core.Abstractions.Discovery;
using OpenRFID.Core.Engine.Configuration;
using OpenRFID.Core.Engine.Discovery;
using OpenRFID.Core.Engine.Orchestration;
using OpenRFID.Management.Api.Middleware;
using OpenRFID.Management.Api.Services;
using OpenRFID.Management.Api.WebSockets;

AppDomain.CurrentDomain.AssemblyResolve += (sender, args) =>
{
    var assemblyName = new System.Reflection.AssemblyName(args.Name).Name;
    if (string.IsNullOrEmpty(assemblyName)) return null;

    string[] probeDirs = [
        AppDomain.CurrentDomain.BaseDirectory,
        Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "lib"),
        @"F:\work\open library\OpenRFID Middleware\src\plugins\OpenRFID.Plugins.Identium\lib",
        @"C:\Users\Akash\Downloads\RFIDDemo3412_beta(2)\RFIDDemo3412_beta"
    ];

    foreach (var dir in probeDirs)
    {
        if (!Directory.Exists(dir)) continue;
        string candidate = Path.Combine(dir, $"{assemblyName}.dll");
        if (File.Exists(candidate))
        {
            try { return System.Reflection.Assembly.LoadFrom(candidate); } catch { }
        }
    }
    return null;
};

var builder = WebApplication.CreateBuilder(args);

// Add Services
builder.Services.AddSingleton<ConfigurationService>();
builder.Services.AddSingleton<MiddlewareOrchestrator>();
builder.Services.AddSingleton<IReaderConnectionFactory, ReaderConnectionFactory>();
builder.Services.AddSingleton<IDiscoveryService, DiscoveryService>();
builder.Services.AddSingleton<TagWebSocketHandler>();
builder.Services.AddSingleton<LogWebSocketHandler>();

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new Microsoft.OpenApi.Models.OpenApiInfo
    {
        Title = "OpenRFID Middleware Management API",
        Version = "v1.0.0",
        Description = "Enterprise REST and WebSockets management endpoints for OpenRFID Middleware."
    });
});

var app = builder.Build();

// Enable WebSockets
app.UseWebSockets();

// Enable Swagger UI
app.UseSwagger();
app.UseSwaggerUI(c =>
{
    c.SwaggerEndpoint("/swagger/v1/swagger.json", "OpenRFID Management API v1");
});

// Serve Dashboard UI static files
app.UseDefaultFiles();
app.UseStaticFiles();

app.UseRouting();

// Register Configurable API Key Authentication Middleware
app.UseMiddleware<ApiKeyAuthMiddleware>();

app.MapControllers();

// WebSocket endpoints
app.Map("/ws/tags", async (HttpContext context, TagWebSocketHandler handler) =>
{
    if (context.WebSockets.IsWebSocketRequest)
    {
        using var webSocket = await context.WebSockets.AcceptWebSocketAsync();
        await handler.HandleWebSocketAsync(context, webSocket);
    }
    else
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
    }
});

app.Map("/ws/logs", async (HttpContext context, LogWebSocketHandler handler) =>
{
    if (context.WebSockets.IsWebSocketRequest)
    {
        using var webSocket = await context.WebSockets.AcceptWebSocketAsync();
        await handler.HandleWebSocketAsync(context, webSocket);
    }
    else
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
    }
});

// Start Middleware Orchestrator
var orchestrator = app.Services.GetRequiredService<MiddlewareOrchestrator>();
var configService = app.Services.GetRequiredService<ConfigurationService>();
var readerFactory = app.Services.GetRequiredService<IReaderConnectionFactory>();
await orchestrator.StartAsync();

foreach (var readerConfig in configService.Current.Readers)
{
    try
    {
        var conn = await readerFactory.CreateConnectionAsync(readerConfig);
        orchestrator.RegisterReaderConnection(conn, readerConfig);
        _ = Task.Run(async () =>
        {
            try
            {
                await orchestrator.ConnectReaderAsync(readerConfig.ReaderId);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Startup] Auto-connect for '{readerConfig.ReaderId}' failed: {ex.Message}");
            }
        });
    }
    catch (Exception ex)
    {
        Console.WriteLine($"[Startup] Failed to create connection for reader '{readerConfig.ReaderId}': {ex.Message}");
    }
}

app.Run();

// Partial class for WebApplicationFactory integration testing
public partial class Program { }

