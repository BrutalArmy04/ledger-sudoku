<#
.SYNOPSIS
    Starts, checks, or stops the local Ledger Sudoku backend stack
    (SQL LocalDB + EF migrations, Azurite, ASP.NET Core API, Azure Functions).
.DESCRIPTION
    RAM-conscious, idempotent, PowerShell 5.1 compatible.
    Tracks only processes spawned by this script in
    %LOCALAPPDATA%\ledger-sudoku-dev\state.json and validates process start times
    before stopping so unrelated processes are never touched.
#>
[CmdletBinding()]
param(
    [ValidateSet('Start', 'Stop', 'Status')]
    [string]$Action = 'Start',

    [switch]$SkipMigrations,

    [switch]$SkipSeed,

    [switch]$Force
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$RepoRoot = Split-Path -Parent $PSScriptRoot
$StateDir = Join-Path $env:LOCALAPPDATA 'ledger-sudoku-dev'
$StateFile = Join-Path $StateDir 'state.json'
$LogDir = Join-Path $StateDir 'logs'
$AzuriteDir = Join-Path $env:LOCALAPPDATA 'ledger-sudoku-azurite'

$ApiBaseUrl = 'http://localhost:5100'
$FuncBaseUrl = 'http://localhost:7071'
$Ports = @{
    azurite   = 10000
    api       = 5100
    functions = 7071
}
$Tiers = @('Easy', 'Medium', 'Hard', 'Expert', 'Master')

$MinFreeRamWarnGB = 1.5
$MinFreeRamAbortGB = 0.8
$RefillTimeoutSec = 90
$DailySeedTimeoutSec = 30

function Get-RamInfo {
    $os = Get-CimInstance -ClassName Win32_OperatingSystem
    return [pscustomobject]@{
        TotalGB = [math]::Round(($os.TotalVisibleMemorySize / 1MB), 2)
        FreeGB  = [math]::Round(($os.FreePhysicalMemory / 1MB), 2)
    }
}

function Get-PortListenerPid {
    param([int]$Port)
    $conn = Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue |
        Select-Object -First 1
    if ($null -eq $conn) { return $null }
    return [int]$conn.OwningProcess
}

function Read-State {
    if (-not (Test-Path -LiteralPath $StateFile)) {
        return @{}
    }
    try {
        $raw = Get-Content -LiteralPath $StateFile -Raw -ErrorAction Stop
        if ([string]::IsNullOrWhiteSpace($raw)) { return @{} }
        $parsed = $raw | ConvertFrom-Json
        $map = @{}
        foreach ($prop in $parsed.PSObject.Properties) {
            $map[$prop.Name] = $prop.Value
        }
        return $map
    }
    catch {
        Write-Warning "Could not parse state file '$StateFile'; treating as empty."
        return @{}
    }
}

function Write-State {
    param([hashtable]$State)
    if (-not (Test-Path -LiteralPath $StateDir)) {
        New-Item -ItemType Directory -Path $StateDir -Force | Out-Null
    }
    if ($State.Count -eq 0) {
        if (Test-Path -LiteralPath $StateFile) {
            Remove-Item -LiteralPath $StateFile -Force -ErrorAction SilentlyContinue
        }
        return
    }
    $json = $State | ConvertTo-Json -Depth 5
    Set-Content -LiteralPath $StateFile -Value $json -Encoding UTF8
}

function Test-ManagedProcessAlive {
    param($Entry)
    if ($null -eq $Entry) { return $false }
    $proc = Get-Process -Id ([int]$Entry.Pid) -ErrorAction SilentlyContinue
    if ($null -eq $proc) { return $false }
    try {
        if ($proc.HasExited) { return $false }
        $actualStart = $proc.StartTime.ToUniversalTime()
        $recordedStart = [DateTime]::Parse(
            [string]$Entry.StartTimeUtc,
            [System.Globalization.CultureInfo]::InvariantCulture,
            [System.Globalization.DateTimeStyles]::RoundtripKind
        ).ToUniversalTime()
        $deltaSec = [math]::Abs(($actualStart - $recordedStart).TotalSeconds)
        return ($deltaSec -le 2.0)
    }
    catch {
        return $false
    }
}

function Stop-ProcessTree {
    param([int]$ProcessId)
    & taskkill /PID $ProcessId /T /F 2>&1 | Out-Null
    for ($i = 0; $i -lt 20; $i++) {
        $p = Get-Process -Id $ProcessId -ErrorAction SilentlyContinue
        if ($null -eq $p) { break }
        Start-Sleep -Milliseconds 250
    }
}

function Invoke-HttpProbe {
    param(
        [string]$Url,
        [string]$Method = 'GET',
        [string]$Body = $null,
        [int]$TimeoutSec = 10
    )
    try {
        $params = @{
            Uri             = $Url
            Method          = $Method
            UseBasicParsing = $true
            TimeoutSec      = $TimeoutSec
            ErrorAction     = 'Stop'
        }
        if (-not [string]::IsNullOrEmpty($Body)) {
            $params['ContentType'] = 'application/json'
            $params['Body'] = $Body
        }
        $resp = Invoke-WebRequest @params
        $json = $null
        if (-not [string]::IsNullOrWhiteSpace($resp.Content)) {
            try { $json = $resp.Content | ConvertFrom-Json } catch { $json = $null }
        }
        return [pscustomobject]@{
            StatusCode = [int]$resp.StatusCode
            Content    = $resp.Content
            Json       = $json
            Error      = $null
        }
    }
    catch [System.Net.WebException] {
        $webResp = $_.Exception.Response
        if ($null -ne $webResp) {
            $code = [int]$webResp.StatusCode
            $content = ''
            try {
                $stream = $webResp.GetResponseStream()
                if ($null -ne $stream) {
                    $reader = New-Object System.IO.StreamReader($stream)
                    $content = $reader.ReadToEnd()
                    $reader.Close()
                }
            }
            catch { }
            $json = $null
            if (-not [string]::IsNullOrWhiteSpace($content)) {
                try { $json = $content | ConvertFrom-Json } catch { $json = $null }
            }
            return [pscustomobject]@{
                StatusCode = $code
                Content    = $content
                Json       = $json
                Error      = $_.Exception.Message
            }
        }
        return [pscustomobject]@{
            StatusCode = 0
            Content    = ''
            Json       = $null
            Error      = $_.Exception.Message
        }
    }
    catch {
        return [pscustomobject]@{
            StatusCode = 0
            Content    = ''
            Json       = $null
            Error      = $_.Exception.Message
        }
    }
}

function Read-LogLinesSafe {
    param([string]$Path)
    if ([string]::IsNullOrWhiteSpace($Path) -or -not (Test-Path -LiteralPath $Path)) {
        return @()
    }
    $lines = New-Object System.Collections.Generic.List[string]
    $fs = $null
    $sr = $null
    try {
        $fs = New-Object System.IO.FileStream(
            $Path,
            [System.IO.FileMode]::Open,
            [System.IO.FileAccess]::Read,
            [System.IO.FileShare]::ReadWrite
        )
        $sr = New-Object System.IO.StreamReader($fs)
        while (-not $sr.EndOfStream) {
            $lines.Add($sr.ReadLine())
        }
    }
    catch {
        return @()
    }
    finally {
        if ($null -ne $sr) { $sr.Close() }
        if ($null -ne $fs) { $fs.Close() }
    }
    return $lines.ToArray()
}

function Test-RefillInFlight {
    param([string]$LogPath)
    $lines = Read-LogLinesSafe -Path $LogPath
    if ($lines.Count -eq 0) { return $false }

    $lastExecuting = -1
    $lastExecuted = -1
    for ($i = 0; $i -lt $lines.Count; $i++) {
        if ($lines[$i] -match "Executing 'Functions\.RefillPuzzleBank'") {
            $lastExecuting = $i
        }
        elseif ($lines[$i] -match "Executed 'Functions\.RefillPuzzleBank'") {
            $lastExecuted = $i
        }
    }
    return ($lastExecuting -ge 0 -and $lastExecuted -lt $lastExecuting)
}

function Wait-RefillCompletion {
    param(
        [string]$LogPath,
        [int]$TimeoutSeconds = 90
    )
    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    while ([DateTime]::UtcNow -lt $deadline) {
        if (-not (Test-RefillInFlight -LogPath $LogPath)) {
            return $true
        }
        Start-Sleep -Seconds 1
    }
    return $false
}

function Test-LocalSettingsConfig {
    $examplePath = Join-Path $RepoRoot 'functions\local.settings.example.json'
    $localPath = Join-Path $RepoRoot 'functions\local.settings.json'

    if (-not (Test-Path -LiteralPath $examplePath)) {
        throw "Expected template file not found: $examplePath"
    }

    if (-not (Test-Path -LiteralPath $localPath)) {
        Copy-Item -LiteralPath $examplePath -Destination $localPath -Force
        Write-Host "[NOTICE] Created functions\local.settings.json from functions\local.settings.example.json (git-ignored)." -ForegroundColor Cyan
        return
    }

    $exampleJson = Get-Content -LiteralPath $examplePath -Raw | ConvertFrom-Json
    $localJson = Get-Content -LiteralPath $localPath -Raw | ConvertFrom-Json

    $missing = New-Object System.Collections.Generic.List[string]
    foreach ($sectionName in @('Values', 'ConnectionStrings')) {
        $exSection = $exampleJson.$sectionName
        if ($null -eq $exSection) { continue }
        $locSection = $localJson.$sectionName
        $locKeys = @()
        if ($null -ne $locSection) {
            $locKeys = @($locSection.PSObject.Properties | ForEach-Object { $_.Name })
        }
        foreach ($prop in $exSection.PSObject.Properties) {
            if ($locKeys -notcontains $prop.Name) {
                $missing.Add("$sectionName.$($prop.Name)")
            }
        }
    }

    if ($missing.Count -gt 0) {
        Write-Host ("[WARN] functions\local.settings.json is missing key(s) present in local.settings.example.json: " + ($missing -join ', ') + ". Existing file was NOT overwritten.") -ForegroundColor Yellow
    }

    if ($null -ne $exampleJson.Values -and $null -ne $localJson.Values) {
        $exValueKeys = @($exampleJson.Values.PSObject.Properties | ForEach-Object { $_.Name })
        $locValueKeys = @($localJson.Values.PSObject.Properties | ForEach-Object { $_.Name })
        if (($exValueKeys -contains 'DailyPuzzleSchedule') -and ($locValueKeys -contains 'DailyPuzzleSchedule')) {
            $exSched = [string]$exampleJson.Values.DailyPuzzleSchedule
            $locSched = [string]$localJson.Values.DailyPuzzleSchedule
            if ($locSched -ne $exSched) {
                Write-Host "[WARN] functions\local.settings.json has DailyPuzzleSchedule='$locSched' (local.settings.example.json has '$exSched'). Existing file was NOT overwritten." -ForegroundColor Yellow
            }
        }
    }
}

function Show-StackStatus {
    param([hashtable]$State)

    Write-Host ''
    Write-Host '=== Ledger Sudoku Local Stack Status ===' -ForegroundColor Cyan
    foreach ($name in @('azurite', 'api', 'functions')) {
        $port = $Ports[$name]
        $entry = if ($State.ContainsKey($name)) { $State[$name] } else { $null }
        $managedAlive = Test-ManagedProcessAlive -Entry $entry
        $listenerPid = Get-PortListenerPid -Port $port

        if ($managedAlive -and $null -ne $listenerPid) {
            Write-Host ("  {0,-10} RUNNING  (managed PID {1}, listener PID {2}, port {3})" -f $name, $entry.Pid, $listenerPid, $port) -ForegroundColor Green
        }
        elseif ($null -ne $listenerPid) {
            Write-Host ("  {0,-10} RUNNING  (external PID {1}, port {2} — not managed by dev-local)" -f $name, $listenerPid, $port) -ForegroundColor Yellow
        }
        else {
            Write-Host ("  {0,-10} STOPPED  (port {1})" -f $name, $port) -ForegroundColor DarkGray
        }
    }

    $health = Invoke-HttpProbe -Url "$ApiBaseUrl/api/health" -TimeoutSec 5
    if ($health.StatusCode -eq 200 -and $null -ne $health.Json) {
        Write-Host ("  API health : 200 healthy (version={0}, commit={1}, env={2})" -f $health.Json.version, $health.Json.commit, $health.Json.environment)
    }
    else {
        Write-Host ("  API health : unreachable (HTTP {0})" -f $health.StatusCode) -ForegroundColor Yellow
    }

    $ready = Invoke-HttpProbe -Url "$ApiBaseUrl/api/health/ready" -TimeoutSec 5
    if ($ready.StatusCode -eq 200 -and $null -ne $ready.Json) {
        Write-Host ("  API ready  : 200 {0} (sql={1})" -f $ready.Json.status, $ready.Json.checks.sql)
    }
    else {
        Write-Host ("  API ready  : HTTP {0}" -f $ready.StatusCode) -ForegroundColor Yellow
    }

    $fnHost = Invoke-HttpProbe -Url "$FuncBaseUrl/admin/host/status" -TimeoutSec 5
    if ($fnHost.StatusCode -eq 200 -and $null -ne $fnHost.Json) {
        Write-Host ("  Functions  : 200 {0} (hostId={1}, runtime={2})" -f $fnHost.Json.state, $fnHost.Json.id, $fnHost.Json.version)
    }
    else {
        Write-Host ("  Functions  : HTTP {0}" -f $fnHost.StatusCode) -ForegroundColor Yellow
    }

    $readyTiers = 0
    foreach ($tier in $Tiers) {
        $p = Invoke-HttpProbe -Url "$ApiBaseUrl/api/puzzles/$tier" -TimeoutSec 5
        if ($p.StatusCode -eq 200) { $readyTiers++ }
    }
    Write-Host ("  Puzzle bank: {0}/{1} tiers ready" -f $readyTiers, $Tiers.Count)

    $daily = Invoke-HttpProbe -Url "$ApiBaseUrl/api/daily" -TimeoutSec 5
    if ($daily.StatusCode -eq 200 -and $null -ne $daily.Json) {
        Write-Host ("  Daily      : 200 ({0}, {1}, {2} clues)" -f $daily.Json.date, $daily.Json.difficulty, $daily.Json.clueCount)
    }
    else {
        Write-Host ("  Daily      : HTTP {0}" -f $daily.StatusCode) -ForegroundColor Yellow
    }

    $ram = Get-RamInfo
    Write-Host ("  Memory     : {0} GB free / {1} GB total" -f $ram.FreeGB, $ram.TotalGB)
    Write-Host ("  Logs       : {0}" -f $LogDir)
}

function Invoke-StopAction {
    $state = Read-State
    if ($state.Count -eq 0) {
        Write-Host 'No managed dev-local processes recorded.'
        return
    }

    foreach ($name in @('functions', 'api', 'azurite')) {
        if (-not $state.ContainsKey($name)) { continue }
        $entry = $state[$name]
        if (Test-ManagedProcessAlive -Entry $entry) {
            Stop-ProcessTree -ProcessId ([int]$entry.Pid)
            Write-Host ("Stopped {0} (PID {1})." -f $name, $entry.Pid)
        }
        else {
            Write-Host ("Skipped {0} (PID {1} already exited or PID reused)." -f $name, $entry.Pid)
        }
        $state.Remove($name)
    }

    Write-State -State $state
    Write-Host 'Managed dev-local stack stopped (LocalDB and external processes untouched).'
}

function Invoke-StartAction {
    $ram = Get-RamInfo
    Write-Host ("RAM: {0} GB free / {1} GB total" -f $ram.FreeGB, $ram.TotalGB)
    if ($ram.FreeGB -lt $MinFreeRamAbortGB -and -not $Force) {
        throw ("Free RAM ({0} GB) is below the {1} GB safety floor. Close heavy apps or pass -Force to override." -f $ram.FreeGB, $MinFreeRamAbortGB)
    }
    if ($ram.FreeGB -lt $MinFreeRamWarnGB) {
        Write-Host ("[WARN] Free RAM ({0} GB) is below {1} GB; close unused browser tabs or Docker Desktop before running the client." -f $ram.FreeGB, $MinFreeRamWarnGB) -ForegroundColor Yellow
    }

    foreach ($tool in @('sqllocaldb', 'dotnet', 'func', 'azurite')) {
        if ($null -eq (Get-Command $tool -ErrorAction SilentlyContinue)) {
            throw "Required tool '$tool' was not found on PATH."
        }
    }

    Test-LocalSettingsConfig

    Write-Host 'Ensuring LocalDB instance MSSQLLocalDB is running...'
    & sqllocaldb start MSSQLLocalDB | Out-Null
    if ($LASTEXITCODE -ne 0) {
        throw "sqllocaldb start MSSQLLocalDB failed with exit code $LASTEXITCODE."
    }

    if (-not $SkipMigrations) {
        Write-Host 'Applying EF Core migrations to LedgerSudokuDev...'
        Push-Location $RepoRoot
        try {
            & dotnet tool run dotnet-ef database update --project shared/LedgerSudoku.Core --startup-project api
            if ($LASTEXITCODE -ne 0) {
                throw "dotnet-ef database update failed with exit code $LASTEXITCODE."
            }
        }
        finally {
            Pop-Location
        }
    }

    $state = Read-State
    foreach ($name in @($state.Keys)) {
        if (-not (Test-ManagedProcessAlive -Entry $state[$name])) {
            $state.Remove($name)
        }
    }
    Write-State -State $state

    $needAzurite = (-not $state.ContainsKey('azurite')) -and ($null -eq (Get-PortListenerPid -Port $Ports['azurite']))
    $needApi = (-not $state.ContainsKey('api')) -and ($null -eq (Get-PortListenerPid -Port $Ports['api']))
    $needFunctions = (-not $state.ContainsKey('functions')) -and ($null -eq (Get-PortListenerPid -Port $Ports['functions']))

    if (-not $needAzurite -and -not $state.ContainsKey('azurite')) {
        Write-Host "[WARN] Port $($Ports['azurite']) is already in use by an external process; reusing it (will NOT be stopped by -Action Stop)." -ForegroundColor Yellow
    }
    if (-not $needApi -and -not $state.ContainsKey('api')) {
        Write-Host "[WARN] Port $($Ports['api']) is already in use by an external process; reusing it (will NOT be stopped by -Action Stop)." -ForegroundColor Yellow
    }
    if (-not $needFunctions -and -not $state.ContainsKey('functions')) {
        Write-Host "[WARN] Port $($Ports['functions']) is already in use by an external process; reusing it (will NOT be stopped by -Action Stop)." -ForegroundColor Yellow
    }

    if ($needApi -or $needFunctions) {
        Push-Location $RepoRoot
        try {
            if ($needApi) {
                Write-Host 'Building API project...'
                & dotnet build api/LedgerSudoku.Api.csproj -c Debug --nologo
                if ($LASTEXITCODE -ne 0) { throw "dotnet build api failed with exit code $LASTEXITCODE." }
            }
            if ($needFunctions) {
                Write-Host 'Building Functions project...'
                & dotnet build functions/LedgerSudoku.Functions.csproj -c Debug --nologo
                if ($LASTEXITCODE -ne 0) { throw "dotnet build functions failed with exit code $LASTEXITCODE." }
            }
        }
        finally {
            Pop-Location
        }
    }

    if (-not (Test-Path -LiteralPath $LogDir)) {
        New-Item -ItemType Directory -Path $LogDir -Force | Out-Null
    }
    if (-not (Test-Path -LiteralPath $AzuriteDir)) {
        New-Item -ItemType Directory -Path $AzuriteDir -Force | Out-Null
    }

    # 1. Start Azurite
    if ($needAzurite) {
        $azOut = Join-Path $LogDir 'azurite.out.log'
        $azErr = Join-Path $LogDir 'azurite.err.log'
        Write-Host "Starting Azurite (data dir: $AzuriteDir)..."
        $azProc = Start-Process -FilePath 'cmd.exe' `
            -ArgumentList '/c', "azurite --location `"$AzuriteDir`" --silent" `
            -PassThru -WindowStyle Hidden `
            -RedirectStandardOutput $azOut `
            -RedirectStandardError $azErr

        $state['azurite'] = [pscustomobject]@{
            Name         = 'azurite'
            Pid          = $azProc.Id
            StartTimeUtc = $azProc.StartTime.ToUniversalTime().ToString('o')
            Port         = $Ports['azurite']
            StdOutLog    = $azOut
            StdErrLog    = $azErr
        }
        Write-State -State $state

        $ready = $false
        for ($i = 0; $i -lt 40; $i++) {
            Start-Sleep -Milliseconds 500
            if ($azProc.HasExited) {
                throw "Azurite exited prematurely with code $($azProc.ExitCode). Check $azErr"
            }
            if ($null -ne (Get-PortListenerPid -Port $Ports['azurite'])) {
                $ready = $true
                break
            }
        }
        if (-not $ready) {
            throw "Timed out waiting for Azurite on port $($Ports['azurite']). Check $azErr"
        }
    }
    else {
        Write-Host 'Azurite already running; skipping launch.'
    }

    # 2. Start API
    if ($needApi) {
        $apiOut = Join-Path $LogDir 'api.out.log'
        $apiErr = Join-Path $LogDir 'api.err.log'
        Write-Host "Starting API ($ApiBaseUrl, DevFake messaging)..."
        $apiProc = Start-Process -FilePath 'dotnet' `
            -ArgumentList 'run', '--no-build', '--project', 'api', '--launch-profile', 'http' `
            -WorkingDirectory $RepoRoot `
            -PassThru -WindowStyle Hidden `
            -RedirectStandardOutput $apiOut `
            -RedirectStandardError $apiErr

        $state['api'] = [pscustomobject]@{
            Name         = 'api'
            Pid          = $apiProc.Id
            StartTimeUtc = $apiProc.StartTime.ToUniversalTime().ToString('o')
            Port         = $Ports['api']
            StdOutLog    = $apiOut
            StdErrLog    = $apiErr
        }
        Write-State -State $state

        $ready = $false
        for ($i = 0; $i -lt 60; $i++) {
            Start-Sleep -Milliseconds 500
            if ($apiProc.HasExited) {
                throw "API exited prematurely with code $($apiProc.ExitCode). Check $apiErr"
            }
            $probe = Invoke-HttpProbe -Url "$ApiBaseUrl/api/health/ready" -TimeoutSec 3
            if ($probe.StatusCode -eq 200) {
                $ready = $true
                break
            }
        }
        if (-not $ready) {
            throw "Timed out waiting for API readiness at $ApiBaseUrl/api/health/ready. Check $apiErr"
        }
    }
    else {
        Write-Host 'API already running; skipping launch.'
    }

    # 3. Start Functions (from functions\bin\Debug\net10.0 to match dotnet run Host ID with zero warnings)
    $funcOutLog = if ($state.ContainsKey('functions')) { [string]$state['functions'].StdOutLog } else { $null }
    if ($needFunctions) {
        $funcBinDir = Join-Path $RepoRoot 'functions\bin\Debug\net10.0'
        if (-not (Test-Path -LiteralPath $funcBinDir)) {
            throw "Functions build output directory not found: $funcBinDir"
        }
        $funcOut = Join-Path $LogDir 'functions.out.log'
        $funcErr = Join-Path $LogDir 'functions.err.log'
        $funcOutLog = $funcOut
        Write-Host "Starting Functions host ($FuncBaseUrl, cwd: functions\bin\Debug\net10.0)..."
        $fnProc = Start-Process -FilePath 'func' `
            -ArgumentList 'start' `
            -WorkingDirectory $funcBinDir `
            -PassThru -WindowStyle Hidden `
            -RedirectStandardOutput $funcOut `
            -RedirectStandardError $funcErr

        $state['functions'] = [pscustomobject]@{
            Name         = 'functions'
            Pid          = $fnProc.Id
            StartTimeUtc = $fnProc.StartTime.ToUniversalTime().ToString('o')
            Port         = $Ports['functions']
            StdOutLog    = $funcOut
            StdErrLog    = $funcErr
        }
        Write-State -State $state

        $ready = $false
        for ($i = 0; $i -lt 90; $i++) {
            Start-Sleep -Milliseconds 500
            if ($fnProc.HasExited) {
                throw "Functions host exited prematurely with code $($fnProc.ExitCode). Check $funcErr"
            }
            $probe = Invoke-HttpProbe -Url "$FuncBaseUrl/admin/host/status" -TimeoutSec 3
            if ($probe.StatusCode -eq 200 -and $null -ne $probe.Json -and $probe.Json.state -eq 'Running') {
                $ready = $true
                break
            }
        }
        if (-not $ready) {
            throw "Timed out waiting for Functions host at $FuncBaseUrl/admin/host/status. Check $funcErr"
        }
        # Brief pause so host lock lease and any IsPastDue timer execution enter this run's log.
        Start-Sleep -Seconds 3
    }
    else {
        Write-Host 'Functions host already running; skipping launch.'
    }

    # 4. Conditional seeding (never double-refill within rotation grace)
    if (-not $SkipSeed) {
        $missingTiers = New-Object System.Collections.Generic.List[string]
        foreach ($tier in $Tiers) {
            $p = Invoke-HttpProbe -Url "$ApiBaseUrl/api/puzzles/$tier" -TimeoutSec 5
            if ($p.StatusCode -ne 200) {
                $missingTiers.Add($tier)
            }
        }

        if ($missingTiers.Count -eq 0) {
            Write-Host 'Puzzle bank already populated (all 5 tiers ready); skipping manual RefillPuzzleBank.'
        }
        else {
            Write-Host ("Puzzle bank missing tier(s): {0}." -f ($missingTiers -join ', '))
            if (-not [string]::IsNullOrWhiteSpace($funcOutLog) -and (Test-RefillInFlight -LogPath $funcOutLog)) {
                Write-Host "RefillPuzzleBank is already in-flight in this run's Functions log; waiting (timeout ${RefillTimeoutSec}s)..."
                $finished = Wait-RefillCompletion -LogPath $funcOutLog -TimeoutSeconds $RefillTimeoutSec
                if (-not $finished) {
                    throw "Timed out after ${RefillTimeoutSec}s waiting for in-flight RefillPuzzleBank to finish."
                }
            }

            $stillMissing = New-Object System.Collections.Generic.List[string]
            foreach ($tier in $Tiers) {
                $p = Invoke-HttpProbe -Url "$ApiBaseUrl/api/puzzles/$tier" -TimeoutSec 5
                if ($p.StatusCode -ne 200) {
                    $stillMissing.Add($tier)
                }
            }

            if ($stillMissing.Count -gt 0) {
                Write-Host 'Triggering RefillPuzzleBank once via Functions admin endpoint...'
                $trigger = Invoke-HttpProbe -Url "$FuncBaseUrl/admin/functions/RefillPuzzleBank" -Method 'POST' -Body '{}' -TimeoutSec 15
                if ($trigger.StatusCode -lt 200 -or $trigger.StatusCode -ge 300) {
                    throw "POST /admin/functions/RefillPuzzleBank failed with HTTP $($trigger.StatusCode): $($trigger.Error)"
                }

                $deadline = [DateTime]::UtcNow.AddSeconds($RefillTimeoutSec)
                $bankReady = $false
                while ([DateTime]::UtcNow -lt $deadline) {
                    Start-Sleep -Seconds 2
                    if (-not [string]::IsNullOrWhiteSpace($funcOutLog) -and (Test-RefillInFlight -LogPath $funcOutLog)) {
                        continue
                    }
                    $okCount = 0
                    foreach ($tier in $Tiers) {
                        $p = Invoke-HttpProbe -Url "$ApiBaseUrl/api/puzzles/$tier" -TimeoutSec 5
                        if ($p.StatusCode -eq 200) { $okCount++ }
                    }
                    if ($okCount -eq $Tiers.Count) {
                        $bankReady = $true
                        break
                    }
                }
                if (-not $bankReady) {
                    throw "Timed out after ${RefillTimeoutSec}s waiting for all 5 puzzle bank tiers to populate."
                }
                Write-Host 'Puzzle bank seeded (all 5 tiers ready).'
            }
            else {
                Write-Host 'In-flight RefillPuzzleBank populated all 5 tiers; no manual trigger needed.'
            }
        }

        $dailyProbe = Invoke-HttpProbe -Url "$ApiBaseUrl/api/daily" -TimeoutSec 5
        if ($dailyProbe.StatusCode -eq 200) {
            Write-Host "Today's Daily puzzle already exists ($($dailyProbe.Json.date), $($dailyProbe.Json.difficulty)); skipping manual trigger."
        }
        elseif ($dailyProbe.StatusCode -eq 404) {
            Write-Host 'Triggering GenerateDailyPuzzle via Functions admin endpoint...'
            $triggerDaily = Invoke-HttpProbe -Url "$FuncBaseUrl/admin/functions/GenerateDailyPuzzle" -Method 'POST' -Body '{}' -TimeoutSec 15
            if ($triggerDaily.StatusCode -lt 200 -or $triggerDaily.StatusCode -ge 300) {
                throw "POST /admin/functions/GenerateDailyPuzzle failed with HTTP $($triggerDaily.StatusCode): $($triggerDaily.Error)"
            }
            $deadline = [DateTime]::UtcNow.AddSeconds($DailySeedTimeoutSec)
            $dailyReady = $false
            while ([DateTime]::UtcNow -lt $deadline) {
                Start-Sleep -Seconds 1
                $dp = Invoke-HttpProbe -Url "$ApiBaseUrl/api/daily" -TimeoutSec 5
                if ($dp.StatusCode -eq 200) {
                    $dailyReady = $true
                    break
                }
            }
            if (-not $dailyReady) {
                throw "Timed out after ${DailySeedTimeoutSec}s waiting for GET /api/daily to return 200."
            }
            Write-Host "Today's Daily puzzle seeded."
        }
        else {
            throw "Unexpected HTTP $($dailyProbe.StatusCode) from GET /api/daily: $($dailyProbe.Error)"
        }
    }

    Show-StackStatus -State $state
    Write-Host ''
    Write-Host 'Next steps (run one client at a time to stay within RAM budget):' -ForegroundColor Cyan
    Write-Host '  Web client      : npm run dev             (http://localhost:5173)'
    Write-Host '  Electron client : npm run electron:dev'
    Write-Host '  Smoke test      : .\scripts\smoke-test.ps1'
    Write-Host '  Stop backend    : .\scripts\dev-local.ps1 -Action Stop'
}

switch ($Action) {
    'Start'  { Invoke-StartAction }
    'Stop'   { Invoke-StopAction }
    'Status' { Show-StackStatus -State (Read-State) }
}
