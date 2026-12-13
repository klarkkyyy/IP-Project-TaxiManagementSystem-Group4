using LARGA.Dispatch.Models;
using LARGA.Dispatch.Services;

namespace LARGA.Dispatch.Api;

// The JSON shapes the API receives and returns. Trip and Driver are returned as they are.

/// <summary>Returned with every 4xx and 5xx status.</summary>
public record ApiError(string Error);

/// <summary>A map point. Address is optional; the API looks it up when it is missing.</summary>
public record PointRequest(double Lat, double Lng, string? Address = null);

public record FareRequest(PointRequest? Pickup, PointRequest? Dropoff);

/// <summary>QuotedFare is optional: when sent, the booking is refused (409) if the fare has changed since.</summary>
public record BookingRequest(
    string? PassengerName, string? PassengerEmail, PointRequest? Pickup, PointRequest? Dropoff, decimal? QuotedFare = null);

/// <summary>EmailStatus says whether the passenger was emailed. A failed email does not undo the change.</summary>
public record TripResult(Trip Trip, string EmailStatus);

public record DriverRequest(string? Name, string? Phone, string? PlateNumber, string? TaxiModel);

public record DriverInfo(int Id, string Name, string Phone, string PlateNumber, string TaxiModel, bool IsBusy);

public record OpenBooking(int TripId, string PassengerName, string PickupAddress, double PickupLat, double PickupLng);

public record DashboardStats(
    int TripsToday, int WaitingForDriver, int OnTheRoad, decimal RevenueToday, List<OpenBooking> OpenBookings);

public record DashboardConditions(
    WeatherSnapshot? Weather, string? Holiday, UpcomingHoliday? NextHoliday, int SurchargePercent, List<string> SurchargeReasons);
