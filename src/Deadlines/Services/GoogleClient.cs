using System.IO;
using System.Reflection;
using Google.Apis.Auth.OAuth2;

namespace Deadlines.Services;

/// <summary>
/// The app's Google OAuth "Desktop app" client, loaded from client_secrets.json
/// (the file Google Cloud Console gives you with "Download JSON").
///
/// The file is never in the repo (.gitignore). It's found in this order:
///  1. Built into Deadlines.exe: the build embeds client_secrets.json from the repo root if it's there.
///     GitHub releases write it from the GOOGLE_CLIENT_SECRETS secret before building.
///  2. Next to Deadlines.exe.
///
/// For desktop apps Google doesn't treat the client secret as a real secret
/// (https://developers.google.com/identity/protocols/oauth2/native-app): every user still signs in
/// with their own account, and nobody else's data goes through this client.
/// </summary>
internal static class GoogleClient
{
    public const string FileName = "client_secrets.json";

    private static readonly Lazy<ClientSecrets?> Loaded = new(Load);

    public static ClientSecrets? Secrets => Loaded.Value;

    public static bool IsConfigured => Secrets is not null;

    private static ClientSecrets? Load()
    {
        try
        {
            using var embedded = Assembly.GetExecutingAssembly().GetManifestResourceStream(FileName);
            if (embedded is not null) return Parse(embedded);

            var path = Path.Combine(AppContext.BaseDirectory, FileName);
            if (File.Exists(path))
            {
                using var file = File.OpenRead(path);
                return Parse(file);
            }
        }
        catch
        {
            // Broken file: treat as not set up, and the popup says what to do.
        }
        return null;
    }

    private static ClientSecrets? Parse(Stream stream)
    {
        var secrets = GoogleClientSecrets.FromStream(stream).Secrets;
        return string.IsNullOrWhiteSpace(secrets?.ClientId) ? null : secrets;
    }
}
