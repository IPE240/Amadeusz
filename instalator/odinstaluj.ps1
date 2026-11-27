# Amadeusz (LokalneAI) — odinstalowanie. Uruchamia się z Ustawienia → Aplikacje → Amadeusz (LokalneAI) albo ręcznie:
#   powershell -NoProfile -ExecutionPolicy Bypass -File "C:\Program Files\Amadeusz\odinstaluj.ps1"
#
#   -BezPytan     bez pytań: dane użytkownika, certyfikat bramy i zmienna OLLAMA_NUM_PARALLEL zostają
#   -UsunDane     usuń też dane użytkownika bez pytania (ustawienia, klucze API, historię, własne umiejętności i notatki)
#   -Folder <dir> folder programu (domyślnie ten, w którym leży ten skrypt, albo z wpisu w Aplikacjach)
#
# 1. Pytania (domyślnie wszystko zostaje). 2. Folder programu: część administratora (czesc_administratora.ps1 przez okienko
# UAC) usuwa tylko pliki ze spisu instalacji (MANIFEST.json) i wpis w Aplikacjach. 3. Na koncie użytkownika: skróty,
# dane (tylko po „t”), certyfikat i zmienna (tylko po „t”). 4. Lista tego, co zostaje (z poleceniami do usunięcia).
# Ollama i modele zostają (mogą ich używać inne programy) — odinstalowuje się je osobno: Ustawienia → Aplikacje → Ollama.
#
# Próby: -BezUAC (część administratora bez okienka, nie w Program Files) i -KorzenUzytkownika <dir> (skróty i dane
# z podfolderów <dir>; certyfikaty, Menedżer poświadczeń, zapora i zmienne tylko odczytywane, nic nie jest z nich usuwane).
param(
    [string]$Folder = "",
    [switch]$BezPytan,
    [switch]$UsunDane,
    [switch]$BezUAC,
    [string]$KorzenUzytkownika = ""
)

$ErrorActionPreference = "Stop"
trap { Write-Host ""; Write-Host $_.Exception.Message -ForegroundColor Red; exit 1 }   # sam opis po polsku, bez śladu PowerShella
$porownanie = [StringComparison]::OrdinalIgnoreCase
$interaktywnie = -not $BezPytan -and -not [Console]::IsInputRedirected
Set-Location $env:TEMP   # nie trzymać folderu programu jako bieżącego (nie dałoby się go usunąć)

function Krok($tekst) { Write-Host ""; Write-Host "== $tekst" -ForegroundColor Cyan }

if ($BezUAC -and -not $KorzenUzytkownika) { throw "Próba -BezUAC wymaga -KorzenUzytkownika <folder>." }
$proba = [bool]$KorzenUzytkownika
if ($proba) {
    $KorzenUzytkownika = [System.IO.Path]::GetFullPath($KorzenUzytkownika).TrimEnd('\')
    $roaming = Join-Path $KorzenUzytkownika "Roaming"
    $lokalne = Join-Path $KorzenUzytkownika "Local"
    $pulpit = Join-Path $KorzenUzytkownika "Pulpit"
} else {
    $roaming = $env:APPDATA
    $lokalne = $env:LOCALAPPDATA
    $pulpit = [Environment]::GetFolderPath("Desktop")
}
$menuStart = Join-Path $roaming "Microsoft\Windows\Start Menu\Programs"
$pasekZadan = Join-Path $roaming "Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar"
$daneRoaming = Join-Path $roaming "LokalneAI"
$daneLokalne = Join-Path $lokalne "LokalneAI"
$kluczAplikacji = "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Amadeusz"

function Wewnatrz([string]$sciezka, [string]$folder) {
    if (-not $sciezka -or -not $folder) { return $false }
    return $sciezka.StartsWith($folder.TrimEnd('\') + '\', $porownanie)
}

function Jest-Dowiazaniem($e) { return ($e.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0 }

# Usuwa plik albo folder; dowiązanie jako dowiązanie (Remove-Item -Recurse w PowerShellu 5.1 potrafi skasować jego cel).
function Usun([string]$sciezka) {
    $e = Get-Item -LiteralPath $sciezka -Force -ErrorAction SilentlyContinue
    if (-not $e) { return }
    if ($e -is [System.IO.DirectoryInfo]) {
        if (-not (Jest-Dowiazaniem $e)) { foreach ($d in $e.EnumerateFileSystemInfos()) { Usun $d.FullName } }
        $e.Attributes = [System.IO.FileAttributes]::Directory
        [System.IO.Directory]::Delete($e.FullName, $false)
    } else {
        $e.Attributes = [System.IO.FileAttributes]::Normal
        [System.IO.File]::Delete($e.FullName)
    }
}

function Pytanie([string]$tekst) {
    if (-not $interaktywnie) { return $false }
    $odpowiedz = (Read-Host "$tekst [t/N]").Trim().ToLowerInvariant()
    return $odpowiedz -in @("t", "tak", "y", "yes")
}

function Opis-Folderu([string]$f) {
    if (-not (Test-Path -LiteralPath $f)) { return $null }
    $pliki = @(Get-ChildItem -LiteralPath $f -Recurse -File -Force -ErrorAction SilentlyContinue)
    $mb = [math]::Round((($pliki | Measure-Object Length -Sum).Sum) / 1MB, 1)
    return "$f ($($pliki.Count) plików, $mb MB)"
}

function Zamknij-ProgramZ([string]$folder) {
    $procesy = @(Get-Process -ErrorAction SilentlyContinue | Where-Object {
            $s = $null
            try { $s = $_.Path } catch { }
            $s -and (Wewnatrz $s $folder)
        })
    foreach ($p in $procesy) {
        Write-Host "Zamykam działający program: $($p.Path)"
        try {
            [void]$p.CloseMainWindow()
            if (-not $p.WaitForExit(5000)) { $p.Kill(); [void]$p.WaitForExit(5000) }
        } catch { Write-Warning "Nie udało się zamknąć PID $($p.Id)." }
    }
}

# Ta sama funkcja jest w instaluj.ps1: część administratora w osobnym procesie (UAC albo próba -BezUAC); skrypt jest
# czytany do pamięci, sprawdzany sumą SHA-256 z MANIFEST.json i wykonywany z pamięci.
function Uruchom-CzescAdministratora([string]$skrypt, [string]$sha, [System.Collections.IDictionary]$argumenty, [string[]]$przelaczniki, [bool]$bezOkienka) {
    $lit = { param($s) "'" + ([string]$s -replace "'", "''") + "'" }
    $folderWyniku = Join-Path $env:TEMP "LokalneAI-instalacja"
    New-Item -ItemType Directory -Force $folderWyniku | Out-Null
    $wynik = Join-Path $folderWyniku ("wynik-" + [guid]::NewGuid().ToString("N") + ".txt")
    $arg = @("-Wynik " + (& $lit $wynik))
    foreach ($k in $argumenty.Keys) { $arg += "-$k " + (& $lit $argumenty[$k]) }
    foreach ($p in $przelaczniki) { $arg += "-$p" }
    $polecenie = "`$ErrorActionPreference='Stop'; `$w=" + (& $lit $wynik) + "; try { `$b=[IO.File]::ReadAllBytes(" + (& $lit $skrypt) + "); " +
        "`$h=([BitConverter]::ToString([Security.Cryptography.SHA256]::Create().ComputeHash(`$b))).Replace('-','').ToLower(); " +
        "if (`$h -ne '" + $sha.ToLowerInvariant() + "') { [IO.File]::AppendAllText(`$w, 'WYNIK: BLAD (kod 3): czesc_administratora.ps1 nie zgadza sie z MANIFEST.json'); exit 3 }; " +
        "`$t=[Text.Encoding]::UTF8.GetString(`$b); if (`$t.Length -gt 0 -and `$t[0] -eq [char]0xFEFF) { `$t=`$t.Substring(1) }; " +
        "& ([scriptblock]::Create(`$t)) " + ($arg -join ' ') + " } catch { [IO.File]::AppendAllText(`$w, 'WYNIK: BLAD (kod 1): ' + `$_); exit 1 }; exit 1"
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = Join-Path $env:SystemRoot "System32\WindowsPowerShell\v1.0\powershell.exe"
    $psi.Arguments = "-NoProfile -NonInteractive -Command `"" + $polecenie + "`""
    if ($bezOkienka) {
        $psi.UseShellExecute = $false
    } else {
        $psi.UseShellExecute = $true
        $psi.Verb = "runas"
        $psi.WindowStyle = [System.Diagnostics.ProcessWindowStyle]::Hidden
    }
    try {
        $proces = [System.Diagnostics.Process]::Start($psi)
    } catch {
        $e = $_.Exception
        while ($e -and -not ($e -is [System.ComponentModel.Win32Exception])) { $e = $e.InnerException }
        if ($e -and $e.NativeErrorCode -eq 1223) { return [pscustomobject]@{ Kod = -1; Anulowano = $true; Dziennik = @() } }
        throw
    }
    $proces.WaitForExit()
    $kod = $proces.ExitCode
    $dziennik = @()
    if (Test-Path -LiteralPath $wynik) {
        $dziennik = @(Get-Content -LiteralPath $wynik -Encoding UTF8)
        Remove-Item -LiteralPath $wynik -Force -ErrorAction SilentlyContinue
    }
    return [pscustomobject]@{ Kod = $kod; Anulowano = $false; Dziennik = $dziennik }
}

# ----- folder programu -----
if (-not $Folder) {
    if (Test-Path -LiteralPath (Join-Path $PSScriptRoot "MANIFEST.json")) { $Folder = $PSScriptRoot }
    else { try { $Folder = (Get-ItemProperty $kluczAplikacji -ErrorAction Stop).InstallLocation } catch { } }
}
if (-not $Folder) { throw "Nie wiem, gdzie jest Amadeusz — podaj folder: -Folder ""C:\Program Files\Amadeusz""." }
$Folder = [System.IO.Path]::GetFullPath($Folder).TrimEnd('\')
$spisPlikow = Join-Path $Folder "MANIFEST.json"
if (-not (Test-Path -LiteralPath $spisPlikow)) {
    throw "W $Folder nie ma MANIFEST.json (spisu plików z instalacji) — to nie jest instalacja Amadeusza z tego instalatora. Nic nie usunąłem."
}
$spis = [System.IO.File]::ReadAllText($spisPlikow) | ConvertFrom-Json
$wpisSkryptu = @($spis.pliki | Where-Object { $_.sciezka -eq "czesc_administratora.ps1" }) | Select-Object -First 1
$skrypt = Join-Path $Folder "czesc_administratora.ps1"
if (-not $wpisSkryptu -or -not (Test-Path -LiteralPath $skrypt)) {
    throw "W $Folder brakuje czesc_administratora.ps1 — instalacja jest uszkodzona. Zainstaluj Amadeusza jeszcze raz (instaluj.bat) i wtedy odinstaluj."
}

Krok "Odinstalowanie Amadeusza ($($spis.wersja)) z $Folder"
if ($proba) { Write-Host "PRÓBA: dane użytkownika w $KorzenUzytkownika" -ForegroundColor Yellow }

# ----- 1. pytania (domyślnie wszystko zostaje) -----
$daneDoUsuniecia = @(@($daneRoaming, $daneLokalne) | Where-Object { Test-Path -LiteralPath $_ })
$kasujDane = $false
if ($daneDoUsuniecia.Count -gt 0) {
    if ($UsunDane) { $kasujDane = $true }
    else {
        Write-Host "Twoje dane Amadeusza (ustawienia, klucze API, historia, własne umiejętności i notatki, źródła wiedzy):"
        $daneDoUsuniecia | ForEach-Object { Write-Host ("  " + (Opis-Folderu $_)) }
        $kasujDane = Pytanie "Usunąć też te dane? Bez nich nie da się wrócić do ustawień i własnych umiejętności"
    }
}

$certyfikaty = @()
try { $certyfikaty = @(Get-ChildItem Cert:\CurrentUser\My -ErrorAction Stop | Where-Object { $_.Subject -like "CN=Amadeusz brama *" }) } catch { }
$usunCertyfikaty = $false
if ($certyfikaty.Count -gt 0 -and -not $proba) {
    Write-Host ""
    Write-Host "Certyfikat bramy (Osobisty magazyn certyfikatów, z kluczem prywatnym — inne komputery mają przypięty jego odcisk):"
    $certyfikaty | ForEach-Object { Write-Host "  $($_.Subject), odcisk $($_.Thumbprint), ważny do $($_.NotAfter.ToString('yyyy-MM-dd'))" }
    $usunCertyfikaty = Pytanie "Usunąć certyfikat bramy?"
}

$rownolegle = [Environment]::GetEnvironmentVariable("OLLAMA_NUM_PARALLEL", "User")
$usunZmienna = $false
if ($rownolegle -and -not $proba) {
    Write-Host ""
    Write-Host "Zmienna użytkownika OLLAMA_NUM_PARALLEL = $rownolegle (gniazda Ollamy ustawione przez Amadeusza; Ollama i inne programy też ją czytają)."
    $usunZmienna = Pytanie "Usunąć zmienną OLLAMA_NUM_PARALLEL?"
}

# ----- 2. folder programu (część administratora) -----
Zamknij-ProgramZ $Folder
Krok "Folder programu"
if (-not $BezUAC) {
    Write-Host "Windows zapyta o zgodę administratora (okienko UAC) — ta część usuwa tylko pliki programu z $Folder."
} else {
    Write-Host "PRÓBA: część administratora bez okienka UAC." -ForegroundColor Yellow
}
$przelaczniki = @()
if ($BezUAC) { $przelaczniki += "BezUAC" }
$wynik = Uruchom-CzescAdministratora $skrypt ([string]$wpisSkryptu.sha256) ([ordered]@{ Tryb = "odinstalowanie"; Folder = $Folder }) $przelaczniki ([bool]$BezUAC)
if ($wynik.Anulowano) {
    Write-Host "Anulowano okienko administratora (UAC). Amadeusz zostaje zainstalowany; nic nie zmieniono." -ForegroundColor Yellow
    exit 1
}
if (-not $BezUAC) { $wynik.Dziennik | Where-Object { $_ -notlike "WYNIK:*" } | ForEach-Object { Write-Host "  $_" } }
if ($wynik.Kod -ne 0) {
    $opis = @($wynik.Dziennik | Where-Object { $_ -like "WYNIK:*" }) | Select-Object -Last 1
    Write-Warning "Folder programu nie został w pełni usunięty — $opis"
}

# ----- 3. konto użytkownika -----
Krok "Skróty i dane użytkownika"
$exe = Join-Path $Folder "LokalneAI.exe"
$powloka = New-Object -ComObject WScript.Shell
$usunieteSkroty = 0
foreach ($miejsce in @($menuStart, $pulpit, $pasekZadan)) {
    if (-not (Test-Path -LiteralPath $miejsce)) { continue }
    $rekurencyjnie = $miejsce -eq $menuStart
    foreach ($l in @(Get-ChildItem -LiteralPath $miejsce -Filter *.lnk -File -Recurse:$rekurencyjnie -ErrorAction SilentlyContinue)) {
        $cel = [string]$powloka.CreateShortcut($l.FullName).TargetPath
        $nasz = ($cel -ieq $exe) -or (Wewnatrz $cel $Folder) -or
            (($l.Name -ieq "Amadeusz.lnk" -or $l.Name -ieq "LokalneAI.lnk") -and $cel -like "*\LokalneAI.exe" -and -not (Test-Path -LiteralPath $cel))
        if ($nasz) { Remove-Item -LiteralPath $l.FullName -Force; $usunieteSkroty++ }
    }
}
Write-Host "Usunięte skróty: $usunieteSkroty."
if (-not $proba) {
    $staryWpis = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\LokalneAI"
    if (Test-Path $staryWpis) { Remove-Item $staryWpis -Recurse -Force }
}

if ($kasujDane) {
    foreach ($f in $daneDoUsuniecia) {
        try { Usun $f; Write-Host "Usunięto: $f" } catch { Write-Warning "Nie usunąłem $f ($($_.Exception.Message)) — zamknij Amadeusza i usuń ręcznie." }
    }
}
if ($usunCertyfikaty) {
    foreach ($c in $certyfikaty) {
        try { Remove-Item -LiteralPath $c.PSPath -DeleteKey; Write-Host "Usunięto certyfikat $($c.Subject) ($($c.Thumbprint))." }
        catch { Write-Warning "Nie usunąłem certyfikatu $($c.Thumbprint): $($_.Exception.Message)" }
    }
}
if ($usunZmienna) {
    [Environment]::SetEnvironmentVariable("OLLAMA_NUM_PARALLEL", $null, "User")
    Write-Host "Usunięto zmienną OLLAMA_NUM_PARALLEL (Ollama przyjmie ją po ponownym uruchomieniu)."
}

# ----- 4. co zostaje -----
Krok "Co zostaje na tym komputerze"
if (-not $kasujDane) {
    foreach ($f in $daneDoUsuniecia) { Write-Host ("Dane: " + (Opis-Folderu $f)) }
    $wlasne = Join-Path $daneLokalne "umiejetnosci"
    if (Test-Path -LiteralPath $wlasne) { Write-Host "  w tym własne umiejętności: $(@(Get-ChildItem -LiteralPath $wlasne -Directory).Count) ($wlasne)" }
}
Write-Host "Rozmowy: Dokumenty\Amadeusz i foldery .amadeusz w folderach grup (to Twoje dokumenty — zostają zawsze)."
if (-not $usunCertyfikaty -and $certyfikaty.Count -gt 0) {
    Write-Host "Certyfikat bramy: $(($certyfikaty | ForEach-Object { $_.Subject + ' ' + $_.Thumbprint }) -join '; ')"
    Write-Host "  usunięcie: certmgr.msc → Osobisty → Certyfikaty → 'Amadeusz brama …' → Usuń"
}
$poswiadczenia = @()
try {
    $poswiadczenia = @(& cmdkey.exe /list 2>$null | ForEach-Object {
            $i = $_.IndexOf("Amadeusz:", $porownanie)
            if ($i -ge 0) { $_.Substring($i).Trim() }
        } | Sort-Object -Unique)
} catch { }
if ($poswiadczenia.Count -gt 0) {
    Write-Host "Menedżer poświadczeń Windows (adresy, loginy i hasła baz, FTP, SMB): $($poswiadczenia -join ', ')"
    Write-Host "  usunięcie: Panel sterowania → Menedżer poświadczeń → Poświadczenia systemu Windows → 'Amadeusz:…' → Usuń"
}
$reguly = @()
try {
    $reguly = @(Get-NetFirewallRule -ErrorAction Stop | Where-Object { $_.DisplayName -like "LokalneAI*" -or $_.DisplayName -like "Amadeusz*" })
} catch { }
if ($reguly.Count -gt 0) {
    # Reguły „LokalneAI - brama …” zakłada program (Ustawienia → Udostępnianie); pozostałe (nazwa programu) tworzy sam Windows
    # po pytaniu zapory — mogą też dotyczyć innej kopii Amadeusza, dlatego tylko wypisujemy.
    $nazwy = @($reguly | ForEach-Object { $_.DisplayName } | Sort-Object -Unique)
    Write-Host "Reguły zapory Windows: $($nazwy -join '; ')"
    Write-Host ("  usunięcie (PowerShell jako administrator): Remove-NetFirewallRule -DisplayName " + (($nazwy | ForEach-Object { "'" + ($_ -replace "'", "''") + "'" }) -join ', '))
}
if (-not $usunZmienna -and $rownolegle) {
    Write-Host "Zmienna użytkownika OLLAMA_NUM_PARALLEL = $rownolegle"
    Write-Host "  usunięcie: [Environment]::SetEnvironmentVariable('OLLAMA_NUM_PARALLEL', `$null, 'User')"
}
Write-Host "Ollama i modele: odinstaluj osobno (Ustawienia → Aplikacje → Ollama), jeśli nie używa ich nic innego."

Krok "Gotowe"
if ($wynik.Kod -eq 0) { Write-Host "Amadeusz odinstalowany." -ForegroundColor Green }
else { Write-Host "Amadeusz odinstalowany częściowo — opis wyżej." -ForegroundColor Yellow; exit 1 }
