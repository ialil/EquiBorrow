using System.Text.Json;

namespace EquiBorrow.UI.Api;

/// <summary>
/// Where the API lives. Order: environment variable EQUIBORROW_API_URL, then "Api:BaseUrl" in appsettings.json,
/// then http://localhost:5080. The desktop application has no database settings at all.
/// </summary>
public static class ApiSettings
{
    public const string DefaultBaseUrl = "http://localhost:5080";

    public static Uri ResolveBaseUri()
    {
        var fromEnvironment = Environment.GetEnvironmentVariable("EQUIBORROW_API_URL");
        var text = !string.IsNullOrWhiteSpace(fromEnvironment)
            ? fromEnvironment
            : ReadFromFile() ?? DefaultBaseUrl;
        return new Uri(text.Trim().TrimEnd('/') + "/");
    }

    private static string? ReadFromFile()
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
            if (!File.Exists(path))
                return null;

            using var document = JsonDocument.Parse(File.ReadAllText(path));
            if (document.RootElement.TryGetProperty("Api", out var api) &&
                api.TryGetProperty("BaseUrl", out var url))
                return url.GetString();
        }
        catch (Exception)
        {
            // Fall back to the default address.
        }
        return null;
    }
}
