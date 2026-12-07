using System.Net;
using System.Text;
using LARGA.Dispatch.Models;

namespace LARGA.Dispatch.Services;

/// <summary>An email in two forms: HTML for mail apps that show it, plain text for the rest.</summary>
public record EmailContent(string Subject, string Text, string Html);

/// <summary>
/// Builds the passenger emails. The HTML uses tables and inline styles because Gmail and
/// Outlook ignore most stylesheet CSS. Every value is HTML-encoded before it goes into the page.
/// </summary>
public static class EmailTemplates
{
    private const string Brand = "#019bcf";
    private const string Dark = "#1d1d1d";
    private const string Muted = "#6b7280";

    public static EmailContent BookingReceived(Trip trip)
    {
        string subject = $"Booking #{trip.Id} received - LARGA Dispatch";

        string fareNote = string.IsNullOrWhiteSpace(trip.FareNote) ? "" : $" ({trip.FareNote})";
        string text =
            $"Hello {trip.PassengerName},\n\n" +
            $"Your taxi booking #{trip.Id} has been received.\n\n" +
            $"PICKUP\n{trip.PickupAddress}\n\n" +
            $"DROP-OFF\n{trip.DropoffAddress}\n\n" +
            $"Distance:       {trip.DistanceKm} km (about {trip.DurationMin} min)\n" +
            $"Estimated fare: PHP {trip.Fare:N0}{fareNote}\n\n" +
            "We will email you again once a driver is assigned.\n\n- LARGA Dispatch";

        StringBuilder body = new();
        body.Append(Paragraph($"Hello <strong>{E(trip.PassengerName)}</strong>,"));
        body.Append(Paragraph("Your taxi booking has been received. Here are the details:"));
        body.Append(Location("Pickup", trip.PickupAddress, Brand));
        body.Append(Location("Drop-off", trip.DropoffAddress, Dark));
        body.Append(DetailsTable(
            ("Distance", $"{trip.DistanceKm} km"),
            ("Travel time", $"about {trip.DurationMin} min")));
        body.Append(FareBox(trip.Fare, trip.FareNote));
        body.Append(Paragraph("We will email you again once a driver is assigned.", Muted));

        return new EmailContent(subject, text, Layout($"Booking #{trip.Id} received", body.ToString()));
    }

    public static EmailContent DriverAssigned(Trip trip, Driver driver)
    {
        string subject = $"Your taxi is on the way (booking #{trip.Id})";

        string text =
            $"Hello {trip.PassengerName},\n\n" +
            $"A driver has been assigned to booking #{trip.Id}.\n\n" +
            $"Driver: {driver.Name}\nPhone:  {driver.Phone}\n" +
            $"Taxi:   {driver.TaxiModel}\nPlate:  {driver.PlateNumber}\n\n" +
            $"PICKUP\n{trip.PickupAddress}\n\n- LARGA Dispatch";

        StringBuilder body = new();
        body.Append(Paragraph($"Hello <strong>{E(trip.PassengerName)}</strong>,"));
        body.Append(Paragraph("Good news, a driver has been assigned and is heading to your pickup point."));
        body.Append(DetailsTable(
            ("Driver", driver.Name),
            ("Phone", driver.Phone),
            ("Taxi", driver.TaxiModel),
            ("Plate number", driver.PlateNumber)));
        body.Append(Location("Pickup", trip.PickupAddress, Brand));
        body.Append(Paragraph("Please be ready at the pickup point.", Muted));

        return new EmailContent(subject, text, Layout("Your taxi is on the way", body.ToString(), $"Booking #{trip.Id}"));
    }

    // ---- Building blocks ----

    private static string E(string value) => WebUtility.HtmlEncode(value);

    private static string Layout(string title, string content, string? subtitle = null) => $"""
        <!DOCTYPE html>
        <html><body style="margin:0;padding:0;background:#eef6fa;">
        <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="background:#eef6fa;padding:24px 12px;">
        <tr><td align="center">
          <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="max-width:560px;background:#ffffff;border-radius:12px;overflow:hidden;font-family:Arial,Helvetica,sans-serif;color:{Dark};">
            <tr><td style="background:{Brand};padding:20px 28px;">
              <div style="font-size:13px;letter-spacing:2px;color:#d9f3fc;font-weight:bold;">LARGA DISPATCH</div>
              <div style="font-size:22px;color:#ffffff;font-weight:bold;margin-top:4px;">{E(title)}</div>
              {(subtitle is null ? "" : $"<div style=\"font-size:14px;color:#d9f3fc;margin-top:2px;\">{E(subtitle)}</div>")}
            </td></tr>
            <tr><td style="padding:24px 28px;font-size:15px;line-height:1.5;">
              {content}
            </td></tr>
            <tr><td style="padding:16px 28px;background:#f7f9fa;font-size:12px;color:{Muted};text-align:center;">
              LARGA Dispatch &middot; Cebu taxi booking. This is an automated message.
            </td></tr>
          </table>
        </td></tr>
        </table>
        </body></html>
        """;

    // `html` is trusted markup built in this file; callers encode any user values first.
    private static string Paragraph(string html, string color = Dark) =>
        $"<p style=\"margin:0 0 14px;color:{color};\">{html}</p>";

    /// <summary>Shows the short place name in bold and the rest of the long Nominatim address below it.</summary>
    private static string Location(string label, string address, string dotColor)
    {
        int comma = address.IndexOf(',');
        string place = comma > 0 ? address[..comma] : address;
        string rest = comma > 0 ? address[(comma + 1)..].Trim() : "";

        return $"""
            <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="margin:0 0 12px;">
              <tr>
                <td width="18" valign="top" style="padding-top:5px;">
                  <div style="width:10px;height:10px;border-radius:5px;background:{dotColor};"></div>
                </td>
                <td>
                  <div style="font-size:12px;color:{Muted};text-transform:uppercase;letter-spacing:1px;">{label}</div>
                  <div style="font-weight:bold;">{E(place)}</div>
                  <div style="font-size:13px;color:{Muted};">{E(rest)}</div>
                </td>
              </tr>
            </table>
            """;
    }

    private static string DetailsTable(params (string Label, string Value)[] rows)
    {
        StringBuilder sb = new("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:4px 0 16px;border-top:1px solid #e5e7eb;\">");
        foreach ((string label, string value) in rows)
        {
            sb.Append($"<tr><td style=\"padding:8px 0;border-bottom:1px solid #e5e7eb;color:{Muted};\">{E(label)}</td>" +
                      $"<td align=\"right\" style=\"padding:8px 0;border-bottom:1px solid #e5e7eb;font-weight:bold;\">{E(value)}</td></tr>");
        }
        return sb.Append("</table>").ToString();
    }

    private static string FareBox(decimal fare, string note)
    {
        string noteHtml = string.IsNullOrWhiteSpace(note)
            ? ""
            : $"<div style=\"font-size:13px;color:{Muted};margin-top:4px;\">Includes {E(note)}</div>";

        return $"""
            <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="margin:0 0 18px;background:#eef6fa;border-radius:8px;">
              <tr><td style="padding:14px 16px;">
                <div style="font-size:12px;color:{Muted};text-transform:uppercase;letter-spacing:1px;">Estimated fare</div>
                <div style="font-size:26px;font-weight:bold;color:{Brand};">&#8369;{fare:N0}</div>
                {noteHtml}
              </td></tr>
            </table>
            """;
    }
}
