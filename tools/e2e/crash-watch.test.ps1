# Self-test of the crash path of tail-ektest.ps1 + orphans.ps1 -Kill. Uses only temp folders and
# processes it starts itself; never the real install root, the game or dalamud.log.
# Usage: powershell -ExecutionPolicy Bypass -File crash-watch.test.ps1   exit 0 = pass.
$ErrorActionPreference = "Stop"
$id = "crashtest$(Get-Random)"
$base = Join-Path $env:TEMP "ek-crash-watch-$([guid]::NewGuid().ToString('N'))"
$root = Join-Path $base "root"
$engineDir = Join-Path $root "echokrautts"
$crashDir = Join-Path $base "crash"
$dalamudLog = Join-Path $base "dalamud.log"
$childPidFile = Join-Path $base "child.pid"
$tailOut = Join-Path $base "tail.out"
$tailErr = Join-Path $base "tail.err"
$started = New-Object System.Collections.ArrayList
$failures = New-Object System.Collections.ArrayList

function Fail([string]$msg) { [void]$failures.Add($msg) }
function Test-Alive($process) { $process.Refresh(); -not $process.HasExited }
function Wait-Until([scriptblock]$cond, [int]$seconds) {
    $deadline = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $deadline) { if (& $cond) { return $true }; Start-Sleep -Milliseconds 200 }
    return [bool](& $cond)
}
function Start-Ps([string]$arguments, [hashtable]$extra = @{}) {
    $p = Start-Process -FilePath "powershell.exe" -ArgumentList $arguments -WindowStyle Hidden -PassThru @extra
    $null = $p.Handle
    [void]$started.Add($p)
    return $p
}

try {
    New-Item -ItemType Directory -Force -Path $engineDir, $crashDir | Out-Null
    New-Item -ItemType File -Force -Path $dalamudLog | Out-Null

    $sleepScript = Join-Path $base "sleep.ps1"
    Set-Content -LiteralPath $sleepScript -Encoding ASCII -Value 'Start-Sleep -Seconds 600'
    $parentScript = Join-Path $engineDir "parent.ps1"
    Set-Content -LiteralPath $parentScript -Encoding ASCII -Value @(
        'param([string]$SleepScript, [string]$PidFile)',
        '$c = Start-Process -FilePath powershell.exe -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$SleepScript`"" -WindowStyle Hidden -PassThru',
        'Set-Content -LiteralPath $PidFile -Encoding ASCII -Value $c.Id',
        'Start-Sleep -Seconds 600'
    )

    $parent = Start-Ps "-NoProfile -ExecutionPolicy Bypass -File `"$parentScript`" -SleepScript `"$sleepScript`" -PidFile `"$childPidFile`""
    if (-not (Wait-Until { (Test-Path -LiteralPath $childPidFile) -and (Get-Content -LiteralPath $childPidFile) } 30)) {
        throw "the root process did not start its child within 30 s"
    }
    $childId = [int](Get-Content -LiteralPath $childPidFile | Select-Object -First 1)
    $child = Get-Process -Id $childId
    $null = $child.Handle
    [void]$started.Add($child)
    $outside = Start-Ps "-NoProfile -ExecutionPolicy Bypass -File `"$sleepScript`""

    $since = Get-Date
    $old = Join-Path $crashDir "dalamud_appcrash_old.log"
    Set-Content -LiteralPath $old -Encoding ASCII -Value "old crash before the run"
    (Get-Item -LiteralPath $old).LastWriteTime = $since.AddHours(-1)

    $tailScript = Join-Path $PSScriptRoot "tail-ektest.ps1"
    $tailArgs = "-NoProfile -ExecutionPolicy Bypass -File `"$tailScript`" -Id $id -TimeoutMinutes 2" +
                " -Since `"$($since.ToString('o'))`" -CrashDir `"$crashDir`" -DalamudLog `"$dalamudLog`" -InstallRoot `"$root`""
    $tail = Start-Ps $tailArgs @{ RedirectStandardOutput = $tailOut; RedirectStandardError = $tailErr }

    Start-Sleep -Seconds 3
    if ($tail.HasExited) { throw "tail-ektest.ps1 ended before the crash file existed (exit $($tail.ExitCode)): $(Get-Content -Raw $tailOut) $(Get-Content -Raw $tailErr)" }

    $newName = "dalamud_appcrash_20990101_000000_000_1.log"
    Set-Content -LiteralPath (Join-Path $crashDir $newName) -Encoding ASCII -Value @("Unhandled native exception occurred at test", "Code: C0000005")

    if (-not $tail.WaitForExit(60000)) { throw "tail-ektest.ps1 did not end within 60 s after the crash file" }
    $exit = $tail.ExitCode
    $out = @(Get-Content -LiteralPath $tailOut)
    $err = (Get-Content -Raw -LiteralPath $tailErr)

    $crashLines = @($out | Where-Object { $_ -like "EKTEST $id crash *" })
    $expected = "EKTEST $id crash ${newName}: Unhandled native exception occurred at test"
    if ($crashLines.Count -ne 1) { Fail "expected exactly one crash line, got $($crashLines.Count)" }
    elseif ($crashLines[0] -ne $expected) { Fail "crash line was '$($crashLines[0])', expected '$expected'" }
    $cleanup = @($out | Where-Object { $_ -like "EKTEST $id crash-cleanup OK *; restore the config with tools/e2e/restore.sh" })
    if ($cleanup.Count -ne 1) { Fail "expected one 'crash-cleanup OK ...' line" }
    if ($exit -ne 4) { Fail "exit code was $exit, expected 4" }
    if (Test-Alive $parent) { Fail "root process $($parent.Id) still alive" }
    if (Test-Alive $child) { Fail "child of the root process $childId still alive" }
    if (-not (Test-Alive $outside)) { Fail "process outside the root $($outside.Id) was killed" }

    "--- tail-ektest.ps1 output (exit $exit) ---"
    $out
    if ($err) { "--- stderr ---"; $err }
} catch {
    Fail "test error: $($_.Exception.Message)"
} finally {
    # Process objects hold a handle, so a reused pid is never hit.
    foreach ($p in $started) { try { if (-not $p.HasExited) { $p.Kill() } } catch { } }
    Start-Sleep -Milliseconds 500
    Remove-Item -LiteralPath $base -Recurse -Force -ErrorAction SilentlyContinue
}

if ($failures.Count -gt 0) {
    $failures | ForEach-Object { "FAIL $_" }
    exit 1
}
"PASS crash-watch: one crash line, crash-cleanup, exit 4, root tree gone, outside process alive"
exit 0
