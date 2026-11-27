# Amadeusz (LokalneAI) — instalacja. Uruchamiaj przez instaluj.bat, zwykłym dwuklikiem na koncie osoby, która będzie
# używać Amadeusza (bez „Uruchom jako administrator”).
#
#   instaluj.bat                                       model liczy na tym PC: instalator pokazuje listę modeli do pobrania
#                                                      (zalecany według pamięci karty graficznej) i instaluje Ollamę
#   instaluj.bat -SerwerModelu http://serwer-ai:11434  model liczy na serwerze w biurze (bez Ollamy na tym PC)
#   instaluj.bat -Model qwen3.5:4b-q4_K_M              bez pytania: te modele (kilka po przecinku, pierwszy = domyślny)
#   instaluj.bat -BezPytan                             bez pytań: model zalecany, folder C:\Program Files\Amadeusz
#   instaluj.bat -BezOllamy                            bez Ollamy i modeli na tym PC (liczy inny komputer albo chmura)
#   instaluj.bat -Folder "D:\Programy\Amadeusz"        inny folder programu (domyślnie C:\Program Files\Amadeusz)
#   instaluj.bat -PozwolStarsza                        pozwól zainstalować wersję starszą niż zainstalowana
#   instaluj.bat -BezSkrotuNaPulpicie                  tylko skrót w menu Start
#
# Jak przebiega instalacja:
#   1. Sprawdzenie paczki: każdy plik według MANIFEST.json (SHA-256), brak .git*, suma zipa z pliku .sha256 obok zipa.
#   2. Program do folderu programu (domyślnie C:\Program Files\Amadeusz): osobny skrypt czesc_administratora.ps1 przez
#      okienko UAC — zwykły użytkownik prosi administratora o hasło. Ta część tylko kopiuje sprawdzone pliki, usuwa pliki
#      poprzedniej wersji, których nowa nie ma, zapisuje spis plików, pilnuje braku .git* i robi wpis w Aplikacjach.
#      Anulowanie okienka UAC = nic nie zostaje zmienione.
#   3. Reszta na koncie użytkownika: przeniesienie danych ze starej instalacji (%LOCALAPPDATA%\Programs\LokalneAI, wersje
#      do 0.9.0), skróty, Ollama i modele, ustawienia startowe.
#
# Dane użytkownika (zostają przy aktualizacji i odinstalowaniu, chyba że sam zdecydujesz inaczej):
#   %APPDATA%\LokalneAI\                      ustawienia, klucze API, liczniki
#   %APPDATA%\LokalneAI\zrodla\<umiej.>.json  Twoje źródła wiedzy umiejętności z paczki (okno „Źródła wiedzy”)
#   %LOCALAPPDATA%\LokalneAI\wiedza\<umiej.>\ Twoje notatki do umiejętności (pobrana dokumentacja: podfolder zrodla\)
#   %LOCALAPPDATA%\LokalneAI\umiejetnosci\    Twoje własne umiejętności
#
# Próby bez instalowania naprawdę (nie do zwykłej instalacji):
#   -BezUAC                   część administratora bez okienka UAC, w tym samym oknie; odmawia folderu w Program Files
#                             i wymaga -KorzenUzytkownika
#   -KorzenUzytkownika <dir>  zamiast %APPDATA%, %LOCALAPPDATA%, pulpitu i menu Start podfoldery <dir> (Roaming, Local,
#                             Pulpit); bez zmian w rejestrze, certyfikatach i zmiennych środowiskowych
#   -StaryFolder <dir>        stara instalacja do przeniesienia (domyślnie <Local>\Programs\LokalneAI)
param(
    [string]$SerwerModelu = "",
    [string[]]$Model = @(),
    [switch]$BezPytan,
    [switch]$BezSkrotuNaPulpicie,
    [string]$Folder = "",
    [switch]$BezOllamy,
    [switch]$PozwolStarsza,
    [switch]$BezUAC,
    [string]$KorzenUzytkownika = "",
    [string]$StaryFolder = ""
)

$ErrorActionPreference = "Stop"
$zrodlo = $PSScriptRoot
$interaktywnie = -not $BezPytan -and -not [Console]::IsInputRedirected
$utf8 = New-Object System.Text.UTF8Encoding($false)
$porownanie = [StringComparison]::OrdinalIgnoreCase
$zakazaneNazwy = @(".git", ".gitmodules", ".gitattributes", ".gitconfig", ".githooks", ".gitignore")

function Krok($tekst) { Write-Host ""; Write-Host "== $tekst" -ForegroundColor Cyan }

# ----- miejsca użytkownika (w próbie: pod -KorzenUzytkownika) -----

if ($BezUAC -and -not $KorzenUzytkownika) { throw "Próba -BezUAC wymaga -KorzenUzytkownika <folder> (żeby nie ruszać prawdziwych skrótów i danych)." }
if ($StaryFolder -and -not $KorzenUzytkownika) { throw "-StaryFolder działa tylko w próbie z -KorzenUzytkownika." }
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
$stary = if ($StaryFolder) { [System.IO.Path]::GetFullPath($StaryFolder).TrimEnd('\') } else { Join-Path $lokalne "Programs\LokalneAI" }
$programFiles = if ($env:ProgramW6432) { $env:ProgramW6432 } else { $env:ProgramFiles }
$kluczAplikacji = "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Amadeusz"

# ----- pomocnicze -----

function Wewnatrz([string]$sciezka, [string]$folder) {
    if (-not $sciezka -or -not $folder) { return $false }
    return $sciezka.StartsWith($folder.TrimEnd('\') + '\', $porownanie)
}

function Zakazana([string]$nazwa) {
    $n = $nazwa.TrimEnd('.', ' ').ToLowerInvariant()
    return ($zakazaneNazwy -contains $n) -or ($n -match '^git~\d+$')
}

function Jest-Dowiazaniem($e) { return ($e.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0 }

# Pliki i foldery pod $folder bez wchodzenia w dowiązania.
function Elementy([string]$folder) {
    $wynik = New-Object System.Collections.Generic.List[System.IO.FileSystemInfo]
    $stos = New-Object System.Collections.Generic.Stack[System.IO.DirectoryInfo]
    $stos.Push((New-Object System.IO.DirectoryInfo($folder)))
    while ($stos.Count -gt 0) {
        foreach ($e in $stos.Pop().EnumerateFileSystemInfos()) {
            $wynik.Add($e)
            if ($e -is [System.IO.DirectoryInfo] -and -not (Jest-Dowiazaniem $e)) { $stos.Push($e) }
        }
    }
    return , $wynik
}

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

function Sha256-Pliku([string]$p) { return (Get-FileHash -LiteralPath $p -Algorithm SHA256).Hash.ToLowerInvariant() }
function Sha256-Bajtow([byte[]]$b) {
    return ([BitConverter]::ToString([System.Security.Cryptography.SHA256]::Create().ComputeHash($b)) -replace '-', '').ToLowerInvariant()
}
function Tekst-Bez-Bom([byte[]]$b) {
    $t = $utf8.GetString($b)
    if ($t.Length -gt 0 -and $t[0] -eq [char]0xFEFF) { $t = $t.Substring(1) }
    return $t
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

# Postać kanoniczna JSON — ta sama funkcja jest w narzedzia\zbuduj_instalator.ps1 (sumy dawnych wersji zrodla.json).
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
    try {
        $kanon = Kanon-Json ($tekst | ConvertFrom-Json)
        return ([BitConverter]::ToString([System.Security.Cryptography.SHA256]::Create().ComputeHash($utf8.GetBytes($kanon))) -replace '-', '').ToLowerInvariant()
    } catch { return $null }
}

# Ścieżka z MANIFEST.json tylko wewnątrz $baza (bez „..”, dysku, „:”, .git*).
function Sciezka([string]$baza, [string]$wzgledna) {
    if (-not $wzgledna -or $wzgledna.Contains(':') -or $wzgledna.StartsWith('/') -or $wzgledna.StartsWith('\')) { throw "niedozwolona ścieżka w MANIFEST.json: '$wzgledna'" }
    $zle = [System.IO.Path]::GetInvalidFileNameChars()
    foreach ($c in ($wzgledna -split '[\\/]')) {
        if ($c -eq '' -or $c -eq '.' -or $c -eq '..' -or $c.TrimEnd('.', ' ') -ne $c -or $c.IndexOfAny($zle) -ge 0 -or (Zakazana $c)) {
            throw "niedozwolona ścieżka w MANIFEST.json: '$wzgledna'"
        }
    }
    $pelna = [System.IO.Path]::GetFullPath((Join-Path $baza ($wzgledna -replace '/', '\')))
    if (-not (Wewnatrz $pelna $baza)) { throw "ścieżka poza folderem: '$wzgledna'" }
    return $pelna
}

function Wersja-Z([string]$tekst) {
    $v = $null
    if ($tekst -and [version]::TryParse(($tekst.Trim() -replace '[^0-9.].*$', ''), [ref]$v)) { return $v }
    return $null
}

function Wersja-W([string]$folder) {
    $spis = Join-Path $folder "MANIFEST.json"
    if (Test-Path -LiteralPath $spis) {
        try { return [string]((Tekst-Bez-Bom ([System.IO.File]::ReadAllBytes($spis))) | ConvertFrom-Json).wersja } catch { }
    }
    $plik = Join-Path $folder "WERSJA.txt"
    if (Test-Path -LiteralPath $plik) { return [string](Get-Content -LiteralPath $plik -TotalCount 1) }
    return $null
}

# Paczka, której administrator z okienka UAC (inne konto) może nie przeczytać: dysk sieciowy (mapowania są per konto)
# albo OneDrive (pliki „na żądanie” pobiera klient OneDrive użytkownika).
function Wymaga-KopiiLokalnej([string]$p) {
    if ($p.StartsWith('\\')) { return $true }
    foreach ($onedrive in @($env:OneDrive, $env:OneDriveCommercial, $env:OneDriveConsumer) | Where-Object { $_ }) {
        if (Wewnatrz $p $onedrive) { return $true }
    }
    try { return (New-Object System.IO.DriveInfo($p.Substring(0, 1))).DriveType -eq [System.IO.DriveType]::Network } catch { return $false }
}

# Opis problemu z folderem programu albo $null. Te same zasady (bez starego miejsca) sprawdza czesc_administratora.ps1.
function Sprawdz-Folder([string]$sciezka) {
    if (-not $sciezka -or $sciezka -notmatch '^[A-Za-z]:\\') { return "Folder programu musi być pełną ścieżką na dysku tego komputera, np. C:\Program Files\Amadeusz (podano: '$sciezka')." }
    try { $pelna = [System.IO.Path]::GetFullPath($sciezka).TrimEnd('\') } catch { return "Zła ścieżka: '$sciezka'." }
    if ($pelna.Length -le 3) { return "Nie instaluję w katalogu głównym dysku ($pelna)." }
    if ((New-Object System.IO.DriveInfo($pelna.Substring(0, 1))).DriveType -ne [System.IO.DriveType]::Fixed) {
        return "Folder programu musi być na dysku tego komputera (nie sieciowym ani wymiennym): $pelna."
    }
    $uzytkownicy = if ($env:PUBLIC) { Split-Path $env:PUBLIC -Parent } else { $null }
    foreach ($s in @($env:SystemRoot, $env:ProgramFiles, ${env:ProgramFiles(x86)}, $env:ProgramW6432, $env:ProgramData, $uzytkownicy, $env:USERPROFILE) | Where-Object { $_ }) {
        if ($pelna -ieq $s.TrimEnd('\')) { return "To folder systemu ($pelna) — wybierz jego podfolder, np. $($s.TrimEnd('\'))\Amadeusz." }
    }
    if (Wewnatrz $pelna $env:SystemRoot) { return "Nie instaluję w folderze Windows ($pelna)." }
    $staraLokalizacja = Join-Path $env:LOCALAPPDATA "Programs\LokalneAI"
    if ($pelna -ieq $staraLokalizacja -or (Wewnatrz $pelna $staraLokalizacja) -or $pelna -ieq $stary -or (Wewnatrz $pelna $stary)) {
        return "To miejsce starej instalacji ($pelna) — nowa wersja instaluje się gdzie indziej (domyślnie $programFiles\Amadeusz), a stara zostanie usunięta."
    }
    if ($pelna -ieq $zrodlo -or (Wewnatrz $pelna $zrodlo) -or (Wewnatrz $zrodlo $pelna)) { return "Folder programu nie może leżeć w folderze paczki ani go zawierać ($pelna)." }
    if ($BezUAC) {
        foreach ($pf in @($env:ProgramFiles, ${env:ProgramFiles(x86)}, $env:ProgramW6432) | Where-Object { $_ }) {
            if ($pelna -ieq $pf.TrimEnd('\') -or (Wewnatrz $pelna $pf)) { return "Próba bez UAC (-BezUAC) nie instaluje w Program Files ($pelna)." }
        }
    }
    if ((Test-Path -LiteralPath $pelna) -and @(Get-ChildItem -LiteralPath $pelna -Force | Where-Object { $_.Name -ne "_nowa_wersja" }).Count -gt 0 -and
        -not ((Test-Path -LiteralPath (Join-Path $pelna "MANIFEST.json")) -or (Test-Path -LiteralPath (Join-Path $pelna "LokalneAI.exe")))) {
        return "Folder $pelna nie jest pusty i nie ma w nim Amadeusza — wybierz pusty folder albo $programFiles\Amadeusz."
    }
    return $null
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
        } catch { Write-Warning "Nie udało się zamknąć $($p.Path) (PID $($p.Id))." }
    }
}

# Część administratora (czesc_administratora.ps1) w osobnym procesie PowerShella: przez okienko UAC albo — w próbie
# -BezUAC — bez niego, w tym samym oknie. Polecenie startowe czyta skrypt do pamięci, sprawdza jego SHA-256 z MANIFEST.json
# i wykonuje tę samą, sprawdzoną treść: nie trzeba -ExecutionPolicy Bypass ani -File na pliku z folderu, w którym zwykły
# użytkownik może pisać (podmiana po sprawdzeniu nic nie da). Zwraca kod wyjścia i dziennik (plik wyniku w %TEMP%
# użytkownika — administrator wpisany w okienku UAC też może w nim pisać).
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
        # To samo co Start-Process powershell -Verb RunAs -Wait, ale z pewnym rozpoznaniem anulowania (błąd 1223) i kodem wyjścia.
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

# Sprawdza każdy plik paczki według MANIFEST.json; zwraca spis i SHA-256 samego MANIFEST.json.
function Sprawdz-Paczke([string]$folder) {
    $plikSpisu = Join-Path $folder "MANIFEST.json"
    if (-not (Test-Path -LiteralPath $plikSpisu)) {
        throw "W paczce ($folder) nie ma MANIFEST.json — jest niekompletna albo zbudowana starym skryptem. Pobierz paczkę jeszcze raz."
    }
    $bajty = [System.IO.File]::ReadAllBytes($plikSpisu)
    $sha = Sha256-Bajtow $bajty
    $spis = (Tekst-Bez-Bom $bajty) | ConvertFrom-Json
    if ([int]$spis.format -ne 1) { throw "Nieznany format MANIFEST.json ($($spis.format)) — użyj instaluj.bat z tej samej paczki." }

    $elementy = Elementy $folder
    $zle = @($elementy | Where-Object { (Zakazana $_.Name) -or (Jest-Dowiazaniem $_) })
    if ($zle.Count -gt 0) {
        $zle | Select-Object -First 10 | ForEach-Object { Write-Host "  $($_.FullName)" -ForegroundColor Red }
        throw "W paczce są elementy, których nie może w niej być (.git*, dowiązania). Nie instaluję — pobierz paczkę jeszcze raz z pewnego źródła."
    }
    $wpisy = @($spis.pliki)
    Write-Host "Sprawdzam $($wpisy.Count) plików paczki (SHA-256 według MANIFEST.json)…"
    $znane = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    $niezgodne = @()
    foreach ($p in $wpisy) {
        $pelna = Sciezka $folder ([string]$p.plik)
        [void]$znane.Add($pelna)
        $plik = Get-Item -LiteralPath $pelna -Force -ErrorAction SilentlyContinue
        if (-not $plik -or $plik -isnot [System.IO.FileInfo]) { $niezgodne += "$($p.plik) (brak)"; continue }
        if ($plik.Length -ne [long]$p.rozmiar -or (Sha256-Pliku $pelna) -ne ([string]$p.sha256).ToLowerInvariant()) { $niezgodne += [string]$p.plik }
    }
    if ($niezgodne.Count -gt 0) {
        $niezgodne | Select-Object -First 10 | ForEach-Object { Write-Host "  niezgodny: $_" -ForegroundColor Red }
        throw "$($niezgodne.Count) plików paczki nie zgadza się z MANIFEST.json (uszkodzone albo podmienione). Nic nie zainstalowałem — pobierz paczkę jeszcze raz."
    }
    $obce = @($elementy | Where-Object {
            $_ -is [System.IO.FileInfo] -and -not $znane.Contains($_.FullName) -and
            ($_.FullName.Substring($folder.Length + 1) -match '^(program|profile|docs)\\')
        })
    if ($obce.Count -gt 0) {
        Write-Warning "W paczce są pliki spoza MANIFEST.json ($($obce.Count)) — nie zostaną zainstalowane, np. $($obce[0].FullName)"
    }
    Write-Host "Paczka zgodna z MANIFEST.json: $($wpisy.Count) plików, wersja $($spis.wersja)." -ForegroundColor Green
    return [pscustomobject]@{ Spis = $spis; Sha = $sha }
}

# Suma zipa i plik .sha256 obok niego (zbuduj_instalator.ps1 zapisuje: suma zipa, suma MANIFEST.json).
function Pokaz-SumePaczki([string]$folderPaczki, [string]$wersja, [string]$shaSpisu) {
    $nazwa = "Amadeusz-$wersja"
    $miejsca = @((Split-Path $folderPaczki -Parent), $folderPaczki)
    $plikSumy = $miejsca | ForEach-Object { Join-Path $_ "$nazwa.zip.sha256" } | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
    $zip = $miejsca | ForEach-Object { Join-Path $_ "$nazwa.zip" } | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
    $sumy = @{}
    if ($plikSumy) {
        foreach ($linia in (Get-Content -LiteralPath $plikSumy)) {
            if ($linia -match '^\s*([0-9a-fA-F]{64})\s+\*?(.+?)\s*$') { $sumy[$Matches[2]] = $Matches[1].ToLowerInvariant() }
        }
    }
    if ($zip) {
        $sumaZipa = Sha256-Pliku $zip
        Write-Host "SHA-256 zipa: $sumaZipa"
        Write-Host "  ($zip)"
        if ($sumy["$nazwa.zip"]) {
            if ($sumy["$nazwa.zip"] -ne $sumaZipa) { throw "Zip nie zgadza się z sumą w $plikSumy — paczka uszkodzona albo podmieniona. Nie instaluję." }
            Write-Host "  zgodna z $plikSumy" -ForegroundColor Green
        }
    }
    if ($sumy["$nazwa/MANIFEST.json"]) {
        if ($sumy["$nazwa/MANIFEST.json"] -ne $shaSpisu) { throw "Rozpakowana paczka nie zgadza się z $plikSumy (MANIFEST.json) — nie instaluję." }
        Write-Host "SHA-256 MANIFEST.json: $shaSpisu (zgodna z $plikSumy)" -ForegroundColor Green
    } else {
        Write-Host "SHA-256 MANIFEST.json: $shaSpisu"
    }
    if (-not $plikSumy) { Write-Host "Obok zipa nie ma pliku $nazwa.zip.sha256." }
    Write-Host "Porównaj sumę zipa z sumą od osoby, która wydała paczkę — podaną INNYM kanałem niż sam zip (wiadomość, strona"
    Write-Host "udziału z paczkami). Plik .sha256 obok zipa mógł zostać podmieniony razem z zipem. Inna suma: przerwij (Ctrl+C) i zgłoś."
}

# Kopiuje plik bez nadpisywania: gdy w miejscu docelowym jest inny plik o tej nazwie, dokłada „ (stara instalacja)”.
function Kopiuj-BezNadpisywania([string]$z, [string]$do, $raport) {
    New-Item -ItemType Directory -Force (Split-Path $do -Parent) | Out-Null
    if (Test-Path -LiteralPath $do) {
        if ((Sha256-Pliku $do) -eq (Sha256-Pliku $z)) { return $do }
        $katalog = Split-Path $do -Parent
        $baza = [System.IO.Path]::GetFileNameWithoutExtension($do)
        $rozszerzenie = [System.IO.Path]::GetExtension($do)
        $n = 1
        do {
            $przyrostek = if ($n -eq 1) { " (stara instalacja)" } else { " (stara instalacja $n)" }
            $nowy = Join-Path $katalog ($baza + $przyrostek + $rozszerzenie)
            $n++
        } while (Test-Path -LiteralPath $nowy)
        Copy-Item -LiteralPath $z -Destination $nowy
        $raport.Konflikty.Add("$do już był — zapisane jako $(Split-Path $nowy -Leaf)")
        return $nowy
    }
    Copy-Item -LiteralPath $z -Destination $do
    return $do
}

# Przenosi dane użytkownika ze starej instalacji (%LOCALAPPDATA%\Programs\LokalneAI, wersje do 0.9.0) i ją usuwa.
function Przenies-StaraInstalacje($spis) {
    if (-not (Test-Path -LiteralPath $stary)) { return }
    if (-not (Test-Path -LiteralPath (Join-Path $stary "LokalneAI.exe"))) {
        Write-Warning "W $stary nie ma LokalneAI.exe — to nie wygląda na starą instalację Amadeusza, nie ruszam tego folderu."
        return
    }
    Krok "Stara instalacja ($stary) — przenoszę Twoje dane"
    $r = [pscustomobject]@{
        Umiejetnosci = New-Object System.Collections.Generic.List[string]
        Zrodla       = New-Object System.Collections.Generic.List[string]
        Notatki      = New-Object System.Collections.Generic.List[string]
        Kopie        = New-Object System.Collections.Generic.List[string]
        Wycofane     = New-Object System.Collections.Generic.List[string]
        Konflikty    = New-Object System.Collections.Generic.List[string]
        Bledy        = New-Object System.Collections.Generic.List[string]
    }
    $plikiPaczki = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    $umiejetnosciPaczki = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    foreach ($p in @($spis.pliki)) {
        $c = [string]$p.cel
        if ($c -and $c.StartsWith("profile/", $porownanie)) {
            [void]$plikiPaczki.Add($c.Substring(8))
            [void]$umiejetnosciPaczki.Add(($c.Substring(8) -split '/')[0])
        }
    }
    # Historia z gita (zbuduj_instalator.ps1): pliki i wersje zrodla.json, które kiedykolwiek były w paczce — to nie są
    # dane użytkownika, tylko stare albo wycofane pliki programu.
    $historiaPlikow = $null; $historiaUmiejetnosci = $null; $historiaZrodel = @{}
    if ($spis.historia) {
        $historiaPlikow = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
        $historiaUmiejetnosci = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
        foreach ($h in @($spis.historia.profile)) { [void]$historiaPlikow.Add([string]$h) }
        foreach ($h in @($spis.historia.umiejetnosci)) { [void]$historiaUmiejetnosci.Add([string]$h) }
        if ($spis.historia.zrodla) { foreach ($w in $spis.historia.zrodla.PSObject.Properties) { $historiaZrodel[$w.Name] = @($w.Value) } }
    } else {
        Write-Host "MANIFEST.json bez historii — pliki spoza paczki traktuję jako Twoje (nie odróżnię wycofanych z paczki)."
    }
    $umiejetnosciUzytkownika = Join-Path $daneLokalne "umiejetnosci"
    $wiedzaUzytkownika = Join-Path $daneLokalne "wiedza"
    $zrodlaUzytkownika = Join-Path $daneRoaming "zrodla"
    $kopiaZapasowa = Join-Path $daneLokalne "stara_instalacja\profile"

    $profilStary = Join-Path $stary "profile"
    $foldery = if (Test-Path -LiteralPath $profilStary) { @(Get-ChildItem -LiteralPath $profilStary -Directory -Force) } else { @() }
    foreach ($u in $foldery) {
        $nazwa = $u.Name
        if (Jest-Dowiazaniem $u) { $r.Bledy.Add("profile\$nazwa jest dowiązaniem — pominięte"); continue }
        $pliki = @((Elementy $u.FullName) | Where-Object { $_ -is [System.IO.FileInfo] -and -not (Jest-Dowiazaniem $_) })
        try {
            if (-not $umiejetnosciPaczki.Contains($nazwa)) {
                if ($historiaUmiejetnosci -and $historiaUmiejetnosci.Contains($nazwa)) {
                    $r.Wycofane.Add("umiejętność $nazwa (wycofana z paczki)")
                    continue
                }
                # Własna umiejętność użytkownika: cała, bez pobranej dokumentacji (wiedza\zrodla pobierze się znowu).
                $cel = Join-Path $umiejetnosciUzytkownika $nazwa
                foreach ($f in $pliki) {
                    $wzgledna = $f.FullName.Substring($u.FullName.Length + 1)
                    if ($wzgledna -like "wiedza\zrodla\*") { continue }
                    [void](Kopiuj-BezNadpisywania $f.FullName (Join-Path $cel $wzgledna) $r)
                }
                $r.Umiejetnosci.Add("$nazwa → $cel")
                continue
            }
            foreach ($f in $pliki) {
                $wzgledna = $f.FullName.Substring($u.FullName.Length + 1)
                $wPaczce = $nazwa + "/" + ($wzgledna -replace '\\', '/')
                if ($wzgledna -like "wiedza\zrodla\*") { continue }
                if ($wzgledna -ieq "zrodla.json") {
                    $suma = Kanon-ZrodlaJson ([System.IO.File]::ReadAllText($f.FullName))
                    $nowy = Join-Path $Folder "profile\$nazwa\zrodla.json"
                    $sumaPaczki = if (Test-Path -LiteralPath $nowy) { Kanon-ZrodlaJson ([System.IO.File]::ReadAllText($nowy)) } else { $null }
                    if ($suma -and $suma -eq $sumaPaczki) { continue }                          # taki sam jak w nowej paczce
                    if ($suma -and @($historiaZrodel[$nazwa]) -contains $suma) { continue }     # dawna wersja z paczki, nie zmiana użytkownika
                    $cel = Kopiuj-BezNadpisywania $f.FullName (Join-Path $zrodlaUzytkownika "$nazwa.json") $r
                    $r.Zrodla.Add("$nazwa → $cel" + $(if (-not $suma) { " (nie da się go odczytać jako JSON — sprawdź)" } else { "" }))
                    continue
                }
                if ($plikiPaczki.Contains($wPaczce)) { continue }                                 # nowa wersja jest w folderze programu
                if ($historiaPlikow -and $historiaPlikow.Contains($wPaczce)) { $r.Wycofane.Add("profile/$wPaczce"); continue }
                if ($wzgledna -like "wiedza\*") {
                    $cel = Kopiuj-BezNadpisywania $f.FullName (Join-Path (Join-Path $wiedzaUzytkownika $nazwa) $wzgledna.Substring(7)) $r
                    $r.Notatki.Add($cel)
                } else {
                    # Inne pliki dopisane do umiejętności z paczki: nie działają już jako jej część, ale ich nie gubimy.
                    $cel = Kopiuj-BezNadpisywania $f.FullName (Join-Path (Join-Path $kopiaZapasowa $nazwa) $wzgledna) $r
                    $r.Kopie.Add($cel)
                }
            }
        } catch {
            $r.Bledy.Add("profile\${nazwa}: $($_.Exception.Message)")
        }
    }

    Write-Host "Własne umiejętności: $($r.Umiejetnosci.Count)"
    $r.Umiejetnosci | ForEach-Object { Write-Host "  $_" }
    Write-Host "Twoje źródła wiedzy (zrodla.json inne niż w paczce): $($r.Zrodla.Count)"
    $r.Zrodla | ForEach-Object { Write-Host "  $_" }
    Write-Host "Twoje notatki w wiedza\ umiejętności z paczki: $($r.Notatki.Count)"
    $r.Notatki | Select-Object -First 20 | ForEach-Object { Write-Host "  $_" }
    if ($r.Kopie.Count -gt 0) {
        Write-Host "Inne Twoje pliki w folderach umiejętności z paczki (kopia, nie są już używane): $($r.Kopie.Count)"
        $r.Kopie | Select-Object -First 20 | ForEach-Object { Write-Host "  $_" }
    }
    if ($r.Wycofane.Count -gt 0) {
        Write-Host "Pliki wycofane z paczki (nie przenoszę): $($r.Wycofane.Count)"
        $r.Wycofane | Select-Object -First 10 | ForEach-Object { Write-Host "  $_" }
    }
    if ($r.Konflikty.Count -gt 0) {
        Write-Host "Nie nadpisałem istniejących plików:" -ForegroundColor Yellow
        $r.Konflikty | ForEach-Object { Write-Host "  $_" -ForegroundColor Yellow }
    }
    if ($r.Bledy.Count -gt 0) {
        $r.Bledy | ForEach-Object { Write-Warning $_ }
        Write-Warning "Nie wszystko udało się przenieść — stara instalacja zostaje w $stary (usuń ją ręcznie, gdy sprawdzisz)."
        return
    }

    # Stary program: zamknąć, usunąć folder i wpis „LokalneAI” w Aplikacjach (skróty przestawia krok „Skróty”).
    Zamknij-ProgramZ $stary
    try {
        Usun $stary
        Write-Host "Usunięto starą instalację: $stary" -ForegroundColor Green
    } catch {
        Write-Warning "Nie udało się usunąć $stary ($($_.Exception.Message)). Zamknij Amadeusza i usuń ten folder ręcznie."
    }
}

# Pamięć karty graficznej w GB (największa karta). Win32_VideoController.AdapterRAM kończy się na 4 GB,
# więc czytamy wpis sterownika w rejestrze (HardwareInformation.qwMemorySize), a WMI tylko w zapasie.
function Pamiec-Karty {
    $najwiecej = 0.0
    $klasa = "HKLM:\SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"
    Get-ChildItem $klasa -ErrorAction SilentlyContinue | Where-Object { $_.PSChildName -match '^\d{4}$' } | ForEach-Object {
        try {
            $wpis = Get-ItemProperty $_.PSPath -ErrorAction Stop
            $bajty = 0.0
            $qw = $wpis."HardwareInformation.qwMemorySize"
            $dw = $wpis."HardwareInformation.MemorySize"
            if ($qw) { $bajty = [double]$qw }
            elseif ($dw -is [byte[]] -and $dw.Length -ge 4) { $bajty = [double][BitConverter]::ToUInt32($dw, 0) }
            elseif ($dw) { $bajty = [double]$dw }
            if ($bajty / 1GB -gt $najwiecej) { $najwiecej = $bajty / 1GB }
        } catch { }
    }
    if ($najwiecej -le 0) {
        try {
            Get-CimInstance Win32_VideoController -ErrorAction Stop | ForEach-Object {
                if ($_.AdapterRAM / 1GB -gt $najwiecej) { $najwiecej = $_.AdapterRAM / 1GB }
            }
        } catch { }
    }
    return [math]::Round($najwiecej, 1)
}

# Modele już pobrane w Ollamie na tym PC (pusta lista, gdy Ollama nie działa).
function Pobrane-Modele {
    try { return @((Invoke-RestMethod "http://127.0.0.1:11434/api/tags" -TimeoutSec 3).models.name) } catch { return @() }
}

# Modele do wyboru przy instalacji (rozmiary z ollama.com, listopad 2026). Karta = ile GB pamięci karty graficznej
# potrzeba, żeby model liczył się w całości na karcie (z kontekstem); mniej = liczy częściowo procesor, kilka razy wolniej.
$katalog = @(
    [pscustomobject]@{ Nazwa = "SpeakLeash/bielik-11b-v3.0-instruct:Q4_K_M"; Krotko = "Bielik 11B v3"; GB = 6.7; Karta = 8
        Opis = "polski, najlepszy z Bielików; domyślny w biurze" }
    [pscustomobject]@{ Nazwa = "qwen3.5:9b-q4_K_M"; Krotko = "Qwen3.5 9B"; GB = 6.6; Karta = 8
        Opis = "najcelniejszy w Code (SQL, polecenia), najlepszy w tłumaczeniu; wolniejszy" }
    [pscustomobject]@{ Nazwa = "SpeakLeash/bielik-minitron-7B-v3.0-instruct:Q4_K_M"; Krotko = "Bielik-Minitron 7B v3"; GB = 4.5; Karta = 6
        Opis = "polski, 2-3 razy szybszy od 11B, słabszy w SQL" }
    [pscustomobject]@{ Nazwa = "qwen3.5:4b-q4_K_M"; Krotko = "Qwen3.5 4B"; GB = 3.3; Karta = 4
        Opis = "słabszy komputer (karta 4 GB); Code tylko w prostych sprawach" }
    [pscustomobject]@{ Nazwa = "qwen3.5:2b-q4_K_M"; Krotko = "Qwen3.5 2B"; GB = 1.9; Karta = 3
        Opis = "bardzo słaby komputer albo bez karty; proste pytania w Czacie" }
    [pscustomobject]@{ Nazwa = "SpeakLeash/bielik-1.5b-v3.0-instruct:Q8_0"; Krotko = "Bielik 1.5B v3"; GB = 1.7; Karta = 3
        Opis = "polski, bardzo mały; tylko Czat (bez narzędzi w Code)" }
)

function Rozmiar-GB($nazwa) {
    $znany = $katalog | Where-Object { $_.Nazwa -eq $nazwa } | Select-Object -First 1
    if ($znany) { return $znany.GB } else { return 7.0 }   # nieznany model: zakładamy tyle, ile duży
}

# =====================================================================================================================

$tymczasowe = @()
try {
    $ja = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
    if (-not $proba -and $ja.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        Write-Warning ("Instalator działa z prawami administratora jako $env:USERNAME. Skróty, Ollama, modele i ustawienia trafią na to konto. " +
            "Jeśli Amadeusz jest dla innej osoby, zamknij to okno i uruchom instaluj.bat zwykłym dwuklikiem na jej koncie.")
    }
    if ($proba) { Write-Host "PRÓBA: dane użytkownika w $KorzenUzytkownika, stara instalacja: $stary" -ForegroundColor Yellow }

    # 1. Paczka: zbudowana (program\ obok tego skryptu) albo klon repozytorium (instalator\ w repo — budujemy paczkę).
    $folderPaczki = $zrodlo
    if (-not (Test-Path -LiteralPath (Join-Path $zrodlo "program"))) {
        $repo = Split-Path $zrodlo -Parent
        $budowa = Join-Path $repo "narzedzia\zbuduj_instalator.ps1"
        if (-not (Test-Path -LiteralPath (Join-Path $repo "LokalneAI.App\LokalneAI.App.csproj")) -or -not (Test-Path -LiteralPath $budowa)) {
            throw "Brak folderu 'program' obok instalatora ($zrodlo). Rozpakuj całą paczkę Amadeusz-<wersja>.zip i uruchom instaluj.bat z niej."
        }
        Krok "Instalacja z repozytorium ($repo) — buduję paczkę"
        if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
            throw "Do instalacji z repozytorium potrzebny jest .NET SDK 10 (https://dot.net). Bez niego użyj gotowej paczki Amadeusz-<wersja>.zip."
        }
        $zrodlo = Join-Path $env:TEMP "LokalneAI-instalacja\paczka-z-repozytorium"
        # Bypass: nasz skrypt z tego samego repozytorium (domyślna zasada Windows nie uruchomi żadnego .ps1).
        & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $budowa -BezTestow -BezZipa -Cel $zrodlo
        if ($LASTEXITCODE -ne 0) { throw "Budowanie paczki nie powiodło się (opis wyżej)." }
        $tymczasowe += $zrodlo
    } elseif (Wymaga-KopiiLokalnej $zrodlo) {
        # Administrator z okienka UAC nie widzi dysków sieciowych ani OneDrive użytkownika — paczka idzie najpierw do %TEMP%.
        Krok "Paczka na dysku sieciowym albo w OneDrive — kopiuję ją na ten komputer"
        $lokalna = Join-Path $env:TEMP ("LokalneAI-instalacja\paczka-" + [guid]::NewGuid().ToString("N").Substring(0, 8))
        Copy-Item -LiteralPath $zrodlo -Destination $lokalna -Recurse
        $zrodlo = $lokalna
        $tymczasowe += $lokalna
    }

    Krok "Sprawdzam paczkę"
    $paczka = Sprawdz-Paczke $zrodlo
    $spis = $paczka.Spis
    $wersja = [string]$spis.wersja
    if ($folderPaczki -eq $PSScriptRoot -and (Test-Path -LiteralPath (Join-Path $PSScriptRoot "program"))) { Pokaz-SumePaczki $folderPaczki $wersja $paczka.Sha }
    if ($spis.proba -or (Test-Path -LiteralPath (Join-Path $zrodlo "PROBA.txt"))) {
        if (-not $BezUAC) { throw "To paczka próbna (zbudowana z -BezPublikacji, bez programu) — nie instaluję jej naprawdę." }
        Write-Host "Paczka próbna (bez programu) — dozwolona tylko w próbie -BezUAC." -ForegroundColor Yellow
    }

    # 2. Folder programu: podany, dotychczasowy (wpis w Aplikacjach) albo propozycja C:\Program Files\Amadeusz.
    $domyslny = Join-Path $programFiles "Amadeusz"
    $dotychczasowy = $null
    try { $dotychczasowy = (Get-ItemProperty $kluczAplikacji -ErrorAction Stop).InstallLocation } catch { }
    if ($Folder) {
        $problem = Sprawdz-Folder $Folder
        if ($problem) { throw $problem }
    } elseif ($dotychczasowy -and (Test-Path -LiteralPath (Join-Path $dotychczasowy "LokalneAI.exe")) -and -not $proba) {
        $Folder = $dotychczasowy
        Write-Host "Amadeusz jest zainstalowany w $Folder — aktualizuję w tym samym folderze."
    } elseif ($proba) {
        throw "Próba wymaga -Folder <folder tymczasowy>."
    } elseif ($interaktywnie) {
        Krok "Gdzie zainstalować program?"
        while ($true) {
            $odpowiedz = (Read-Host "Folder programu (Enter = $domyslny)").Trim().Trim('"')
            if (-not $odpowiedz) { $odpowiedz = $domyslny }
            $problem = Sprawdz-Folder $odpowiedz
            if (-not $problem) { $Folder = $odpowiedz; break }
            Write-Host $problem -ForegroundColor Yellow
        }
    } else {
        $Folder = $domyslny
    }
    $Folder = [System.IO.Path]::GetFullPath($Folder).TrimEnd('\')
    $problem = Sprawdz-Folder $Folder
    if ($problem) { throw $problem }

    # Bez cofania wersji (poprawki bezpieczeństwa), chyba że -PozwolStarsza.
    $vNowa = Wersja-Z $wersja
    foreach ($miejsce in @($Folder, $stary)) {
        $jest = if (Test-Path -LiteralPath $miejsce) { Wersja-W $miejsce } else { $null }
        $vJest = Wersja-Z $jest
        if ($vNowa -and $vJest -and $vNowa -lt $vJest -and -not $PozwolStarsza) {
            throw "W $miejsce jest Amadeusz $jest, a paczka ma starszą wersję $wersja. Żeby mimo to ją zainstalować: instaluj.bat -PozwolStarsza"
        }
    }

    # Miejsce na program: rozmiar paczki + 200 MB zapasu (pliki trafiają najpierw do folderu tymczasowego obok).
    $bajtyProgramu = [long](@($spis.pliki | Where-Object { $_.cel } | ForEach-Object { [long]$_.rozmiar }) | Measure-Object -Sum).Sum
    $dyskProgramu = New-Object System.IO.DriveInfo($Folder.Substring(0, 1))
    if ($dyskProgramu.AvailableFreeSpace -lt $bajtyProgramu + 200MB) {
        throw ("Za mało miejsca na dysku {0} ({1:N1} GB wolne, program potrzebuje ok. {2:N1} GB). Zwolnij miejsce i uruchom instalację jeszcze raz." -f
            $dyskProgramu.Name, ($dyskProgramu.AvailableFreeSpace / 1GB), (($bajtyProgramu + 200MB) / 1GB))
    }

    # 3. Modele: z parametru -Model, bez pytania (zalecany) albo z wyboru w oknie instalatora.
    #    Pierwszy model na liście zostaje modelem domyślnym programu.
    $wybraneModele = @($Model | ForEach-Object { $_ -split '[,;\s]+' } | Where-Object { $_ })
    $modeleZWyboru = $wybraneModele.Count -gt 0
    if (-not $BezOllamy -and -not $SerwerModelu -and $wybraneModele.Count -eq 0) {
        $karta = Pamiec-Karty
        $ramGB = 0
        try { $ramGB = [math]::Round((Get-CimInstance Win32_ComputerSystem -ErrorAction Stop).TotalPhysicalMemory / 1GB) } catch { }
        $zalecany = $katalog | Where-Object { $_.Karta -le [math]::Max($karta + 0.3, 3) } | Select-Object -First 1
        if (-not $zalecany) { $zalecany = $katalog[-2] }
        $pobrane = Pobrane-Modele

        if (-not $interaktywnie) {
            $wybraneModele = @($zalecany.Nazwa)
        } else {
            Krok "Które modele językowe pobrać na ten komputer?"
            $opisKarty = if ($karta -gt 0) { "$karta GB" } else { "nie rozpoznano" }
            Write-Host "Karta graficzna: $opisKarty pamięci; pamięć RAM: $ramGB GB."
            Write-Host ""
            for ($i = 0; $i -lt $katalog.Count; $i++) {
                $m = $katalog[$i]
                $znak = if ($m -eq $zalecany) { "*" } else { " " }
                $stan = if ($pobrane -contains $m.Nazwa) { "  (już pobrany)" } else { "" }
                $kolor = if ($m.Karta -gt [math]::Max($karta + 0.3, 3)) { "DarkGray" } else { "Gray" }
                Write-Host ("{0}[{1}] {2,-22} {3,4:N1} GB  {4}{5}" -f $znak, ($i + 1), $m.Krotko, $m.GB, $m.Opis, $stan) -ForegroundColor $kolor
            }
            Write-Host ""
            Write-Host "* = zalecany dla tego komputera; szare = za duże dla tej karty (policzy, ale kilka razy wolniej)."
            Write-Host "Wpisz numery po przecinku (np. 4,6) — pierwszy będzie domyślnym modelem programu."
            Write-Host "Można też wpisać pełną nazwę innego modelu z ollama.com."
            $cosPobrane = @($pobrane).Count -gt 0
            if ($cosPobrane) {
                Write-Host "Enter = nic nowego nie pobieraj (na tym komputerze są już modele); 0 = to samo."
            } else {
                Write-Host "Enter = zalecany ($([array]::IndexOf($katalog, $zalecany) + 1). $($zalecany.Krotko)); 0 = bez modelu (wybierzesz później albo użyjesz chmury)."
            }
            while ($true) {
                $odpowiedz = (Read-Host "Modele").Trim()
                if ($odpowiedz -eq "") {
                    $wybraneModele = if ($cosPobrane) { @() } else { @($zalecany.Nazwa) }
                    break
                }
                if ($odpowiedz -eq "0") { $wybraneModele = @(); break }
                $lista = @(); $blad = $null
                foreach ($czesc in ($odpowiedz -split '[,;\s]+' | Where-Object { $_ })) {
                    if ($czesc -match '^\d+$') {
                        $nr = [int]$czesc
                        if ($nr -lt 1 -or $nr -gt $katalog.Count) { $blad = "Nie ma pozycji $nr (są 1–$($katalog.Count))."; break }
                        $lista += $katalog[$nr - 1].Nazwa
                    } elseif ($czesc -match '^[\w./:-]+$') {
                        $lista += $czesc
                    } else { $blad = "Nie rozumiem: $czesc (to nie numer ani nazwa modelu)."; break }
                }
                if ($blad) { Write-Host $blad -ForegroundColor Yellow; continue }
                $wybraneModele = @($lista | Select-Object -Unique)
                break
            }
            $modeleZWyboru = $wybraneModele.Count -gt 0
            foreach ($nazwa in $wybraneModele) {
                $m = $katalog | Where-Object { $_.Nazwa -eq $nazwa } | Select-Object -First 1
                if ($m -and $karta -gt 0 -and $m.Karta -gt $karta + 0.3) {
                    Write-Warning "$($m.Krotko) potrzebuje ok. $($m.Karta) GB pamięci karty, a ta ma $karta GB — będzie liczył częściowo na procesorze, kilka razy wolniej."
                }
            }
            if ($wybraneModele.Count -gt 0) { Write-Host ("Wybrane: " + ($wybraneModele -join ", ")) -ForegroundColor Green }
            else { Write-Host "Bez pobierania modeli." -ForegroundColor Green }
        }
    }
    # Po wyborze lista bywa $null albo napisem (PowerShell rozpakowuje tablice z if) — zawsze tablica bez pustych nazw.
    $wybraneModele = @($wybraneModele | Where-Object { $_ })

    # 4. Program do folderu programu — część administratora (okienko UAC).
    Krok "Amadeusz $wersja → $Folder"
    $wpisSkryptu = @($spis.pliki | Where-Object { $_.plik -eq "czesc_administratora.ps1" }) | Select-Object -First 1
    if (-not $wpisSkryptu) { throw "W paczce nie ma czesc_administratora.ps1 — pobierz paczkę jeszcze raz." }
    if (-not $BezUAC) {
        Write-Host "Windows zapyta teraz o zgodę administratora (okienko UAC). Ta część tylko kopiuje sprawdzony program do $Folder."
        Write-Host "Jeśli nie masz praw administratora, poproś informatyka o wpisanie hasła administratora w tym okienku."
    } else {
        Write-Host "PRÓBA: część administratora bez okienka UAC." -ForegroundColor Yellow
    }
    $argumenty = [ordered]@{ Tryb = "instalacja"; Folder = $Folder; Zrodlo = $zrodlo; ManifestSha256 = $paczka.Sha }
    $przelaczniki = @()
    if ($PozwolStarsza) { $przelaczniki += "PozwolStarsza" }
    if ($BezUAC) { $przelaczniki += "BezUAC" }
    $wynik = Uruchom-CzescAdministratora (Join-Path $zrodlo "czesc_administratora.ps1") ([string]$wpisSkryptu.sha256) $argumenty $przelaczniki ([bool]$BezUAC)
    if ($wynik.Anulowano) {
        Write-Host ""
        Write-Host "Anulowano okienko administratora (UAC). Nic nie zostało zainstalowane ani zmienione." -ForegroundColor Yellow
        Write-Host "Amadeusz instaluje się w $Folder, więc potrzebna jest zgoda administratora: poproś informatyka o wpisanie"
        Write-Host "hasła administratora i uruchom instaluj.bat jeszcze raz."
        exit 1
    }
    if (-not $BezUAC) { $wynik.Dziennik | Where-Object { $_ -notlike "WYNIK:*" } | ForEach-Object { Write-Host "  $_" } }
    if ($wynik.Kod -ne 0) {
        $opis = @($wynik.Dziennik | Where-Object { $_ -like "WYNIK:*" }) | Select-Object -Last 1
        if (-not $opis) { $opis = "kod $($wynik.Kod), bez opisu" }
        throw "Instalacja programu nie powiodła się — $opis"
    }
    Write-Host "Program zainstalowany w $Folder." -ForegroundColor Green

    # 5. Dane ze starej instalacji (wersje do 0.9.0 w %LOCALAPPDATA%\Programs\LokalneAI).
    Przenies-StaraInstalacje $spis
    if (-not $proba) {
        $staryWpis = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\LokalneAI"
        if (Test-Path $staryWpis) { Remove-Item $staryWpis -Recurse -Force; Write-Host "Usunięto stary wpis 'Amadeusz (LokalneAI)' w Aplikacjach (instalacja na konto)." }
    }

    # 6. Skróty na koncie użytkownika: Amadeusz w menu Start i na pulpicie; stare skróty do starej instalacji
    #    (menu Start, pulpit, paski zadań) wskazują teraz nowy program, a „LokalneAI.lnk” z wersji do 0.3.0 znikają.
    Krok "Skróty"
    $exe = Join-Path $Folder "LokalneAI.exe"
    $powloka = New-Object -ComObject WScript.Shell
    $przestawione = 0
    foreach ($miejsce in @($menuStart, $pulpit, $pasekZadan)) {
        if (-not (Test-Path -LiteralPath $miejsce)) { continue }
        $rekurencyjnie = $miejsce -eq $menuStart
        foreach ($l in @(Get-ChildItem -LiteralPath $miejsce -Filter *.lnk -File -Recurse:$rekurencyjnie -ErrorAction SilentlyContinue)) {
            $skrot = $powloka.CreateShortcut($l.FullName)
            $cel = [string]$skrot.TargetPath
            if (-not ($cel -ieq (Join-Path $stary "LokalneAI.exe") -or (Wewnatrz $cel $stary) -or ($l.Name -ieq "LokalneAI.lnk" -and $cel -ieq $exe))) { continue }
            if ($l.Name -ieq "LokalneAI.lnk") { Remove-Item -LiteralPath $l.FullName -Force; continue }
            $skrot.TargetPath = $exe
            $skrot.WorkingDirectory = $Folder
            $skrot.IconLocation = "$exe,0"
            $skrot.Save()
            $przestawione++
        }
    }
    if ($przestawione -gt 0) { Write-Host "Skróty starej instalacji przestawione na nowy program: $przestawione." }
    $miejsca = @(Join-Path $menuStart "Amadeusz.lnk")
    if (-not $BezSkrotuNaPulpicie) { $miejsca += Join-Path $pulpit "Amadeusz.lnk" }
    foreach ($lnk in $miejsca) {
        New-Item -ItemType Directory -Force (Split-Path $lnk) | Out-Null
        $skrot = $powloka.CreateShortcut($lnk)
        $skrot.TargetPath = $exe
        $skrot.WorkingDirectory = $Folder
        $skrot.Description = "Amadeusz — asystent AI biura ODS"
        $skrot.Save()
    }
    Write-Host ("Skróty: " + ($miejsca -join ", "))

    # 7. Model: lokalnie przez Ollamę, serwer w biurze albo bez modelu na tym PC.
    $adres = if ($SerwerModelu) { $SerwerModelu.TrimEnd('/') } else { "http://127.0.0.1:11434" }
    $nieudane = @()
    $lista = @()
    if ($SerwerModelu) {
        Krok "Serwer modelu: $adres"
        try {
            $v = Invoke-RestMethod "$adres/api/version" -TimeoutSec 5
            Write-Host "Serwer odpowiada (Ollama $($v.version))."
        } catch {
            Write-Warning "Serwer $adres teraz nie odpowiada — program pokaże to w oknie. Adres można zmienić w Ustawieniach programu."
        }
    } elseif ($BezOllamy) {
        Krok "Bez Ollamy na tym komputerze (-BezOllamy)"
        Write-Host "Model wybierzesz w programie: Ustawienia → Gdzie liczyć (inny komputer) albo modele w chmurze."
    } else {
        Krok "Ollama i modele na tym komputerze"
        $ollama = Join-Path $env:LOCALAPPDATA "Programs\Ollama\ollama.exe"
        if (-not (Test-Path $ollama)) {
            $wSciezce = Get-Command ollama -ErrorAction SilentlyContinue
            if ($wSciezce) { $ollama = $wSciezce.Source }
        }
        if (-not (Test-Path $ollama)) {
            Write-Host "Instaluję Ollamę (https://ollama.com, bez praw administratora)…"
            Invoke-RestMethod https://ollama.com/install.ps1 | Invoke-Expression
            $ollama = Join-Path $env:LOCALAPPDATA "Programs\Ollama\ollama.exe"
            if (-not (Test-Path $ollama)) { throw "Nie udało się zainstalować Ollamy. Zainstaluj ją ręcznie: irm https://ollama.com/install.ps1 | iex" }
        } else {
            Write-Host "Ollama już jest: $ollama"
        }

        # Serwer Ollamy musi działać, żeby pobrać model.
        $dziala = $false
        try { Invoke-RestMethod "http://127.0.0.1:11434/api/version" -TimeoutSec 3 | Out-Null; $dziala = $true } catch { }
        if (-not $dziala) {
            $aplikacja = Join-Path (Split-Path $ollama) "ollama app.exe"
            if (Test-Path $aplikacja) { Start-Process $aplikacja } else { Start-Process $ollama -ArgumentList "serve" -WindowStyle Hidden }
            for ($i = 0; $i -lt 30 -and -not $dziala; $i++) {
                Start-Sleep 1
                try { Invoke-RestMethod "http://127.0.0.1:11434/api/version" -TimeoutSec 3 | Out-Null; $dziala = $true } catch { }
            }
        }
        if (-not $dziala) { throw "Ollama nie wystartowała. Uruchom ją z menu Start i powtórz instalację." }

        $lista = Pobrane-Modele
        # Celowo bez „ollama pull” dla pobranych — pull na pobranym modelu podmienia go na nowszą wersję z rejestru.
        foreach ($nazwa in $wybraneModele) { if ($lista -contains $nazwa) { Write-Host "Model $nazwa już jest pobrany." } }
        $doPobrania = @($wybraneModele | Where-Object { $lista -notcontains $_ })
        if ($doPobrania.Count -gt 0) {
            # Miejsce sprawdzamy tam, gdzie Ollama trzyma modele: suma rozmiarów + 1 GB zapasu.
            $folderModeli = if ($env:OLLAMA_MODELS) { $env:OLLAMA_MODELS } else { Join-Path $env:USERPROFILE ".ollama\models" }
            $dysk = [System.IO.Path]::GetPathRoot([System.IO.Path]::GetFullPath($folderModeli))
            $wolneGB = [math]::Round((New-Object System.IO.DriveInfo($dysk)).AvailableFreeSpace / 1GB, 1)
            $potrzebaGB = [math]::Round((($doPobrania | ForEach-Object { Rozmiar-GB $_ }) | Measure-Object -Sum).Sum + 1, 1)
            if ($wolneGB -lt $potrzebaGB) {
                throw "Za mało miejsca na dysku $dysk ($wolneGB GB wolne, wybrane modele potrzebują ok. $potrzebaGB GB). Program jest już zainstalowany; zwolnij miejsce albo wybierz mniej modeli i uruchom instalację jeszcze raz."
            }
            $nr = 0
            foreach ($nazwa in $doPobrania) {
                $nr++
                Write-Host ""
                Write-Host ("Pobieram model {0}/{1}: {2} (ok. {3:N1} GB, to potrwa)…" -f $nr, $doPobrania.Count, $nazwa, (Rozmiar-GB $nazwa))
                & $ollama pull $nazwa
                if ($LASTEXITCODE -ne 0) { Write-Warning "Nie udało się pobrać modelu $nazwa."; $nieudane += $nazwa }
            }
            $lista = Pobrane-Modele
        }
    }

    # 8. Ustawienia startowe. Nowy użytkownik: adres serwera, model domyślny (pierwszy wybrany) i wybrane modele jako ulubione.
    #    Aktualizacja niczego nie nadpisuje — wyjątek: gdy model domyślny użytkownika nie istnieje w Ollamie na tym PC,
    #    a w instalatorze wybrano modele, model domyślny staje się pierwszym z nich.
    $ustawienia = Join-Path $daneRoaming "ustawienia.json"
    $dostepne = if ($SerwerModelu) { @($wybraneModele) } else { @($wybraneModele | Where-Object { $lista -contains $_ }) }
    $domyslnyModel = $dostepne | Select-Object -First 1
    if (-not $domyslnyModel -and -not $SerwerModelu) { $domyslnyModel = $lista | Select-Object -First 1 }
    if (-not (Test-Path -LiteralPath $ustawienia)) {
        New-Item -ItemType Directory -Force (Split-Path $ustawienia) | Out-Null
        $poczatkowe = [ordered]@{ ollamaUrl = $adres }
        if ($domyslnyModel) { $poczatkowe.model = $domyslnyModel }
        if ($dostepne.Count -gt 0) { $poczatkowe.favoriteModels = @($dostepne) }
        [System.IO.File]::WriteAllText($ustawienia, ($poczatkowe | ConvertTo-Json), $utf8)
        $opisModelu = if ($domyslnyModel) { $domyslnyModel } else { "brak — wybierz w Ustawieniach programu" }
        Write-Host "Ustawienia: serwer modelu $adres, model domyślny $opisModelu."
    } else {
        $tekst = [System.IO.File]::ReadAllText($ustawienia)
        $wzor = '(?m)^  "model": "([^"]*)"'
        $obecny = if ($tekst -match $wzor) { $Matches[1] } else { $null }
        if (-not $SerwerModelu -and -not $BezOllamy -and $modeleZWyboru -and $obecny -and $domyslnyModel -and $lista -notcontains $obecny) {
            $tekst = ([regex]$wzor).Replace($tekst, '  "model": "' + $domyslnyModel + '"', 1)
            [System.IO.File]::WriteAllText($ustawienia, $tekst, $utf8)
            Write-Host "Ustawienia użytkownika zostają; zmieniony tylko model domyślny: $obecny (nie ma go na tym komputerze) → $domyslnyModel."
        } else {
            Write-Host "Ustawienia użytkownika zostają bez zmian ($ustawienia)."
        }
    }

    Krok "Gotowe"
    if ($nieudane.Count -gt 0) {
        Write-Warning ("Nie pobrały się: " + ($nieudane -join ", ") + ". Program działa; model pobierzesz, uruchamiając instalację jeszcze raz (sprawdź internet i miejsce na dysku).")
    }
    Write-Host "Program: $Folder (wersja $wersja)"
    Write-Host "Twoje dane: $daneRoaming, $daneLokalne"
    Write-Host "Uruchom Amadeusza z menu Start albo skrótu na pulpicie."
    Write-Host "Odinstalowanie: Ustawienia → Aplikacje → Amadeusz (LokalneAI)."
} catch {
    # Sam opis po polsku, bez technicznego śladu PowerShella.
    Write-Host ""
    Write-Host $_.Exception.Message -ForegroundColor Red
    exit 1
} finally {
    foreach ($t in $tymczasowe) { try { Usun $t } catch { } }
}
