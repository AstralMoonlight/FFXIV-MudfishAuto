using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Configuration;
using Dalamud.Game.Command;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace MudfishAuto;

[Serializable]
public sealed class Config : IPluginConfiguration
{
    public int Version { get; set; } = 1;
    public bool Enabled { get; set; } = true;
    public int MarginMs { get; set; } = 40; // cuánto por encima de la media cuenta como pico
    public int GainMs { get; set; } = 20;   // cuánto debe prometer mejorar una ruta recomendada para cambiar a ella
}

public sealed class Plugin : IDalamudPlugin
{
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(30);   // Mudfish mide cada ~27 s
    private static readonly TimeSpan Cooldown = TimeSpan.FromMinutes(5); // evita saltar de ruta en ruta

    private readonly IDalamudPluginInterface pi;
    private readonly ICommandManager commands;
    private readonly IFramework framework;
    private readonly IPlayerState player;
    private readonly IChatGui chat;
    private readonly IPluginLog log;
    private readonly Config config;
    private readonly SemaphoreSlim gate = new(1, 1);

    private (int Iid, List<Dest> Dests)? item;
    private uint lastWorld;
    private byte region;
    private string dcName = "";
    private bool comparePending; // comparar la ruta actual con la mejor recomendada cuando haya datos
    private DateTime nextCheck, quietUntil;

    private string destName = "", route = "", status = "";
    private int ping, median;
    private bool open;

    public Plugin(IDalamudPluginInterface pi, ICommandManager commands, IFramework framework,
                  IPlayerState player, IChatGui chat, IPluginLog log)
    {
        (this.pi, this.commands, this.framework, this.player, this.chat, this.log) = (pi, commands, framework, player, chat, log);
        config = pi.GetPluginConfig() as Config ?? new Config();

        commands.AddHandler("/mudfish", new CommandInfo((_, _) => open = !open) { HelpMessage = "Abre la ventana de Mudfish Auto." });
        pi.UiBuilder.Draw += Draw;
        pi.UiBuilder.OpenConfigUi += Toggle;
        pi.UiBuilder.OpenMainUi += Toggle;
        framework.Update += OnUpdate;
        _ = StartAuto();
    }

    // Al cargar el plugin (normalmente en la pantalla de título) deja que Mudfish elija los nodos.
    private async Task StartAuto()
    {
        if (!config.Enabled) return;
        comparePending = true; // la selección automática de Mudfish puede elegir peor que su propia recomendación
        await gate.WaitAsync();
        try
        {
            var (iid, _) = item ??= await Mudfish.Item();
            var current = await Mudfish.Current(iid);
            var auto = new Route { Mode = current.Mode, From = -1, To = -1, Label = "Selección automática" };
            if (current.SameAs(auto)) { status = "Mudfish ya estaba en selección automática."; return; }

            await Mudfish.Apply(auto);
            await Mudfish.ResetPings();
            quietUntil = DateTime.UtcNow + Cooldown;
            route = auto.Label;
            status = $"{DateTime.Now:HH:mm} inicio → selección automática de nodos";
            log.Information(status);
            chat.Print("[Mudfish] Inicio: selección automática de nodos.");
        }
        catch (Exception e)
        {
            status = $"Error: {e.Message}";
            log.Error(e, "Mudfish Auto (inicio)");
        }
        finally { gate.Release(); }
    }

    public void Dispose()
    {
        framework.Update -= OnUpdate;
        pi.UiBuilder.Draw -= Draw;
        pi.UiBuilder.OpenConfigUi -= Toggle;
        pi.UiBuilder.OpenMainUi -= Toggle;
        commands.RemoveHandler("/mudfish");
    }

    private void Toggle() => open = !open;

    private void OnUpdate(IFramework fw)
    {
        if (!player.IsLoaded) { lastWorld = 0; region = 0; return; } // al volver a entrar se revisa de nuevo

        var w = player.CurrentWorld;
        if (w.RowId != 0 && w.RowId != lastWorld && w.ValueNullable?.DataCenter.ValueNullable is { } dc)
        {
            lastWorld = w.RowId;
            dcName = dc.Name.ToString();
            var reg = (byte)dc.Region.RowId;
            if (reg != region) { region = reg; comparePending = true; nextCheck = DateTime.MinValue; }
        }

        if (lastWorld == 0 || DateTime.UtcNow < nextCheck) return;
        nextCheck = DateTime.UtcNow + Every;
        _ = Check(force: false);
    }

    // Destino de Mudfish para el DC actual: por nombre (AETHER, LIGHT...) o, si no está, por región.
    private Dest? FindDest(List<Dest> dests) =>
        dests.FirstOrDefault(d => d.Location.Contains(dcName, StringComparison.OrdinalIgnoreCase))
        ?? dests.FirstOrDefault(d => d.Location.Contains(region switch { 1 => "Japan", 2 => "US", 3 => "Europe", 4 => "Oceanic", _ => "\0" }));

    private async Task Check(bool force)
    {
        if (!gate.Wait(0)) return;
        var compare = false;
        try
        {
            var (iid, dests) = item ??= await Mudfish.Item();
            var d = FindDest(dests) ?? throw new Exception($"Mudfish no tiene un destino para {dcName}.");
            destName = d.Location;

            var pings = await Mudfish.Pings(iid, d.Rid);
            var spike = Spike.IsSpike(pings, config.MarginMs, out median);
            ping = pings.LastOrDefault(p => p > 0);

            // Una ruta mala desde el principio no tiene picos contra su propia media: se compara
            // con la recomendada al iniciar y al cambiar de región, en cuanto hay muestras suficientes.
            compare = comparePending && pings.Count(p => p > 0) >= Spike.MinSamples;
            if (compare) comparePending = false;

            var act = force || (config.Enabled && (compare || (spike && DateTime.UtcNow >= quietUntil)));
            if (!act) return;

            var current = await Mudfish.Current(iid);
            route = current.Label;
            var recs = await Mudfish.Recommended(iid, d.Rid, current.Mode);
            var best = recs.FirstOrDefault(r => !r.SameAs(current) && r.Rtt > 0);
            if (best == null) { status = "Mudfish no tiene otra ruta recomendada para este destino."; return; }

            // Solo cambia si la recomendada promete mejorar el ping real al menos en GainMs.
            var real = spike ? ping : median;
            if (!force && (real == 0 || best.Rtt + config.GainMs >= real))
            {
                status = $"{DateTime.Now:HH:mm} {dcName}: ping {real} ms; la mejor recomendada ({best.Rtt:0} ms) no mejora {config.GainMs} ms.";
                log.Information(status);
                return;
            }

            await Mudfish.Apply(best);
            await Mudfish.ResetPings();
            quietUntil = DateTime.UtcNow + Cooldown;
            route = best.Label;

            var why = force ? "cambio manual"
                    : !spike ? $"{dcName}: ping {median} ms"
                    : ping >= Spike.Loss ? "pérdida de paquetes" : $"ping {ping} ms, media {median} ms";
            status = $"{DateTime.Now:HH:mm} {why} → {best.Label} (~{best.Rtt:0} ms)";
            log.Information(status);
            chat.Print($"[Mudfish] {why} → {best.Label} (~{best.Rtt:0} ms)");
        }
        catch (Exception e)
        {
            status = $"Error: {e.Message}";
            log.Error(e, "Mudfish Auto");
            if (force || compare) chat.PrintError($"[Mudfish] {e.Message}");
        }
        finally { gate.Release(); }
    }

    private void Draw()
    {
        if (!open) return;
        if (!ImGui.Begin("Mudfish Auto", ref open, ImGuiWindowFlags.AlwaysAutoResize)) { ImGui.End(); return; }

        var enabled = config.Enabled;
        if (ImGui.Checkbox("Cambio automático de ruta (al iniciar, en picos y al cambiar de región)", ref enabled))
        { config.Enabled = enabled; pi.SavePluginConfig(config); }

        var margin = config.MarginMs;
        ImGui.SetNextItemWidth(110);
        if (ImGui.InputInt("ms por encima de la media = pico", ref margin, 5))
        { config.MarginMs = Math.Clamp(margin, 5, 1000); pi.SavePluginConfig(config); }

        var gain = config.GainMs;
        ImGui.SetNextItemWidth(110);
        if (ImGui.InputInt("ms que debe mejorar la recomendada para cambiar", ref gain, 5))
        { config.GainMs = Math.Clamp(gain, 0, 1000); pi.SavePluginConfig(config); }

        ImGui.Separator();
        if (lastWorld == 0) ImGui.Text("Sin personaje conectado.");
        else
        {
            ImGui.Text($"DC: {dcName}   Destino en Mudfish: {destName}");
            ImGui.Text(ping >= Spike.Loss ? $"Ping: pérdida de paquetes · media {median} ms" : $"Ping: {ping} ms · media {median} ms");
            if (route.Length > 0) ImGui.Text($"Ruta: {route}");
            if (ImGui.Button("Cambiar ahora a la recomendada")) _ = Check(force: true);
        }
        if (status.Length > 0) ImGui.TextWrapped(status);
        ImGui.End();
    }
}
