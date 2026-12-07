using System.Text.Json;
using Microsoft.Extensions.FileProviders;
using MerchantCommerceApi.Data;
using MerchantCommerceApi.Endpoints;
using MerchantCommerceApi.Helpers;

if (args.Contains("--self-test"))
{
    var exitCode = await TestRunner.RunAllAsync(Directory.GetCurrentDirectory());
    Environment.Exit(exitCode);
}

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton<SqliteDb>();
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower;
    options.SerializerOptions.DictionaryKeyPolicy = JsonNamingPolicy.SnakeCaseLower;
});
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        policy.AllowAnyOrigin()
              .AllowAnyHeader()
              .AllowAnyMethod();
    });
});

var app = builder.Build();
app.UseCors();

var db = app.Services.GetRequiredService<SqliteDb>();
db.EnsureFullSchemaAndSeed();
AuthEndpoints.EnsureAuthSchemaAndSeed(db);

var v1 = app.MapGroup("/api/v1");
v1.MapAuthEndpoints();
v1.MapCoreEndpoints();
v1.MapGovernanceEndpoints();
v1.MapPaymentsEndpoints();
v1.MapAiAndCommerceEndpoints();

// Serve built React frontend from ../frontend/dist so `dotnet run` runs the full app
var frontendDist = Path.GetFullPath(Path.Combine(app.Environment.ContentRootPath, "..", "frontend", "dist"));
if (Directory.Exists(frontendDist))
{
    var fileProvider = new PhysicalFileProvider(frontendDist);
    app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = fileProvider });
    app.UseStaticFiles(new StaticFileOptions { FileProvider = fileProvider });

    var indexFile = Path.Combine(frontendDist, "index.html");
    app.MapFallback(async context =>
    {
        if (context.Request.Path.StartsWithSegments("/api"))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }
        context.Response.ContentType = "text/html; charset=utf-8";
        await context.Response.SendFileAsync(indexFile);
    });
}

var port = Environment.GetEnvironmentVariable("PORT");
if (!string.IsNullOrWhiteSpace(port))
{
    app.Run($"http://0.0.0.0:{port}");
}
else
{
    app.Run("http://localhost:8000");
}
