using System.Data;
using LARGA.Dispatch.Data;
using LARGA.Dispatch.Models;
using Microsoft.EntityFrameworkCore;

namespace LARGA.Dispatch.Services;

public class DriverAvailabilityService
{
    public async Task<bool> IsBusyAsync(AppDb db, int driverId, int? excludeTripId = null)
    {
        return await db.Trips.AnyAsync(t =>
            t.DriverId == driverId &&
            t.Status == TripStatus.Assigned &&
            (!excludeTripId.HasValue || t.Id != excludeTripId.Value));
    }

    public async Task<List<Driver>> GetAvailableDriversAsync(AppDb db, int? includeTripId = null)
    {
        int? currentDriverId = includeTripId.HasValue
            ? await db.Trips.Where(t => t.Id == includeTripId.Value).Select(t => t.DriverId).FirstOrDefaultAsync()
            : null;

        List<Driver> drivers = await db.Drivers.OrderBy(d => d.Name).ToListAsync();
        List<Driver> available = new();
        foreach (Driver driver in drivers)
        {
            if (driver.Id == currentDriverId || !await IsBusyAsync(db, driver.Id))
            {
                available.Add(driver);
            }
        }

        return available;
    }

    public async Task<HashSet<int>> GetBusyDriverIdsAsync(AppDb db)
    {
        List<int> ids = await db.Trips
            .Where(t => t.Status == TripStatus.Assigned && t.DriverId.HasValue)
            .Select(t => t.DriverId!.Value)
            .Distinct()
            .ToListAsync();
        return ids.ToHashSet();
    }

    public async Task AssignAsync(AppDb db, int tripId, int driverId)
    {
        await using Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction =
            await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);

        Trip? trip = await db.Trips.FirstOrDefaultAsync(t => t.Id == tripId);
        if (trip is null)
        {
            throw new TripNotFoundException();
        }

        if (trip.Status is not TripStatus.Pending and not TripStatus.Assigned)
        {
            throw new InvalidTripStatusException();
        }

        Driver? driver = await db.Drivers.FirstOrDefaultAsync(d => d.Id == driverId);
        if (driver is null)
        {
            throw new DriverNotFoundException();
        }

        // Re-check immediately before saving.
        if (await IsBusyAsync(db, driverId, tripId))
        {
            throw new DriverBusyException();
        }

        trip.DriverId = driverId;
        trip.Status = TripStatus.Assigned;
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
    }

    public async Task DeleteAsync(AppDb db, int driverId)
    {
        await using Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction =
            await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);

        Driver? driver = await db.Drivers.FirstOrDefaultAsync(d => d.Id == driverId);
        if (driver is null)
        {
            throw new DriverNotFoundException();
        }

        // Re-check immediately before saving.
        if (await IsBusyAsync(db, driverId))
        {
            throw new DriverBusyException("Cannot delete a driver with an active trip.");
        }

        // Completed and cancelled trips still point to the driver, and the database
        // does not allow removing a driver that trips refer to. Keep the trip history.
        if (await db.Trips.AnyAsync(t => t.DriverId == driverId))
        {
            throw new DriverHasTripHistoryException();
        }

        db.Drivers.Remove(driver);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
    }
}

public class TripNotFoundException : Exception;
public class DriverNotFoundException : Exception;
public class InvalidTripStatusException : Exception;
public class DriverHasTripHistoryException()
    : Exception("Cannot delete a driver who has trip history. Their past trips would lose their driver.");
public class DriverBusyException : Exception
{
    public DriverBusyException() : base("Driver already has an active trip.") { }
    public DriverBusyException(string message) : base(message) { }
}
