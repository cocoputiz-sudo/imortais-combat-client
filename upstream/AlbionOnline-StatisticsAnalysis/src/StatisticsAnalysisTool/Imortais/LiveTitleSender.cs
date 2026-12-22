using System;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using StatisticsAnalysisTool.Common;
using StatisticsAnalysisTool.Network.Manager;

namespace StatisticsAnalysisTool.Imortais;

// Opcional, aba STREAM: envia só o nick do personagem logado ao bot da live do próprio streamer,
// para o título da Twitch acompanhar o personagem. Nada é enviado com a opção desligada ou sem
// endereço https e chave. Não usa o pareamento do War Room nem a conta do Discord.
public static class LiveTitleSender
{
    public const string DefaultUrl = "https://pix.macknacloud.com.br/badmack/api/streamer";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };
    private static readonly Regex NickPattern = new("^[A-Za-z0-9]{2,16}$", RegexOptions.Compiled);
    private static readonly Regex KeyPattern = new("^[0-9A-F]{64}$", RegexOptions.Compiled);
    private static readonly TimeSpan ResendEvery = TimeSpan.FromSeconds(120); // o bot guarda o nick por 5 min
    private static readonly TimeSpan RetryAfterFailure = TimeSpan.FromSeconds(30);
    private static readonly object Gate = new();
    private static Settings _settings = new();
    private static string? _lastSent;
    private static DateTime _lastSentUtc, _nextAttemptUtc;
    private static int _busy;
    private static string _status = "Desligado";

    public sealed class Settings
    {
        public bool Enabled { get; set; }
        public string Url { get; set; } = DefaultUrl;
        public string Key { get; set; } = "";
    }

    public static string FilePath => Path.Combine(ImortaisTelemetryConfig.DirectoryPath, "stream-title.json");
    public static string Status { get { lock (Gate) return _status; } }
    public static Settings Current
    {
        get { lock (Gate) return new Settings { Enabled = _settings.Enabled, Url = _settings.Url, Key = _settings.Key }; }
    }

    public static void Load()
    {
        Settings? loaded = null;
        try { if (File.Exists(FilePath)) loaded = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)); }
        catch { /* arquivo inválido: segue desligado */ }
        lock (Gate)
        {
            _settings = loaded ?? new Settings();
            if (string.IsNullOrWhiteSpace(_settings.Url)) _settings.Url = DefaultUrl;
            _status = _settings.Enabled ? "Ligado · aguardando o personagem" : "Desligado";
        }
    }

    public static string? Validate(bool enabled, string? url, string? key)
    {
        if (!enabled) return null;
        if (!Uri.TryCreate((url ?? "").Trim(), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            return "Informe o endereço https do bot.";
        if (!KeyPattern.IsMatch((key ?? "").Trim())) return "A chave do bot tem 64 caracteres (0-9 e A-F).";
        return null;
    }

    public static string? Save(bool enabled, string? url, string? key)
    {
        var error = Validate(enabled, url, key);
        if (error != null) return error;
        var settings = new Settings
        {
            Enabled = enabled,
            Url = string.IsNullOrWhiteSpace(url) ? DefaultUrl : url.Trim(),
            Key = (key ?? "").Trim()
        };
        try
        {
            Directory.CreateDirectory(ImortaisTelemetryConfig.DirectoryPath);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(settings));
        }
        catch { return "Não foi possível salvar a configuração neste PC."; }
        lock (Gate)
        {
            _settings = settings;
            _lastSent = null;
            _nextAttemptUtc = DateTime.MinValue;
            _status = enabled ? "Ligado · aguardando o personagem" : "Desligado";
        }
        return null;
    }

    // Chamado pelo temporizador da janela (a cada 2 s). Envia na troca de personagem e a cada 2 min.
    public static void Tick()
    {
        Settings settings;
        lock (Gate) settings = _settings;
        if (!settings.Enabled || Validate(true, settings.Url, settings.Key) != null) return;

        string? nick = null;
        try
        {
            if (ServiceLocator.IsServiceInDictionary<TrackingController>())
                nick = ServiceLocator.Resolve<TrackingController>().EntityController.LocalUserData?.Username;
        }
        catch { /* rastreamento ainda não iniciado */ }

        var now = DateTime.UtcNow;
        lock (Gate)
        {
            if (string.IsNullOrWhiteSpace(nick) || !NickPattern.IsMatch(nick)) { _status = "Ligado · entre no Albion"; return; }
            var changed = !string.Equals(nick, _lastSent, StringComparison.Ordinal);
            if (!changed && now - _lastSentUtc < ResendEvery) return;
            if (now < _nextAttemptUtc) return;
        }
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;

        _ = Task.Run(async () =>
        {
            string status;
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, settings.Url);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.Key);
                request.Content = new StringContent(JsonSerializer.Serialize(new { character = nick }), Encoding.UTF8, "application/json");
                using var response = await Http.SendAsync(request);
                if (response.IsSuccessStatusCode)
                {
                    lock (Gate) { _lastSent = nick; _lastSentUtc = DateTime.UtcNow; }
                    status = "Enviado: " + nick + " · " + DateTime.Now.ToString("HH:mm");
                }
                else
                {
                    var code = (int)response.StatusCode;
                    status = code == 401 ? "Chave recusada pelo bot" : code == 503 ? "Bot sem a chave configurada" : "Bot respondeu " + code;
                    lock (Gate) _nextAttemptUtc = DateTime.UtcNow + RetryAfterFailure;
                }
            }
            catch
            {
                status = "Bot indisponível · nova tentativa em 30 s";
                lock (Gate) _nextAttemptUtc = DateTime.UtcNow + RetryAfterFailure;
            }
            finally { Interlocked.Exchange(ref _busy, 0); }
            lock (Gate) _status = status;
        });
    }
}
