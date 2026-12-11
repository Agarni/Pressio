using System;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace Pressio.Services;

public sealed record AuthResult(bool Success, string? Error, bool NeedsEmailConfirmation = false, bool SessionInvalid = false);

/// <summary>Cliente Supabase (Auth e-mail+senha + snapshot de sync via PostgREST). Credenciais ficam em Settings, fora do Git.</summary>
public sealed class SupabaseClient
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private string _url = string.Empty;
    private string _anonKey = string.Empty;

    public string? AccessToken { get; private set; }
    public string? RefreshToken { get; private set; }
    public string? UserId { get; private set; }
    public string? Email { get; private set; }

    public void Configure(string url, string anonKey)
    {
        _url = url.TrimEnd('/');
        _anonKey = anonKey.Trim();
    }

    public bool IsConfigured => _url.Length > 0 && _anonKey.Length > 0;
    public bool IsAuthenticated => !string.IsNullOrEmpty(AccessToken) && !string.IsNullOrEmpty(UserId);

    public void ClearSession() { AccessToken = RefreshToken = UserId = Email = null; }

    public string SerializeSession() => IsAuthenticated ? $"{AccessToken}|{RefreshToken}|{UserId}|{Email}" : string.Empty;

    public void RestoreSession(string payload)
    {
        if (string.IsNullOrWhiteSpace(payload)) return;
        var parts = payload.Split('|');
        if (parts.Length < 3) return;
        AccessToken = parts[0];
        RefreshToken = parts.Length > 1 && parts[1].Length > 0 ? parts[1] : null;
        UserId = parts[2];
        Email = parts.Length > 3 ? parts[3] : null;
    }

    public async Task<AuthResult> RefreshAsync()
    {
        // Reaproveita o access token enquanto válido: evita rotacionar o refresh token a cada sync.
        // No Supabase o refresh token só pode ser usado uma vez; rotacionar demais (ou entre
        // dispositivos) pode disparar a detecção de reuso e encerrar a sessão inteira.
        if (IsAccessTokenFresh()) return new(true, null);
        if (string.IsNullOrEmpty(RefreshToken)) return new(false, "Sessão expirada. Entre novamente.", SessionInvalid: true);
        using var request = NewRequest(HttpMethod.Post, "/auth/v1/token?grant_type=refresh_token", authed: false);
        request.Content = new StringContent(JsonSerializer.Serialize(new { refresh_token = RefreshToken }), Encoding.UTF8, "application/json");
        using var response = await _http.SendAsync(request);
        if (!response.IsSuccessStatusCode)
        {
            // 4xx = refresh token inválido/expirado/revogado (a sessão morreu de fato);
            // 5xx (ex.: projeto pausado) e falhas de rede são transitórios e não devem limpar a sessão.
            var invalid = (int)response.StatusCode is >= 400 and < 500;
            return new(false, await ReadErrorAsync(response), SessionInvalid: invalid);
        }
        var json = JsonNode.Parse(await response.Content.ReadAsStringAsync()) as JsonObject;
        var token = json?["access_token"]?.GetValue<string>();
        if (string.IsNullOrEmpty(token)) return new(false, "Não foi possível renovar a sessão.");
        SetSession(token, json?["refresh_token"]?.GetValue<string>() ?? RefreshToken, json?["user"]?["id"]?.GetValue<string>() ?? UserId);
        Email ??= json?["user"]?["email"]?.GetValue<string>();
        return new(true, null);
    }

    // true se o access token (JWT) ainda é válido por pelo menos 5 minutos.
    private bool IsAccessTokenFresh()
    {
        if (string.IsNullOrEmpty(AccessToken)) return false;
        return ReadJwtExpiry(AccessToken) is { } exp && exp > DateTimeOffset.UtcNow.AddMinutes(5);
    }

    private static DateTimeOffset? ReadJwtExpiry(string jwt)
    {
        try
        {
            var parts = jwt.Split('.');
            if (parts.Length < 2) return null;
            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
            var json = JsonNode.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(payload))) as JsonObject;
            var exp = json?["exp"]?.GetValue<long>();
            return exp is { } e ? DateTimeOffset.FromUnixTimeSeconds(e) : null;
        }
        catch { return null; }
    }

    private HttpRequestMessage NewRequest(HttpMethod method, string path, bool authed)
    {
        var request = new HttpRequestMessage(method, _url + path);
        request.Headers.Add("apikey", _anonKey);
        if (authed && AccessToken is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", AccessToken);
        return request;
    }

    private static async Task<string> ReadErrorAsync(HttpResponseMessage response)
    {
        try
        {
            var body = await response.Content.ReadAsStringAsync();
            var node = JsonNode.Parse(body);
            if (node is JsonObject obj)
            {
                // Supabase usa "msg" (GoTrue); PostgREST usa "message".
                if (obj["msg"] is JsonValue v1) return v1.GetValue<string>() ?? response.ReasonPhrase ?? "Erro";
                if (obj["message"] is JsonValue v2) return v2.GetValue<string>() ?? response.ReasonPhrase ?? "Erro";
            }
        }
        catch { }
        return response.ReasonPhrase ?? "Erro desconhecido";
    }

    public async Task<AuthResult> SignUpAsync(string email, string password)
    {
        if (!IsConfigured) return new(false, "Configure a URL e a chave do Supabase em Configurações.");
        using var request = NewRequest(HttpMethod.Post, "/auth/v1/signup", authed: false);
        request.Content = new StringContent(JsonSerializer.Serialize(new { email, password }), Encoding.UTF8, "application/json");
        using var response = await _http.SendAsync(request);
        if (!response.IsSuccessStatusCode) return new(false, await ReadErrorAsync(response));

        var json = JsonNode.Parse(await response.Content.ReadAsStringAsync()) as JsonObject;
        if (json is null) return new(false, "Resposta inválida do servidor.");
        // Com confirmação de e-mail ativa, não vem access_token -> aguardar confirmação.
        var token = json["access_token"]?.GetValue<string>();
        if (string.IsNullOrEmpty(token)) return new(true, "Conta criada. Confirme seu e-mail para entrar.", NeedsEmailConfirmation: true);

        Email = json["user"]?["email"]?.GetValue<string>() ?? email;
        SetSession(token, json["refresh_token"]?.GetValue<string>(), json["user"]?["id"]?.GetValue<string>());
        return new(true, null);
    }

    public async Task<AuthResult> SignInAsync(string email, string password)
    {
        if (!IsConfigured) return new(false, "Configure a URL e a chave do Supabase em Configurações.");
        using var request = NewRequest(HttpMethod.Post, "/auth/v1/token?grant_type=password", authed: false);
        request.Content = new StringContent(JsonSerializer.Serialize(new { email, password }), Encoding.UTF8, "application/json");
        using var response = await _http.SendAsync(request);
        if (!response.IsSuccessStatusCode) return new(false, await ReadErrorAsync(response));

        var json = JsonNode.Parse(await response.Content.ReadAsStringAsync()) as JsonObject;
        var token = json?["access_token"]?.GetValue<string>();
        if (string.IsNullOrEmpty(token)) return new(false, "Não foi possível entrar.");
        Email = json?["user"]?["email"]?.GetValue<string>() ?? email;
        SetSession(token, json?["refresh_token"]?.GetValue<string>(), json?["user"]?["id"]?.GetValue<string>());
        return new(true, null);
    }

    public async Task<AuthResult> SendMagicLinkAsync(string email)
    {
        if (!IsConfigured) return new(false, "Configure a URL e a chave do Supabase em Configurações.");
        using var request = NewRequest(HttpMethod.Post, "/auth/v1/magiclink", authed: false);
        request.Content = new StringContent(JsonSerializer.Serialize(new { email, options = new { redirect_to = "pressio://auth" } }), Encoding.UTF8, "application/json");
        using var response = await _http.SendAsync(request);
        if (!response.IsSuccessStatusCode) return new(false, await ReadErrorAsync(response));
        return new(true, null);
    }

    // Completa a sessão a partir dos tokens recebidos no deep-link do magic link e busca o usuário.
    public async Task<AuthResult> CompleteMagicLinkAsync(string accessToken, string refreshToken)
    {
        AccessToken = accessToken;
        RefreshToken = refreshToken;
        using var request = NewRequest(HttpMethod.Get, "/auth/v1/user", authed: true);
        using var response = await _http.SendAsync(request);
        if (!response.IsSuccessStatusCode) { ClearSession(); return new(false, await ReadErrorAsync(response)); }
        var json = JsonNode.Parse(await response.Content.ReadAsStringAsync()) as JsonObject;
        UserId = json?["id"]?.GetValue<string>();
        Email = json?["email"]?.GetValue<string>();
        return IsAuthenticated ? new(true, null) : new(false, "Não foi possível identificar o usuário a partir do link.");
    }

    public async Task<AuthResult> ResetPasswordAsync(string email)
    {
        if (!IsConfigured) return new(false, "Configure a URL e a chave do Supabase em Configurações.");
        using var request = NewRequest(HttpMethod.Post, "/auth/v1/recover", authed: false);
        request.Content = new StringContent(JsonSerializer.Serialize(new { email }), Encoding.UTF8, "application/json");
        using var response = await _http.SendAsync(request);
        if (!response.IsSuccessStatusCode) return new(false, await ReadErrorAsync(response));
        return new(true, null);
    }

    private void SetSession(string access, string? refresh, string? userId)
    {
        AccessToken = access;
        RefreshToken = refresh;
        UserId = userId;
    }

    public async Task<string?> FetchSnapshotAsync()
    {
        if (!IsAuthenticated) return null;
        using var request = NewRequest(HttpMethod.Get, $"/rest/v1/pressio_sync?select=snapshot&user_id=eq.{UserId}", authed: true);
        using var response = await _http.SendAsync(request);
        if (!response.IsSuccessStatusCode) throw new InvalidOperationException(await ReadErrorAsync(response));
        var json = JsonNode.Parse(await response.Content.ReadAsStringAsync()) as JsonArray;
        if (json is null || json.Count == 0) return null;
        return json[0]?["snapshot"]?.GetValue<string>();
    }

    public async Task SaveSnapshotAsync(string snapshot)
    {
        if (!IsAuthenticated) return;
        using var request = NewRequest(HttpMethod.Post, "/rest/v1/pressio_sync", authed: true);
        request.Content = new StringContent(JsonSerializer.Serialize(new[] { new { user_id = UserId, snapshot, updated_at = DateTime.UtcNow.ToString("O") } }), Encoding.UTF8, "application/json");
        request.Headers.Add("Prefer", "resolution=merge-duplicates");
        using var response = await _http.SendAsync(request);
        if (!response.IsSuccessStatusCode) throw new InvalidOperationException(await ReadErrorAsync(response));
    }
}
