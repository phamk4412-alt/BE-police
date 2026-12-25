using PoliceBackend.Config;
using PoliceBackend.Controllers;

namespace PoliceBackend.Modules.Pursuit;

public static class PursuitModule
{
    private const string StaffPolicy = AuthorizationPolicies.CanViewIncidents;     // Admin, Police, Support
    private const string CoordinatorPolicy = AuthorizationPolicies.CanManageNews;  // Admin, Support

    public static IEndpointRouteBuilder MapPursuitModule(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api");

        // Cong khai: ai cung xem duoc.
        api.MapGet("/wanted", PursuitController.GetWantedAsync).AllowAnonymous();
        api.MapGet("/traffic-cameras", PursuitController.GetCamerasAsync).AllowAnonymous();
        api.MapGet("/pursuits/public", PursuitController.GetPublicPursuitsAsync).AllowAnonymous();

        // Nguoi dan (va moi tai khoan) gui tin nhin thay.
        api.MapPost("/pursuits/sightings", PursuitController.CreateSightingAsync)
            .DisableAntiforgery()
            .RequireAuthorization(AuthorizationPolicies.CanTrackIncident);
        api.MapGet("/pursuits/sightings/mine", PursuitController.GetMySightingsAsync)
            .RequireAuthorization(AuthorizationPolicies.CanTrackIncident);

        // Can bo xem vu truy bat va tin bao.
        api.MapGet("/pursuits", PursuitController.GetCasesAsync).RequireAuthorization(StaffPolicy);
        api.MapGet("/pursuits/sightings", PursuitController.GetSightingsAsync).RequireAuthorization(StaffPolicy);

        // Admin / Ho tro: xac minh tin, mo vu, dieu phoi.
        api.MapPatch("/pursuits/sightings/{id:guid}", PursuitController.ReviewSightingAsync).RequireAuthorization(CoordinatorPolicy);
        api.MapPost("/pursuits", PursuitController.CreateCaseAsync).RequireAuthorization(CoordinatorPolicy);
        api.MapPatch("/pursuits/{id:guid}", PursuitController.UpdateCaseAsync).RequireAuthorization(CoordinatorPolicy);
        api.MapPost("/pursuits/{id:guid}/dispatches", PursuitController.CreateDispatchAsync).RequireAuthorization(CoordinatorPolicy);
        api.MapPatch("/pursuits/dispatches/{id:guid}", PursuitController.UpdateDispatchAsync).RequireAuthorization(CoordinatorPolicy);

        // Canh sat nhan lenh dieu phoi.
        api.MapGet("/police/me/dispatches", PursuitController.GetMyDispatchesAsync).RequireAuthorization(AuthorizationPolicies.PoliceOnly);
        api.MapPatch("/police/me/dispatches/{id:guid}", PursuitController.UpdateMyDispatchAsync).RequireAuthorization(AuthorizationPolicies.PoliceOnly);

        // Admin va Ho tro cap nhat danh sach truy na (them, sua, xoa, tai anh khuon mat).
        // Ho tro goi qua /api/support/wanted, Admin dung ca /api/admin/wanted cu.
        foreach (var prefix in new[] { "/admin/wanted", "/support/wanted" })
        {
            api.MapGet(prefix, PursuitController.GetAllWantedAsync).RequireAuthorization(CoordinatorPolicy);
            api.MapPost(prefix, PursuitController.CreateWantedAsync).RequireAuthorization(CoordinatorPolicy);
            api.MapPut(prefix + "/{id:guid}", PursuitController.UpdateWantedAsync).RequireAuthorization(CoordinatorPolicy);
            api.MapDelete(prefix + "/{id:guid}", PursuitController.DeleteWantedAsync).RequireAuthorization(CoordinatorPolicy);
            api.MapPost(prefix + "/{id:guid}/photo", FaceMatchController.UploadWantedPhotoAsync)
                .DisableAntiforgery().RequireAuthorization(CoordinatorPolicy);
        }

        // Nhan dien khuon mat truy na (Face++): camera IoT (X-Device-Key) hoac Admin / Ho tro gui anh.
        api.MapPost("/wanted/face-match", FaceMatchController.MatchAsync).DisableAntiforgery().AllowAnonymous();
        api.MapGet("/wanted/face-match/status", FaceMatchController.GetStatus).RequireAuthorization(CoordinatorPolicy);

        // Admin quan ly camera giao thong.
        api.MapGet("/admin/traffic-cameras", PursuitController.GetAllCamerasAsync).RequireAuthorization(AuthorizationPolicies.AdminOnly);
        api.MapPost("/admin/traffic-cameras", PursuitController.CreateCameraAsync).RequireAuthorization(AuthorizationPolicies.AdminOnly);
        api.MapPut("/admin/traffic-cameras/{id:guid}", PursuitController.UpdateCameraAsync).RequireAuthorization(AuthorizationPolicies.AdminOnly);
        api.MapDelete("/admin/traffic-cameras/{id:guid}", PursuitController.DeleteCameraAsync).RequireAuthorization(AuthorizationPolicies.AdminOnly);

        return app;
    }
}
