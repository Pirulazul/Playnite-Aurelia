# Aurelia (Steam)

Integración de biblioteca para gestionar juegos de Steam desde Playnite 10 en Windows. Usa [Aurelia](https://github.com/Drackrath/Aurelia) para las descargas y permite elegir Steam o Aurelia como lanzador global.

## Instalación

1. Instala el cliente de Steam y configura tus carpetas de biblioteca. Instala [Unified Download Manager](https://github.com/hawkeye116477/playnite-unifiedDownloadManager-plugin/releases/tag/1.1.1) en Playnite.
2. Descarga el [ejecutable de Aurelia para Windows x64](https://github.com/Drackrath/Aurelia/releases/latest).
3. Abre el [paquete .pext](https://github.com/Pirulazul/Playnite-Aurelia/releases/latest) con Playnite y reinicia cuando se solicite.
4. En **Complementos → Configuración de extensiones → Bibliotecas → Aurelia (Steam)**, busca el ejecutable, pulsa **Iniciar sesión en Aurelia** y guarda la configuración.

## Uso

Para desinstalar un juego, cierra Steam, termina o cancela las descargas pendientes de ese título y elige **Desinstalar** en Playnite. Revisa la carpeta que muestra la confirmación. Aurelia elimina los archivos de instalación y la ficha queda disponible para reinstalar el juego.

Al iniciar Playnite, el plugin comprueba por separado las versiones estables del plugin y del ejecutable de Aurelia. Si hay una actualización del plugin, pulsa el aviso para abrir [Releases](https://github.com/Pirulazul/Playnite-Aurelia/releases) y descargar el nuevo archivo `.pext`. El aviso del ejecutable abre el [repositorio de Aurelia](https://github.com/Drackrath/Aurelia).

- Puedes desmarcar **Buscar actualizaciones del plugin al iniciar Playnite** y usar **Comprobar actualizaciones del plugin** en cualquier momento. Este ajuste solo afecta al plugin.
- Con Steam como lanzador, el plugin usa `steam://rungameid/<AppID>` por defecto. Activa **Iniciar Steam en segundo plano al lanzar juegos (-silent)** para usar `steam.exe -silent -applaunch <AppID>`. Si no se encuentra el ejecutable, se usa la URI. Esta opción no oculta una ventana que ya esté abierta.
- Si ya utilizas la biblioteca oficial de Steam, desactiva su importación antes de pulsar **Migrar las fichas de Steam a Aurelia (Steam)**. La migración cambia el proveedor de las fichas existentes y omite juegos activos y AppID duplicados. Después, actualiza la biblioteca de Playnite.
- Elige una carpeta predeterminada o selecciona el destino al instalar. Las instalaciones y actualizaciones aparecen en Unified Download Manager. El tamaño mostrado es aproximado hasta que Aurelia comunica el volumen de la transferencia.
- La búsqueda de actualizaciones se ejecuta al iniciar Playnite y desde **Comprobar actualizaciones**. La descarga automática es opcional.
- Si Steam está abierto al iniciar o reanudar una actualización, Aurelia pausa la tarea y muestra un aviso en Playnite. Selecciona **Steam → Salir** y reanuda las tareas en Unified Download Manager.

## Compilación

Usa Windows PowerShell con .NET Framework 4.8, Playnite 10 y Unified Download Manager 1.1.1 instalados. Ejecuta ` .\build.ps1` desde la raíz del repositorio. Para instalaciones portátiles, indica las carpetas mediante `-PlayniteDirectory` y `-ManagerDirectory`. El script toma las referencias de esas instalaciones y genera el paquete en `dist`.

## Licencia

Este plugin independiente se distribuye bajo [GPL-3.0-or-later](LICENSE). Aurelia se ejecuta como proceso externo y se distribuye por separado. La API de Unified Download Manager incluida en el paquete lleva su propia [licencia MIT](UnifiedDownloadManager-LICENSE.txt). Consulta los [avisos y enlaces al código fuente](NOTICE.txt).
