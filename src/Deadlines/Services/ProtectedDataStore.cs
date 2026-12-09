using System.IO;
using System.Security.Cryptography;
using System.Text;
using Google.Apis.Json;
using Google.Apis.Util.Store;

namespace Deadlines.Services;

/// <summary>
/// Saves the Google sign-in token in %AppData%\Deadlines, encrypted with Windows DPAPI
/// so only this Windows user on this PC can read it.
/// </summary>
internal sealed class ProtectedDataStore : IDataStore
{
    private readonly string _dir;

    public ProtectedDataStore(string dir) => _dir = dir;

    private string PathFor<T>(string key) =>
        Path.Combine(_dir, $"token-{typeof(T).Name}-{Sanitize(key)}.bin");

    private static string Sanitize(string key) =>
        string.Concat(key.Select(c => char.IsLetterOrDigit(c) ? c : '_'));

    public Task StoreAsync<T>(string key, T value)
    {
        Directory.CreateDirectory(_dir);
        var json = NewtonsoftJsonSerializer.Instance.Serialize(value);
        var bytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(json), null, DataProtectionScope.CurrentUser);
        File.WriteAllBytes(PathFor<T>(key), bytes);
        return Task.CompletedTask;
    }

    public Task<T> GetAsync<T>(string key)
    {
        var path = PathFor<T>(key);
        if (!File.Exists(path)) return Task.FromResult(default(T)!);
        try
        {
            var bytes = ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser);
            return Task.FromResult(NewtonsoftJsonSerializer.Instance.Deserialize<T>(Encoding.UTF8.GetString(bytes)));
        }
        catch
        {
            // Unreadable (e.g. copied from another PC): treat as signed out.
            return Task.FromResult(default(T)!);
        }
    }

    public Task DeleteAsync<T>(string key)
    {
        File.Delete(PathFor<T>(key));
        return Task.CompletedTask;
    }

    public Task ClearAsync()
    {
        if (Directory.Exists(_dir))
            foreach (var f in Directory.GetFiles(_dir, "token-*.bin")) File.Delete(f);
        return Task.CompletedTask;
    }
}
