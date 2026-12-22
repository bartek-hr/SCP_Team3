#!/usr/bin/env bash
# Post-deploy smoke test for a CargoHUB deployment served via nginx or directly.
set -euo pipefail

BASE_URL=${SMOKE_BASE_URL:-http://127.0.0.1:8080}
HOST_HEADER=${SMOKE_HOST:-}
AUTH_PATH=${SMOKE_AUTH_PATH:-/api/v1/warehouses}
RETRIES=${SMOKE_RETRIES:-5}
RETRY_DELAY=${SMOKE_RETRY_DELAY:-2}
TIMEOUT=${SMOKE_TIMEOUT:-10}
API_KEY=${API_KEY:-}

usage() {
  cat <<'EOF'
Usage:
  infra/smoke-test.sh [options] [base-url] [host-header]

Arguments:
  base-url          Target base URL (default: $SMOKE_BASE_URL or http://127.0.0.1:8080)
  host-header       Optional Host header for nginx routing (default: $SMOKE_HOST or empty)

Options:
  --base-url URL    Target base URL
  --host HOST       Host header value (e.g. finalversion.dev, dev.finalversion.dev)
  --auth-path PATH  API path for auth contract checks (default: $SMOKE_AUTH_PATH or /api/v1/warehouses)
  --retries N       Max attempts per check (default: $SMOKE_RETRIES or 5)
  --retry-delay S   Seconds to wait between retries (default: $SMOKE_RETRY_DELAY or 2)
  --timeout S       Per-request timeout in seconds (default: $SMOKE_TIMEOUT or 10)
  -h, --help        Show this help

Environment variables:
  API_KEY           Optional. When set and non-empty, also verifies that PATH returns
                    HTTP 200 when sent in the API_KEY header (value is never logged).
EOF
}

fail_usage() {
  printf 'smoke-test: %s\n' "$*" >&2
  exit 2
}

need() {
  command -v "$1" >/dev/null 2>&1 || {
    printf 'smoke-test: required command is missing: %s\n' "$1" >&2
    exit 1
  }
}

positionals=()
while [[ $# -gt 0 ]]; do
  case $1 in
    --base-url)
      [[ $# -ge 2 ]] || fail_usage "--base-url requires a value"
      BASE_URL=$2
      shift 2
      ;;
    --base-url=*)
      BASE_URL=${1#*=}
      shift
      ;;
    --host)
      [[ $# -ge 2 ]] || fail_usage "--host requires a value"
      HOST_HEADER=$2
      shift 2
      ;;
    --host=*)
      HOST_HEADER=${1#*=}
      shift
      ;;
    --auth-path)
      [[ $# -ge 2 ]] || fail_usage "--auth-path requires a value"
      AUTH_PATH=$2
      shift 2
      ;;
    --auth-path=*)
      AUTH_PATH=${1#*=}
      shift
      ;;
    --retries)
      [[ $# -ge 2 ]] || fail_usage "--retries requires a value"
      RETRIES=$2
      shift 2
      ;;
    --retries=*)
      RETRIES=${1#*=}
      shift
      ;;
    --retry-delay)
      [[ $# -ge 2 ]] || fail_usage "--retry-delay requires a value"
      RETRY_DELAY=$2
      shift 2
      ;;
    --retry-delay=*)
      RETRY_DELAY=${1#*=}
      shift
      ;;
    --timeout)
      [[ $# -ge 2 ]] || fail_usage "--timeout requires a value"
      TIMEOUT=$2
      shift 2
      ;;
    --timeout=*)
      TIMEOUT=${1#*=}
      shift
      ;;
    -h|--help)
      usage
      exit 0
      ;;
    --)
      shift
      while [[ $# -gt 0 ]]; do
        positionals+=("$1")
        shift
      done
      ;;
    -*)
      fail_usage "unknown option: $1"
      ;;
    *)
      positionals+=("$1")
      shift
      ;;
  esac
done

if [[ ${#positionals[@]} -gt 2 ]]; then
  fail_usage "expected at most 2 positional arguments (base-url, host-header)"
fi
if [[ ${#positionals[@]} -ge 1 ]]; then
  BASE_URL=${positionals[0]}
fi
if [[ ${#positionals[@]} -ge 2 ]]; then
  HOST_HEADER=${positionals[1]}
fi

need curl
need python3

BASE_URL=${BASE_URL%/}
[[ $BASE_URL =~ ^https?://[^[:space:]]+$ ]] || fail_usage "base-url must be an http:// or https:// URL"
if [[ -n $HOST_HEADER && $HOST_HEADER =~ [[:space:]] ]]; then
  fail_usage "host-header must not contain whitespace"
fi
[[ $AUTH_PATH =~ ^/[^[:space:]]*$ ]] || fail_usage "auth-path must start with '/' and contain no whitespace"
[[ $RETRIES =~ ^[1-9][0-9]*$ ]] || fail_usage "retries must be a positive integer"
[[ $RETRY_DELAY =~ ^[0-9]+(\.[0-9]+)?$ ]] || fail_usage "retry-delay must be a non-negative number"
[[ $TIMEOUT =~ ^[1-9][0-9]*$ ]] || fail_usage "timeout must be a positive integer"
if [[ -n $API_KEY && $API_KEY == *$'\r'* || -n $API_KEY && $API_KEY == *$'\n'* ]]; then
  fail_usage "API_KEY must not contain CR/LF characters"
fi

TMP_DIR=$(mktemp -d)
cleanup() {
  rm -rf "$TMP_DIR"
}
trap cleanup EXIT

AUTH_HEADER_FILE="$TMP_DIR/api-key.header"
if [[ -n $API_KEY ]]; then
  umask 077
  printf 'API_KEY: %s\n' "$API_KEY" > "$AUTH_HEADER_FILE"
  chmod 600 "$AUTH_HEADER_FILE"
fi

LAST_STATUS=""
LAST_DETAIL=""
HEADERS_FILE="$TMP_DIR/headers"
BODY_FILE="$TMP_DIR/body"
ERR_FILE="$TMP_DIR/curl.err"

http_get() {
  local path=$1
  local use_auth=${2:-false}
  local url="${BASE_URL}${path}"
  local -a args=(
    -sS
    --max-time "$TIMEOUT"
    --proto '=http,https'
    -D "$HEADERS_FILE"
    -o "$BODY_FILE"
    -w '%{http_code}'
  )
  if [[ -n $HOST_HEADER ]]; then
    args+=(-H "Host: $HOST_HEADER")
  fi
  if [[ $use_auth == true ]]; then
    args+=(-H "@$AUTH_HEADER_FILE")
  fi

  : > "$HEADERS_FILE"
  : > "$BODY_FILE"
  : > "$ERR_FILE"

  local status=""
  if ! status=$(curl "${args[@]}" "$url" 2>"$ERR_FILE"); then
    LAST_STATUS="000"
    LAST_DETAIL=$(tr '\r\n' ' ' < "$ERR_FILE" | sed -E 's/[[:space:]]+/ /g; s/^ //; s/ $//')
    LAST_DETAIL=${LAST_DETAIL:-curl request failed}
    return 1
  fi
  LAST_STATUS=$status
  LAST_DETAIL=""
  return 0
}

extract_location_header() {
  python3 - "$HEADERS_FILE" <<'PY'
import sys
location = ""
with open(sys.argv[1], "r", encoding="utf-8", errors="replace") as fh:
    for line in fh:
        if line.lower().startswith("location:"):
            location = line.split(":", 1)[1].strip()
print(location)
PY
}

is_swagger_redirect_target() {
  python3 - "$1" "$HOST_HEADER" "$BASE_URL" <<'PY'
import sys
from urllib.parse import urlsplit
raw, host_header, base_url = sys.argv[1].strip(), sys.argv[2].strip(), sys.argv[3].strip()
if not raw:
    raise SystemExit(1)
parts = urlsplit(raw)
if parts.scheme and parts.scheme not in ("http", "https"):
    raise SystemExit(1)
if parts.netloc:
    expected = (host_header or urlsplit(base_url).netloc).lower()
    if parts.netloc.lower() != expected:
        raise SystemExit(1)
path = parts.path
raise SystemExit(0 if path in ("/swagger/index.html", "swagger/index.html") else 1)
PY
}

body_looks_like_swagger() {
  python3 - "$BODY_FILE" <<'PY'
import sys
try:
    with open(sys.argv[1], "r", encoding="utf-8", errors="replace") as fh:
        content = fh.read()
except OSError:
    raise SystemExit(1)
lower = content.lower()
raise SystemExit(0 if ("swagger" in lower and "<html" in lower) else 1)
PY
}

validate_health_ready() {
  http_get "/health/ready" || return 1
  if [[ $LAST_STATUS != "200" ]]; then
    LAST_DETAIL="expected HTTP 200, got HTTP $LAST_STATUS"
    return 1
  fi
  local check_msg
  if ! check_msg=$(python3 - "$BODY_FILE" <<'PY'
import json, sys
try:
    with open(sys.argv[1], "r", encoding="utf-8") as fh:
        data = json.load(fh)
except Exception as exc:
    print(f"invalid JSON: {exc}")
    raise SystemExit(1)
if not isinstance(data, dict) or data.get("status") != "ready":
    print("expected JSON object with status='ready'")
    raise SystemExit(1)
PY
  ); then
    LAST_DETAIL="invalid /health/ready response body (${check_msg:-unknown error})"
    return 1
  fi
  LAST_DETAIL="HTTP 200 (status=ready)"
  return 0
}

validate_swagger() {
  http_get "/swagger" || return 1
  case $LAST_STATUS in
    200)
      if ! body_looks_like_swagger; then
        LAST_DETAIL="HTTP 200 but body does not look like Swagger UI HTML"
        return 1
      fi
      LAST_DETAIL="HTTP 200"
      return 0
      ;;
    301|302|303|307|308)
      local location
      location=$(extract_location_header)
      if ! is_swagger_redirect_target "$location"; then
        LAST_DETAIL="HTTP $LAST_STATUS redirected to unexpected Location '${location:-<empty>}'"
        return 1
      fi
      http_get "/swagger/index.html" || return 1
      if [[ $LAST_STATUS != "200" ]]; then
        LAST_DETAIL="redirect target /swagger/index.html returned HTTP $LAST_STATUS"
        return 1
      fi
      if ! body_looks_like_swagger; then
        LAST_DETAIL="redirect target /swagger/index.html returned non-Swagger body"
        return 1
      fi
      LAST_DETAIL="HTTP 200 via redirect to /swagger/index.html"
      return 0
      ;;
    *)
      LAST_DETAIL="expected HTTP 200 or redirect to /swagger/index.html, got HTTP $LAST_STATUS"
      return 1
      ;;
  esac
}

validate_openapi() {
  http_get "/openapi/v1.json" || return 1
  if [[ $LAST_STATUS != "200" ]]; then
    LAST_DETAIL="expected HTTP 200, got HTTP $LAST_STATUS"
    return 1
  fi
  local check_msg
  if ! check_msg=$(python3 - "$BODY_FILE" <<'PY'
import json, sys
try:
    with open(sys.argv[1], "r", encoding="utf-8") as fh:
        doc = json.load(fh)
except Exception as exc:
    print(f"invalid JSON: {exc}")
    raise SystemExit(1)
if not isinstance(doc, dict):
    print("expected JSON object")
    raise SystemExit(1)
version = doc.get("openapi")
if not isinstance(version, str) or not version.strip():
    print("missing non-empty 'openapi' metadata field")
    raise SystemExit(1)
paths = doc.get("paths")
if not isinstance(paths, dict) or len(paths) == 0:
    print("missing or empty 'paths' object")
    raise SystemExit(1)
print(f"openapi={version}, paths={len(paths)}")
PY
  ); then
    LAST_DETAIL="invalid OpenAPI JSON (${check_msg:-unknown error})"
    return 1
  fi
  LAST_DETAIL="HTTP 200 (${check_msg})"
  return 0
}

validate_unauthenticated() {
  http_get "$AUTH_PATH" false || return 1
  if [[ $LAST_STATUS != "401" ]]; then
    LAST_DETAIL="expected HTTP 401 without API_KEY, got HTTP $LAST_STATUS"
    return 1
  fi
  LAST_DETAIL="HTTP 401"
  return 0
}

validate_authenticated() {
  http_get "$AUTH_PATH" true || return 1
  if [[ $LAST_STATUS != "200" ]]; then
    LAST_DETAIL="expected HTTP 200 with API_KEY, got HTTP $LAST_STATUS"
    return 1
  fi
  LAST_DETAIL="HTTP 200"
  return 0
}

PASSED=0
FAILED=0

run_check() {
  local label=$1
  local fn=$2
  local attempt=1
  while (( attempt <= RETRIES )); do
    if "$fn"; then
      printf '[PASS] %s - %s (attempt %d/%d)\n' "$label" "$LAST_DETAIL" "$attempt" "$RETRIES"
      PASSED=$((PASSED + 1))
      return 0
    fi
    if (( attempt < RETRIES )); then
      printf '[RETRY] %s - %s (attempt %d/%d, retrying in %ss)\n' "$label" "$LAST_DETAIL" "$attempt" "$RETRIES" "$RETRY_DELAY"
      sleep "$RETRY_DELAY"
    fi
    attempt=$((attempt + 1))
  done
  printf '[FAIL] %s - %s (after %d attempts)\n' "$label" "$LAST_DETAIL" "$RETRIES" >&2
  FAILED=$((FAILED + 1))
  return 1
}

if [[ -n $HOST_HEADER ]]; then
  printf 'Running smoke tests against %s (Host: %s)\n' "$BASE_URL" "$HOST_HEADER"
else
  printf 'Running smoke tests against %s\n' "$BASE_URL"
fi

run_check "GET /health/ready" validate_health_ready || true
run_check "GET /swagger" validate_swagger || true
run_check "GET /openapi/v1.json" validate_openapi || true
run_check "GET ${AUTH_PATH} (unauthenticated)" validate_unauthenticated || true

if [[ -n $API_KEY ]]; then
  run_check "GET ${AUTH_PATH} (authenticated)" validate_authenticated || true
else
  printf '[SKIP] GET %s (authenticated) - API_KEY not set\n' "$AUTH_PATH"
fi

printf 'Smoke test summary: %d passed, %d failed\n' "$PASSED" "$FAILED"
(( FAILED == 0 ))
