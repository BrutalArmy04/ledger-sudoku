<#
.SYNOPSIS
    End-to-end HTTP smoke test against a running local Ledger Sudoku API.
.DESCRIPTION
    Exercises health, readiness, puzzle bank (all 5 difficulties + negative cases),
    classic games (auth, idempotency, conflict, cross-user isolation, stats),
    Daily metadata + idempotent start + HMAC rejection, and leaderboard.

    Uses dedicated per-run smoke-* dev oids so fixed UI personas
    (dev-alice, dev-bob, dev-charlie) never receive DailyAttempts or scores.
    Exits 0 iff all assertions pass; non-zero otherwise.
#>
[CmdletBinding()]
param(
    [string]$ApiBaseUrl = 'http://localhost:5100'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$BaseUrl = $ApiBaseUrl.TrimEnd('/')
$Inv = [System.Globalization.CultureInfo]::InvariantCulture
$TodayUtc = [DateTime]::UtcNow.ToString('yyyy-MM-dd', $Inv)

$RunId = [guid]::NewGuid().ToString('N').Substring(0, 8)
$UserAOid = "smoke-$RunId-a"
$UserBOid = "smoke-$RunId-b"
$UserAHeader = "Bearer dev:${UserAOid}:SmokeTestA"
$UserBHeader = "Bearer dev:${UserBOid}:SmokeTestB"

$Script:Passed = 0
$Script:Failed = 0

function Invoke-Api {
    param(
        [string]$Method,
        [string]$Path,
        [string]$AuthHeader = $null,
        $BodyObject = $null,
        [int]$TimeoutSec = 10
    )

    $headers = @{}
    if (-not [string]::IsNullOrEmpty($AuthHeader)) {
        $headers['Authorization'] = $AuthHeader
    }

    $params = @{
        Uri             = "$BaseUrl$Path"
        Method          = $Method
        Headers         = $headers
        UseBasicParsing = $true
        TimeoutSec      = $TimeoutSec
        ErrorAction     = 'Stop'
    }

    if ($null -ne $BodyObject) {
        $params['ContentType'] = 'application/json'
        $params['Body'] = ($BodyObject | ConvertTo-Json -Depth 5 -Compress)
    }

    try {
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
}

function Has-Property {
    param($Obj, [string]$Name)
    if ($null -eq $Obj) { return $false }
    return (@($Obj.PSObject.Properties | ForEach-Object { $_.Name }) -contains $Name)
}

function Assert-Check {
    param(
        [string]$Name,
        [bool]$Condition,
        [string]$Detail = ''
    )
    if ($Condition) {
        $Script:Passed++
        Write-Host ("[PASS] {0}" -f $Name) -ForegroundColor Green
    }
    else {
        $Script:Failed++
        Write-Host ("[FAIL] {0} -- {1}" -f $Name, $Detail) -ForegroundColor Red
    }
}

Write-Host "Running Ledger Sudoku smoke test against $BaseUrl (UTC date: $TodayUtc)" -ForegroundColor Cyan
Write-Host "Dedicated smoke identities: $UserAOid, $UserBOid"
Write-Host ''

# 1. Health & Readiness
$health = Invoke-Api -Method 'GET' -Path '/api/health'
if ($health.StatusCode -eq 0) {
    Assert-Check -Name 'GET /api/health reachable' -Condition $false -Detail "API unreachable at $BaseUrl ($($health.Error))"
    Write-Host ''
    Write-Host "Summary: $Script:Passed passed, $Script:Failed failed." -ForegroundColor Red
    exit 1
}

Assert-Check -Name 'GET /api/health -> 200 healthy with version & commit' `
    -Condition (
        $health.StatusCode -eq 200 -and
        $null -ne $health.Json -and
        $health.Json.status -eq 'healthy' -and
        -not [string]::IsNullOrWhiteSpace($health.Json.version) -and
        -not [string]::IsNullOrWhiteSpace($health.Json.commit) -and
        $health.Json.environment -eq 'Development'
    ) `
    -Detail "HTTP $($health.StatusCode) body=$($health.Content)"

$ready = Invoke-Api -Method 'GET' -Path '/api/health/ready'
Assert-Check -Name 'GET /api/health/ready -> 200 ready (sql=ok)' `
    -Condition (
        $ready.StatusCode -eq 200 -and
        $null -ne $ready.Json -and
        $ready.Json.status -eq 'ready' -and
        $null -ne $ready.Json.checks -and
        $ready.Json.checks.sql -eq 'ok'
    ) `
    -Detail "HTTP $($ready.StatusCode) body=$($ready.Content)"

# 2. Puzzle bank (all 5 difficulties + invalid checks)
foreach ($tier in @('Easy', 'Medium', 'Hard', 'Expert', 'Master')) {
    $p = Invoke-Api -Method 'GET' -Path "/api/puzzles/$tier"
    $ok = (
        $p.StatusCode -eq 200 -and
        $null -ne $p.Json -and
        $p.Json.difficulty -eq $tier -and
        ([string]$p.Json.clues).Length -eq 81 -and
        ([string]$p.Json.solution).Length -eq 81 -and
        [int]$p.Json.clueCount -ge 17 -and
        [int]$p.Json.clueCount -le 81
    )
    Assert-Check -Name "GET /api/puzzles/$tier -> 200 valid 81-char clues & solution" `
        -Condition $ok `
        -Detail "HTTP $($p.StatusCode) body=$($p.Content)"
}

$pInvalid = Invoke-Api -Method 'GET' -Path '/api/puzzles/Invalid'
Assert-Check -Name 'GET /api/puzzles/Invalid -> 400' `
    -Condition ($pInvalid.StatusCode -eq 400) `
    -Detail "Expected 400, got $($pInvalid.StatusCode)"

$pLower = Invoke-Api -Method 'GET' -Path '/api/puzzles/master'
Assert-Check -Name 'GET /api/puzzles/master (wrong case) -> 400' `
    -Condition ($pLower.StatusCode -eq 400) `
    -Detail "Expected 400, got $($pLower.StatusCode)"

# 3. Classic games: auth, POST idempotency, conflict, cross-user isolation, GET, stats
$gameId = [guid]::NewGuid().ToString()
$startedUtc = [DateTime]::UtcNow.AddMinutes(-3).ToString('yyyy-MM-ddTHH:mm:ssZ', $Inv)
$finishedUtc = [DateTime]::UtcNow.AddMinutes(-1).ToString('yyyy-MM-ddTHH:mm:ssZ', $Inv)
$gamePayload = @{
    id            = $gameId
    difficulty    = 'Hard'
    result        = 'Won'
    startedAtUtc  = $startedUtc
    finishedAtUtc = $finishedUtc
    seconds       = 123
    mistakes      = 1
    hintsUsed     = 0
}

$gUnauth = Invoke-Api -Method 'POST' -Path '/api/games' -BodyObject $gamePayload
Assert-Check -Name 'POST /api/games (unauthenticated) -> 401' `
    -Condition ($gUnauth.StatusCode -eq 401) `
    -Detail "Expected 401, got $($gUnauth.StatusCode)"

$gCreate = Invoke-Api -Method 'POST' -Path '/api/games' -AuthHeader $UserAHeader -BodyObject $gamePayload
Assert-Check -Name 'POST /api/games (UserA, new) -> 201 created' `
    -Condition ($gCreate.StatusCode -eq 201 -and $null -ne $gCreate.Json -and $gCreate.Json.status -eq 'created' -and $gCreate.Json.id -eq $gameId) `
    -Detail "HTTP $($gCreate.StatusCode) body=$($gCreate.Content)"

$gReplay = Invoke-Api -Method 'POST' -Path '/api/games' -AuthHeader $UserAHeader -BodyObject $gamePayload
Assert-Check -Name 'POST /api/games (UserA, identical replay) -> 200 duplicate' `
    -Condition ($gReplay.StatusCode -eq 200 -and $null -ne $gReplay.Json -and $gReplay.Json.status -eq 'duplicate') `
    -Detail "HTTP $($gReplay.StatusCode) body=$($gReplay.Content)"

$modifiedPayload = $gamePayload.Clone()
$modifiedPayload['seconds'] = 124
$gDiffPayload = Invoke-Api -Method 'POST' -Path '/api/games' -AuthHeader $UserAHeader -BodyObject $modifiedPayload
Assert-Check -Name 'POST /api/games (UserA, same id, different payload) -> 409' `
    -Condition ($gDiffPayload.StatusCode -eq 409) `
    -Detail "Expected 409, got $($gDiffPayload.StatusCode)"

$gOtherUser = Invoke-Api -Method 'POST' -Path '/api/games' -AuthHeader $UserBHeader -BodyObject $gamePayload
Assert-Check -Name 'POST /api/games (UserB, same id) -> 409 cross-user isolation' `
    -Condition ($gOtherUser.StatusCode -eq 409) `
    -Detail "Expected 409, got $($gOtherUser.StatusCode)"

$gByIdA = Invoke-Api -Method 'GET' -Path "/api/games/$gameId" -AuthHeader $UserAHeader
Assert-Check -Name 'GET /api/games/{id} (UserA owner) -> 200' `
    -Condition ($gByIdA.StatusCode -eq 200 -and $null -ne $gByIdA.Json -and $gByIdA.Json.id -eq $gameId) `
    -Detail "HTTP $($gByIdA.StatusCode) body=$($gByIdA.Content)"

$gByIdB = Invoke-Api -Method 'GET' -Path "/api/games/$gameId" -AuthHeader $UserBHeader
Assert-Check -Name 'GET /api/games/{id} (UserB non-owner) -> 404' `
    -Condition ($gByIdB.StatusCode -eq 404) `
    -Detail "Expected 404, got $($gByIdB.StatusCode)"

$gListA = Invoke-Api -Method 'GET' -Path '/api/games?limit=10&offset=0' -AuthHeader $UserAHeader
Assert-Check -Name 'GET /api/games (UserA) -> 200 contains created game' `
    -Condition (
        $gListA.StatusCode -eq 200 -and
        $null -ne $gListA.Json -and
        [int]$gListA.Json.total -eq 1 -and
        @($gListA.Json.items).Count -eq 1 -and
        @($gListA.Json.items)[0].id -eq $gameId
    ) `
    -Detail "HTTP $($gListA.StatusCode) body=$($gListA.Content)"

$gStatsA = Invoke-Api -Method 'GET' -Path '/api/games/stats' -AuthHeader $UserAHeader
Assert-Check -Name 'GET /api/games/stats (UserA) -> 200 matches recorded win' `
    -Condition (
        $gStatsA.StatusCode -eq 200 -and
        $null -ne $gStatsA.Json -and
        [int]$gStatsA.Json.gamesPlayed -eq 1 -and
        [int]$gStatsA.Json.gamesWon -eq 1 -and
        [int]$gStatsA.Json.currentStreak -eq 1 -and
        [int]$gStatsA.Json.bestStreak -eq 1 -and
        (Has-Property $gStatsA.Json.bestTimes 'Hard') -and
        [int]$gStatsA.Json.bestTimes.Hard -eq 123
    ) `
    -Detail "HTTP $($gStatsA.StatusCode) body=$($gStatsA.Content)"

# 4. Daily metadata + idempotent start + tampered submit check (dedicated smoke oid only)
$daily = Invoke-Api -Method 'GET' -Path '/api/daily'
Assert-Check -Name 'GET /api/daily (anonymous) -> 200 metadata only (no clues/solution/token)' `
    -Condition (
        $daily.StatusCode -eq 200 -and
        $null -ne $daily.Json -and
        $daily.Json.date -eq $TodayUtc -and
        -not [string]::IsNullOrWhiteSpace($daily.Json.dailyPuzzleId) -and
        -not (Has-Property $daily.Json 'clues') -and
        -not (Has-Property $daily.Json 'solution') -and
        -not (Has-Property $daily.Json 'token')
    ) `
    -Detail "HTTP $($daily.StatusCode) body=$($daily.Content)"

$dailyStartUnauth = Invoke-Api -Method 'POST' -Path '/api/daily/start'
Assert-Check -Name 'POST /api/daily/start (unauthenticated) -> 401' `
    -Condition ($dailyStartUnauth.StatusCode -eq 401) `
    -Detail "Expected 401, got $($dailyStartUnauth.StatusCode)"

$dailyStart1 = Invoke-Api -Method 'POST' -Path '/api/daily/start' -AuthHeader $UserAHeader
Assert-Check -Name 'POST /api/daily/start (UserA) -> 200 clues + token, no solution' `
    -Condition (
        $dailyStart1.StatusCode -eq 200 -and
        $null -ne $dailyStart1.Json -and
        $dailyStart1.Json.date -eq $TodayUtc -and
        ([string]$dailyStart1.Json.clues).Length -eq 81 -and
        -not [string]::IsNullOrWhiteSpace($dailyStart1.Json.token) -and
        $dailyStart1.Json.completed -eq $false -and
        -not (Has-Property $dailyStart1.Json 'solution')
    ) `
    -Detail "HTTP $($dailyStart1.StatusCode) body=$($dailyStart1.Content)"

$dailyStart2 = Invoke-Api -Method 'POST' -Path '/api/daily/start' -AuthHeader $UserAHeader
Assert-Check -Name 'POST /api/daily/start (UserA repeat) -> 200 identical startedAtUtc & token' `
    -Condition (
        $dailyStart2.StatusCode -eq 200 -and
        $null -ne $dailyStart1.Json -and
        $null -ne $dailyStart2.Json -and
        $dailyStart2.Json.startedAtUtc -eq $dailyStart1.Json.startedAtUtc -and
        $dailyStart2.Json.token -eq $dailyStart1.Json.token
    ) `
    -Detail "HTTP $($dailyStart2.StatusCode) started1=$($dailyStart1.Json.startedAtUtc) started2=$($dailyStart2.Json.startedAtUtc)"

if ($null -ne $dailyStart1.Json) {
    $expectedTokenError = 'Invalid or expired daily puzzle token.'
    $formatValidGrid = ([string]$dailyStart1.Json.clues).Replace('0', '1')
    $badSubmit = Invoke-Api -Method 'POST' -Path '/api/daily/submit' -AuthHeader $UserAHeader -BodyObject @{
        gameId        = [guid]::NewGuid().ToString()
        dailyPuzzleId = $dailyStart1.Json.dailyPuzzleId
        token         = ($dailyStart1.Json.token + 'tampered')
        submittedGrid = $formatValidGrid
        clientSeconds = 10
    }
    $hasTokenError = (
        $null -ne $badSubmit.Json -and
        (Has-Property $badSubmit.Json 'errors') -and
        (Has-Property $badSubmit.Json.errors 'token') -and
        (@($badSubmit.Json.errors.token) -contains $expectedTokenError)
    )
    Assert-Check -Name 'POST /api/daily/submit (tampered HMAC token, format-valid grid) -> 400 token error' `
        -Condition ($badSubmit.StatusCode -eq 400 -and $hasTokenError) `
        -Detail "Expected 400 with errors.token='$expectedTokenError', got HTTP $($badSubmit.StatusCode) body=$($badSubmit.Content)"
}

# 5. Leaderboard (anonymous, no oid leaked, invalid date check)
$lb = Invoke-Api -Method 'GET' -Path '/api/leaderboard'
$noOidLeaked = $true
if ($null -ne $lb.Json -and $null -ne $lb.Json.entries) {
    foreach ($entry in @($lb.Json.entries)) {
        if ((Has-Property $entry 'oid') -or (Has-Property $entry 'userOid')) {
            $noOidLeaked = $false
            break
        }
    }
}
Assert-Check -Name 'GET /api/leaderboard (anonymous) -> 200 for today, no oid exposed' `
    -Condition (
        $lb.StatusCode -eq 200 -and
        $null -ne $lb.Json -and
        $lb.Json.date -eq $TodayUtc -and
        ($null -eq $daily.Json -or $lb.Json.dailyPuzzleId -eq $daily.Json.dailyPuzzleId) -and
        $noOidLeaked
    ) `
    -Detail "HTTP $($lb.StatusCode) body=$($lb.Content)"

$lbBad = Invoke-Api -Method 'GET' -Path '/api/leaderboard?date=not-a-date'
Assert-Check -Name 'GET /api/leaderboard?date=not-a-date -> 400' `
    -Condition ($lbBad.StatusCode -eq 400) `
    -Detail "Expected 400, got $($lbBad.StatusCode)"

Write-Host ''
Write-Host ("Summary: {0} passed, {1} failed. (Fixed personas dev-alice/dev-bob/dev-charlie untouched.)" -f $Script:Passed, $Script:Failed) `
    -ForegroundColor $(if ($Script:Failed -eq 0) { 'Green' } else { 'Red' })

if ($Script:Failed -gt 0) {
    exit 1
}
exit 0
