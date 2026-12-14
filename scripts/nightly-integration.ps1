# Owner rule 2026-12-14: the full integration suite runs once a day, at night, on the local machine, and not after every task
# (docs/AGENT.md section 4). Windows Task Scheduler starts this script; no AI is involved.
#
#   powershell -ExecutionPolicy Bypass -File scripts/nightly-integration.ps1 -Install     set up, or update, the nightly task
#   powershell -ExecutionPolicy Bypass -File <root>/nightly-integration.ps1               run now
#
# <root> is the folder ProtoDrop-nightly next to the main checkout. It holds a copy of this script, its own clone of the
# repository in src (always reset to origin/develop, so never work there), logs, and last-result.json.
param(
    [switch]$Install,
    [string]$At = '02:30',
    [string]$Filter = '',
    [int]$MaxWaitMinutes = 180,
    [int]$MaxRunMinutes = 240
)

$ErrorActionPreference = 'Stop'
$taskName = 'ProtoDrop nightly integration tests'

if ($Install) {
    $common = git -C $PSScriptRoot rev-parse --path-format=absolute --git-common-dir
    $url = git -C $PSScriptRoot remote get-url origin
    $root = Join-Path (Split-Path (Split-Path $common)) 'ProtoDrop-nightly'
    New-Item -ItemType Directory -Force $root | Out-Null
    Copy-Item $PSCommandPath $root -Force
    if (-not (Test-Path "$root\src")) {
        git clone --quiet --branch develop $url "$root\src"
        if ($LASTEXITCODE -ne 0) { throw 'git clone failed' }
    }
    $action = New-ScheduledTaskAction -Execute 'powershell.exe' -WorkingDirectory $root `
        -Argument "-NoProfile -NonInteractive -WindowStyle Hidden -ExecutionPolicy Bypass -File `"$root\nightly-integration.ps1`""
    $settings = New-ScheduledTaskSettingsSet -WakeToRun -MultipleInstances IgnoreNew -ExecutionTimeLimit (New-TimeSpan -Hours 8)
    # Docker Desktop needs the user's own session, so the task runs only while this user is signed in (a locked screen is fine).
    $principal = New-ScheduledTaskPrincipal -UserId "$env:USERDOMAIN\$env:USERNAME" -LogonType Interactive -RunLevel Limited
    Register-ScheduledTask -TaskName $taskName -Action $action -Settings $settings -Principal $principal -Force `
        -Trigger (New-ScheduledTaskTrigger -Daily -At $At) `
        -Description 'Runs the full ProtoDrop integration suite on develop. Result: last-result.json in the working folder.' | Out-Null
    Write-Output "Installed '$taskName', daily at $At, in $root"
    return
}

$src = "$PSScriptRoot\src"
if (-not (Test-Path "$src\.git")) { throw "No clone in $src. Run scripts/nightly-integration.ps1 -Install from the repository first." }
$logs = New-Item -ItemType Directory -Force "$PSScriptRoot\logs"
Get-ChildItem $logs -Filter *.log | Where-Object { $_.LastWriteTime -lt (Get-Date).AddDays(-30) } | Remove-Item
$started = Get-Date
$log = Join-Path $logs ($started.ToString('yyyy-MM-dd_HHmm') + '.log')
$commit = $null

function Save-Result([string]$Result, [string]$Detail) {
    $finished = $null
    if ($Result -ne 'running') { $finished = (Get-Date).ToString('s') }
    [ordered]@{
        result = $Result; detail = $Detail; commit = $script:commit; filter = $Filter
        started = $started.ToString('s'); finished = $finished; log = $log
    } | ConvertTo-Json | Out-File "$PSScriptRoot\last-result.json" -Encoding utf8
    Write-Output "${Result}: $Detail"
}

# Runs a command with all output in the log and returns its exit code; stops only the process tree it started.
function Invoke-Logged([string]$Command, [int]$Minutes) {
    $p = Start-Process cmd.exe -ArgumentList "/d /s /c `"$Command >> `"$log`" 2>&1`"" -WorkingDirectory $src -WindowStyle Hidden -PassThru
    $null = $p.Handle # keeps the exit code readable after the process ends
    if (-not $p.WaitForExit($Minutes * 60000)) {
        taskkill /T /F /PID $p.Id | Out-Null
        throw "stopped after $Minutes minutes: $Command"
    }
    return $p.ExitCode
}

# Two integration runs at once have hung Docker on this machine.
function Test-OtherRun {
    [bool](Get-CimInstance Win32_Process -Filter "Name='dotnet.exe' OR Name='testhost.exe'" |
        Where-Object { $_.CommandLine -match 'wa\.api\.integration' })
}

$startedDocker = $false
try {
    Save-Result 'running' 'started'
    while (Test-OtherRun) {
        if ((Get-Date) -gt $started.AddMinutes($MaxWaitMinutes)) {
            Save-Result 'skipped' "another integration run was still busy after $MaxWaitMinutes minutes"
            exit 2
        }
        Start-Sleep -Seconds 60
    }

    if ((Invoke-Logged 'docker info' 2) -ne 0) {
        $startedDocker = $true
        if ((Invoke-Logged 'docker desktop start' 10) -ne 0) { throw 'Docker Desktop did not start' }
    }

    if ((Invoke-Logged 'git -c credential.helper= fetch --quiet origin develop' 10) -ne 0) { throw 'git fetch failed' }
    if ((Invoke-Logged 'git checkout --quiet --force --detach FETCH_HEAD' 5) -ne 0) { throw 'git checkout failed' }
    $commit = git -C $src log -1 --format='%h %s'
    Save-Result 'running' 'tests started'

    $command = 'dotnet test tests/wa.api.integration --nologo'
    if ($Filter) { $command += " --filter `"$Filter`"" }
    $code = Invoke-Logged $command $MaxRunMinutes
    $summary = Get-Content $log | Where-Object { $_ -match 'Failed:\s+\d+.*Passed:\s+\d+' } | Select-Object -Last 1
    if ($code -eq 0 -and $summary) { Save-Result 'passed' $summary.Trim(); $exit = 0 }
    elseif ($summary) { Save-Result 'failed' $summary.Trim(); $exit = 1 }
    else { Save-Result 'error' "no tests ran (exit code $code), see the log"; $exit = 1 }
}
catch {
    Save-Result 'error' $_.Exception.Message
    $exit = 1
}
finally {
    if ($startedDocker) { docker desktop stop | Out-Null }
}
exit $exit
