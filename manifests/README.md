# Publicación en el catálogo de Playnite

Estos archivos siguen el formato de [PlayniteAddonDatabase](https://github.com/JosefNemec/PlayniteAddonDatabase). La preparación de la ficha no implica que Playnite la haya aceptado. Revisa las condiciones de admisión antes del envío. Si el nuevo portal ha sustituido al repositorio, usa los campos de la ficha como base y sigue los requisitos del portal.

## Preparar la versión

1. Comprueba que `extension.yaml`, `NOTICE.txt`, el primer paquete de `installer.yaml` y el nombre del archivo de notas corresponden a la misma versión. Ajusta `ReleaseDate` al día real de publicación. Conserva el mismo identificador en todos los manifiestos.
2. Desde la raíz del proyecto, ejecuta `build.ps1`, `Test-Compatibility.ps1` y `Test-Localization.ps1` con Windows PowerShell. Para la 0.5.9 se ha usado el SDK 6.20.0. Si compilas contra otro SDK, revisa `RequiredApiVersion`.
3. Prueba la actualización sobre la versión anterior en una instalación de prueba. Revisa las cinco pestañas y ambos iconos de menú. Prueba que intervenir durante los cinco segundos cancela la instalación desatendida y que una biblioteca desconectada requiere confirmación manual. Verifica que solo aparezcan DLC con licencia confirmada, que estén marcados al inicio y que **Solo juego base** recalcule la descarga y el espacio en disco. Comprueba que **Por defecto** omite `--language` y que al elegir otro idioma se mantiene la selección al llegar la estimación. Utiliza un juego sin mods para comprobar la reparación. Cierra Steam, guarda fuera del juego una copia de un archivo prescindible, retíralo de la instalación de prueba y comprueba que la reparación lo recupera. No uses partidas guardadas ni archivos de configuración.
4. Publica el código en la rama `main` y crea la versión estable `v0.5.9` con las notas de [RELEASE-0.5.9.md](RELEASE-0.5.9.md). Adjunta `AureliaSteam-0.5.9.pext` y `Playnite-Aurelia-0.5.9-source.zip`. El instalador apunta al paquete de esa etiqueta y el actualizador del plugin espera ese nombre exacto.
5. Cuando las URL estén públicas, ejecuta las comprobaciones siguientes desde la raíz del repositorio. Revisa que Toolbox confirme ambos manifiestos y comprueba que el paquete remoto coincide con el local.

```powershell
$toolbox = Join-Path $env:LOCALAPPDATA 'Playnite\Toolbox.exe'
& $toolbox verify Installer 'https://raw.githubusercontent.com/Pirulazul/Playnite-Aurelia/main/manifests/installer.yaml'
& $toolbox verify Addon (Resolve-Path '.\manifests\Pirulazul_AureliaSteam.yaml').Path
$release = gh release view v0.5.9 --repo Pirulazul/Playnite-Aurelia --json assets | ConvertFrom-Json
foreach ($file in 'AureliaSteam-0.5.9.pext','Playnite-Aurelia-0.5.9-source.zip') {
    $asset = $release.assets | Where-Object name -eq $file
    if ($asset.digest -ne "sha256:$((Get-FileHash (Join-Path dist $file)).Hash)") { throw $file }
}
```

## Enviar la ficha

En el flujo de PlayniteAddonDatabase, solo se envía [Pirulazul_AureliaSteam.yaml](Pirulazul_AureliaSteam.yaml) a `addons/library/Pirulazul_AureliaSteam.yaml`. El manifiesto de instalación y el icono se mantienen en el repositorio del plugin. Para versiones posteriores, añade el paquete más reciente al principio de `Packages` y conserva las versiones anteriores compatibles. Revisa el aviso propio de actualizaciones cuando el catálogo empiece a ofrecerlas para evitar notificaciones duplicadas.

## Draft for Playnite reviewers

**Add Aurelia (Steam) by Pirulazul to GameLibrary**

This independent Windows integration imports Steam games into Playnite and uses the separately installed Aurelia CLI for game management. Steam and Aurelia are available as launchers. Users authenticate through Aurelia. Unified Download Manager handles the queue. The plugin includes the MIT-licensed UnifiedDownloadManagerApi.dll and a launch helper built from AureliaPlay.cs and ClientLocale.cs. The plugin source is available under GPL-3.0-or-later.

The plugin checks GitHub for releases by default. The default action opens GitHub. Users can disable plugin checks or opt into downloading a package after clicking a notification. In that mode the plugin verifies the package against the GitHub asset digest and checks the manifest before requesting installation through Playnite. Updates to the external Aurelia CLI are always left to the user.

[Source and build instructions](https://github.com/Pirulazul/Playnite-Aurelia) · [Packages](https://github.com/Pirulazul/Playnite-Aurelia/releases) · [Installer manifest](https://raw.githubusercontent.com/Pirulazul/Playnite-Aurelia/main/manifests/installer.yaml)
