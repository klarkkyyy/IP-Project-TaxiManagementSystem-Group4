using LARGA.Dispatch.Services;

namespace LARGA.Dispatch.Api;

/// <summary>What New Booking needs before a trip is saved: places, routes and fares.</summary>
public static class BookingEndpoints
{
    public static void MapBooking(this RouteGroupBuilder api)
    {
        RouteGroupBuilder group = api.MapGroup("").WithTags("New Booking");

        group.MapGet("/places/search", async (string q, GeocodingService geocoding) =>
        {
            if (string.IsNullOrWhiteSpace(q)) return ApiSupport.Error(400, "Enter a place to search for.");
            GeoResult? place = await geocoding.FindAsync(q);
            return place is null ? ApiSupport.Error(404, "No place found with that name.") : Results.Ok(place);
        })
        .WithSummary("Find a place by name (Nominatim)")
        .Produces<GeoResult>().Produces<ApiError>(400).Produces<ApiError>(404);

        group.MapGet("/places/reverse", async (double lat, double lng, GeocodingService geocoding) =>
            ApiSupport.IsValidPoint(lat, lng)
                ? Results.Ok(new GeoResult(lat, lng, await geocoding.ReverseAsync(lat, lng)))
                : ApiSupport.Error(400, "The coordinates are not valid."))
        .WithSummary("Get the address of a map point (Nominatim)")
        .Produces<GeoResult>().Produces<ApiError>(400);

        group.MapGet("/routes", async (double fromLat, double fromLng, double toLat, double toLng, RoutingService routing) =>
        {
            if (!ApiSupport.IsValidPoint(fromLat, fromLng) || !ApiSupport.IsValidPoint(toLat, toLng))
            {
                return ApiSupport.Error(400, "The coordinates are not valid.");
            }
            RouteResult? route = await routing.GetRouteAsync(new(fromLat, fromLng, ""), new(toLat, toLng, ""));
            return route is null ? ApiSupport.Error(404, "No driving route found between those two points.") : Results.Ok(route);
        })
        .WithSummary("Get the driving route between two points (OSRM)")
        .Produces<RouteResult>().Produces<ApiError>(400).Produces<ApiError>(404);

        group.MapPost("/fares/estimate", async (FareRequest request, BookingService bookings) =>
        {
            if (!ApiSupport.IsValid(request.Pickup) || !ApiSupport.IsValid(request.Dropoff))
            {
                return ApiSupport.Error(400, "Pickup and dropoff are required, each with a valid lat and lng.");
            }
            FareQuote? quote = await bookings.QuoteAsync(
                request.Pickup!.Lat, request.Pickup.Lng, request.Dropoff!.Lat, request.Dropoff.Lng);
            return quote is null ? ApiSupport.Error(404, "No driving route found between those two points.") : Results.Ok(quote);
        })
        .WithSummary("Estimate a fare from the route, weather and holidays (nothing is saved)")
        .Produces<FareQuote>().Produces<ApiError>(400).Produces<ApiError>(404);
    }
}
