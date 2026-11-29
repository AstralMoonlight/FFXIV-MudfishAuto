# Mudfish Auto

Plugin de Dalamud para FFXIV. Cambia la ruta de Mudfish cuando el ping hacia tu data center se dispara.

## Qué hace

- Al iniciar el plugin pone Mudfish en selección automática de nodos.
- Cada 30 segundos lee el ping que Mudfish mide hacia el data center donde estás.
- Si las dos últimas mediciones pasan la media por más del margen (40 ms por defecto) o son pérdida de paquetes, pide a Mudfish sus rutas recomendadas y cambia a la mejor. Solo cambia si esa ruta promete un ping menor por al menos el margen.
- Después de un cambio espera 5 minutos antes de volver a cambiar.
- Al entrar al juego o viajar a otra región compara tu ping con la mejor ruta recomendada para ese data center.
- `/mudfish` muestra el data center, el ping, la media y la ruta actual. Ahí se ajusta el margen, se apaga el cambio automático o se cambia a mano.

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
