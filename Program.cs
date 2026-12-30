using PoliceBackend.Config;
using PoliceBackend.Database;
using PoliceBackend.Middleware;
using PoliceBackend.Modules.Admin;
using PoliceBackend.Modules.Assistant;
using PoliceBackend.Modules.Iot;
using PoliceBackend.Modules.Pursuit;
using PoliceBackend.Modules.News;
using PoliceBackend.Modules.Police;
using PoliceBackend.Modules.Support;
using PoliceBackend.Modules.User;
using PoliceBackend.Routes;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddPoliceBackend(builder.Configuration, builder.Environment);
builder.Services.AddOpenApi();
builder.Services.AddHostedService<PoliceBackend.Services.KeepAwakeService>();
builder.Services.AddHostedService<PoliceBackend.Services.PriorityDispatchExpansionWorker>();

var app = builder.Build();
var demoOpenAccess = app.Configuration.GetValue("DemoOpenAccess", true);

var authSettings = app.Services.GetRequiredService<AuthSettings>();
PoliceBackend.Services.IncidentPhotoAccess.Configure(authSettings.SigningKey.Key);
if (string.IsNullOrWhiteSpace(authSettings.GoogleClientId))
{
    app.Logger.LogWarning("GOOGLE_CLIENT_ID is not set; Google login will be rejected.");
}

if (!authSettings.HasConfiguredSecret)
{
    app.Logger.LogWarning("AUTH_JWT_SECRET is missing or shorter than 32 characters; using a random key, so restarts sign everyone out.");
}

await app.Services.EnsureDatabaseReadyAsync();

app.MapOpenApi();
app.MapScalarApiReference();

app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/uploads") && !PoliceBackend.Services.IncidentPhotoAccess.IsValid(context.Request))
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return;
    }
    if (context.Request.Path.StartsWithSegments("/uploads") && HttpMethods.IsGet(context.Request.Method) &&
        await PoliceBackend.Services.StoredUploadFiles.TryServeAsync(context, app.Environment))
    {
        return;
    }
    await next();
});
app.UseStaticFiles();
app.UseMiddleware<CorsPreflightMiddleware>();
app.UseCors(CorsPolicyNames.OpenRealtime);
app.UseAuthentication();
app.UseMiddleware<AuthDebugMiddleware>();
app.UseAuthorization();

app.MapSharedRoutes();
app.MapNewsModule();
app.MapUserModule(demoOpenAccess);
app.MapPoliceModule(demoOpenAccess);
app.MapSupportModule(demoOpenAccess);
app.MapAdminModule();
app.MapAssistantModule();
app.MapIotModule();
app.MapPursuitModule();
app.MapRealtimeEndpoints(demoOpenAccess);

app.Run();

public partial class Program;
