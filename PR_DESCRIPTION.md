# Pull request description

## What changed
The dispatch app now prevents a driver from being assigned to another trip while that driver's status has an active Assigned trip. It also blocks deletion of busy drivers and updates the Trips and Drivers pages with server feedback and availability status.

## Why
Multiple dispatchers could previously assign the same driver to several trips at the same time. The server now validates availability, and the UI removes busy drivers from assignment choices.

## Files touched
- `LARGA.Dispatch/Services/DriverAvailabilityService.cs`
- `LARGA.Dispatch/Program.cs`
- `LARGA.Dispatch/Components/Pages/Trips.razor`
- `LARGA.Dispatch/Components/Pages/Drivers.razor`
- `LARGA.Dispatch.Tests/LARGA.Dispatch.Tests.csproj`
- `LARGA.Dispatch.Tests/DriverAvailabilityTests.cs`
- `LARGA.Dispatch.slnx`
- `PR_DESCRIPTION.md`

## Manual test steps
1. Create two bookings.
2. Assign Juan to trip 1.
3. Confirm Juan is missing from trip 2's assign dropdown.
4. Force a 409 by opening the browser network tab and submitting the assign request for Juan on trip 2 again.
5. Complete trip 1.
6. Confirm Juan is available and returns to trip 2's dropdown.
