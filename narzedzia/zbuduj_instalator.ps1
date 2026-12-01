# Buduje paczkę instalacyjną Amadeusza: dist\Amadeusz-<wersja>\ (z MANIFEST.json), dist\Amadeusz-<wersja>.zip
# i dist\Amadeusz-<wersja>.zip.sha256.
#   powershell -NoProfile -ExecutionPolicy Bypass -File narzedzia\zbuduj_instalator.ps1 [-Wersja 0.10.1] [-ZDokumentacjaZRepozytoriow]
#
# Program jest publikowany jako self-contained (win-x64): na komputerach biura nie trzeba instalować .NET.
# Pliki pobrane z repozytoriów (profile\*\wiedza\zrodla) domyślnie NIE trafiają do paczki — bywają z prywatnych
# repozytoriów; na każdym komputerze program pobierze je sam, jeśli jego użytkownik ma dostęp.
#
# MANIFEST.json: każdy plik paczki ze ścieżką, SHA-256, rozmiarem i miejscem w folderze programu („cel”; null = plik tylko
# instalatora). instaluj.ps1 sprawdza według niego każdy plik przed kopiowaniem. Sekcja „historia” (z gita) mówi, które
# pliki profili i które wersje zrodla.json były kiedykolwiek w paczce — przy przenoszeniu ze starej instalacji
# (%LOCALAPPDATA%\Programs\LokalneAI) instalator odróżnia dzięki temu własne notatki i umiejętności od wycofanych z paczki.
#
# Budowa się NIE uda, gdy w paczce znajdzie się .git, .gitmodules, .gitattributes, .gitconfig albo .githooks (też jako
# część ścieżki), dowiązanie (junction, symlink) albo plik *.local.json. Pliki .gitignore są pomijane.
#
# Próby (bez testów i publikacji, np. do sprawdzenia instalatora):
#   -BezTestow            bez dotnet test
#   -Program <folder>     gotowy, opublikowany program zamiast dotnet publish
#   -BezPublikacji        zamiast programu atrapa (program\LokalneAI.exe to tekst) i PROBA.txt — instalator przyjmie
#                         taką paczkę tylko w próbie (-BezUAC)
#   -BezZipa              bez zipa i .sha256
#   -Cel <folder>         folder paczki zamiast dist\Amadeusz-<wersja> (zip obok niego)
param(
    [string]$Wersja = "0.10.1",
    [switch]$ZDokumentacjaZRepozytoriow,
    [switch]$BezTestow,
    [switch]$BezPublikacji,
    [string]$Program = "",
    [switch]$BezZipa,
    [string]$Cel = ""
)

$ErrorActionPreference = "Stop"
$repo = Split-Path $PSScriptRoot -Parent
$utf8Bom = New-Object System.Text.UTF8Encoding($true)
$utf8 = New-Object System.Text.UTF8Encoding($false)
$folder = if ($Cel) { [System.IO.Path]::GetFullPath($Cel).TrimEnd('\') } else { Join-Path $repo "dist\Amadeusz-$Wersja" }
$nazwa = Split-Path $folder -Leaf
$zip = Join-Path (Split-Path $folder -Parent) "$nazwa.zip"

# Nazwy zakazane w paczce (instrukcje dla gita). .gitignore jest tylko pomijany.
$zakazane = @(".git", ".gitmodules", ".gitattributes", ".gitconfig", ".githooks")
function Zakazana([string]$n) { $n = $n.TrimEnd('.', ' ').ToLowerInvariant(); return ($zakazane -contains $n) -or ($n -match '^git~\d+$') }
function Pomijana([string]$n) { return $n.TrimEnd('.', ' ').ToLowerInvariant() -eq ".gitignore" }

function Sha256-Pliku([string]$p) { return (Get-FileHash -LiteralPath $p -Algorithm SHA256).Hash.ToLowerInvariant() }
function Sha256-Tekstu([string]$t) {
    $sha = [System.Security.Cryptography.SHA256]::Create()
    return ([BitConverter]::ToString($sha.ComputeHash($utf8.GetBytes($t))) -replace '-', '').ToLowerInvariant()
}

function Json-Tekst([string]$s) {
    if ($null -eq $s) { return 'null' }
    $sb = New-Object System.Text.StringBuilder
    [void]$sb.Append('"')
    foreach ($z in $s.ToCharArray()) {
        if ($z -eq '"') { [void]$sb.Append('\"') }
        elseif ($z -eq '\') { [void]$sb.Append('\\') }
        elseif ([int]$z -lt 0x20) { [void]$sb.Append(('\u{0:x4}' -f [int]$z)) }
        else { [void]$sb.Append($z) }
    }
    [void]$sb.Append('"')
    return $sb.ToString()
}

# Postać kanoniczna JSON (bez odstępów, klucze posortowane) — ta sama funkcja jest w instaluj.ps1. Dzięki niej
# zrodla.json zapisany przez okno programu inaczej sformatowany, ale z tą samą treścią, liczy się jako ten sam.
function Kanon-Json($o) {
    if ($null -eq $o) { return 'null' }
    if ($o -is [string]) { return (Json-Tekst $o) }
    if ($o -is [bool]) { if ($o) { return 'true' } else { return 'false' } }
    if ($o -is [datetime]) { return (Json-Tekst $o.ToString("o")) }
    if ($o -is [ValueType]) { return [string]::Format([System.Globalization.CultureInfo]::InvariantCulture, "{0}", $o) }
    if ($o -is [System.Collections.IEnumerable]) { return '[' + ((@($o) | ForEach-Object { Kanon-Json $_ }) -join ',') + ']' }
    $pola = @($o.PSObject.Properties | Sort-Object Name -CaseSensitive | ForEach-Object { (Json-Tekst $_.Name) + ':' + (Kanon-Json $_.Value) })
    return '{' + ($pola -join ',') + '}'
}
function Kanon-ZrodlaJson([string]$tekst) {
    if ($tekst.Length -gt 0 -and $tekst[0] -eq [char]0xFEFF) { $tekst = $tekst.Substring(1) }
    try { return Sha256-Tekstu (Kanon-Json ($tekst | ConvertFrom-Json)) } catch { return $null }
}

# Usuwa folder bez wchodzenia w dowiązania (Remove-Item -Recurse w PowerShellu 5.1 potrafi skasować cel dowiązania).
function Usun([string]$sciezka) {
    $e = Get-Item -LiteralPath $sciezka -Force -ErrorAction SilentlyContinue
    if (-not $e) { return }
    $dowiazanie = ($e.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0
    if ($e -is [System.IO.DirectoryInfo]) {
        if (-not $dowiazanie) { foreach ($d in $e.EnumerateFileSystemInfos()) { Usun $d.FullName } }
        $e.Attributes = [System.IO.FileAttributes]::Directory
        [System.IO.Directory]::Delete($e.FullName, $false)
    } else {
        $e.Attributes = [System.IO.FileAttributes]::Normal
        [System.IO.File]::Delete($e.FullName)
    }
}

function Elementy([string]$f) {
    $wynik = New-Object System.Collections.Generic.List[System.IO.FileSystemInfo]
    $stos = New-Object System.Collections.Generic.Stack[System.IO.DirectoryInfo]
    $stos.Push((New-Object System.IO.DirectoryInfo($f)))
    while ($stos.Count -gt 0) {
        foreach ($e in $stos.Pop().EnumerateFileSystemInfos()) {
            $wynik.Add($e)
            if ($e -is [System.IO.DirectoryInfo] -and ($e.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -eq 0) { $stos.Push($e) }
        }
    }
    return , $wynik
}

# Polecenie gita z wyjściem w UTF-8 (polskie litery w nazwach plików); $null, gdy gita nie ma albo polecenie się nie udało.
# ErrorActionPreference = Continue: w PowerShellu 5.1 przy „Stop” każdy wiersz na stderr gita przerywa skrypt.
function Wyjscie-Gita([string[]]$argumenty) {
    if (-not (Get-Command git.exe -ErrorAction SilentlyContinue)) { return $null }
    $stare = [Console]::OutputEncoding
    $ErrorActionPreference = "Continue"
    try {
        [Console]::OutputEncoding = $utf8
        $wyjscie = & git.exe -C $repo -c core.quotepath=false @argumenty 2>$null
        if ($LASTEXITCODE -ne 0) { return $null }
        return @($wyjscie)
    } finally { [Console]::OutputEncoding = $stare }
}

if (Test-Path -LiteralPath $folder) {
    $poprzednia = (Test-Path -LiteralPath (Join-Path $folder "MANIFEST.json")) -or (Test-Path -LiteralPath (Join-Path $folder "instaluj.ps1"))
    if (-not $poprzednia -and @(Get-ChildItem -LiteralPath $folder -Force).Count -gt 0) {
        throw "Folder $folder nie jest pusty i nie jest paczką Amadeusza — nie kasuję go. Podaj inny -Cel."
    }
    Usun $folder
}
New-Item -ItemType Directory -Force $folder | Out-Null

if ($BezTestow) {
    Write-Host "[1/6] Testy: pominięte (-BezTestow)." -ForegroundColor Yellow
} else {
    Write-Host "[1/6] Testy..."
    # -m:1 = po kolei: testy Office na net10 i net48 naraz walczą o tego samego Worda/PowerPointa (COM).
    & dotnet test (Join-Path $repo "LokalneAI.sln") -nologo -v q -m:1
    if ($LASTEXITCODE -ne 0) { throw "Testy nie przeszły — paczki nie buduję." }
}

$folderProgramu = Join-Path $folder "program"
if ($Program) {
    Write-Host "[2/6] Program z gotowego folderu: $Program"
    if (-not (Test-Path -LiteralPath (Join-Path $Program "LokalneAI.exe"))) { throw "W $Program nie ma LokalneAI.exe." }
    Copy-Item -LiteralPath $Program -Destination $folderProgramu -Recurse
} elseif ($BezPublikacji) {
    Write-Host "[2/6] Program: ATRAPA (-BezPublikacji) — paczka tylko do prób instalatora." -ForegroundColor Yellow
    New-Item -ItemType Directory -Force $folderProgramu | Out-Null
    [System.IO.File]::WriteAllText((Join-Path $folderProgramu "LokalneAI.exe"), "PRÓBA — to nie jest program.`r`n", $utf8)
    [System.IO.File]::WriteAllText((Join-Path $folder "PROBA.txt"), "Paczka próbna zbudowana z -BezPublikacji: zamiast programu atrapa. Nie rozsyłać.`r`n", $utf8Bom)
} else {
    Write-Host "[2/6] Publikacja programu (self-contained, win-x64)..."
    & dotnet publish (Join-Path $repo "LokalneAI.App\LokalneAI.App.csproj") -c Release -r win-x64 --self-contained true -nologo -v q `
        -p:Version=$Wersja -p:DebugType=none -p:SatelliteResourceLanguages=pl -o $folderProgramu
    if ($LASTEXITCODE -ne 0) { throw "Publikacja nie powiodła się." }
}

Write-Host "[3/6] Profile, dokumentacja, skrypty instalacji..."
Copy-Item -LiteralPath (Join-Path $repo "profile") -Destination (Join-Path $folder "profile") -Recurse
if (-not $ZDokumentacjaZRepozytoriow) {
    # Kopia w folderze paczki (dist\...), nie w repozytorium.
    Get-ChildItem (Join-Path $folder "profile") -Directory | ForEach-Object {
        $pobrane = Join-Path $_.FullName "wiedza\zrodla"
        if (Test-Path -LiteralPath $pobrane) { Usun $pobrane }
    }
}
$docs = Join-Path $folder "docs"
New-Item -ItemType Directory -Force $docs | Out-Null
foreach ($d in @("docs\osadzanie.md", "docs\serwer-modelu.md", "docs\profile.md", "docs\sterowanie.md", "docs\porty.md", "docs\siec.md", "README.md")) {
    Copy-Item -LiteralPath (Join-Path $repo $d) -Destination $docs
}
if (Test-Path (Join-Path $repo "docs\wybor-modelu.md")) { Copy-Item -LiteralPath (Join-Path $repo "docs\wybor-modelu.md") -Destination $docs }
Copy-Item -LiteralPath (Join-Path $repo "instalator\instaluj.bat"), (Join-Path $repo "instalator\CZYTAJ.txt") -Destination $folder
foreach ($skrypt in @("instaluj.ps1", "odinstaluj.ps1", "czesc_administratora.ps1")) {
    # Windows PowerShell 5.1 czyta .ps1 bez BOM jako ANSI — polskie znaki wymagają UTF-8 z BOM.
    $tresc = [System.IO.File]::ReadAllText((Join-Path $repo "instalator\$skrypt"))
    [System.IO.File]::WriteAllText((Join-Path $folder $skrypt), $tresc, $utf8Bom)
}
Set-Content (Join-Path $folder "WERSJA.txt") $Wersja -Encoding ASCII

Write-Host "[4/6] Kontrola: .git*, dowiązania, *.local.json..."
$bledy = @()
$pominiete = 0
foreach ($e in (Elementy $folder)) {
    $wzgledna = $e.FullName.Substring($folder.Length + 1)
    if (Zakazana $e.Name) { $bledy += "$wzgledna (instrukcje gita nie mogą trafić do paczki)" }
    elseif (($e.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) { $bledy += "$wzgledna (dowiązanie)" }
    elseif ($e -is [System.IO.FileInfo] -and $e.Name -like "*.local.json") { $bledy += "$wzgledna (*.local.json — dane lokalne, mogą mieć hasła)" }
}
if ($bledy.Count -gt 0) {
    $bledy | Select-Object -First 20 | ForEach-Object { Write-Host "  $_" -ForegroundColor Red }
    throw "Paczka zawiera niedozwolone elementy ($($bledy.Count)) — nie buduję. Usuń je ze źródła (folder paczki: $folder)."
}
foreach ($e in @((Elementy $folder) | Where-Object { Pomijana $_.Name })) {
    if (Test-Path -LiteralPath $e.FullName) { Usun $e.FullName; $pominiete++ }
}
if ($pominiete -gt 0) { Write-Host "  Pominięte pliki .gitignore: $pominiete." }

Write-Host "[5/6] MANIFEST.json (SHA-256 każdego pliku)..."
# Gdzie trafia plik paczki w folderze programu (null = tylko dla instalatora).
function Cel-Pliku([string]$plik) {
    if ($plik.StartsWith("program/")) { return $plik.Substring(8) }
    if ($plik.StartsWith("profile/") -or $plik.StartsWith("docs/")) { return $plik }
    if (@("odinstaluj.ps1", "czesc_administratora.ps1", "CZYTAJ.txt", "WERSJA.txt") -contains $plik) { return $plik }
    return $null
}
$wpisy = New-Object System.Collections.Generic.List[string]
$cele = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
$pliki = @((Elementy $folder) | Where-Object { $_ -is [System.IO.FileInfo] } | Sort-Object FullName)
foreach ($f in $pliki) {
    $plik = $f.FullName.Substring($folder.Length + 1) -replace '\\', '/'
    if ($plik -eq "MANIFEST.json") { continue }
    $celPliku = Cel-Pliku $plik
    if ($celPliku -and ($celPliku -ieq "MANIFEST.json" -or -not $cele.Add($celPliku))) { throw "Dwa pliki paczki trafiłyby w to samo miejsce: $celPliku" }
    $wpisy.Add("    { `"plik`": " + (Json-Tekst $plik) + ", `"cel`": " + (Json-Tekst $celPliku) + ", `"sha256`": `"" + (Sha256-Pliku $f.FullName) + "`", `"rozmiar`": " + $f.Length + " }")
}
if (-not $cele.Contains("LokalneAI.exe")) { throw "W paczce nie ma program\LokalneAI.exe." }

# Historia profili z gita: wszystkie ścieżki, jakie kiedykolwiek były w profile\, i sumy (kanoniczne) każdej wersji zrodla.json.
$historiaJson = "null"
$commit = @(Wyjscie-Gita @("rev-parse", "HEAD")) | Select-Object -First 1   # jedna linia to napis, nie tablica — [0] dałoby pierwszy znak
$zmiany = Wyjscie-Gita @("status", "--porcelain", "--", ".", ":!skrzynka")   # skrzynka\ (pytania centrali) nie trafia do paczki
$sciezkiHistorii = Wyjscie-Gita @("log", "--no-renames", "--name-only", "--format=", "--", "profile")
if ($null -ne $sciezkiHistorii) {
    $sciezki = @($sciezkiHistorii | Where-Object { $_ -like "profile/*" } | ForEach-Object { $_.Substring(8) } | Sort-Object -Unique)
    $umiejetnosci = @($sciezki | ForEach-Object { ($_ -split '/')[0] } | Sort-Object -Unique)
    $zrodla = @()
    foreach ($u in $umiejetnosci) {
        $sumy = @()
        foreach ($c in @(Wyjscie-Gita @("log", "--no-renames", "--format=%H", "--", "profile/$u/zrodla.json"))) {
            if (-not $c) { continue }
            $tresc = Wyjscie-Gita @("show", "${c}:profile/$u/zrodla.json")
            if ($null -eq $tresc) { continue }
            $suma = Kanon-ZrodlaJson (($tresc) -join "`n")
            if ($suma) { $sumy += $suma }
        }
        $obecny = Join-Path $folder "profile\$u\zrodla.json"
        if (Test-Path -LiteralPath $obecny) {
            $suma = Kanon-ZrodlaJson ([System.IO.File]::ReadAllText($obecny))
            if ($suma) { $sumy += $suma }
        }
        $sumy = @($sumy | Sort-Object -Unique)
        if ($sumy.Count -gt 0) { $zrodla += "      " + (Json-Tekst $u) + ": [" + (($sumy | ForEach-Object { Json-Tekst $_ }) -join ", ") + "]" }
    }
    $historiaJson = "{`r`n    `"profile`": [`r`n" + (($sciezki | ForEach-Object { "      " + (Json-Tekst $_) }) -join ",`r`n") + "`r`n    ],`r`n" +
        "    `"umiejetnosci`": [" + (($umiejetnosci | ForEach-Object { Json-Tekst $_ }) -join ", ") + "],`r`n" +
        "    `"zrodla`": {`r`n" + ($zrodla -join ",`r`n") + "`r`n    }`r`n  }"
} else {
    Write-Warning "Brak gita albo historii repozytorium — MANIFEST.json bez historii (instalator nie odróżni wycofanych plików profili od własnych)."
}
if ($zmiany) { Write-Warning "W repozytorium są niezatwierdzone zmiany — paczka nie odpowiada żadnemu commitowi (zapisane w MANIFEST.json)." }

$manifest = "{`r`n  `"format`": 1,`r`n  `"wersja`": " + (Json-Tekst $Wersja) + ",`r`n" +
    "  `"zbudowano`": " + (Json-Tekst (Get-Date).ToString("yyyy-MM-ddTHH:mm:sszzz")) + ",`r`n" +
    "  `"commit`": " + $(if ($commit) { Json-Tekst ([string]$commit) } else { "null" }) + ",`r`n" +
    "  `"niezatwierdzone_zmiany`": " + $(if ($zmiany) { "true" } else { "false" }) + ",`r`n" +
    "  `"proba`": " + $(if ($BezPublikacji -and -not $Program) { "true" } else { "false" }) + ",`r`n" +
    "  `"pliki`": [`r`n" + ($wpisy -join ",`r`n") + "`r`n  ],`r`n" +
    "  `"historia`": " + $historiaJson + "`r`n}`r`n"
$plikManifestu = Join-Path $folder "MANIFEST.json"
[System.IO.File]::WriteAllText($plikManifestu, $manifest, $utf8)
$null = [System.IO.File]::ReadAllText($plikManifestu) | ConvertFrom-Json   # musi się dać przeczytać
$sumaManifestu = Sha256-Pliku $plikManifestu
Write-Host "  Plików: $($wpisy.Count), SHA-256 MANIFEST.json: $sumaManifestu"

if ($BezZipa) {
    Write-Host "[6/6] Archiwum: pominięte (-BezZipa). Paczka: $folder"
    exit 0
}
Write-Host "[6/6] Archiwum..."
if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip -Force }
Compress-Archive -LiteralPath $folder -DestinationPath $zip
$sumaZipa = Sha256-Pliku $zip
# Format jak sha256sum: obok zipa można sprawdzić „sha256sum -c”, a instalator czyta obie linie.
$plikSumy = "$zip.sha256"
[System.IO.File]::WriteAllText($plikSumy, "$sumaZipa  $nazwa.zip`n$sumaManifestu  $nazwa/MANIFEST.json`n", (New-Object System.Text.ASCIIEncoding))
$mb = [math]::Round((Get-Item -LiteralPath $zip).Length / 1MB, 1)
Write-Host "Gotowe: $zip ($mb MB)"
Write-Host "SHA-256 zipa: $sumaZipa  (zapisane w $plikSumy)"
Write-Host "Podaj tę sumę ludziom INNYM kanałem niż sam zip (np. w wiadomości albo na stronie udziału z paczkami) —"
Write-Host "plik .sha256 obok zipa może zostać podmieniony razem z zipem."
