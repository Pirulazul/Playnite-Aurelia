# Aurelia (Steam)

Integración de biblioteca para gestionar juegos de Steam desde Playnite 10 en Windows. Usa [Aurelia](https://github.com/Drackrath/Aurelia) para las descargas y permite elegir Steam o Aurelia como lanzador global.

## DLC y tamaño de descarga

Por defecto, al instalar un juego se marcan todos los DLC con licencia. Para empezar con el juego base, desactiva **Preseleccionar todos los DLC con licencia al instalar** en **Descargas**. Puedes desmarcarlos uno a uno o elegir **Solo juego base**. El selector y **Gestionar DLCs** solo muestran contenido cuya licencia confirma Aurelia. Si no hay ninguno, el selector oculta la sección de DLC. Aurelia comprueba las licencias al instalar.

El selector muestra el espacio en disco y la descarga estimada por separado. Ambos se recalculan al cambiar la selección. Cuando falta el tamaño de descarga de un DLC, el complemento estima su tamaño a partir de la proporción entre descarga y espacio en disco del juego base. Si no está disponible, utiliza el tamaño en disco como aproximación. Unified Download Manager sustituye la estimación en cuanto Aurelia indica los bytes que necesita descargar. La estimación puede variar con el idioma y los archivos reutilizados.

Para un juego instalado, pulsa el botón derecho y selecciona **Aurelia (Steam) · Gestionar DLCs**. Busca el contenido por nombre y selecciona **Añadir** para instalarlo mediante Unified Download Manager. **Quitar (desactivar)** conserva los archivos y permite volver a usar **Activar** sin descargarlos otra vez. Cierra el juego y Steam antes de aplicar cambios. Se gestiona un DLC por tarea. Los contenidos integrados en el juego sin paquete independiente pueden depender de sus propios ajustes.

## Idioma de los juegos

Al instalar, **Por defecto** deja que Aurelia elija el idioma sin enviar `--language`. También puedes elegir un idioma concreto, incluso con una biblioteca predeterminada. El complemento consulta primero los idiomas de los depósitos de Windows y permite elegir mientras calcula el espacio necesario. La vista previa de Aurelia confirma qué idiomas se pueden instalar. Si falla la consulta inicial, los idiomas aparecen al recibir la vista previa. Unified Download Manager conserva la selección al reanudar la tarea.

Se recomienda [Aurelia 0.7.0](https://github.com/Drackrath/Aurelia/releases/tag/v0.7.0) o posterior para que Aurelia tenga en cuenta el idioma de Steam en Windows.

Para cambiar un juego instalado, cierra el juego y Steam, pulsa el botón derecho en su ficha y elige **Aurelia (Steam) · Cambiar idioma del juego…**. Selecciona el idioma y pulsa **Aplicar idioma**. Aurelia descarga los paquetes necesarios y conserva los archivos comunes. Los idiomas disponibles dependen del juego y no siempre incluyen doblaje. Algunos juegos se configuran desde sus propios ajustes.

## Diagnóstico y errores de descarga

Con Aurelia 0.6.2 o posterior, pulsa **Diagnóstico de Aurelia** en la pestaña **Diagnóstico** o en el menú del complemento. La comprobación se ejecuta bajo demanda y consulta la red. Puedes repetirla desde la ventana de resultados. Si falla la red, el informe sigue mostrando las comprobaciones disponibles.

**Copiar informe** conserva los nombres de comprobaciones conocidos, los resultados, los tiempos y detalles filtrados. La opción de texto completo incluye datos personales, rutas e identificadores de cuenta. Se desmarca después de copiar.

El complemento pasa el formato regional de Windows a Aurelia cuando falta un idioma en LANG o su valor es C o POSIX. Las preferencias explícitas de Aurelia tienen prioridad. El país mostrado en el diagnóstico se usa para los precios. La región de descarga se consulta por separado y sigue en automático salvo que el usuario la haya fijado.

## Uso del daemon

El complemento usa el daemon para instalar y actualizar juegos y para detener esas transferencias. La importación, la búsqueda de actualizaciones, el cálculo de espacio, el inicio de sesión, la desinstalación y el lanzamiento de juegos se ejecutan sin daemon. La opción de lanzamiento con Aurelia usa el auxiliar local `AureliaPlay.exe` para aplicar este ajuste solo al proceso hijo.

Los daemons que arranca el complemento reciben un tiempo de inactividad de un minuto. Aurelia revisa el estado cada 30 segundos y aplaza el cierre mientras haya actividad. Un daemon iniciado anteriormente o desde otra aplicación conserva su propia configuración.

## Instalación

1. Instala el cliente de Steam y configura tus carpetas de biblioteca. Instala [Unified Download Manager](https://github.com/hawkeye116477/playnite-unifiedDownloadManager-plugin/releases/tag/1.1.1) en Playnite.
2. Descarga el [ejecutable de Aurelia para Windows x64](https://github.com/Drackrath/Aurelia/releases/latest).
3. Abre el [paquete .pext](https://github.com/Pirulazul/Playnite-Aurelia/releases/latest) con Playnite y reinicia cuando se solicite.
4. En **Complementos → Configuración de extensiones → Bibliotecas → Aurelia (Steam)**, elige el ejecutable en **Avanzado**, vuelve a **General**, pulsa **Iniciar sesión en Aurelia** y guarda la configuración.

## Uso

En los ajustes del complemento, **General** reúne la cuenta, la importación, la migración y las actualizaciones. **Descargas** permite elegir la biblioteca y los DLC. **Lanzamiento** controla el cliente y el inicio silencioso de Steam. **Avanzado** permite elegir el ejecutable. En **Diagnóstico** puedes consultar las versiones de Playnite, del complemento y de Aurelia, comprobar actualizaciones, revisar las rutas y ejecutar las pruebas de conexión.

### Verificación y reparación

Cierra el juego y Steam. Haz clic derecho sobre un juego instalado de esta integración y elige **Verificar y reparar con Aurelia (Steam)**. Antes de confirmar, **guarda una copia de tus mods**. El comando `verify` comprueba la versión instalada y puede descargar archivos y sobrescribir cambios locales.

Sigue la tarea en Unified Download Manager. Si Steam está abierto, selecciona **Steam → Salir** y reanuda la tarea. Al reanudar, Aurelia vuelve a comprobar los archivos. Si hay otra tarea activa o pausada para el mismo juego, termínala o cancélala primero. Si hay varias copias, revisa las bibliotecas de Steam antes de volver a intentarlo.

### Idioma de la interfaz

La interfaz sigue el idioma de Playnite. Incluye inglés, español, francés, alemán, italiano y portugués de Brasil. Para otros idiomas se utiliza el inglés. Esta opción no cambia el idioma de los juegos ni traduce los mensajes externos de Aurelia, Steam o Windows.

Para desinstalar un juego, cierra Steam, termina o cancela las descargas pendientes de ese título y elige **Desinstalar** en Playnite. Revisa la carpeta que muestra la confirmación. Aurelia elimina los archivos de instalación y la ficha queda disponible para reinstalar el juego.

### Cuenta y actualizaciones

En **General**, Aurelia muestra el nombre público seguido del nombre de cuenta entre paréntesis. **Cerrar sesión** desconecta la sesión compartida de Aurelia después de confirmar. El cambio es inmediato, incluso si cancelas la edición de los ajustes. El complemento no almacena los nombres de la cuenta.

Puedes elegir la frecuencia de comprobación de Aurelia, del complemento y de los juegos por separado. Por defecto se comprueban al iniciar Playnite. Las demás opciones esperan al primer inicio tras un día, una semana, uno, tres o seis meses desde la última consulta correcta. **Solo manualmente** desactiva la comprobación al inicio. Para comprobar Aurelia o el complemento, abre **Diagnóstico** y pulsa **Comprobar actualizaciones** junto a la versión correspondiente. Para los juegos, abre **Menú de Playnite → Extensiones → Aurelia (Steam) → Buscar actualizaciones de juegos**. La descarga automática de juegos se configura aparte. Las actualizaciones del ejecutable de Aurelia se descargan desde su repositorio.

En **Acción del plugin**, elige cómo gestionar el aviso de una versión nueva.

| Opción | Al iniciar Playnite según la frecuencia elegida | Al pulsar la notificación |
| --- | --- | --- |
| No detectar actualizaciones | Omite la comprobación del plugin | Si haces una búsqueda manual, abre [Releases](https://github.com/Pirulazul/Playnite-Aurelia/releases). |
| Detectar (predeterminada) | Busca una versión estable más reciente | Abre la página de versiones para descargar el archivo `.pext`. |
| Detectar e instalar | Busca una versión estable más reciente | Descarga el archivo `.pext`, verifica su tamaño, SHA-256, identificador y versión, y abre el instalador de Playnite. |

El botón manual funciona en los tres modos. La descarga solo empieza al pulsar el aviso de instalación. Confirma la actualización en Playnite y reinicia cuando se solicite. Si la descarga o la verificación falla, puedes abrir GitHub desde el nuevo aviso.

La comprobación del ejecutable de Aurelia es independiente. Su aviso abre el [repositorio de Aurelia](https://github.com/Drackrath/Aurelia).

### Juegos y biblioteca

- Con Aurelia 0.6.0 o posterior, activa **Importar también juegos de las licencias de la cuenta** si quieres añadir los juegos que no aparecen en el catálogo habitual (por ejemplo, gratuitos reclamados y nunca jugados). No importa DLC, demos ni herramientas como fichas nuevas. Requiere una sesión en línea; si no está disponible o se usa una versión antigua, se conserva el catálogo habitual. La opción está desactivada por defecto.
- Cuando Aurelia informa de la fecha de última partida, se importa sin sustituir una fecha más reciente de Playnite. Las fichas instaladas mantienen este dato al leer los manifiestos locales.
- Si Steam comienza a descargar un juego que Aurelia estaba descargando, la tarea se pausa y aparece un aviso. Espera a que Steam termine y reanuda la tarea en Unified Download Manager. Las instalaciones completadas por Steam se detectan sin descargarlas de nuevo. Se sigue solicitando cerrar Steam antes de iniciar o reanudar una actualización.

- Con Steam como lanzador, el plugin usa `steam://rungameid/<AppID>` por defecto. Activa **Iniciar Steam en segundo plano al lanzar juegos (-silent)** para usar `steam.exe -silent -applaunch <AppID>`. Si no se encuentra el ejecutable, se usa la URI. Esta opción no oculta una ventana que ya esté abierta.
- Si ya utilizas la biblioteca oficial de Steam, desactiva su importación antes de pulsar **Migrar las fichas de Steam a Aurelia (Steam)**. La migración cambia el proveedor de las fichas existentes y omite juegos activos y AppID duplicados. Después, actualiza la biblioteca de Playnite.
- En **Descargas**, marca **Activar la instalación desatendida**, selecciona una biblioteca de Steam y guarda. La opción está desactivada de forma predeterminada. Puedes desactivarla sin perder la biblioteca elegida.
- Al instalar un juego, la ventana muestra una cuenta atrás de cinco segundos. Un clic, una pulsación de tecla, un toque o el uso de la rueda dentro de la ventana desactiva la cuenta atrás solo para esa instalación. Puedes cambiar la biblioteca, el idioma y los DLC y pulsar **Instalar** cuando quieras.
- Al terminar la cuenta atrás, el complemento añade el juego a Unified Download Manager en la biblioteca seleccionada. Si Aurelia todavía está calculando el espacio, espera al resultado. Si la biblioteca no está conectada, falta espacio o no se puede comprobar el tamaño, se requiere una selección o confirmación manual.
- Las instalaciones y actualizaciones aparecen en Unified Download Manager. El tamaño de descarga puede diferir del espacio en disco y es aproximado hasta que Aurelia comunica el volumen de la transferencia.
- La búsqueda de actualizaciones se ejecuta según la frecuencia elegida y desde **Buscar actualizaciones de juegos**. La descarga automática es opcional.
- Si Steam está abierto al iniciar o reanudar una actualización, Aurelia pausa la tarea y muestra un aviso en Playnite. Selecciona **Steam → Salir** y reanuda las tareas en Unified Download Manager.

## Compilación

Abre [AureliaSteam.sln](AureliaSteam.sln) en Visual Studio con las herramientas de escritorio de .NET Framework 4.8. [AureliaSteam.csproj](AureliaSteam.csproj) genera el plugin y compila también [AureliaPlay.csproj](AureliaPlay.csproj), el auxiliar que permite aplicar las variables de entorno solo al proceso de Aurelia. Ambos toman la versión de `extension.yaml` mediante [Build.Common.props](Build.Common.props).

Para obtener un único paquete instalable, ejecuta `.\build.ps1` desde la raíz del repositorio con Windows PowerShell y .NET Framework 4.8. El script usa MSBuild y las referencias de Playnite 10 y Unified Download Manager 1.1.1 instalados. El archivo `.pext` se genera en `dist`. Para instalaciones portátiles, indica las carpetas mediante `-PlayniteDirectory` y `-ManagerDirectory`.

Después de compilar, ejecuta `powershell -NoProfile -STA -File .\Test-Localization.ps1` para comprobar los seis diccionarios de `Localization` incluidos en el paquete. El script también admite `-PlayniteDirectory`. Comprueba los parámetros de los mensajes y carga controles, menús, estados de descarga y notificaciones con el SDK de Playnite sin instalar el complemento.

Ejecuta también `powershell -NoProfile -File .\Test-Compatibility.ps1` después de compilar para comprobar la importación de licencias, las fechas de actividad y la clasificación del error 91 sin acceder a Steam.

## Build instructions

Open [AureliaSteam.sln](AureliaSteam.sln) in Visual Studio with the .NET Framework 4.8 targeting pack. The plugin project builds the launch helper automatically. Both projects use the version in `extension.yaml`. The plugin references Playnite.SDK.dll and Newtonsoft.Json.dll from Playnite 10 and UnifiedDownloadManagerApi.dll from Unified Download Manager 1.1.1.

To build and package both projects on Windows, run `.\build.ps1` in Windows PowerShell. It uses the MSBuild bundled with .NET Framework 4.8 and writes one installable `.pext` to `dist`. For portable installations, pass the two directories as shown below or set the corresponding MSBuild properties in your environment before opening Visual Studio.

```powershell
.\build.ps1 -PlayniteDirectory 'D:\Playnite' -ManagerDirectory 'D:\Playnite\Extensions\UnifiedDownloadManager'
```

## Licencia

Este plugin independiente se distribuye bajo [GPL-3.0-or-later](LICENSE). Aurelia se ejecuta como proceso externo y se distribuye por separado. La API de Unified Download Manager incluida en el paquete lleva su propia [licencia MIT](UnifiedDownloadManager-LICENSE.txt). Consulta los [avisos y enlaces al código fuente](NOTICE.txt).
