# Lists processes left from an E2E install root: image or command line under <root>\echokrautts or
# <root>\EchokrautLocalInstaller, plus all their descendants (the interpreters run from uv's python folder).
# Exit 0 = none, 1 = some found (listed). Read-only without -Kill.
# -Kill: taskkill /T /F every top-most process of that set, wait up to 10 s, list what is left;
# exit 0 only when nothing is left. Never touches anything outside the set, never the game.
param(
    [Parameter(Mandatory = $true)][string]$InstallRoot,
    [switch]$Kill
)

$root = $InstallRoot.TrimEnd('\')
$folders = @("$root\echokrautts\", "$root\EchokrautLocalInstaller\")
$gameImages = @("ffxiv_dx11.exe", "ffxiv.exe")

function Get-RootTree {
    $all = @(Get-CimInstance Win32_Process)
    $owned = @($all | Where-Object {
        $p = $_
        $folders | Where-Object { ($p.ExecutablePath -and $p.ExecutablePath.StartsWith($_, 'OrdinalIgnoreCase')) -or
                                  ($p.CommandLine -and $p.CommandLine.IndexOf($_, [StringComparison]::OrdinalIgnoreCase) -ge 0) }
    })
    $ids = New-Object 'System.Collections.Generic.HashSet[int]'
    $queue = New-Object 'System.Collections.Generic.Queue[object]'
    $owned | ForEach-Object { $queue.Enqueue($_) }
    while ($queue.Count -gt 0) {
        $p = $queue.Dequeue()
        if (-not $ids.Add([int]$p.ProcessId)) { continue }
        $all | Where-Object { $_.ParentProcessId -eq $p.ProcessId -and $_.CreationDate -ge $p.CreationDate } | ForEach-Object { $queue.Enqueue($_) }
    }
    return @($all | Where-Object { $ids.Contains([int]$_.ProcessId) } | Where-Object { $_.ProcessId -ne $PID })
}

function Format-Left($p) { "LEFT pid=$($p.ProcessId) parent=$($p.ParentProcessId) start=$($p.CreationDate) $($p.ExecutablePath)" }

$left = @(Get-RootTree)
if ($left.Count -eq 0) { "OK   no process left from $InstallRoot"; exit 0 }
$left | ForEach-Object { Format-Left $_ }
if (-not $Kill) { exit 1 }

$found = @{}
$left | ForEach-Object { $found["$($_.ProcessId)|$($_.CreationDate.Ticks)"] = $true }
$foundIds = @($left | ForEach-Object { [int]$_.ProcessId })
$tops = @($left | Where-Object { $foundIds -notcontains [int]$_.ParentProcessId } |
          Where-Object { $gameImages -notcontains ([string]$_.Name).ToLowerInvariant() })
foreach ($t in $tops) {
    $r = & cmd /c "taskkill /PID $($t.ProcessId) /T /F 2>&1"
    "KILL pid=$($t.ProcessId) $((@($r) | Where-Object { $_ }) -join ' ')"
}

# Children lose their parent link once it is gone, so the original (pid, start) pairs are
# tracked besides a fresh selection.
$deadline = (Get-Date).AddSeconds(10)
do {
    Start-Sleep -Milliseconds 500
    $survivors = @(Get-CimInstance Win32_Process | Where-Object { $found.ContainsKey("$($_.ProcessId)|$($_.CreationDate.Ticks)") })
    $survivorIds = @($survivors | ForEach-Object { [int]$_.ProcessId })
    $remaining = @($survivors) + @(Get-RootTree | Where-Object { $survivorIds -notcontains [int]$_.ProcessId })
} while ($remaining.Count -gt 0 -and (Get-Date) -lt $deadline)

if ($remaining.Count -eq 0) { "OK   no process left from $InstallRoot (killed $($left.Count))"; exit 0 }
$remaining | ForEach-Object { Format-Left $_ }
"FAIL $($remaining.Count) process(es) left from $InstallRoot after kill"
exit 1
