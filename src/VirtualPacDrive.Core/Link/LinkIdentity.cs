using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using VirtualPacDrive.Core.Util;

namespace VirtualPacDrive.Core.Link;

/// <summary>
/// Who this program is for MSME: a random id (made once) and the secret MSME hands out when the user has allowed this program.
/// The secret works like a password for this program, so it lives in its own small file, is never logged and never goes into the
/// diagnostics report. Without it MSME asks its Allow / Deny question again.
/// </summary>
public sealed class LinkIdentity
{
    /// <summary>The name MSME shows in its question.</summary>
    public const string ClientName = "Virtual PacDrive (Stream Deck)";

    private readonly object _gate = new();
    private readonly string _path;
    private string _clientId = "";
    private string _secret = "";

    public LinkIdentity(string? path = null)
    {
        _path = path ?? AppPaths.LinkFile;
        Load();
        if (_clientId.Length == 0)
        {
            _clientId = "vpd-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();
            Save();
        }
    }

    public string ClientId
    {
        get
        {
            lock (_gate)
            {
                return _clientId;
            }
        }
    }

    public string Secret
    {
        get
        {
            lock (_gate)
            {
                return _secret;
            }
        }
    }

    /// <summary>MSME has allowed this program: it gave a secret to keep.</summary>
    public bool IsPaired => Secret.Length > 0;

    public void SetSecret(string secret)
    {
        lock (_gate)
        {
            _secret = secret ?? "";
            Save();
        }
    }

    /// <summary>Forgets the secret (MSME will ask again) and takes a new id.</summary>
    public void Forget()
    {
        lock (_gate)
        {
            _secret = "";
            _clientId = "vpd-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();
            Save();
        }
    }

    private void Load()
    {
        try
        {
            if (File.Exists(_path))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(_path, Encoding.UTF8));
                _clientId = doc.RootElement.TryGetProperty("clientId", out var id) ? id.GetString() ?? "" : "";
                _secret = doc.RootElement.TryGetProperty("secret", out var secret) ? secret.GetString() ?? "" : "";
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Log.Warn($"msme-link.json could not be read, pairing again: {ex.Message}");
        }
    }

    // Called with _gate held (or from the constructor).
    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            string temp = _path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(new { clientId = _clientId, secret = _secret }, new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
            File.Move(temp, _path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"msme-link.json could not be written: {ex.Message}");
        }
    }
}
