#!/usr/bin/env bash
# Builds the API and migration images and checks them against a throwaway SQL Server.
# Used by .github/workflows/backend-images.yml. Needs Linux, bash, Docker, curl, jq and openssl.
# Pushes nothing. Removes only the containers, volumes and network it creates.
set -uo pipefail

cd "$(dirname "$0")/.." || exit 1

COMMIT="${GIT_COMMIT:-$(git rev-parse HEAD)}"
ID="ledger-verify-$$"
API_IMAGE=ledger-sudoku-api:verify
API_IMAGE_NO_COMMIT=ledger-sudoku-api:verify-no-commit
MIGRATIONS_IMAGE=ledger-sudoku-migrations:verify
SQL_IMAGE=mcr.microsoft.com/mssql/server:2022-latest
CONNECTION_VARIABLE=ConnectionStrings__DefaultConnection
MIGRATIONS_DIR=shared/LedgerSudoku.Core/Data/Migrations
SUMMARY="${GITHUB_STEP_SUMMARY:-/dev/stdout}"

WORK="$(mktemp -d)"
CHECKS="$WORK/checks.md"
FACTS="$WORK/facts.md"
FILES="$WORK/files.md"
: > "$CHECKS"; : > "$FACTS"; : > "$FILES"
CONTAINERS=()
PASSED=0
FAILED=0

group() { echo "::group::$1"; }
endgroup() { echo "::endgroup::"; }

pass() { PASSED=$((PASSED + 1)); echo "[PASS] $1"; echo "| $1 | pass |" >> "$CHECKS"; }
fail() { FAILED=$((FAILED + 1)); echo "[FAIL] $1${2:+ - $2}"; echo "| $1 | **FAIL** |" >> "$CHECKS"; }

# expect_equal <name> <expected> <actual>
expect_equal() {
  if [ "$2" = "$3" ]; then pass "$1"; else fail "$1" "expected '$2', got '$3'"; fi
}

# expect_empty <name> <text that must be empty>
expect_empty() {
  if [ -z "$2" ]; then pass "$1"; else fail "$1" "found: $2"; fi
}

# expect_text <name> <fixed text> <file>
expect_text() {
  if grep -qF -- "$2" "$3"; then pass "$1"; else fail "$1" "'$2' is missing"; fi
}

expect_failure_code() {
  if [ "$2" -ne 0 ] && [ "$2" -ne 124 ]; then pass "$1 (exit code $2)"; else fail "$1" "exit code $2"; fi
}

# shellcheck disable=SC2329 # called by the EXIT trap
finish() {
  local code=$?
  trap - EXIT
  if [ "$FAILED" -gt 0 ] || [ "$code" -ne 0 ]; then
    for name in "${CONTAINERS[@]}"; do
      group "Logs of $name"
      docker logs --tail 200 "$name" 2>&1
      endgroup
    done
  fi

  {
    echo "## Backend images"
    echo
    echo "Commit \`$COMMIT\`: **$PASSED passed, $FAILED failed**"
    [ "$code" -eq 0 ] || echo "**The script stopped early (exit code $code), so some checks did not run.**"
    echo
    echo "| Item | Value |"; echo "|---|---|"; cat "$FACTS"
    echo
    echo "| Check | Result |"; echo "|---|---|"; cat "$CHECKS"
    echo
    cat "$FILES"
  } >> "$SUMMARY"

  for name in "${CONTAINERS[@]}"; do docker rm --force --volumes "$name" > /dev/null 2>&1; done
  docker network rm "$ID" > /dev/null 2>&1
  rm -rf "$WORK"
  echo "Images left on this machine:"
  docker images --format '{{.Repository}}:{{.Tag}}  {{.Size}}'

  if [ "$FAILED" -gt 0 ] && [ "$code" -eq 0 ]; then code=1; fi
  exit "$code"
}
trap finish EXIT
trap 'exit 130' INT TERM

# build <target> <tag> [extra docker build arguments]
build() {
  local target="$1" tag="$2" started=$SECONDS
  shift 2
  group "Build $tag"
  docker build --platform linux/amd64 --progress plain -f api/Dockerfile --target "$target" -t "$tag" "$@" . || {
    endgroup
    fail "Build $tag"
    exit 1
  }
  endgroup
  echo "| Build time \`$tag\` | $((SECONDS - started)) s |" >> "$FACTS"
}

# inspect_image <tag> <expected exposed ports as JSON>
inspect_image() {
  local tag="$1" ports="$2" name="$ID-files-${1%%:*}" root="$WORK/${1%%:*}"

  echo "| Size \`$tag\` | $(($(docker image inspect --format '{{.Size}}' "$tag") / 1000000)) MB |" >> "$FACTS"
  expect_equal "$tag is linux/amd64" linux/amd64 "$(docker image inspect --format '{{.Os}}/{{.Architecture}}' "$tag")"
  expect_equal "$tag runs as non-root user 1654" 1654 "$(docker image inspect --format '{{.Config.User}}' "$tag")"
  expect_equal "$tag exposed ports are $ports" "$ports" "$(docker image inspect --format '{{json .Config.ExposedPorts}}' "$tag")"

  docker image inspect --format '{{range .Config.Env}}{{println .}}{{end}}' "$tag" > "$WORK/env.txt"
  docker history --no-trunc --format '{{.CreatedBy}}' "$tag" > "$WORK/history.txt"
  group "Environment and history of $tag"
  cat "$WORK/env.txt" "$WORK/history.txt"
  endgroup
  expect_empty "$tag has no HTTPS port" "$(grep -E 'HTTPS_PORT' "$WORK/env.txt")"
  expect_empty "$tag has no secrets in its environment or history" \
    "$(grep -iE '(password|pwd|accountkey|sharedaccesskey|signingkey|secret|connectionstrings?)[a-z_]*=' "$WORK/env.txt" "$WORK/history.txt")"

  # Read the files through a container that is created but never started.
  docker create --name "$name" "$tag" > /dev/null || { fail "$tag files can be listed"; return; }
  mkdir -p "$root"
  docker export "$name" > "$WORK/image.tar"
  docker rm "$name" > /dev/null
  tar -tf "$WORK/image.tar" | grep -v '/$' | sort > "$WORK/all-files.txt"
  tar -xf "$WORK/image.tar" -C "$root" app
  rm "$WORK/image.tar"

  group "All files in $tag"
  cat "$WORK/all-files.txt"
  endgroup
  if grep -q '^app/' "$WORK/all-files.txt"; then pass "$tag files can be listed"; else fail "$tag files can be listed"; fi
  {
    echo "<details><summary>Files in <code>/app</code> of <code>$tag</code></summary>"
    echo; echo '```'; grep '^app/' "$WORK/all-files.txt"; echo '```'; echo "</details>"; echo
  } >> "$FILES"

  expect_empty "$tag has no SDK, source or local files" "$(grep -E \
    '(^|/)(\.env[^/]*|\.git|node_modules|local\.settings\.json|appsettings\.Development\.json|launchSettings\.json|secrets\.json)(/|$)|\.(cs|csproj|slnx|pfx)$|^usr/(share|lib)/dotnet/sdk/|^src/' \
    "$WORK/all-files.txt")"
  expect_empty "$tag has no secrets in its text files" "$(grep -rIlE \
    'Password=|Pwd=|AccountKey=|SharedAccessKey=|PRIVATE KEY|"SigningKey"' "$root/app")"
}

sql_query() {
  SQLCMDPASSWORD="$SQL_PASSWORD" docker exec -e SQLCMDPASSWORD "$ID-sql" \
    /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -b -h -1 -W -Q "SET NOCOUNT ON; $1"
}

run_migrations() {
  docker run --rm --network "$ID" -e "$CONNECTION_VARIABLE" "$MIGRATIONS_IMAGE" > "$1" 2>&1
  local code=$?
  group "Migration output (exit code $code)"
  cat "$1"
  endgroup
  return "$code"
}

# start_api <container> <image>
start_api() {
  CONTAINERS+=("$1")
  docker run --detach --name "$1" --network "$ID" --publish 127.0.0.1::8080 \
    -e ASPNETCORE_ENVIRONMENT=Development \
    -e Auth__Mode=DevStub \
    -e Messaging__Provider=DevFake \
    -e BlobStorage__ConnectionString=UseDevelopmentStorage=true \
    -e Health__ExposeReadiness=true \
    -e "$CONNECTION_VARIABLE" \
    "$2" > /dev/null || return 1
  wait_for_api "$1"
}

# wait_for_api <container>
wait_for_api() {
  BASE_URL="http://$(docker port "$1" 8080/tcp | head -n 1)"
  for _ in $(seq 60); do
    curl -fsS --max-time 2 -o /dev/null "$BASE_URL/api/health" 2> /dev/null && return 0
    sleep 1
  done
  return 1
}

# request <output file> [curl arguments] -> prints the status code
request() {
  local output="$1"
  shift
  curl -sS --max-time 30 -o "$output" -w '%{http_code}' "$@"
}

echo "== Build context"
CONTEXT="$WORK/context"
mkdir -p "$CONTEXT"
git archive HEAD | tar -x -C "$CONTEXT"
for path in .git/config .env .env.development.local node_modules/a.js dist/a.js release/a.exe docs/plan/a.md \
  functions/local.settings.json api/.env.local api/bin/a.dll api/obj/a.json api/local.settings.json \
  shared/LedgerSudoku.Core/bin/a.dll shared/LedgerSudoku.Core/obj/a.json; do
  mkdir -p "$CONTEXT/$(dirname "$path")"
  echo canary > "$CONTEXT/$path"
done
printf 'FROM scratch\nCOPY . /\n' > "$WORK/context.Dockerfile"
if docker build -q -f "$WORK/context.Dockerfile" --output "type=local,dest=$WORK/sent" "$CONTEXT" > /dev/null; then
  (cd "$WORK/sent" && find . -type f | sed 's|^\./||' | sort) > "$WORK/sent.txt"
  group "Files sent to the builder"
  cat "$WORK/sent.txt"
  endgroup
  expect_empty "Build context has only backend files" "$(grep -vE \
    '^(global\.json|Directory\.Packages\.props|\.config/dotnet-tools\.json|(api|shared)/.*(\.cs|\.csproj)|api/appsettings\.json)$' "$WORK/sent.txt")"
  expect_empty "Build context has no planted local files" "$(grep -rl canary "$WORK/sent")"
else
  fail "Build context can be listed"
fi

echo "== Build"
build api "$API_IMAGE" --build-arg "GIT_COMMIT=$COMMIT"
build migrations "$MIGRATIONS_IMAGE"
build api "$API_IMAGE_NO_COMMIT"
pass "All images build, with and without a commit hash"
docker build --platform linux/amd64 --progress plain -f api/Dockerfile --target api \
  --build-arg GIT_COMMIT=abc123 . > "$WORK/invalid.log" 2>&1
expect_failure_code "Build with an invalid commit hash fails" $?
if grep -qE '^#[0-9]+ [0-9.]+ GIT_COMMIT must be a full 40-character' "$WORK/invalid.log"; then
  pass "The invalid hash is the reason"
else
  fail "The invalid hash is the reason"
fi

echo "== Image contents"
inspect_image "$API_IMAGE" '{"8080/tcp":{}}'
inspect_image "$MIGRATIONS_IMAGE" null

echo "== Migration image without a connection string"
for value in "" "   "; do
  label="$([ -z "$value" ] && echo missing || echo blank)"
  if [ -z "$value" ]; then
    timeout 60 docker run --rm "$MIGRATIONS_IMAGE" > "$WORK/no-connection.log" 2>&1
  else
    timeout 60 docker run --rm -e "$CONNECTION_VARIABLE=$value" "$MIGRATIONS_IMAGE" > "$WORK/no-connection.log" 2>&1
  fi
  code=$?
  cat "$WORK/no-connection.log"
  expect_failure_code "Migration stops when the connection string is $label" "$code"
  expect_text "The error names the variable ($label)" "$CONNECTION_VARIABLE is not set" "$WORK/no-connection.log"
  expect_empty "LocalDB is not tried ($label)" "$(grep -i '(localdb)' "$WORK/no-connection.log")"
done

echo "== SQL Server"
SQL_PASSWORD="Aa1-$(openssl rand -hex 20)"
if [ "${GITHUB_ACTIONS:-}" = true ]; then echo "::add-mask::$SQL_PASSWORD"; fi
export ConnectionStrings__DefaultConnection="Server=$ID-sql,1433;Database=LedgerVerify;User ID=sa;Password=$SQL_PASSWORD;Encrypt=True;TrustServerCertificate=True"

docker network create "$ID" > /dev/null || exit 1
CONTAINERS+=("$ID-sql")
MSSQL_SA_PASSWORD="$SQL_PASSWORD" docker run --detach --name "$ID-sql" --network "$ID" \
  -e ACCEPT_EULA=Y -e MSSQL_PID=Developer -e MSSQL_SA_PASSWORD "$SQL_IMAGE" > /dev/null || exit 1
ready=no
for _ in $(seq 60); do
  if [ "$(sql_query 'SELECT 1' 2> /dev/null)" = 1 ]; then ready=yes; break; fi
  sleep 2
done
expect_equal "SQL Server container is ready" yes "$ready"
[ "$ready" = yes ] || exit 1

echo "== Migrations"
expected="$(find "$MIGRATIONS_DIR" -name '[0-9]*_*.cs' ! -name '*.Designer.cs' -exec basename {} .cs \; | sort)"
history_query="SELECT MigrationId FROM LedgerVerify.dbo.__EFMigrationsHistory ORDER BY MigrationId"
run_migrations "$WORK/first.log"
expect_equal "First migration run exits with 0" 0 $?
expect_equal "First run applies every migration in the repository" "$expected" \
  "$(grep -oE "Applying migration '[^']+'" "$WORK/first.log" | cut -d"'" -f2 | sort -u)"
expect_equal "The database records those migrations" "$expected" "$(sql_query "$history_query")"
run_migrations "$WORK/second.log"
expect_equal "Second migration run exits with 0" 0 $?
expect_empty "Second run applies nothing" "$(grep 'Applying migration' "$WORK/second.log")"
expect_equal "The migration history is unchanged" "$expected" "$(sql_query "$history_query")"
echo "| Migrations applied | $(echo "$expected" | wc -l) |" >> "$FACTS"

echo "== API in Development"
if start_api "$ID-api" "$API_IMAGE"; then pass "API container starts"; else fail "API container starts"; fi
expect_equal "GET /api/health returns 200" 200 "$(request "$WORK/health.json" "$BASE_URL/api/health")"
expect_equal "/api/health shows the commit" "$COMMIT" "$(jq -r .commit "$WORK/health.json")"
expect_equal "GET /api/health/ready returns 200 (SQL)" 200 "$(request "$WORK/ready.json" "$BASE_URL/api/health/ready")"
jq -n --arg id "$(cat /proc/sys/kernel/random/uuid)" \
  --arg started "$(date -u -d '-3 minutes' +%FT%TZ)" --arg finished "$(date -u -d '-1 minute' +%FT%TZ)" \
  '{id: $id, difficulty: "Hard", result: "Won", startedAtUtc: $started, finishedAtUtc: $finished,
    seconds: 120, mistakes: 0, hintsUsed: 0}' > "$WORK/game.json"
AUTH="Authorization: Bearer dev:verify-images:Verify"
expect_equal "POST /api/games returns 201 (SQL write)" 201 "$(request "$WORK/created.json" \
  -H "$AUTH" -H 'Content-Type: application/json' --data "@$WORK/game.json" "$BASE_URL/api/games")"
expect_equal "GET /api/games/stats returns 200 (SQL read)" 200 \
  "$(request "$WORK/stats.json" -H "$AUTH" "$BASE_URL/api/games/stats")"
expect_equal "The stats include the stored game" 1 "$(jq -r .gamesWon "$WORK/stats.json")"

if start_api "$ID-api-no-commit" "$API_IMAGE_NO_COMMIT"; then
  request "$WORK/health.json" "$BASE_URL/api/health" > /dev/null
  expect_equal "Without a commit hash /api/health shows unknown" unknown "$(jq -r .commit "$WORK/health.json")"
else
  fail "API container without a commit hash starts"
fi

echo "== API in Production"
# Every other setting is present, so the missing Entra setup is the only possible reason to stop.
CONTAINERS+=("$ID-api-production")
Hmac__SigningKey="$(openssl rand -base64 32)" timeout 60 docker run --name "$ID-api-production" --network "$ID" \
  -e ASPNETCORE_ENVIRONMENT=Production \
  -e "$CONNECTION_VARIABLE" \
  -e Hmac__SigningKey \
  -e BlobStorage__ServiceUri=https://example.invalid \
  -e Messaging__Provider=ServiceBus \
  -e ServiceBus__FullyQualifiedNamespace=example.invalid \
  "$API_IMAGE" > "$WORK/production.log" 2>&1
expect_failure_code "API stops in Production" $?
cat "$WORK/production.log"
expect_text "The reason is the missing Entra setup" "Entra authentication is not configured yet" "$WORK/production.log"
expect_equal "There is no other unhandled error" 1 "$(grep -c 'Unhandled exception' "$WORK/production.log")"

# Settings for a tenant that does not exist. The API contacts it only for a request with a token.
ENTRA_SETTINGS=(
  -e Auth__Entra__TenantId=11111111-1111-4111-8111-111111111111
  -e Auth__Entra__Audience=22222222-2222-4222-8222-222222222222
  -e Auth__Entra__RequiredScope=games.access
  -e Auth__Entra__Authority=https://login.example.invalid/11111111-1111-4111-8111-111111111111/v2.0
)

# run_production_api <container> <extra docker run arguments>
run_production_api() {
  local name="$1"
  shift
  CONTAINERS+=("$name")
  Hmac__SigningKey="$(openssl rand -base64 32)" timeout 60 docker run --name "$name" --network "$ID" \
    -e ASPNETCORE_ENVIRONMENT=Production \
    -e "$CONNECTION_VARIABLE" \
    -e Hmac__SigningKey \
    -e BlobStorage__ServiceUri=https://example.invalid \
    -e Messaging__Provider=ServiceBus \
    -e ServiceBus__FullyQualifiedNamespace=example.invalid \
    "$@" "$API_IMAGE"
}

echo "== API in Production with one Entra setting missing"
run_production_api "$ID-api-partial-entra" "${ENTRA_SETTINGS[@]:0:6}" > "$WORK/partial-entra.log" 2>&1
expect_failure_code "API stops when one Entra setting is missing" $?
cat "$WORK/partial-entra.log"
expect_text "The error names the missing setting" "'Auth:Entra:Authority' is missing" "$WORK/partial-entra.log"

echo "== API in Production with complete Entra settings"
if run_production_api "$ID-api-entra" --detach --publish 127.0.0.1::8080 "${ENTRA_SETTINGS[@]}" > /dev/null \
  && wait_for_api "$ID-api-entra"; then
  pass "API starts in Production with complete Entra settings"
else
  fail "API starts in Production with complete Entra settings"
fi
expect_equal "Production GET /api/health returns 200" 200 "$(request "$WORK/health.json" "$BASE_URL/api/health")"
expect_equal "It reports the Production environment" Production "$(jq -r .environment "$WORK/health.json")"
expect_equal "Production GET /api/games without a token returns 401" 401 "$(request "$WORK/games.json" "$BASE_URL/api/games")"

echo "$PASSED passed, $FAILED failed"
exit 0
