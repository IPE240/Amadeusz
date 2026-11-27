# Amadeusz (LokalneAI) — część instalacji i odinstalowania z prawami administratora: TYLKO folder programu
# (domyślnie C:\Program Files\Amadeusz) i wpis w Ustawienia → Aplikacje (HKLM).
#
# Nie uruchamiaj ręcznie: startuje go instaluj.ps1 albo odinstaluj.ps1 przez okienko UAC. Zwykle użytkownik nie jest
# administratorem i w okienku UAC wpisuje się konto administratora — wtedy ten skrypt działa na INNYM koncie niż
# użytkownik. Dlatego nie używa %APPDATA%, %LOCALAPPDATA%, %TEMP%, pulpitu ani HKCU: wszystko dostaje w parametrach,
# a skróty, Ollama, modele, ustawienia i dane użytkownika robi proces użytkownika (instaluj.ps1 / odinstaluj.ps1).
#
# Polecenie startowe czyta ten plik do pamięci, porównuje jego SHA-256 z MANIFEST.json i dopiero wtedy go wykonuje —
# podmiana pliku po sprawdzeniu nic nie da. Pliki paczki są kopiowane do folderu tymczasowego w folderze programu
# z liczeniem SHA-256 w trakcie kopiowania (to, co sprawdzone, jest tym, co zapisane); dopiero gdy wszystkie się
# zgadzają, trafiają na miejsce. Kopiowana jest sama treść plików, bez strumieni NTFS — znacznik „pobrane z internetu”
# (Zone.Identifier) nie przechodzi do folderu programu, więc Unblock-File nie jest potrzebny.
#
# Wynik: kod wyjścia i plik -Wynik (dziennik; ostatnia linia „WYNIK: OK” albo „WYNIK: BŁĄD (kod n): …”):
#   0 = gotowe, 1 = inny błąd, 2 = zły folder albo brak praw administratora, 3 = paczka niezgodna z MANIFEST.json,
#   4 = nie udało się usunąć wpisów .git* z folderu programu, 5 = program działa i blokuje pliki,
#   6 = paczka starsza niż zainstalowana wersja (bez -PozwolStarsza).
param(
    [ValidateSet("instalacja", "odinstalowanie")]
    [string]$Tryb,
    [string]$Folder,
    [string]$Zrodlo = "",
    [string]$ManifestSha256 = "",
    [string]$Wynik,
    [switch]$PozwolStarsza,
    [switch]$BezUAC
)

$ErrorActionPreference = "Stop"
$utf8 = New-Object System.Text.UTF8Encoding($true)
$utf8BezBom = New-Object System.Text.UTF8Encoding($false)
$porownanie = [StringComparison]::OrdinalIgnoreCase

# Nazwy, których nie może być w folderze programu (instrukcje dla gita: git wykonuje z nich polecenia i haki).
$zakazaneNazwy = @(".git", ".gitmodules", ".gitattributes", ".gitconfig", ".githooks", ".gitignore")
$folderTymczasowy = "_nowa_wersja"
$kluczAplikacji = "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Amadeusz"

function Zapisz([string]$tekst) {
    Write-Host $tekst
    # Brak dostępu do pliku wyniku nie może zmienić przebiegu ani kodu wyjścia (instalator czyta wtedy sam kod).
    if ($Wynik) { try { [System.IO.File]::AppendAllText($Wynik, $tekst + "`r`n", $utf8) } catch { } }
}

function Koniec([int]$kod, [string]$opis = "") {
    if ($kod -eq 0) { Zapisz "WYNIK: OK" } else { Zapisz "WYNIK: BŁĄD (kod $kod): $opis" }
    exit $kod
}

function Wewnatrz([string]$sciezka, [string]$folder) {
    if (-not $sciezka -or -not $folder) { return $false }
    return $sciezka.StartsWith($folder.TrimEnd('\') + '\', $porownanie)
}

function Zakazana([string]$nazwa) {
    # Windows obcina kropki i spacje na końcu nazwy, a „GIT~1” to krótka nazwa (8.3) folderu .git.
    $n = $nazwa.TrimEnd('.', ' ').ToLowerInvariant()
    return ($zakazaneNazwy -contains $n) -or ($n -match '^git~\d+$')
}

function Jest-Dowiazaniem($element) {
    return ($element.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0
}

# Wszystkie pliki i foldery pod $folder, bez wchodzenia w dowiązania (junction, symlink) — same dowiązania są na liście.
function Elementy([string]$folder) {
    $lista = New-Object System.Collections.Generic.List[System.IO.FileSystemInfo]   # nie $wynik — to parametr skryptu
    $doPrzejscia = New-Object System.Collections.Generic.Stack[System.IO.DirectoryInfo]
    $doPrzejscia.Push((New-Object System.IO.DirectoryInfo($folder)))
    while ($doPrzejscia.Count -gt 0) {
        foreach ($e in $doPrzejscia.Pop().EnumerateFileSystemInfos()) {
            $lista.Add($e)
            if (($e -is [System.IO.DirectoryInfo]) -and -not (Jest-Dowiazaniem $e)) { $doPrzejscia.Push($e) }
        }
    }
    return , $lista
}

# Usuwa plik albo folder. Dowiązanie usuwa jako dowiązanie (nie wchodzi do folderu, na który wskazuje —
# Remove-Item -Recurse w PowerShellu 5.1 potrafi skasować zawartość celu dowiązania).
function Usun([string]$sciezka) {
    $e = Get-Item -LiteralPath $sciezka -Force -ErrorAction SilentlyContinue
    if (-not $e) { return }
    if ($e -is [System.IO.DirectoryInfo]) {
        if (-not (Jest-Dowiazaniem $e)) {
            foreach ($dziecko in $e.EnumerateFileSystemInfos()) { Usun $dziecko.FullName }
        }
        $e.Attributes = [System.IO.FileAttributes]::Directory
        [System.IO.Directory]::Delete($e.FullName, $false)
    } else {
        $e.Attributes = [System.IO.FileAttributes]::Normal
        [System.IO.File]::Delete($e.FullName)
    }
}

# Pełna ścieżka pliku z MANIFEST.json, tylko wewnątrz $baza: bez „..”, bez dysku, bez strumieni („:”), bez .git*.
function Sciezka([string]$baza, [string]$wzgledna) {
    if (-not $wzgledna -or $wzgledna.Contains(':') -or $wzgledna.StartsWith('/') -or $wzgledna.StartsWith('\')) {
        throw "niedozwolona ścieżka w MANIFEST.json: '$wzgledna'"
    }
    $zle = [System.IO.Path]::GetInvalidFileNameChars()
    foreach ($czesc in ($wzgledna -split '[\\/]')) {
        if ($czesc -eq '' -or $czesc -eq '.' -or $czesc -eq '..' -or $czesc.TrimEnd('.', ' ') -ne $czesc -or
            $czesc.IndexOfAny($zle) -ge 0 -or (Zakazana $czesc)) {
            throw "niedozwolona ścieżka w MANIFEST.json: '$wzgledna'"
        }
    }
    $pelna = [System.IO.Path]::GetFullPath((Join-Path $baza ($wzgledna -replace '/', '\')))
    if (-not (Wewnatrz $pelna $baza)) { throw "ścieżka poza folderem: '$wzgledna'" }
    return $pelna
}

function Sprawdz-Folder([string]$sciezka) {
    if (-not $sciezka -or $sciezka -notmatch '^[A-Za-z]:\\') { return "Folder programu musi być pełną ścieżką na dysku tego komputera: '$sciezka'." }
    $pelna = [System.IO.Path]::GetFullPath($sciezka).TrimEnd('\')
    if ($pelna.Length -le 3) { return "Nie instaluję w katalogu głównym dysku ($pelna)." }
    if ((New-Object System.IO.DriveInfo($pelna.Substring(0, 1))).DriveType -ne [System.IO.DriveType]::Fixed) {
        return "Folder programu musi być na dysku tego komputera (nie sieciowym ani wymiennym): $pelna."
    }
    $uzytkownicy = if ($env:PUBLIC) { Split-Path $env:PUBLIC -Parent } else { $null }   # C:\Users
    $systemowe = @($env:SystemRoot, $env:ProgramFiles, ${env:ProgramFiles(x86)}, $env:ProgramW6432, $env:ProgramData, $uzytkownicy) |
        Where-Object { $_ } | ForEach-Object { $_.TrimEnd('\') }
    foreach ($s in $systemowe) {
        if ($pelna -ieq $s) { return "To folder systemu ($pelna) — wybierz jego podfolder, np. $s\Amadeusz." }
    }
    if (Wewnatrz $pelna $env:SystemRoot) { return "Nie instaluję w folderze Windows ($pelna)." }
    if ($BezUAC) {
        foreach ($pf in @($env:ProgramFiles, ${env:ProgramFiles(x86)}, $env:ProgramW6432) | Where-Object { $_ }) {
            if ($pelna -ieq $pf.TrimEnd('\') -or (Wewnatrz $pelna $pf)) { return "Próba bez UAC (-BezUAC) nie instaluje w Program Files ($pelna)." }
        }
    }
    return $null
}

function Jest-Administratorem {
    $ja = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
    return $ja.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

# Folder należy do Amadeusza: ma spis z instalacji albo (instalacja bez spisu) LokalneAI.exe i WERSJA.txt.
function Jest-Amadeuszem([string]$folder) {
    return (Test-Path -LiteralPath (Join-Path $folder "MANIFEST.json")) -or
        ((Test-Path -LiteralPath (Join-Path $folder "LokalneAI.exe")) -and (Test-Path -LiteralPath (Join-Path $folder "WERSJA.txt")))
}

function Czytaj-Json([byte[]]$bajty) {
    $tekst = $utf8BezBom.GetString($bajty)
    if ($tekst.Length -gt 0 -and $tekst[0] -eq [char]0xFEFF) { $tekst = $tekst.Substring(1) }
    return ($tekst | ConvertFrom-Json)
}

function Sha256([byte[]]$bajty) {
    $sha = [System.Security.Cryptography.SHA256]::Create()
    return ([BitConverter]::ToString($sha.ComputeHash($bajty)) -replace '-', '').ToLowerInvariant()
}

function Json-Tekst([string]$s) {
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

function Wersja-Z([string]$tekst) {
    $v = $null
    if ($tekst -and [version]::TryParse(($tekst.Trim() -replace '[^0-9.].*$', ''), [ref]$v)) { return $v }
    return $null
}

function Zainstalowana-Wersja([string]$folder) {
    $spis = Join-Path $folder "MANIFEST.json"
    if (Test-Path -LiteralPath $spis) {
        try { return [string](Czytaj-Json ([System.IO.File]::ReadAllBytes($spis))).wersja } catch { }
    }
    $plik = Join-Path $folder "WERSJA.txt"
    if (Test-Path -LiteralPath $plik) { return [string](Get-Content -LiteralPath $plik -TotalCount 1) }
    return $null
}

# Kopiuje treść pliku (bez strumieni NTFS) i liczy SHA-256 tego, co zapisuje. Zwraca @(suma, rozmiar).
function Kopiuj-ZSuma([string]$z, [string]$do) {
    $sha = [System.Security.Cryptography.SHA256]::Create()
    $rozmiar = [long]0
    $we = [System.IO.File]::Open($z, 'Open', 'Read', 'Read')
    try {
        $wy = [System.IO.File]::Open($do, 'CreateNew', 'Write', 'None')
        try {
            $bufor = New-Object byte[] 1048576
            while (($n = $we.Read($bufor, 0, $bufor.Length)) -gt 0) {
                [void]$sha.TransformBlock($bufor, 0, $n, $null, 0)
                $wy.Write($bufor, 0, $n)
                $rozmiar += $n
            }
            [void]$sha.TransformFinalBlock($bufor, 0, 0)
        } finally { $wy.Dispose() }
    } finally { $we.Dispose() }
    return @((([BitConverter]::ToString($sha.Hash) -replace '-', '').ToLowerInvariant()), $rozmiar)
}

# „Policjant”: w folderze programu nie może być .git, .gitmodules, .gitattributes, .gitconfig, .githooks ani .gitignore.
# Znalezione usuwa (folder programu jest nasz) i opisuje; gdy nie da się usunąć — kończy z kodem 4.
function Policjant([string]$folder, [string]$kiedy) {
    if (-not (Test-Path -LiteralPath $folder)) { return }
    $wszystkie = Elementy $folder
    $znalezione = @($wszystkie | Where-Object { Zakazana $_.Name })
    $dowiazania = @($wszystkie | Where-Object { (Jest-Dowiazaniem $_) -and -not (Zakazana $_.Name) })
    foreach ($d in $dowiazania) { Zapisz "  Uwaga: dowiązanie w folderze programu (nie z paczki): $($d.FullName)" }
    if ($znalezione.Count -eq 0) { Zapisz "Kontrola .git ($kiedy): czysto."; return }
    foreach ($e in $znalezione) {
        if (-not (Test-Path -LiteralPath $e.FullName)) { continue }   # leżał w już usuniętym folderze .git
        try {
            Usun $e.FullName
            Zapisz "Kontrola .git ($kiedy): usunięto $($e.FullName)"
        } catch {
            Koniec 4 "W folderze programu jest $($e.FullName) i nie udało się go usunąć ($($_.Exception.Message)). Usuń go ręcznie jako administrator i powtórz instalację."
        }
    }
}

function Zamknij-Program([string]$folder) {
    $procesy = @(Get-Process -ErrorAction SilentlyContinue | Where-Object {
            $sciezka = $null
            try { $sciezka = $_.Path } catch { }
            $sciezka -and (Wewnatrz $sciezka $folder)
        })
    foreach ($p in $procesy) {
        Zapisz "Zamykam działający program: $($p.ProcessName) (PID $($p.Id))."
        try {
            [void]$p.CloseMainWindow()
            if (-not $p.WaitForExit(5000)) { $p.Kill(); [void]$p.WaitForExit(5000) }
        } catch { Zapisz "  Nie udało się zamknąć PID $($p.Id): $($_.Exception.Message)" }
    }
}

function Zablokowany([string]$plik) {
    if (-not (Test-Path -LiteralPath $plik)) { return $false }
    try {
        $info = New-Object System.IO.FileInfo($plik)
        if ($info.IsReadOnly) { $info.IsReadOnly = $false }
        $s = [System.IO.File]::Open($plik, 'Open', 'ReadWrite', 'None')
        $s.Dispose()
        return $false
    } catch { return $true }
}

# Puste foldery po usuniętych plikach — od najgłębszych, nigdy sam folder programu ani nic poza nim.
function Usun-PusteFoldery([string]$folder, $foldery) {
    $kolejka = @($foldery | Where-Object { $_ } | Sort-Object -Unique | Sort-Object { $_.Length } -Descending)
    foreach ($f in $kolejka) {
        $biezacy = $f
        while ((Wewnatrz $biezacy $folder) -and (Test-Path -LiteralPath $biezacy)) {
            if (@(Get-ChildItem -LiteralPath $biezacy -Force).Count -gt 0) { break }
            [System.IO.Directory]::Delete($biezacy, $false)
            $biezacy = Split-Path $biezacy -Parent
        }
    }
}

# Czy zwykli użytkownicy mogą pisać w folderze programu (Program Files: nie; folder założony np. w C:\ — zwykle tak).
function Ostrzez-OUprawnieniach([string]$folder) {
    $zapis = [System.Security.AccessControl.FileSystemRights]'WriteData, AppendData, Delete, ChangePermissions, TakeOwnership, Write, Modify, FullControl'
    $zwykli = @("S-1-1-0", "S-1-5-11", "S-1-5-32-545", "S-1-5-4")   # Wszyscy, Użytkownicy uwierzytelnieni, Użytkownicy, INTERACTIVE
    try {
        $acl = Get-Acl -LiteralPath $folder
        $zle = @($acl.GetAccessRules($true, $true, [System.Security.Principal.SecurityIdentifier]) | Where-Object {
                $_.AccessControlType -eq 'Allow' -and ($zwykli -contains $_.IdentityReference.Value) -and (($_.FileSystemRights -band $zapis) -ne 0)
            })
        if ($zle.Count -gt 0) {
            Zapisz "UWAGA: zwykli użytkownicy mogą zmieniać pliki w $folder (uprawnienia odziedziczone po folderze nadrzędnym). Bezpieczniej instalować w C:\Program Files\Amadeusz."
        }
    } catch { Zapisz "Nie sprawdziłem uprawnień folderu: $($_.Exception.Message)" }
}

function Zapisz-WpisAplikacji([string]$folder, [string]$wersja, [long]$bajty) {
    $powershell = Join-Path $env:SystemRoot "System32\WindowsPowerShell\v1.0\powershell.exe"
    New-Item -Force $kluczAplikacji | Out-Null
    Set-ItemProperty $kluczAplikacji -Name DisplayName -Value "Amadeusz (LokalneAI)"
    Set-ItemProperty $kluczAplikacji -Name DisplayVersion -Value $wersja
    Set-ItemProperty $kluczAplikacji -Name Publisher -Value "Optimal Design of Structures Sp. z o.o."
    Set-ItemProperty $kluczAplikacji -Name InstallLocation -Value $folder
    Set-ItemProperty $kluczAplikacji -Name DisplayIcon -Value (Join-Path $folder "LokalneAI.exe")
    # Bypass tylko dla naszego odinstaluj.ps1 z folderu tylko dla administratorów (sprawdzonego sumą przy instalacji):
    # domyślna zasada Windows (Restricted) nie uruchomi żadnego pliku .ps1.
    Set-ItemProperty $kluczAplikacji -Name UninstallString -Value ("`"$powershell`" -NoProfile -ExecutionPolicy Bypass -File `"" + (Join-Path $folder "odinstaluj.ps1") + "`"")
    Set-ItemProperty $kluczAplikacji -Name InstallDate -Value (Get-Date -Format "yyyyMMdd")
    Set-ItemProperty $kluczAplikacji -Name EstimatedSize -Value ([int][math]::Ceiling($bajty / 1KB)) -Type DWord
    Set-ItemProperty $kluczAplikacji -Name NoModify -Value 1 -Type DWord
    Set-ItemProperty $kluczAplikacji -Name NoRepair -Value 1 -Type DWord
}

# ---------------------------------------------------------------------------------------------------------------------

try {
    $problem = Sprawdz-Folder $Folder
    if ($problem) { Koniec 2 $problem }
    $Folder = [System.IO.Path]::GetFullPath($Folder).TrimEnd('\')
    if (-not $BezUAC -and -not (Jest-Administratorem)) { Koniec 2 "Ta część instalacji wymaga praw administratora (okienko UAC)." }
    $konto = [Security.Principal.WindowsIdentity]::GetCurrent().Name
    Zapisz "Część administratora ($Tryb), konto: $konto, folder: $Folder"
    if ((Test-Path -LiteralPath $Folder) -and (Jest-Dowiazaniem (Get-Item -LiteralPath $Folder -Force))) {
        Koniec 2 "$Folder jest dowiązaniem do innego folderu — nie instaluję w nim."
    }

    if ($Tryb -eq "odinstalowanie") {
        if (-not (Test-Path -LiteralPath (Join-Path $Folder "MANIFEST.json"))) {
            Koniec 2 "W $Folder nie ma MANIFEST.json (spisu plików z instalacji) — nie wiem, co jest Amadeusza. Nic nie usunąłem."
        }
        Zamknij-Program $Folder
        Policjant $Folder "przed odinstalowaniem"
        $spis = Czytaj-Json ([System.IO.File]::ReadAllBytes((Join-Path $Folder "MANIFEST.json")))
        $foldery = @()
        $nieusuniete = @()
        $usuniete = 0
        foreach ($p in @($spis.pliki)) {
            try { $pelna = Sciezka $Folder ([string]$p.sciezka) } catch { Zapisz "  Pomijam: $($_.Exception.Message)"; continue }
            $foldery += Split-Path $pelna -Parent
            if (-not (Test-Path -LiteralPath $pelna)) { continue }
            try { Usun $pelna; $usuniete++ } catch { $nieusuniete += $pelna }
        }
        $tymczasowy = Join-Path $Folder $folderTymczasowy
        if (Test-Path -LiteralPath $tymczasowy) { Usun $tymczasowy }
        if ($nieusuniete.Count -eq 0) { Usun (Join-Path $Folder "MANIFEST.json") }
        Usun-PusteFoldery $Folder $foldery
        Zapisz "Usunięto plików programu: $usuniete."
        $zostalo = @()
        if (Test-Path -LiteralPath $Folder) {
            $zostalo = @((Elementy $Folder) | Where-Object { $_ -is [System.IO.FileInfo] })
            if ($zostalo.Count -eq 0) {
                try { Usun $Folder } catch { Zapisz "Nie usunąłem pustego folderu ${Folder}: $($_.Exception.Message)" }
            }
        }
        if (Test-Path -LiteralPath $Folder) {
            Zapisz "Folder $Folder zostaje — są w nim pliki spoza instalacji ($($zostalo.Count)), np.:"
            $zostalo | Select-Object -First 10 | ForEach-Object { Zapisz "  $($_.FullName)" }
        } else {
            Zapisz "Usunięto folder $Folder."
        }
        if (-not $BezUAC) {
            if (Test-Path $kluczAplikacji) { Remove-Item $kluczAplikacji -Recurse -Force; Zapisz "Usunięto wpis w Ustawienia → Aplikacje." }
        } else {
            Zapisz "Próba (-BezUAC): wpisu w Ustawienia → Aplikacje (HKLM) nie ruszam."
        }
        if ($nieusuniete.Count -gt 0) {
            $nieusuniete | Select-Object -First 10 | ForEach-Object { Zapisz "  Nie usunięto: $_" }
            Koniec 1 "Nie udało się usunąć $($nieusuniete.Count) plików programu (czy Amadeusz działa?)."
        }
        Koniec 0
    }

    # ----- instalacja -----
    if (-not $Zrodlo -or -not (Test-Path -LiteralPath (Join-Path $Zrodlo "MANIFEST.json"))) { Koniec 2 "Brak paczki albo jej MANIFEST.json: '$Zrodlo'." }
    $Zrodlo = [System.IO.Path]::GetFullPath($Zrodlo).TrimEnd('\')
    if ((Wewnatrz $Folder $Zrodlo) -or (Wewnatrz $Zrodlo $Folder) -or $Folder -ieq $Zrodlo) {
        Koniec 2 "Folder programu i folder paczki nie mogą leżeć jeden w drugim ($Folder, $Zrodlo)."
    }

    # Spis paczki: ten sam, który sprawdził instaluj.ps1 (suma z polecenia startowego).
    $bajtySpisu = [System.IO.File]::ReadAllBytes((Join-Path $Zrodlo "MANIFEST.json"))
    if ((Sha256 $bajtySpisu) -ne $ManifestSha256.ToLowerInvariant()) {
        Koniec 3 "MANIFEST.json paczki zmienił się po sprawdzeniu przez instalator — przerwano, nic nie zmieniono."
    }
    $spis = Czytaj-Json $bajtySpisu
    $nowaWersja = [string]$spis.wersja

    $doInstalacji = New-Object System.Collections.Generic.List[object]
    $cele = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    $bajtyRazem = [long]0
    foreach ($p in @($spis.pliki)) {
        if (-not $p.cel) { continue }
        try {
            $zrodlowy = Sciezka $Zrodlo ([string]$p.plik)
            $docelowy = Sciezka $Folder ([string]$p.cel)
        } catch { Koniec 3 $_.Exception.Message }
        $cel = ([string]$p.cel) -replace '\\', '/'
        if ($cel -ieq "MANIFEST.json" -or $cel.StartsWith("$folderTymczasowy/", $porownanie) -or -not $cele.Add($cel)) {
            Koniec 3 "MANIFEST.json: niedozwolony albo powtórzony plik docelowy '$cel'."
        }
        if ([string]$p.sha256 -notmatch '^[0-9a-fA-F]{64}$') { Koniec 3 "MANIFEST.json: brak sumy SHA-256 dla '$cel'." }
        $doInstalacji.Add([pscustomobject]@{ Zrodlo = $zrodlowy; Cel = $cel; Docelowy = $docelowy; Sha = ([string]$p.sha256).ToLowerInvariant(); Rozmiar = [long]$p.rozmiar })
        $bajtyRazem += [long]$p.rozmiar
    }
    if ($doInstalacji.Count -eq 0 -or -not ($cele.Contains("LokalneAI.exe"))) { Koniec 3 "MANIFEST.json nie ma pliku LokalneAI.exe — to nie jest paczka Amadeusza." }

    # Folder: pusty, nowy albo z Amadeuszem. Nie instaluję w cudzym folderze (np. repozytorium), bo Policjant usuwa z niego .git.
    $byl = Test-Path -LiteralPath $Folder
    $zawartosc = if ($byl) { @(Get-ChildItem -LiteralPath $Folder -Force | Where-Object { $_.Name -ne $folderTymczasowy }) } else { @() }
    if ($zawartosc.Count -gt 0 -and -not (Jest-Amadeuszem $Folder)) {
        Koniec 2 "Folder $Folder nie jest pusty i nie ma w nim Amadeusza — wybierz pusty folder albo C:\Program Files\Amadeusz."
    }
    $staraWersja = if ($byl) { Zainstalowana-Wersja $Folder } else { $null }
    $vNowa = Wersja-Z $nowaWersja
    $vStara = Wersja-Z $staraWersja
    if ($vNowa -and $vStara -and $vNowa -lt $vStara -and -not $PozwolStarsza) {
        Koniec 6 "W $Folder jest Amadeusz $staraWersja, a paczka ma starszą wersję $nowaWersja. Cofnięcie wersji tylko z -PozwolStarsza."
    }
    if ($staraWersja) { Zapisz "Aktualizacja: $staraWersja → $nowaWersja." } else { Zapisz "Nowa instalacja: $nowaWersja." }

    Policjant $Folder "przed kopiowaniem"

    # 1. Kopia do folderu tymczasowego w folderze programu (zwykły użytkownik nie może w nim pisać) z sumą w trakcie.
    New-Item -ItemType Directory -Force $Folder | Out-Null
    $tymczasowy = Join-Path $Folder $folderTymczasowy
    if (Test-Path -LiteralPath $tymczasowy) { Usun $tymczasowy }
    New-Item -ItemType Directory -Force $tymczasowy | Out-Null
    $niezgodne = @()
    foreach ($p in $doInstalacji) {
        $plikZrodla = Get-Item -LiteralPath $p.Zrodlo -Force -ErrorAction SilentlyContinue
        if (-not $plikZrodla -or $plikZrodla -isnot [System.IO.FileInfo] -or (Jest-Dowiazaniem $plikZrodla)) { $niezgodne += "$($p.Cel) (brak pliku)"; continue }
        $p | Add-Member -NotePropertyName Tymczasowy -NotePropertyValue (Join-Path $tymczasowy ($p.Cel -replace '/', '\'))
        New-Item -ItemType Directory -Force (Split-Path $p.Tymczasowy -Parent) | Out-Null
        $suma, $rozmiar = Kopiuj-ZSuma $p.Zrodlo $p.Tymczasowy
        if ($suma -ne $p.Sha -or $rozmiar -ne $p.Rozmiar) { $niezgodne += $p.Cel }
    }
    if ($niezgodne.Count -gt 0) {
        Usun $tymczasowy
        if (-not $byl) { try { [System.IO.Directory]::Delete($Folder, $false) } catch { } }
        $niezgodne | Select-Object -First 10 | ForEach-Object { Zapisz "  Niezgodny z MANIFEST.json: $_" }
        Koniec 3 "$($niezgodne.Count) plików paczki nie zgadza się z MANIFEST.json (podmienione albo uszkodzone). Nic nie zmieniono w $Folder."
    }
    Zapisz "Sprawdzono i skopiowano do folderu tymczasowego: $($doInstalacji.Count) plików ($([math]::Round($bajtyRazem / 1MB, 1)) MB)."

    # 2. Poprzedni spis (do usunięcia plików, których nowa wersja już nie ma).
    $staryCele = @()
    $staryHash = @{}
    $plikSpisu = Join-Path $Folder "MANIFEST.json"
    if (Test-Path -LiteralPath $plikSpisu) {
        try {
            foreach ($s in @((Czytaj-Json ([System.IO.File]::ReadAllBytes($plikSpisu))).pliki)) {
                $staryCele += [string]$s.sciezka
                $staryHash[([string]$s.sciezka).ToLowerInvariant()] = [string]$s.sha256
            }
        } catch { Zapisz "Poprzedni MANIFEST.json jest nieczytelny — niczego ze starej wersji nie usuwam." }
    } elseif ($byl -and $staraWersja) {
        Zapisz "Poprzednia instalacja nie ma spisu plików — niczego z niej nie usuwam (pliki spoza paczki są wypisane niżej)."
    }

    # 3. Program nie może działać (blokuje pliki) — także u innego użytkownika tego komputera.
    Zamknij-Program $Folder
    $sprawdzane = @($doInstalacji | ForEach-Object { $_.Docelowy }) + @($staryCele | ForEach-Object { try { Sciezka $Folder $_ } catch { } })
    $zablokowane = @()
    for ($proba = 0; $proba -lt 3; $proba++) {
        $zablokowane = @($sprawdzane | Where-Object { Zablokowany $_ })
        if ($zablokowane.Count -eq 0) { break }
        Start-Sleep -Seconds 2
    }
    if ($zablokowane.Count -gt 0) {
        Usun $tymczasowy
        $zablokowane | Select-Object -First 5 | ForEach-Object { Zapisz "  Zajęty: $_" }
        Koniec 5 "Pliki programu są w użyciu (Amadeusz działa, może u innego użytkownika?). Zamknij go i powtórz instalację. Nic nie zmieniono."
    }

    # 4. Na miejsce.
    $nowe = 0; $zmienione = 0; $bezZmian = 0
    foreach ($p in $doInstalacji) {
        $poprzedni = $staryHash[$p.Cel.ToLowerInvariant()]
        if (Test-Path -LiteralPath $p.Docelowy) {
            if ($poprzedni -and $poprzedni -ieq $p.Sha) { $bezZmian++ } else { $zmienione++ }
            Usun $p.Docelowy
        } else { $nowe++ }
        New-Item -ItemType Directory -Force (Split-Path $p.Docelowy -Parent) | Out-Null
        [System.IO.File]::Move($p.Tymczasowy, $p.Docelowy)
    }
    Zapisz "Pliki programu: nowe $nowe, zmienione $zmienione, bez zmian $bezZmian."

    # 5. Pliki poprzedniej wersji, których nie ma w nowej (np. wycofane umiejętności) — tylko te z poprzedniego spisu.
    $usuniete = @()
    $folderyPoUsunieciu = @()
    foreach ($s in $staryCele) {
        if ($cele.Contains(($s -replace '\\', '/'))) { continue }
        try { $pelna = Sciezka $Folder $s } catch { Zapisz "  Pomijam w starym spisie: $($_.Exception.Message)"; continue }
        if (Test-Path -LiteralPath $pelna) {
            Usun $pelna
            $usuniete += $s
            $folderyPoUsunieciu += Split-Path $pelna -Parent
        }
    }
    Usun-PusteFoldery $Folder $folderyPoUsunieciu
    if ($usuniete.Count -gt 0) {
        Zapisz "Usunięto pliki poprzedniej wersji, których nie ma w nowej: $($usuniete.Count)"
        $usuniete | Select-Object -First 30 | ForEach-Object { Zapisz "  - $_" }
        if ($usuniete.Count -gt 30) { Zapisz "  … i $($usuniete.Count - 30) innych" }
    }

    # 6. Spis zainstalowanych plików (ścieżki względem folderu programu, „/”): do usuwania przy następnej aktualizacji
    #    i przy odinstalowaniu oraz do sprawdzania przez program, czy pliki są z paczki.
    $sb = New-Object System.Text.StringBuilder
    [void]$sb.Append("{`r`n  `"format`": 1,`r`n  `"wersja`": " + (Json-Tekst $nowaWersja) + ",`r`n")
    [void]$sb.Append("  `"zainstalowano`": " + (Json-Tekst (Get-Date).ToString("yyyy-MM-ddTHH:mm:sszzz")) + ",`r`n")
    [void]$sb.Append("  `"paczka_manifest_sha256`": " + (Json-Tekst $ManifestSha256.ToLowerInvariant()) + ",`r`n  `"pliki`": [`r`n")
    $pierwszy = $true
    foreach ($p in ($doInstalacji | Sort-Object Cel)) {
        if (-not $pierwszy) { [void]$sb.Append(",`r`n") }
        $pierwszy = $false
        [void]$sb.Append("    { `"sciezka`": " + (Json-Tekst $p.Cel) + ", `"sha256`": `"" + $p.Sha + "`", `"rozmiar`": " + $p.Rozmiar + " }")
    }
    [void]$sb.Append("`r`n  ]`r`n}`r`n")
    [System.IO.File]::WriteAllText($plikSpisu, $sb.ToString(), $utf8BezBom)

    Usun $tymczasowy
    Policjant $Folder "po kopiowaniu"

    # 7. Pliki spoza paczki zostają (nie są nasze) — tylko je wypisujemy.
    $obce = @((Elementy $Folder) | Where-Object { $_ -is [System.IO.FileInfo] } | ForEach-Object {
            $_.FullName.Substring($Folder.Length + 1) -replace '\\', '/'
        } | Where-Object { $_ -ine "MANIFEST.json" -and -not $cele.Contains($_) })
    if ($obce.Count -gt 0) {
        Zapisz "W folderze programu są pliki spoza paczki ($($obce.Count)) — zostają, np.:"
        $obce | Select-Object -First 10 | ForEach-Object { Zapisz "  $_" }
    }

    if (-not ((Wewnatrz $Folder $env:ProgramFiles) -or ($env:ProgramW6432 -and (Wewnatrz $Folder $env:ProgramW6432)))) {
        Ostrzez-OUprawnieniach $Folder
    }

    if (-not $BezUAC) {
        Zapisz-WpisAplikacji $Folder $nowaWersja $bajtyRazem
        Zapisz "Wpis w Ustawienia → Aplikacje: Amadeusz (LokalneAI) $nowaWersja."
    } else {
        Zapisz "Próba (-BezUAC): bez wpisu w Ustawienia → Aplikacje (HKLM)."
    }
    Koniec 0
} catch {
    Koniec 1 ($_.Exception.Message + " (" + $_.InvocationInfo.PositionMessage.Split("`n")[0].Trim() + ")")
}
