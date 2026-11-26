# Kopia działającego instalatora Ollamy na serwerze biura. Skrypt NICZEGO nie kopiuje na serwer i niczego nie instaluje:
# podaje „na tacy” plik do podmiany, a podmianę robisz sam.
#
# Co robi:
#   1. czyta wersję zainstalowanej (działającej) Ollamy;
#   2. czyta listę kopii w folderze na serwerze (tylko odczyt, pliki OllamaSetup-<wersja>.exe);
#   3. liczy, ile wydań Ollamy (GitHub, bez wersji wstępnych) minęło od kopii na serwerze;
#   4. gdy kopii nie ma albo minęło co najmniej „co_ile_wersji” wydań — pobiera instalator ZAINSTALOWANEJ wersji
#      do Pobrane\Ollama-kopia, sprawdza sumę SHA-256 z GitHubem, zapisuje CZYTAJ.txt (co i gdzie położyć)
#      i otwiera Eksploratora z zaznaczonym plikiem.
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File narzedzia\kopia_ollamy.ps1              # sprawdź i w razie potrzeby przygotuj plik
#   powershell -NoProfile -ExecutionPolicy Bypass -File narzedzia\kopia_ollamy.ps1 -Sprawdz     # tylko powiedz, czy trzeba
#   ... -Wersja 0.40.16        # przygotuj kopię tej wersji zamiast zainstalowanej
#   ... -Okienko               # wynik także w okienku (do Harmonogramu zadań)
#   ... -Zarejestruj           # dopisz zadanie do Harmonogramu zadań Windows: co poniedziałek 9:00, z -Okienko
#                              #   (tylko gdy sam tego chcesz; usuwa się je w Harmonogramie zadań: „Amadeusz - kopia Ollamy”)
#
# Ustawienia — adresu serwera nie ma w repozytorium: narzedzia\kopia_ollamy.local.json (poza gitem),
# wzór: narzedzia\kopia_ollamy.przyklad.json. Inny plik: -Ustawienia <plik.json>.
# Kody wyjścia: 0 = nic do zrobienia albo plik przygotowany, 1 = błąd, 2 = brak ustawień, 3 = (-Sprawdz) trzeba podmienić.
param(
    [switch]$Sprawdz,
    [switch]$Okienko,
    [switch]$Zarejestruj,
    [string]$Wersja,
    [string]$Ustawienia
)

$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"   # Invoke-WebRequest w PowerShellu 5.1 bez paska jest wielokrotnie szybszy
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

function Pokaz([string]$Tekst, [string]$Tytul = "Kopia Ollamy") {
    Write-Host $Tekst
    if ($Okienko) {
        Add-Type -AssemblyName System.Windows.Forms
        [void][System.Windows.Forms.MessageBox]::Show($Tekst, $Tytul)
    }
}

if ($Zarejestruj) {
    $akcja = New-ScheduledTaskAction -Execute "powershell.exe" `
        -Argument "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$PSCommandPath`" -Okienko"
    $kiedy = New-ScheduledTaskTrigger -Weekly -DaysOfWeek Monday -At 9am
    Register-ScheduledTask -TaskName "Amadeusz - kopia Ollamy" -Action $akcja -Trigger $kiedy `
        -Description "Co tydzień sprawdza, czy kopię instalatora Ollamy na serwerze trzeba podmienić (niczego sam nie kopiuje)." -Force | Out-Null
    Write-Host "Dopisane do Harmonogramu zadań: „Amadeusz - kopia Ollamy”, co poniedziałek 9:00."
    exit 0
}

# 1. Ustawienia
$plikUstawien = if ($Ustawienia) { $Ustawienia } else { Join-Path $PSScriptRoot "kopia_ollamy.local.json" }
if (-not (Test-Path $plikUstawien)) {
    Pokaz ("Brak ustawień: $plikUstawien`n" +
        "Skopiuj narzedzia\kopia_ollamy.przyklad.json jako narzedzia\kopia_ollamy.local.json i wpisz folder kopii na serwerze.")
    exit 2
}

$ust = Get-Content $plikUstawien -Raw -Encoding UTF8 | ConvertFrom-Json
$folder = [string]$ust.folder_na_serwerze
$coIle = if ($ust.co_ile_wersji) { [int]$ust.co_ile_wersji } else { 3 }
if (-not $folder) {
    Pokaz "W $plikUstawien brakuje pola folder_na_serwerze."
    exit 2
}

# 2. Wersja do kopii: podana albo zainstalowana
if (-not $Wersja) {
    try {
        $Wersja = (Invoke-RestMethod "http://127.0.0.1:11434/api/version" -TimeoutSec 5).version
    }
    catch {
        $exe = Get-Command ollama -ErrorAction SilentlyContinue
        if ($exe) {
            $tekst = (& $exe.Source --version 2>&1 | Out-String)
            if ($tekst -match '(\d+\.\d+\.\d+)') { $Wersja = $Matches[1] }
        }
    }
}

if (-not ($Wersja -match '^\d+\.\d+\.\d+$')) {
    Pokaz "Nie znam wersji Ollamy (Ollama nie działa i nie ma polecenia ollama). Podaj ją: -Wersja 0.40.16"
    exit 1
}

$zainstalowana = [version]$Wersja

# 3. Kopie na serwerze — tylko odczyt
if (-not (Test-Path -LiteralPath $folder)) {
    Pokaz "Nie widzę folderu kopii: $folder (sieć, VPN, uprawnienia?). Nic nie zrobiłem."
    exit 1
}

$kopie = @(Get-ChildItem -LiteralPath $folder -Filter "OllamaSetup-*.exe" | ForEach-Object {
        if ($_.Name -match '^OllamaSetup-(\d+\.\d+\.\d+)\.exe$') { [pscustomobject]@{ Plik = $_; Wersja = [version]$Matches[1] } }
    } | Sort-Object Wersja -Descending)
$naSerwerze = $kopie | Select-Object -First 1

# 4. Wydania Ollamy z GitHuba (bez wstępnych)
try {
    # PowerShell 5.1 oddaje tablicę JSON jako jeden obiekt — ForEach-Object ją rozwija.
    $wydania = @(Invoke-RestMethod "https://api.github.com/repos/ollama/ollama/releases?per_page=100" `
            -Headers @{ "User-Agent" = "Amadeusz-kopia-ollamy"; "Accept" = "application/vnd.github+json" } -TimeoutSec 30 | ForEach-Object { $_ })
}
catch {
    Pokaz "Nie odczytałem listy wydań Ollamy z GitHuba: $($_.Exception.Message)"
    exit 1
}

$wersje = @($wydania | Where-Object { -not $_.prerelease -and -not $_.draft } | ForEach-Object {
        if ($_.tag_name -match '^v?(\d+\.\d+\.\d+)$') { [version]$Matches[1] }
    })

if ($naSerwerze) {
    if ($naSerwerze.Wersja -ge $zainstalowana) {
        Write-Host "Kopia na serwerze: $($naSerwerze.Plik.Name) — nie starsza niż $Wersja. Nic do zrobienia."
        exit 0
    }

    $minelo = @($wersje | Where-Object { $_ -gt $naSerwerze.Wersja -and $_ -le $zainstalowana }).Count
    if ($minelo -lt $coIle) {
        Write-Host "Kopia na serwerze: $($naSerwerze.Plik.Name); do $Wersja minęło $minelo wydań (podmiana co $coIle). Jeszcze nie trzeba."
        exit 0
    }

    $powod = "od kopii $($naSerwerze.Wersja) do $Wersja minęło $minelo wydań Ollamy (podmiana co $coIle)"
}
else {
    $powod = "w folderze kopii nie ma jeszcze żadnego instalatora Ollamy"
}

if ($Sprawdz) {
    Pokaz "Trzeba podmienić kopię Ollamy na serwerze: $powod. Uruchom skrypt bez -Sprawdz — przygotuje plik OllamaSetup-$Wersja.exe."
    exit 3
}

# 5. Instalator tej wersji do Pobrane\Ollama-kopia (nie na serwer)
$cel = Join-Path $env:USERPROFILE "Downloads\Ollama-kopia"
New-Item -ItemType Directory -Force $cel | Out-Null
$nazwa = "OllamaSetup-$Wersja.exe"
$plik = Join-Path $cel $nazwa
$adres = "https://github.com/ollama/ollama/releases/download/v$Wersja/OllamaSetup.exe"
if (-not (Test-Path $plik)) {
    Write-Host "Pobieram $adres (to duży plik, kilka minut)…"
    Invoke-WebRequest $adres -OutFile "$plik.czesc" -UseBasicParsing -Headers @{ "User-Agent" = "Amadeusz-kopia-ollamy" }
    Move-Item "$plik.czesc" $plik -Force
}

$suma = (Get-FileHash $plik -Algorithm SHA256).Hash
$wydanie = $wydania | Where-Object { $_.tag_name -eq "v$Wersja" } | Select-Object -First 1
$zasob = $wydanie.assets | Where-Object { $_.name -eq "OllamaSetup.exe" } | Select-Object -First 1
$zgodnosc = "GitHub nie podał sumy tego pliku — porównaj ręcznie ze stroną wydania."
if ($zasob -and ([string]$zasob.digest) -match '^sha256:([0-9a-fA-F]{64})$') {
    if ($Matches[1].ToUpperInvariant() -ne $suma) {
        Pokaz "UWAGA: suma SHA-256 pobranego pliku nie zgadza się z GitHubem. Nie używaj go: $plik"
        exit 1
    }

    $zgodnosc = "Zgodna z sumą podaną przez GitHub."
}

# 6. CZYTAJ.txt i Eksplorator
$czytaj = Join-Path $cel "CZYTAJ.txt"
$stare = if ($kopie.Count -gt 0) { ($kopie | ForEach-Object { $_.Plik.Name }) -join ", " } else { "brak" }
@"
Kopia instalatora Ollamy do podmiany na serwerze ($(Get-Date -Format 'yyyy-MM-dd HH:mm'))

Plik:        $plik
Wersja:      $Wersja ($(if ($PSBoundParameters.ContainsKey('Wersja')) { 'podana ręcznie' } else { 'zainstalowana na tym komputerze' }))
SHA-256:     $suma
             $zgodnosc
Źródło:      $adres
Powód:       $powod

Co zrobić:
1. Skopiuj $nazwa do: $folder
2. Starsze kopie w tym folderze ($stare) możesz zostawić albo usunąć — skrypt niczego nie kasuje.
3. Jeśli kiedyś nowa Ollama zepsuje Amadeusza: odinstaluj ją i zainstaluj z tej kopii.
"@ | Set-Content $czytaj -Encoding UTF8

Start-Process explorer.exe "/select,`"$plik`""
Pokaz "Przygotowałem plik do podmiany na serwerze: $plik`nPołóż go w: $folder`nSzczegóły: $czytaj" "Kopia Ollamy — do podmiany"
exit 0
