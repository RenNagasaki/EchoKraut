# Follows dalamud.log and prints every "EKTEST <id> ..." line; ends after "EKTEST <id> done".
# Re-opens the file when it shrinks (Dalamud rotates it to dalamud.old.log). Windows PowerShell 5.1.
# A dalamud_appcrash_*.log written since the run start ends the watch: one crash line, orphans.ps1 -Kill
# on the install root, one crash-cleanup line. Exit 0 = done, 2 = watch-timeout, 4 = game crash.
param(
    [Parameter(Mandatory = $true)][string]$Id,
    [int]$TimeoutMinutes = 600,
    [string]$Since = "",
    [string]$CrashDir = (Join-Path $env:APPDATA "XIVLauncher"),
    [string]$DalamudLog = (Join-Path $env:APPDATA "XIVLauncher\dalamud.log"),
    [string]$InstallRoot = "E:\EkE2E"
)
$ErrorActionPreference = "Stop"
$log = $DalamudLog
$needle = "EKTEST $Id "
$doneNeedle = "EKTEST $Id done "
$tailStart = (Get-Date).ToUniversalTime()
$deadline = (Get-Date).AddMinutes($TimeoutMinutes)

function Read-FirstLine([string]$path) {
    $fs = [System.IO.File]::Open($path, "Open", "Read", "ReadWrite")
    try {
        $sr = New-Object System.IO.StreamReader($fs)
        return [string]$sr.ReadLine()
    } finally { $fs.Dispose() }
}

# Dalamud lines start with "yyyy-MM-dd HH:mm:ss.fff zzz"; the Windows clock, like the crash files.
function Find-RunStart {
    $oldLog = Join-Path (Split-Path -Parent $log) "dalamud.old.log"
    foreach ($path in @($oldLog, $log)) {
        if (-not (Test-Path -LiteralPath $path)) { continue }
        $fs = [System.IO.File]::Open($path, "Open", "Read", "ReadWrite")
        try {
            $sr = New-Object System.IO.StreamReader($fs)
            while ($null -ne ($line = $sr.ReadLine())) {
                if ($line.IndexOf($needle) -lt 0 -or $line.Length -lt 30) { continue }
                $stamp = [DateTimeOffset]::MinValue
                if ([DateTimeOffset]::TryParseExact($line.Substring(0, 30), "yyyy-MM-dd HH:mm:ss.fff zzz",
                        [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::None, [ref]$stamp)) {
                    return $stamp.UtcDateTime
                }
            }
        } finally { $fs.Dispose() }
    }
    return $null
}

$runStart = Find-RunStart
if ($null -eq $runStart -and $Since) {
    $runStart = [DateTimeOffset]::Parse($Since, [Globalization.CultureInfo]::InvariantCulture).UtcDateTime
}
if ($null -eq $runStart) { $runStart = $tailStart }

function Test-Crash {
    if (-not (Test-Path -LiteralPath $CrashDir)) { return }
    $crash = Get-ChildItem -LiteralPath $CrashDir -Filter "dalamud_appcrash_*.log" -File -ErrorAction SilentlyContinue |
             Where-Object { $_.LastWriteTimeUtc -ge $runStart } | Sort-Object LastWriteTimeUtc | Select-Object -First 1
    if ($null -eq $crash) { return }
    $first = ""
    try { $first = (Read-FirstLine $crash.FullName).Trim() } catch { $first = "(unreadable: $($_.Exception.Message))" }
    Write-Output "EKTEST $Id crash $($crash.Name): $first"
    $result = ""
    try {
        $out = @(& (Join-Path $PSScriptRoot "orphans.ps1") -InstallRoot $InstallRoot -Kill)
        $result = "$($out[-1])".Trim()
    } catch { $result = "FAIL orphans.ps1: $($_.Exception.Message)" }
    Write-Output "EKTEST $Id crash-cleanup $result; restore the config with tools/e2e/restore.sh"
    exit 4
}

$pos = (Get-Item $log).Length   # only lines written from now on
$rest = ""
while ((Get-Date) -lt $deadline) {
    $len = (Get-Item $log).Length
    if ($len -lt $pos) { $pos = 0; $rest = "" }   # rotated
    if ($len -gt $pos) {
        $fs = [System.IO.File]::Open($log, "Open", "Read", "ReadWrite")
        try {
            $fs.Seek($pos, "Begin") | Out-Null
            $buf = New-Object byte[] ($len - $pos)
            $n = $fs.Read($buf, 0, $buf.Length)
            $pos += $n
            $text = $rest + [System.Text.Encoding]::UTF8.GetString($buf, 0, $n)
        } finally { $fs.Dispose() }
        $lines = $text -split "`n"
        $rest = $lines[-1]
        foreach ($line in $lines[0..($lines.Length - 2)]) {
            $i = $line.IndexOf($needle)
            if ($i -ge 0) {
                Write-Output $line.Substring($i).TrimEnd()
                if ($line.IndexOf($doneNeedle) -ge 0) { exit 0 }
            }
        }
    }
    Test-Crash
    Start-Sleep -Milliseconds 500
}
Write-Output "EKTEST $Id watch-timeout after $TimeoutMinutes min"
exit 2
