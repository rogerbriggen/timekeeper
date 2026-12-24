using Microsoft.AspNetCore.Mvc;
using Timekeeper.Core.Sync;
using Timekeeper.Server.Auth;

namespace Timekeeper.Server.Sync;

public static class SyncEndpoint
{
    // 500 entries with full notes, every character escaped as \uXXXX, need about 1.7 MB.
    public const long MaxBodySize = 2 * 1024 * 1024;

    public static void MapSync(this IEndpointRouteBuilder api) =>
        api.MapPost(ApiRoutes.Sync, HandleAsync)
            .WithMetadata(new RequestSizeLimitAttribute(MaxBodySize));

    private static async Task<IResult> HandleAsync(
        SyncRequest request, ICurrentUser user, SyncService sync, CancellationToken ct)
    {
        if (SyncRequestValidator.Validate(request) is { } error)
        {
            return TypedResults.Problem(error, statusCode: StatusCodes.Status400BadRequest);
        }

        var response = await sync.SyncAsync(user.UserId, request, ct);
        return TypedResults.Json(response, CoreJsonContext.Default.SyncResponse);
    }
}
