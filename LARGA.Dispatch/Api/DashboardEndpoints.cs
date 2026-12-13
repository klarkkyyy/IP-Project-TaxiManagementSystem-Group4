using LARGA.Dispatch.Data;
using LARGA.Dispatch.Models;
using LARGA.Dispatch.Services;
using Microsoft.EntityFrameworkCore;

namespace LARGA.Dispatch.Api;

public static class DashboardEndpoints
{
    public static void MapDashboard(this RouteGroupBuilder api)
    {
        RouteGroupBuilder group = api.MapGroup("/dashboard").WithTags("Dashboard");

        group.MapGet("/stats", async (IDbContextFactory<AppDb> dbFactory) =>
        {
            await using AppDb db = await dbFactory.CreateDbContextAsync();
            List<Trip> trips = await db.Trips.AsNoTracking().ToListAsync();
            List<Trip> todays = trips.Where(t => t.CreatedAt.Date == PhTime.Now.Date).ToList();

            return new DashboardStats(
                TripsToday: todays.Count,
                WaitingForDriver: trips.Count(t => t.Status == TripStatus.Pending),
                OnTheRoad: trips.Count(t => t.Status == TripStatus.Assigned),
                // Revenue = fares of today's bookings that are completed. Trips have no completion
                // time yet, so a trip booked yesterday and completed today is not counted.
                RevenueToday: todays.Where(t => t.Status == TripStatus.Completed).Sum(t => t.Fare),
                OpenBookings: trips
                    .Where(t => t.Status is TripStatus.Pending or TripStatus.Assigned)
                    .Select(t => new OpenBooking(t.Id, t.PassengerName, t.PickupAddress, t.PickupLat, t.PickupLng))
                    .ToList());
        })
        .WithSummary("Today's trip counts, revenue and open bookings (from the database)");

        group.MapGet("/conditions", async (WeatherService weather, HolidayService holidays) =>
        {
            WeatherSnapshot? current = await weather.GetCurrentAsync();
            string? holiday = await holidays.GetHolidayNameAsync(PhTime.Now);
            UpcomingHoliday? next = await holidays.GetNextHolidayAsync(PhTime.Now.Date);

            bool raining = current?.IsRaining == true;
            List<string> reasons = new();
            if (raining) reasons.Add("rain");
            if (holiday is not null) reasons.Add("holiday");

            return new DashboardConditions(
                current, holiday, next, FareCalculator.SurchargePercent(holiday is not null, raining), reasons);
        })
        .WithSummary("Weather, holidays and the fare surcharge right now (Open-Meteo or MET Norway, and Nager.Date)");
    }
}
