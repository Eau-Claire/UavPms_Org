#!/usr/bin/env bash
# Production health checks for the AI pipeline. Runs on the server (needs docker access).
# Usage: check_production.sh [--strict]
#   default : configuration checks fail the run; queue backlog/stuck runs are warnings
#   --strict: every check fails the run (used by the scheduled health check)
set -u

STRICT=false
[ "${1:-}" = "--strict" ] && STRICT=true

DB_CONTAINER="${DB_CONTAINER:-uavpms-db}"
DB_USER="${DB_USER:-uavpms}"
DB_NAME="${DB_NAME:-uavpms}"
AI_CONTAINER="${AI_CONTAINER:-uav-ai-inspection-service}"
OPS_CONTAINER="${OPS_CONTAINER:-uav-operations-service}"
RABBIT_CONTAINER="${RABBIT_CONTAINER:-uav-rabbitmq}"
STUCK_MINUTES="${STUCK_MINUTES:-30}"
STATE_DIR="${STATE_DIR:-$HOME/.uavpms-ops}"

failures=0
warnings=0
ok()   { echo "OK    $*"; }
bad()  { echo "FAIL  $*"; failures=$((failures + 1)); }
info() { echo "INFO  $*"; }
warn() { if $STRICT; then bad "$*"; else echo "WARN  $*"; warnings=$((warnings + 1)); fi; }
sql()  { docker exec "$DB_CONTAINER" psql -U "$DB_USER" -d "$DB_NAME" -tAX -v ON_ERROR_STOP=1 -c "$1"; }

echo "== AI pipeline health ($(date -u +%FT%TZ), strict=$STRICT)"

# 1. AI runs call Modal directly over HTTPS (BE-REQ-212); the old RabbitMQ bridge is gone.
modal_url="$(docker exec "$AI_CONTAINER" printenv Modal__Url 2>/dev/null || echo "")"
if [ -n "$modal_url" ]; then ok "Modal__Url is configured on $AI_CONTAINER"; else bad "Modal__Url is unset on $AI_CONTAINER"; fi

# 2. Dead-letter queues of the remaining RabbitMQ flows.
queues="$(docker exec "$RABBIT_CONTAINER" rabbitmqctl -q list_queues name messages consumers 2>/dev/null)"
if [ -z "$queues" ]; then
  bad "cannot list RabbitMQ queues in $RABBIT_CONTAINER"
else
  # Dead-letter queues: only growth since the previous check is a problem; old backlog is reported once.
  mkdir -p "$STATE_DIR"
  for q in ai.analysis.result.dead-letter ai.analysis.dead-letter; do
    n="$(awk -v q="$q" '$1==q {print $2}' <<<"$queues")"; n="${n:-0}"
    state="$STATE_DIR/$q.count"
    prev="$(cat "$state" 2>/dev/null || echo "")"
    if [ "$n" = "0" ]; then ok "$q is empty"
    elif [ -z "$prev" ]; then info "$q holds $n message(s); recorded as baseline"
    elif [ "$n" -gt "$prev" ]; then warn "$q grew from $prev to $n message(s)"
    else info "$q holds $n old message(s), no new ones"; fi
    echo "$n" >"$state"
  done
fi

# 4. Every AiLabel:* mapping points to an existing defect category (or NONE).
broken="$(sql "SELECT s.\"Key\" || ' -> ' || coalesce(s.\"Value\", '') FROM \"SystemSettings\" s
  WHERE s.\"Key\" LIKE 'AiLabel:%' AND NOT s.\"IsDeleted\" AND upper(coalesce(s.\"Value\", '')) <> 'NONE'
  AND NOT EXISTS (SELECT 1 FROM \"DefectCategories\" c WHERE c.\"CategoryCode\" = s.\"Value\")" 2>&1)"
if [ $? -ne 0 ]; then bad "cannot read AiLabel mappings: $broken"
elif [ -n "$broken" ]; then bad "AiLabel mappings without a DefectCategory: $(tr '\n' ' ' <<<"$broken")"
else ok "AiLabel mappings resolve to DefectCategories"; fi

# 6. No analysis run stuck in Pending/Processing.
# Only runs stuck within the last day count as a new problem; older ones are reported as info.
stuck="$(sql "SELECT count(*) FILTER (WHERE \"CreatedAt\" >= now() - interval '1 day') || ' ' || count(*)
  FROM \"AIAnalysisRuns\" WHERE NOT \"IsDeleted\" AND \"Status\" IN ('Pending','Processing')
  AND \"CreatedAt\" < now() - interval '$STUCK_MINUTES minutes'" 2>&1)"
recent="${stuck%% *}"; total="${stuck##* }"
if ! [[ "$recent" =~ ^[0-9]+$ ]]; then bad "cannot count stuck runs: $stuck"
elif [ "$recent" != "0" ]; then warn "$recent run(s) stuck in Pending/Processing over $STUCK_MINUTES min (last 24h)"
elif [ "$total" != "0" ]; then info "$total old run(s) stuck for more than a day (close them with the STALE_PENDING update)"
else ok "no runs stuck over $STUCK_MINUTES min"; fi

# 7. Internal secret hardening (telemetry goes UAV -> MQTT -> FE directly, not through the backend).
shared_key="$(docker exec "$OPS_CONTAINER" printenv InternalServices__SharedKey 2>/dev/null || echo unset)"
if [ "$shared_key" = "uavpms-internal-shared-key" ] || [ "$shared_key" = "unset" ] || [ -z "$shared_key" ]; then
  bad "InternalServices__SharedKey is unset or using the insecure legacy default"
else
  ok "InternalServices__SharedKey is configured"
fi

echo "== $failures failure(s), $warnings warning(s)"
[ "$failures" -eq 0 ]
