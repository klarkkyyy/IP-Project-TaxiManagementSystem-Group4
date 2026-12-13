using LARGA.Dispatch.Data;
using LARGA.Dispatch.Models;
using LARGA.Dispatch.Services;
using Microsoft.EntityFrameworkCore;

namespace LARGA.Dispatch.Api;

public static class TripEndpoints
{
    public static void MapTrips(this RouteGroupBuilder api)
    {
        RouteGroupBuilder group = api.MapGroup("/trips").WithTags("Trips");

        group.MapGet("", async (TripStatus? status, IDbContextFactory<AppDb> dbFactory) =>
        {
            await using AppDb db = await dbFactory.CreateDbContextAsync();
            IQueryable<Trip> trips = db.Trips.AsNoTracking().Include(t => t.Driver);
            if (status is not null) trips = trips.Where(t => t.Status == status);
            return await trips.OrderByDescending(t => t.CreatedAt).ToListAsync();
        })
        .WithSummary("List trips, newest first. Filter with ?status=Pending, Assigned, Completed or Cancelled");

        group.MapGet("/{id:int}", async (int id, IDbContextFactory<AppDb> dbFactory) =>
        {
            await using AppDb db = await dbFactory.CreateDbContextAsync();
            Trip? trip = await db.Trips.AsNoTracking().Include(t => t.Driver).FirstOrDefaultAsync(t => t.Id == id);
            return trip is null ? TripNotFound() : Results.Ok(trip);
        })
        .WithSummary("Get one trip")
        .Produces<Trip>().Produces<ApiError>(404);

        group.MapPost("", async (BookingRequest request, BookingService bookings, EmailService email) =>
        {
            string name = request.PassengerName?.Trim() ?? "";
            string address = request.PassengerEmail?.Trim() ?? "";

            if (name == "") return ApiSupport.Error(400, "Please enter the passenger name.");
            if (address != "" && !ApiSupport.IsValidEmail(address))
            {
                return ApiSupport.Error(400, "The passenger email is not valid.");
            }
            if (!ApiSupport.IsValid(request.Pickup) || !ApiSupport.IsValid(request.Dropoff))
            {
                return ApiSupport.Error(400, "Pickup and dropoff are required, each with a valid lat and lng.");
            }

            try
            {
                Trip? trip = await bookings.CreateAsync(new Trip
                {
                    PassengerName = name,
                    PassengerEmail = address,
                    PickupAddress = request.Pickup!.Address?.Trim() ?? "",
                    PickupLat = request.Pickup.Lat,
                    PickupLng = request.Pickup.Lng,
                    DropoffAddress = request.Dropoff!.Address?.Trim() ?? "",
                    DropoffLat = request.Dropoff.Lat,
                    DropoffLng = request.Dropoff.Lng
                }, request.QuotedFare);
                if (trip is null) return ApiSupport.Error(404, "No driving route found between those two points.");

                string emailStatus = address == ""
                    ? "No passenger email entered, so no confirmation was sent."
                    : await email.SendAsync(address, EmailTemplates.BookingReceived(trip));
                return Results.Created($"/api/trips/{trip.Id}", new TripResult(trip, emailStatus));
            }
            catch (FareChangedException ex)
            {
                return ApiSupport.Error(409, ex.Message);
            }
        })
        .WithSummary("Create a booking. The server works out the fare and emails the passenger")
        .Produces<TripResult>(201).Produces<ApiError>(400).Produces<ApiError>(404).Produces<ApiError>(409);

        group.MapPost("/{id:int}/assign", async (
            int id, int driverId, IDbContextFactory<AppDb> dbFactory, DriverAvailabilityService availability, EmailService email) =>
        {
            await using AppDb db = await dbFactory.CreateDbContextAsync();
            try
            {
                await availability.AssignAsync(db, id, driverId);
            }
            catch (TripNotFoundException) { return TripNotFound(); }
            catch (DriverNotFoundException) { return ApiSupport.Error(404, "Driver not found."); }
            catch (InvalidTripStatusException) { return ApiSupport.Error(409, "Trip cannot be assigned in its current status."); }
            catch (DriverBusyException ex) { return ApiSupport.Error(409, ex.Message); }

            Trip trip = await db.Trips.Include(t => t.Driver).FirstAsync(t => t.Id == id);
            string emailStatus = string.IsNullOrWhiteSpace(trip.PassengerEmail)
                ? "No passenger email, so no email was sent."
                : await email.SendAsync(trip.PassengerEmail, EmailTemplates.DriverAssigned(trip, trip.Driver!));
            return Results.Ok(new TripResult(trip, emailStatus));
        })
        .WithSummary("Assign a free driver to a trip and email the passenger")
        .Produces<TripResult>().Produces<ApiError>(404).Produces<ApiError>(409);

        group.MapPost("/{id:int}/complete", (int id, BookingService bookings) =>
            ChangeStatus(() => bookings.CompleteAsync(id), "Only a trip with an assigned driver can be completed."))
        .WithSummary("Mark an assigned trip as completed")
        .Produces<Trip>().Produces<ApiError>(404).Produces<ApiError>(409);

        group.MapPost("/{id:int}/cancel", (int id, BookingService bookings) =>
            ChangeStatus(() => bookings.CancelAsync(id), "Only a pending or assigned trip can be cancelled."))
        .WithSummary("Cancel a pending or assigned trip")
        .Produces<Trip>().Produces<ApiError>(404).Produces<ApiError>(409);
    }

    private static async Task<IResult> ChangeStatus(Func<Task<Trip>> change, string notAllowed)
    {
        try { return Results.Ok(await change()); }
        catch (TripNotFoundException) { return TripNotFound(); }
        catch (InvalidTripStatusException) { return ApiSupport.Error(409, notAllowed); }
    }

    private static IResult TripNotFound() => ApiSupport.Error(404, "Trip not found.");
}
