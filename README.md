# Mudfish Auto

Plugin de Dalamud para FFXIV. Cambia la ruta de Mudfish cuando el ping hacia tu data center se dispara.

## Qué hace

- Al iniciar el plugin pone Mudfish en selección automática de nodos.
- Cada 30 segundos lee el ping que Mudfish mide hacia el data center donde estás.
- Si las dos últimas mediciones pasan la media por más de 40 ms o son pérdida de paquetes, pide a Mudfish sus rutas recomendadas y cambia a la mejor.
- Después de iniciar y al viajar a otra región, en cuanto hay unos 3 minutos de mediciones, compara tu ping con la mejor ruta recomendada para ese data center. La selección automática de Mudfish a veces elige una ruta peor que su propia recomendación; esto la corrige.
- Solo cambia a una ruta recomendada si promete al menos 20 ms menos que tu ping. Después de un cambio espera 5 minutos antes de volver a cambiar por un pico.
- `/mudfish` muestra el data center, el ping, la media y la ruta actual. Ahí se ajustan los dos márgenes, se apaga el cambio automático o se cambia a mano.

## Requisitos

- Mudfish abierto y con sesión iniciada, con el item de FFXIV activo.
- Mudfish en modo simple (una sola ruta para todo), con origen y destino o con un solo nodo.

## Instalación

En Dalamud: Settings → Experimental → Custom Plugin Repositories, agrega

```
https://raw.githubusercontent.com/AstralMoonlight/FFXIV-AstralES/main/repo.json
```

y busca "Mudfish Auto" en `/xlplugins`.

## Aviso

Mudfish Auto no es un producto de Mudfish Networks. Usa la misma interfaz local que el panel web de Mudfish (`127.0.0.1:8282`), que no está documentada y puede cambiar con una actualización.
