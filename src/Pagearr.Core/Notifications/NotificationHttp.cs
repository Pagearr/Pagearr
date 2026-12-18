using System.Text.Json;

namespace Pagearr.Core.Notifications;

internal static class NotificationHttp
{
    /// <summary>Reads a string property from a JSON error body; null when the body is not JSON or lacks it.</summary>
    public static string? Description(string body, string property)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty(property, out var p) && p.ValueKind == JsonValueKind.String
                ? p.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
