using LARGA.Dispatch.Data;
using LARGA.Dispatch.Models;
using Microsoft.EntityFrameworkCore;

namespace LARGA.Dispatch.Services;

public record FareQuote(double DistanceKm, double DurationMin, decimal Fare, string FareNote);

public class FareChangedException(decimal newFare)
    : Exception($"The fare is now PHP {newFare:N0} because the weather or holiday surcharge changed. Please get a new estimate.");

/// <summary>Business rules for quoting a fare and for moving a booking through its statuses.</summary>
public class BookingService(
    IDbContextFactory<AppDb> dbFactory,
    GeocodingService geocoding,
    RoutingService routing,
    WeatherService weather,
    HolidayService holidays)
{
    // Chain of integrations: pins -> Routing -> Weather + Holidays -> FareCalculator
    /// <summary>Returns null when there is no driving route between the two points.</summary>
    public async Task<FareQuote?> QuoteAsync(double fromLat, double fromLng, double toLat, double toLng)
    {
        RouteResult? route = await routing.GetRouteAsync(new(fromLat, fromLng, ""), new(toLat, toLng, ""));
        if (route is null) return null;

        WeatherSnapshot? current = await weather.GetCurrentAsync();
        string? holiday = await holidays.GetHolidayNameAsync(PhTime.Now);
        FareEstimate fare = FareCalculator.Calculate(
            route.DistanceKm, route.DurationMin, holiday, current?.IsRaining == true);

        return new FareQuote(route.DistanceKm, route.DurationMin, fare.Total, fare.Note);
    }

    /// <summary>
    /// Saves a booking. The fare is always calculated here, never taken from the caller.
    /// If the caller was quoted a fare that no longer applies, nothing is saved.
    /// Returns null when there is no driving route.
    /// </summary>
    public async Task<Trip?> CreateAsync(Trip trip, decimal? quotedFare)
    {
        FareQuote? quote = await QuoteAsync(trip.PickupLat, trip.PickupLng, trip.DropoffLat, trip.DropoffLng);
        if (quote is null) return null;
        if (quotedFare is not null && quotedFare != quote.Fare) throw new FareChangedException(quote.Fare);

        if (string.IsNullOrWhiteSpace(trip.PickupAddress))
        {
            trip.PickupAddress = await geocoding.ReverseAsync(trip.PickupLat, trip.PickupLng);
        }
        if (string.IsNullOrWhiteSpace(trip.DropoffAddress))
        {
            trip.DropoffAddress = await geocoding.ReverseAsync(trip.DropoffLat, trip.DropoffLng);
        }

        trip.DistanceKm = quote.DistanceKm;
        trip.DurationMin = quote.DurationMin;
        trip.Fare = quote.Fare;
        trip.FareNote = quote.FareNote;

        await using AppDb db = await dbFactory.CreateDbContextAsync();
        db.Trips.Add(trip);
        await db.SaveChangesAsync();
        return trip;
    }

    /// <summary>Only a trip that has a driver can be completed.</summary>
    public Task<Trip> CompleteAsync(int tripId) =>
        ChangeStatusAsync(tripId, TripStatus.Completed, TripStatus.Assigned);

    /// <summary>A trip can be cancelled until it is completed.</summary>
    public Task<Trip> CancelAsync(int tripId) =>
        ChangeStatusAsync(tripId, TripStatus.Cancelled, TripStatus.Pending, TripStatus.Assigned);

    private async Task<Trip> ChangeStatusAsync(int tripId, TripStatus newStatus, params TripStatus[] allowedFrom)
    {
        await using AppDb db = await dbFactory.CreateDbContextAsync();

        // One UPDATE that also checks the current status, so two requests at once cannot both succeed.
        int changed = await db.Trips
            .Where(t => t.Id == tripId && allowedFrom.Contains(t.Status))
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, newStatus));

        Trip? trip = await db.Trips.Include(t => t.Driver).FirstOrDefaultAsync(t => t.Id == tripId);
        if (trip is null) throw new TripNotFoundException();
        if (changed == 0) throw new InvalidTripStatusException();
        return trip;
    }
}
