// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.StealthFin.Push;

/// <summary>What became of one message.</summary>
public enum SendResult
{
    Sent,

    /// <summary>The token no longer belongs to an install: forget the device.</summary>
    TokenGone,

    /// <summary>Anything else (no account set, network, quota): try next time.</summary>
    Failed,
}

/// <summary>
/// Sends Firebase Cloud Messaging (HTTP v1) messages with the service account
/// the administrator set. Messages are data-only, in the shape the app's
/// notification library reads (title, message, body, channelId, categoryId),
/// so the app shows them itself, also when it runs in the background.
/// </summary>
public sealed class FcmClient : IDisposable
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    private readonly ILogger<FcmClient> _logger;
    private readonly SemaphoreSlim _tokenLock = new(1, 1);
    private string? _accessToken;
    private DateTime _accessTokenUntil;
    private string? _accessTokenFor;

    public FcmClient(ILogger<FcmClient> logger)
    {
        _logger = logger;
    }

    /// <summary>Whether a service account is set at all.</summary>
    public static bool IsConfigured => Account() is not null;

    public async Task<SendResult> SendAsync(string token, IReadOnlyDictionary<string, string> data, CancellationToken cancellationToken)
    {
        if (Account() is not ServiceAccount account)
        {
            return SendResult.Failed;
        }

        var accessToken = await AccessTokenAsync(account, cancellationToken).ConfigureAwait(false);
        if (accessToken is null)
        {
            return SendResult.Failed;
        }

        var payload = new JsonObject
        {
            ["message"] = new JsonObject
            {
                ["token"] = token,
                ["data"] = new JsonObject(data.Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)kv.Value))),
                ["android"] = new JsonObject { ["priority"] = "high" },
            },
        };

        var url = $"{FcmBase()}/v1/projects/{Uri.EscapeDataString(account.ProjectId)}/messages:send";
        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        try
        {
            using var response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                return SendResult.Sent;
            }

            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound || body.Contains("UNREGISTERED", StringComparison.Ordinal)
                || (response.StatusCode == HttpStatusCode.BadRequest && body.Contains("registration token", StringComparison.OrdinalIgnoreCase)))
            {
                return SendResult.TokenGone;
            }

            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                _accessToken = null;
            }

            _logger.LogWarning("StealthFin: FCM answered {Status}", (int)response.StatusCode);
            return SendResult.Failed;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            _logger.LogWarning("StealthFin: FCM not reachable: {Message}", ex.Message);
            return SendResult.Failed;
        }
    }

    private async Task<string?> AccessTokenAsync(ServiceAccount account, CancellationToken cancellationToken)
    {
        await _tokenLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_accessToken is not null && _accessTokenFor == account.ClientEmail && DateTime.UtcNow < _accessTokenUntil)
            {
                return _accessToken;
            }

            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var header = B64(JsonSerializer.SerializeToUtf8Bytes(new { alg = "RS256", typ = "JWT" }));
            var claims = B64(JsonSerializer.SerializeToUtf8Bytes(new
            {
                iss = account.ClientEmail,
                scope = "https://www.googleapis.com/auth/firebase.messaging",
                aud = account.TokenUri,
                iat = now,
                exp = now + 3600,
            }));
            string jwt;
            using (var rsa = RSA.Create())
            {
                rsa.ImportFromPem(account.PrivateKey);
                var signature = rsa.SignData(Encoding.ASCII.GetBytes(header + "." + claims), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                jwt = header + "." + claims + "." + B64(signature);
            }

            using var form = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "urn:ietf:params:oauth:grant-type:jwt-bearer",
                ["assertion"] = jwt,
            });
            using var response = await Http.PostAsync(account.TokenUri, form, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("StealthFin: Google refused the service account ({Status})", (int)response.StatusCode);
                return null;
            }

            var answer = JsonNode.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
            _accessToken = answer?["access_token"]?.GetValue<string>();
            var lifetime = answer?["expires_in"]?.GetValue<int>() ?? 3600;
            _accessTokenUntil = DateTime.UtcNow.AddSeconds(Math.Max(60, lifetime - 120));
            _accessTokenFor = account.ClientEmail;
            return _accessToken;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or CryptographicException or ArgumentException or JsonException)
        {
            _logger.LogWarning("StealthFin: no FCM access token: {Message}", ex.Message);
            return null;
        }
        finally
        {
            _tokenLock.Release();
        }
    }

    private static string FcmBase() =>
        (string.IsNullOrWhiteSpace(Plugin.Instance?.Configuration.FcmBaseUrl)
            ? "https://fcm.googleapis.com"
            : Plugin.Instance!.Configuration.FcmBaseUrl).TrimEnd('/');

    private static ServiceAccount? Account()
    {
        var raw = Plugin.Instance?.Configuration.FirebaseServiceAccountJson;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        try
        {
            var node = JsonNode.Parse(raw);
            var project = node?["project_id"]?.GetValue<string>();
            var email = node?["client_email"]?.GetValue<string>();
            var key = node?["private_key"]?.GetValue<string>();
            var tokenUri = node?["token_uri"]?.GetValue<string>() ?? "https://oauth2.googleapis.com/token";
            return string.IsNullOrEmpty(project) || string.IsNullOrEmpty(email) || string.IsNullOrEmpty(key)
                ? null
                : new ServiceAccount(project, email, key, tokenUri);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    private static string B64(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public void Dispose() => _tokenLock.Dispose();

    private sealed record ServiceAccount(string ProjectId, string ClientEmail, string PrivateKey, string TokenUri);
}
