namespace Deadlines.Services;

/// <summary>
/// The app's Google OAuth "Desktop app" client. Create it once in Google Cloud Console
/// (see README → "Developer setup") and paste the two values here.
///
/// For desktop apps Google treats these as public, not real secrets
/// (https://developers.google.com/identity/protocols/oauth2/native-app), so they can live in a public repo.
/// Every user signs in with their own Google account; nobody else's data goes through this client.
/// </summary>
internal static class GoogleClient
{
    public const string ClientId = "PASTE-YOUR-CLIENT-ID.apps.googleusercontent.com";
    public const string ClientSecret = "PASTE-YOUR-CLIENT-SECRET";

    public static bool IsConfigured => !ClientId.StartsWith("PASTE", StringComparison.Ordinal);
}
