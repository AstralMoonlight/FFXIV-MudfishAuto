using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace MudfishAuto;

public sealed class Route
{
    public int Mode { get; set; } // adnmode de Mudfish: 0 = un nodo, 1/2 = origen → destino
    public int From { get; set; }
    public int To { get; set; } = -1;
    public string Label { get; set; } = "";
    public double Rtt { get; set; } // ping esperado según Mudfish (solo en recomendaciones)

    public bool SameAs(Route o) => Mode == o.Mode && From == o.From && (Mode == 0 || To == o.To);
}

public sealed record Dest(int Rid, string Location);

public static class Spike
{
    public const int Loss = 2800;   // Mudfish marca la pérdida de paquetes como 3000 ms
    public const int Recent = 2;    // muestras seguidas que deben estar altas (~1 min)
    public const int MinSamples = 6; // mínimo de muestras para tener una media fiable (~3 min)

    /// Pico = las últimas muestras superan la mediana anterior + margen, o son pérdida de paquetes.
    public static bool IsSpike(IReadOnlyList<int> series, int marginMs, out int median)
    {
        median = 0;
        var v = series.Where(x => x > 0).ToList(); // 0 = sin dato
        if (v.Count < MinSamples) return false;

        var recent = v.TakeLast(Recent).ToList();
        var normal = v.SkipLast(Recent).Where(x => x < Loss).Order().ToList();
        var med = normal.Count > 0 ? normal[normal.Count / 2] : 0;
        median = med;

        if (recent.All(x => x >= Loss)) return true;
        return normal.Count > 0 && recent.All(x => x > med + marginMs);
    }
}

// API sin documentar: replica lo que hace el panel web de Mudfish (127.0.0.1:8282).
internal static class Mudfish
{
    private const string Local = "http://127.0.0.1:8282";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    private static async Task<(string Jwt, string Api, bool Running)> Status()
    {
        var s = await Http.GetFromJsonAsync<JsonObject>($"{Local}/do/mudrun/status")
                ?? throw new Exception("Mudfish no responde en 127.0.0.1:8282");
        return (s["jwt"]?.ToString() ?? throw new Exception("Mudfish no tiene sesión iniciada"),
                s["api_server"]?.ToString() ?? "api.mudfish.net",
                s["core_running"]?.GetValue<bool>() ?? false);
    }

    private static async Task<JsonObject> Send(HttpMethod method, string url, string? jwt = null, object? body = null)
    {
        using var req = new HttpRequestMessage(method, url);
        if (jwt != null) req.Headers.TryAddWithoutValidation("Authorization", jwt);
        if (body != null) req.Content = JsonContent.Create(body);
        using var resp = await Http.SendAsync(req);
        var text = await resp.Content.ReadAsStringAsync(); // /do/rt/refresh responde vacío cuando todo va bien
        var json = (string.IsNullOrWhiteSpace(text) ? null : JsonNode.Parse(text) as JsonObject) ?? new JsonObject();
        var status = json["status"]?.ToString();
        if (!resp.IsSuccessStatusCode || (status != null && status != "200"))
            throw new Exception($"{url}: {json["error"] ?? json["msg"] ?? resp.StatusCode.ToString()}");
        return json;
    }

    private static async Task<JsonNode> User(string fields)
    {
        var (jwt, api, _) = await Status();
        return (await Send(HttpMethod.Post, $"https://{api}/graphql", jwt, new { query = $"{{ user {{ {fields} }} }}" }))["data"]?["user"]
               ?? throw new Exception("Respuesta inesperada de Mudfish");
    }

    private static int Int(JsonNode? n) => int.Parse(n?.ToString() ?? "-1");

    public static int[] ParsePath(string sids) => sids
        .Split("->", StringSplitOptions.RemoveEmptyEntries)
        .Select(int.Parse).Where(s => s is > 0 and < 999999).ToArray();

    /// Item activo de FFXIV en Mudfish y sus destinos (uno por DC: AETHER, CRYSTAL, Japan...).
    public static async Task<(int Iid, List<Dest> Dests)> Item()
    {
        var active = ((await User("items { iid name active }"))["items"]?.AsArray() ?? [])
            .Where(i => Int(i?["active"]) == 1).ToList();
        var item = active.FirstOrDefault(i => i?["name"]?.ToString().Contains("XIV") == true) ?? active.FirstOrDefault()
                   ?? throw new Exception("No hay ningún item activo en Mudfish");
        var iid = Int(item["iid"]);
        var dests = (await User($"item(iid: {iid}) {{ destinations {{ rid location }} }}"))["item"]?["destinations"]?.AsArray() ?? [];
        return (iid, dests.Select(d => new Dest(Int(d?["rid"]), d?["location"]?.ToString() ?? "")).ToList());
    }

    public static async Task<Route> Current(int iid)
    {
        var u = await User("simpleConf { adnmode confSidfrom confSidto } items { iid route }");
        var c = u["simpleConf"];
        var label = (u["items"]?.AsArray() ?? []).FirstOrDefault(i => Int(i?["iid"]) == iid)?["route"]?.ToString() ?? "";
        return new Route { Mode = Int(c?["adnmode"]), From = Int(c?["confSidfrom"]), To = Int(c?["confSidto"]), Label = WebUtility.HtmlDecode(label) };
    }

    /// Ping (ms) hacia ese destino por la ruta actual; una muestra cada ~27 s de los últimos ~20 min.
    public static async Task<List<int>> Pings(int iid, int rid)
    {
        var key = $"{iid}_{rid}";
        var arr = await Http.GetFromJsonAsync<JsonArray>($"{Local}/do/status/pingstat") ?? [];
        return arr.Select(o => o?[key] is { } v ? Int(v) : 0).ToList();
    }

    /// Rutas recomendadas por Mudfish para ese destino, de mejor a peor.
    public static async Task<List<Route>> Recommended(int iid, int rid, int mode)
    {
        var (jwt, api, _) = await Status();
        try
        {   // sube las mediciones RTT locales, como hace el panel, para que la recomendación use datos frescos
            var rtts = (await Http.GetFromJsonAsync<JsonObject>($"{Local}/do/rtt/staticnodes"))?["rtts"];
            if (rtts is JsonArray { Count: > 0 })
            {
                await Send(HttpMethod.Post, $"https://{api}/rtt/staticnodes", jwt, rtts);
                await Task.Delay(5000); // justo después de subirlas, rttmap responde 500 / "too many requests"
            }
        }
        catch { /* sin esto la recomendación usa las mediciones anteriores */ }

        object body = mode == 0 ? new { iid, rid, onlyone = 1 } : new { iid, rid, onlytwo = 1 };
        JsonObject res;
        for (var attempt = 1; ; attempt++)
        {
            try { res = await Send(HttpMethod.Post, $"https://{api}/rttmap/advanced", jwt, body); break; }
            catch when (attempt < 3) { await Task.Delay(5000); }
        }
        var want = mode == 0 ? 1 : 2;
        return (res["pathes"]?.AsArray() ?? [])
            .Select(p => (Sids: ParsePath(p?["path_sids"]?.ToString() ?? ""), P: p))
            .Where(x => x.Sids.Length == want)
            .Select(x => new Route
            {
                Mode = mode, From = x.Sids[0], To = want == 2 ? x.Sids[1] : -1,
                Label = WebUtility.HtmlDecode(x.P?["path"]?.ToString() ?? ""),
                Rtt = double.TryParse(x.P?["expected_rttavg"]?.ToString(), System.Globalization.CultureInfo.InvariantCulture, out var r) ? r : 0,
            }).ToList();
    }

    public static async Task Apply(Route r)
    {
        var (jwt, api, running) = await Status();
        var body = new
        {
            adnMode = r.Mode,
            sidFrom = r.Mode == 0 ? r.From : -1,
            adnSidFrom = r.From,
            adnSidTo = r.Mode == 0 ? -1 : r.To,
        };
        await Send(HttpMethod.Post, $"https://{api}/simple/conf", jwt, body); // guarda en la cuenta
        try { await Send(HttpMethod.Post, $"{Local}/do/db/simple_conf", body: body); } // historial local del panel
        catch { /* solo afecta al historial del panel; la ruta ya quedó guardada */ }
        if (running) await Send(HttpMethod.Get, $"{Local}/do/rt/refresh");    // aplica sin reiniciar Mudfish
    }

    /// Borra el historial de ping para que la media se calcule solo con la ruta nueva.
    public static async Task ResetPings()
    {
        try { await Send(HttpMethod.Get, $"{Local}/do/reset/pingstat"); } catch { }
    }
}
