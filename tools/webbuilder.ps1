# Met a jour le site (site\) a partir du launcher compile, puis prepare
# le dossier web\ et l'archive web.zip a envoyer sur l'hebergeur.
# Appele par webbuilder.bat. Fichier en ASCII seul : PowerShell 5 lit mal l'UTF-8 sans BOM.
param([string]$Root)
$ErrorActionPreference = 'Stop'
Set-Location $Root
$utf8 = New-Object Text.UTF8Encoding $false

function Fail($msg) { Write-Host "[ERREUR] $msg" -ForegroundColor Red; exit 1 }
function Read-Utf8($p) { [IO.File]::ReadAllText((Resolve-Path $p), $utf8) }
function Write-Utf8($p, $t) { [IO.File]::WriteAllText((Join-Path $Root $p), $t, $utf8) }

# ---- Informations du launcher -------------------------------------------------
$ini = @{}
foreach ($l in (Read-Utf8 'launcher.ini') -split "`r?`n") {
    if ($l -match '^\s*([A-Za-z]+)\s*=\s*(.*?)\s*$' -and -not $l.TrimStart().StartsWith(';')) { $ini[$Matches[1]] = $Matches[2] }
}
$m = [regex]::Match((Read-Utf8 'src\App.cs'), 'AssemblyVersion\("(\d+)\.(\d+)\.(\d+)')
if (-not $m.Success) { Fail 'AssemblyVersion introuvable dans src\App.cs.' }
$version = '{0}.{1}.{2}' -f $m.Groups[1].Value, $m.Groups[2].Value, $m.Groups[3].Value

if (-not (Test-Path 'AfterWorld Launcher.exe')) { Fail 'AfterWorld Launcher.exe introuvable : lancez d''abord build.bat.' }
$exe = Get-Item 'AfterWorld Launcher.exe'
$fv = $exe.VersionInfo
if (('{0}.{1}.{2}' -f $fv.FileMajorPart, $fv.FileMinorPart, $fv.FileBuildPart) -ne $version) {
    Fail "AfterWorld Launcher.exe n'est pas a jour (v$($fv.FileVersion), src\App.cs dit v$version) : relancez build.bat."
}
$sha = (Get-FileHash $exe.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
$fr = [Globalization.CultureInfo]::GetCultureInfo('fr-FR')
$size = ([math]::Max(0.1, [math]::Round($exe.Length / 1MB, 1))).ToString('0.0', $fr)
$date = (Get-Date).ToString('dd/MM/yyyy')

Write-Host "Launcher v$version, $size Mo, SHA-256 $sha"

# ---- site\index.html ----------------------------------------------------------
$count = @{}
function Sub([string]$text, [string]$pattern, [string]$replacement, [string]$label) {
    $n = [regex]::Matches($text, $pattern).Count
    $count[$label] = $n
    return [regex]::Replace($text, $pattern, $replacement)
}

$html = Read-Utf8 'site\index.html'
$html = Sub $html '(?<=Launcher v|<b>v|[Vv]ersion )\d+\.\d+\.\d+' $version 'version'
$html = Sub $html '\d+,\d+(?= Mo\b)' $size 'taille'
$html = Sub $html '(?<=[Vv]ersion \d+\.\d+\.\d+ du )\d{2}/\d{2}/\d{4}' $date 'date'
$html = Sub $html '(?<=SHA-256\s*:\s*<code>)[0-9a-f]{64}' $sha 'empreinte'

if ($ini['Server']) {
    $old = [regex]::Match($html, 'data-ip="([^"]+)"').Groups[1].Value
    if ($old -and $old -ne $ini['Server']) { $html = $html.Replace($old, $ini['Server']) }
    $count['IP'] = 1
}
if ($ini['DiscordURL']) {
    $html = Sub $html 'https://discord\.gg/[A-Za-z0-9-]+' $ini['DiscordURL'] 'Discord'
}
if ($ini['UpdateRepo']) {
    $html = Sub $html '(?<=github\.com/)[A-Za-z0-9-]+/[A-Za-z0-9._-]+?(?=/releases|")' $ini['UpdateRepo'] 'GitHub'
}
Write-Utf8 'site\index.html' $html
foreach ($k in $count.Keys) {
    if ($count[$k] -eq 0) { Write-Host "  Attention : aucun texte '$k' trouve dans index.html." -ForegroundColor Yellow }
}

# status.php : meme adresse que le launcher
if ($ini['Server']) {
    $php = Read-Utf8 'site\status.php'
    $php = [regex]::Replace($php, "(?<=\`$adresse = ')[^']*", $ini['Server'])
    Write-Utf8 'site\status.php' $php
}

# ---- Dossier web\ et web.zip --------------------------------------------------
if (Test-Path 'web') { Remove-Item 'web' -Recurse -Force }
New-Item -ItemType Directory 'web' | Out-Null
Get-ChildItem 'site' -File | Where-Object { $_.Name -notin @('status-cache.json', 'cle-steam.exemple.php') } |
    Copy-Item -Destination 'web'
if (-not (Test-Path 'site\cle-steam.php')) {
    Write-Host '  Attention : site\cle-steam.php absent. Sans lui, le statut en direct du serveur ne s''affiche pas.' -ForegroundColor Yellow
    Write-Host '              Copiez site\cle-steam.exemple.php en cle-steam.php et mettez-y votre cle Steam.' -ForegroundColor Yellow
}
if (Test-Path 'web.zip') { Remove-Item 'web.zip' -Force }
Compress-Archive -Path 'web\*' -DestinationPath 'web.zip'

Write-Host ''
Write-Host "OK : site mis a jour pour le launcher v$version."
Write-Host "     A envoyer sur l'hebergeur : le contenu du dossier web\ (ou web.zip)."
