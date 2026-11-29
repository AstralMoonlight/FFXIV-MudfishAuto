// dotnet run --project Check          → prueba la detección de picos
// dotnet run --project Check -- live  → además lee (sin escribir) tu Mudfish real
using System.Diagnostics;
using MudfishAuto;

int[] calm = [128, 130, 131, 130, 129, 130]; // mediana 130
Trace.Assert(!Spike.IsSpike(calm, 40, out var m) && m == 130, "ping estable no es pico");
Trace.Assert(!Spike.IsSpike([.. calm, 200], 40, out _), "una sola muestra alta no basta");
Trace.Assert(Spike.IsSpike([.. calm, 200, 210], 40, out m) && m == 130, "dos muestras altas = pico");
Trace.Assert(!Spike.IsSpike([.. calm, 160, 165], 40, out _), "dentro del margen no es pico");
Trace.Assert(Spike.IsSpike([.. calm, 3000, 3000], 40, out _), "pérdida de paquetes = pico");
Trace.Assert(!Spike.IsSpike([0, 0, 130, 3000, 3000], 40, out _), "pocas muestras: no decide");
Trace.Assert(Spike.IsSpike([.. calm, 3000, 3000, 3000, 250, 260], 40, out m) && m == 130, "la pérdida anterior no ensucia la media");
Trace.Assert(Mudfish.ParsePath("0->683->617->999999->").SequenceEqual([683, 617]));
Trace.Assert(Mudfish.ParsePath("0->683->999999->").SequenceEqual([683]));
Console.WriteLine("OK: detección de picos");

if (args.Contains("live"))
{
    var (iid, dests) = await Mudfish.Item();
    var cur = await Mudfish.Current(iid);
    Console.WriteLine($"item {iid}, ruta actual: {cur.Label} (modo {cur.Mode}: {cur.From} → {cur.To})");
    foreach (var d in dests)
    {
        var p = await Mudfish.Pings(iid, d.Rid);
        var spike = Spike.IsSpike(p, 40, out var med);
        Console.WriteLine($"  {d.Location,-28} último {p.LastOrDefault(x => x > 0),5} ms  media {med,5} ms  pico={spike}  ({p.Count(x => x > 0)} muestras)");
    }
}
