using LARGA.Dispatch.Data;
using LARGA.Dispatch.Models;
using LARGA.Dispatch.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LARGA.Dispatch.Tests;

public class DriverAvailabilityTests
{
    [Fact]
    public async Task AssignFreeDriverSucceeds()
    {
        await using TestDatabase test = await TestDatabase.CreateAsync();
        Driver driver = test.Db.Drivers.Single();
        Trip trip = test.Db.Trips.First();
        DriverAvailabilityService availability = new();

        await availability.AssignAsync(test.Db, trip.Id, driver.Id);

        Assert.Equal(TripStatus.Assigned, trip.Status);
        Assert.Equal(driver.Id, trip.DriverId);
    }

    [Fact]
    public async Task AssignBusyDriverIsRejected()
    {
        await using TestDatabase test = await TestDatabase.CreateAsync();
        Driver driver = test.Db.Drivers.Single();
        Trip trip1 = test.Db.Trips.First();
        Trip trip2 = test.Db.Trips.OrderBy(t => t.Id).Last();
        DriverAvailabilityService availability = new();
        await availability.AssignAsync(test.Db, trip1.Id, driver.Id);

        await Assert.ThrowsAsync<DriverBusyException>(
            () => availability.AssignAsync(test.Db, trip2.Id, driver.Id));
    }

    [Fact]
    public async Task SameTripReassignIsAllowed()
    {
        await using TestDatabase test = await TestDatabase.CreateAsync();
        Driver driver = test.Db.Drivers.Single();
        Trip trip = test.Db.Trips.First();
        DriverAvailabilityService availability = new();
        await availability.AssignAsync(test.Db, trip.Id, driver.Id);

        await availability.AssignAsync(test.Db, trip.Id, driver.Id);

        Assert.Equal(driver.Id, trip.DriverId);
        Assert.Equal(TripStatus.Assigned, trip.Status);
    }

    [Theory]
    [InlineData(TripStatus.Completed)]
    [InlineData(TripStatus.Cancelled)]
    public async Task CompletingOrCancellingTripFreesDriver(TripStatus status)
    {
        await using TestDatabase test = await TestDatabase.CreateAsync();
        Driver driver = test.Db.Drivers.Single();
        Trip trip = test.Db.Trips.First();
        DriverAvailabilityService availability = new();
        await availability.AssignAsync(test.Db, trip.Id, driver.Id);

        trip.Status = status;
        await test.Db.SaveChangesAsync();

        Assert.False(await availability.IsBusyAsync(test.Db, driver.Id));
    }

    [Fact]
    public async Task DeletingBusyDriverIsBlocked()
    {
        await using TestDatabase test = await TestDatabase.CreateAsync();
        Driver driver = test.Db.Drivers.Single();
        Trip trip = test.Db.Trips.First();
        DriverAvailabilityService availability = new();
        await availability.AssignAsync(test.Db, trip.Id, driver.Id);

        await Assert.ThrowsAsync<DriverBusyException>(
            () => availability.DeleteAsync(test.Db, driver.Id));
    }

    [Fact]
    public async Task DeletingDriverWithTripHistoryIsBlocked()
    {
        await using TestDatabase test = await TestDatabase.CreateAsync();
        Driver driver = test.Db.Drivers.Single();
        Trip trip = test.Db.Trips.First();
        DriverAvailabilityService availability = new();
        await availability.AssignAsync(test.Db, trip.Id, driver.Id);
        trip.Status = TripStatus.Completed;
        await test.Db.SaveChangesAsync();

        await Assert.ThrowsAsync<DriverHasTripHistoryException>(
            () => availability.DeleteAsync(test.Db, driver.Id));
        Assert.True(await test.Db.Drivers.AnyAsync(d => d.Id == driver.Id));
    }

    [Fact]
    public async Task DeletingDriverWithoutTripsSucceeds()
    {
        await using TestDatabase test = await TestDatabase.CreateAsync();
        Driver driver = test.Db.Drivers.Single();
        DriverAvailabilityService availability = new();

        await availability.DeleteAsync(test.Db, driver.Id);

        Assert.False(await test.Db.Drivers.AnyAsync());
    }
}

internal sealed class TestDatabase : IAsyncDisposable
{
    private readonly SqliteConnection _connection;

    private TestDatabase(SqliteConnection connection, AppDb db)
    {
        _connection = connection;
        Db = db;
    }

    public AppDb Db { get; }

    public static async Task<TestDatabase> CreateAsync()
    {
        SqliteConnection connection = new("Data Source=:memory:");
        await connection.OpenAsync();
        DbContextOptions<AppDb> options = new DbContextOptionsBuilder<AppDb>()
            .UseSqlite(connection)
            .Options;
        AppDb db = new(options);
        await db.Database.EnsureCreatedAsync();
        db.Drivers.Add(new Driver
        {
            Name = "Juan Dela Cruz",
            Phone = "0917",
            PlateNumber = "NBC 1234",
            TaxiModel = "Toyota Vios"
        });
        db.Trips.AddRange(
            new Trip { PassengerName = "Trip 1", Status = TripStatus.Pending },
            new Trip { PassengerName = "Trip 2", Status = TripStatus.Pending });
        await db.SaveChangesAsync();
        return new TestDatabase(connection, db);
    }

    public async ValueTask DisposeAsync()
    {
        await Db.DisposeAsync();
        await _connection.DisposeAsync();
    }
}
