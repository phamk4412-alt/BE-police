using PoliceBackend.Config;
using PoliceBackend.Controllers;

namespace PoliceBackend.Modules.Iot;

public static class IotModule
{
    public static IEndpointRouteBuilder MapIotModule(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api");

        // ESP32 gui anh JPEG (body thô, Content-Type: image/jpeg) kem header X-Device-Key.
        api.MapPost("/iot/motion", IotController.ReceiveMotionAsync)
            .AllowAnonymous()
            .DisableAntiforgery();

        api.MapPost("/iot/heartbeat", IotController.HeartbeatAsync)
            .AllowAnonymous()
            .DisableAntiforgery();

        // Trang Giam sat IoT cua Ho tro chi doc danh sach thiet bi (khong co khoa).
        api.MapGet("/support/iot-devices", IotController.GetDevicesAsync)
            .RequireAuthorization(policy => policy.RequireRole(AppRoles.Support, AppRoles.Admin));

        api.MapPut("/support/uploads/{fileName}/restore", PoliceBackend.Services.StoredUploadFiles.RestoreMissingAsync)
            .RequireAuthorization(policy => policy.RequireRole(AppRoles.Support, AppRoles.Admin))
            .DisableAntiforgery();

        api.MapPost("/support/incidents/{id:guid}/call-attempts", IotController.AddCallAttemptAsync)
            .RequireAuthorization(AuthorizationPolicies.SupportOnly);

        api.MapGet("/admin/iot-devices", IotController.GetDevicesAsync)
            .RequireAuthorization(AuthorizationPolicies.AdminOnly);
        api.MapPost("/admin/iot-devices", IotController.CreateDeviceAsync)
            .RequireAuthorization(AuthorizationPolicies.AdminOnly);
        api.MapPut("/admin/iot-devices/{id:guid}", IotController.UpdateDeviceAsync)
            .RequireAuthorization(AuthorizationPolicies.AdminOnly);
        api.MapPost("/admin/iot-devices/{id:guid}/rotate-key", IotController.RotateKeyAsync)
            .RequireAuthorization(AuthorizationPolicies.AdminOnly);
        api.MapDelete("/admin/iot-devices/{id:guid}", IotController.DeleteDeviceAsync)
            .RequireAuthorization(AuthorizationPolicies.AdminOnly);

        return app;
    }
}
