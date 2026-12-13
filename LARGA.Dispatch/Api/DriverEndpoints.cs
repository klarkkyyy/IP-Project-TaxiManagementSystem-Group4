using LARGA.Dispatch.Data;
using LARGA.Dispatch.Models;
using LARGA.Dispatch.Services;
using Microsoft.EntityFrameworkCore;

namespace LARGA.Dispatch.Api;

public static class DriverEndpoints
{
    public static void MapDrivers(this RouteGroupBuilder api)
    {
        RouteGroupBuilder group = api.MapGroup("/drivers").WithTags("Drivers");

        group.MapGet("", async (bool? available, IDbContextFactory<AppDb> dbFactory, DriverAvailabilityService availability) =>
        {
            await using AppDb db = await dbFactory.CreateDbContextAsync();
            HashSet<int> busy = await availability.GetBusyDriverIdsAsync(db);
            List<Driver> drivers = await db.Drivers.AsNoTracking().OrderBy(d => d.Name).ToListAsync();
            return drivers
                .Select(d => ToInfo(d, busy.Contains(d.Id)))
                .Where(d => available is null || d.IsBusy != available)
                .ToList();
        })
        .WithSummary("List drivers and whether each is busy. Add ?available=true for free drivers only");

        group.MapGet("/{id:int}", async (int id, IDbContextFactory<AppDb> dbFactory, DriverAvailabilityService availability) =>
        {
            await using AppDb db = await dbFactory.CreateDbContextAsync();
            Driver? driver = await db.Drivers.FindAsync(id);
            return driver is null
                ? ApiSupport.Error(404, "Driver not found.")
                : Results.Ok(ToInfo(driver, await availability.IsBusyAsync(db, id)));
        })
        .WithSummary("Get one driver")
        .Produces<DriverInfo>().Produces<ApiError>(404);

        group.MapPost("", async (DriverRequest request, IDbContextFactory<AppDb> dbFactory) =>
        {
            if (string.IsNullOrWhiteSpace(request.Name)) return ApiSupport.Error(400, "Please enter the driver's name.");

            Driver driver = new()
            {
                Name = request.Name.Trim(),
                Phone = request.Phone?.Trim() ?? "",
                PlateNumber = request.PlateNumber?.Trim() ?? "",
                TaxiModel = request.TaxiModel?.Trim() ?? ""
            };
            await using AppDb db = await dbFactory.CreateDbContextAsync();
            db.Drivers.Add(driver);
            await db.SaveChangesAsync();
            return Results.Created($"/api/drivers/{driver.Id}", ToInfo(driver, isBusy: false));
        })
        .WithSummary("Add a driver")
        .Produces<DriverInfo>(201).Produces<ApiError>(400);

        group.MapDelete("/{id:int}", async (int id, IDbContextFactory<AppDb> dbFactory, DriverAvailabilityService availability) =>
        {
            await using AppDb db = await dbFactory.CreateDbContextAsync();
            try
            {
                await availability.DeleteAsync(db, id);
                return Results.NoContent();
            }
            catch (DriverNotFoundException) { return ApiSupport.Error(404, "Driver not found."); }
            catch (DriverBusyException ex) { return ApiSupport.Error(409, ex.Message); }
            catch (DriverHasTripHistoryException ex) { return ApiSupport.Error(409, ex.Message); }
        })
        .WithSummary("Delete a driver who has no trips")
        .Produces(204).Produces<ApiError>(404).Produces<ApiError>(409);

        api.MapGet("/vehicles", (string? q) => VehicleCatalog.Search(q))
            .WithTags("Drivers")
            .WithSummary("Suggest taxi models that match the typed text");
    }

    private static DriverInfo ToInfo(Driver d, bool isBusy) =>
        new(d.Id, d.Name, d.Phone, d.PlateNumber, d.TaxiModel, isBusy);
}
