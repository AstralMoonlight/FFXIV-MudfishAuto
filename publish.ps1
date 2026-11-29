# Publica una versión nueva de Mudfish Auto en el repositorio de Dalamud de AstralES.
#
#   1. Sube <Version> en MudfishAuto/MudfishAuto.csproj (Dalamud solo actualiza si cambia).
#   2. powershell -File publish.ps1
#
# Compila en Release, sube los cambios, crea el release de GitHub con latest.zip y actualiza la
# entrada de Mudfish Auto en el repo.json de AstralES (..\FFXIV AstralES), sin tocar las demás.

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$astral = Join-Path $PSScriptRoot '..\FFXIV AstralES'

dotnet build MudfishAuto/MudfishAuto.csproj -c Release | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'Falló la compilación.' }

$out = 'MudfishAuto/bin/Release/MudfishAuto'
$manifest = Get-Content "$out/MudfishAuto.json" -Raw -Encoding UTF8 | ConvertFrom-Json
$tag = "v$($manifest.AssemblyVersion)"

if (git tag --list $tag) { throw "La versión $tag ya está publicada: sube <Version> en el .csproj." }
git -C $astral fetch -q
if ([int](git -C $astral rev-list --count origin/main..main) -gt 0) { throw 'AstralES tiene commits sin subir: publícalos antes.' }

git push
gh release create $tag "$out/latest.zip" --title "Mudfish Auto $tag" --notes "Mudfish Auto $tag"
if ($LASTEXITCODE -ne 0) { throw 'Falló el release de GitHub.' }
git fetch --tags -q

# Siempre el último release, así repo.json no tiene que cambiar el enlace en cada versión.
$zip = 'https://github.com/AstralMoonlight/FFXIV-MudfishAuto/releases/latest/download/latest.zip'
$manifest | Add-Member DownloadLinkInstall $zip
$manifest | Add-Member DownloadLinkTesting $zip
$manifest | Add-Member DownloadLinkUpdate $zip
$manifest | Add-Member IsHide $false
$manifest | Add-Member IsTestingExclusive $false
$manifest | Add-Member LastUpdate ([DateTimeOffset]::UtcNow.ToUnixTimeSeconds())

$current = Get-Content "$astral/repo.json" -Raw -Encoding UTF8 | ConvertFrom-Json
$list = @($current | Where-Object { $_.InternalName -ne $manifest.InternalName }) + $manifest
$json = ConvertTo-Json -InputObject $list -Depth 5
[IO.File]::WriteAllText("$astral/repo.json", $json, (New-Object Text.UTF8Encoding $false))

git -C $astral add repo.json
git -C $astral commit -m "Publicar Mudfish Auto $tag" -- repo.json
git -C $astral push
