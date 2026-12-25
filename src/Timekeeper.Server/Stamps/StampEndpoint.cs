using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Timekeeper.Core.Model;
using Timekeeper.Core.Sync;
using Timekeeper.Server.Auth;

namespace Timekeeper.Server.Stamps;

public static class StampEndpoint
{
    private const long MaxBodySize = 16 * 1024;

    public static void MapStamps(this IEndpointRouteBuilder api) =>
        api.MapPost(ApiRoutes.Stamps, HandleAsync)
            .WithMetadata(new RequestSizeLimitAttribute(MaxBodySize));

    private static async Task<IResult> HandleAsync(
        HttpRequest http, ICurrentUser user, StampService stamps, CancellationToken ct)
    {
        try
        {
            var request = await StampRequestReader.ReadAsync(http.Body, ct);
            var entry = await stamps.AddAsync(user.UserId, request, ct);
            return TypedResults.Json(entry, CoreJsonContext.Default.TimeEntry, statusCode: StatusCodes.Status201Created);
        }
        catch (JsonException)
        {
            return Invalid("The body is not valid JSON, the time is not an ISO 8601 time with UTC offset, or \"inactive\" is not true or false.");
        }
        catch (ArgumentException)
        {
            return Invalid($"The note must not be longer than {TimeEntry.MaxNoteLength} characters, and the year must be from {DateLimits.MinYear} to {DateLimits.MaxYear}.");
        }
        catch (BadHttpRequestException e)
        {
            return TypedResults.Problem(statusCode: e.StatusCode);
        }
    }

    private static IResult Invalid(string detail) =>
        TypedResults.Problem(detail, statusCode: StatusCodes.Status400BadRequest);
}
