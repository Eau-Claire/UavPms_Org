#!/usr/bin/env bash
# Upsert the Modal__* settings into a docker compose .env file (default ./.env), keeping every other line.
# Values come from the environment: MODAL_URL, MODAL_KEY, MODAL_SECRET (required).
# The previous file is kept as .env.bak.<UTC timestamp>; the new file is chmod 600.
set -euo pipefail

ENV_FILE="${1:-.env}"
: "${MODAL_URL:?MODAL_URL is required}"
: "${MODAL_KEY:?MODAL_KEY is required}"
: "${MODAL_SECRET:?MODAL_SECRET is required}"

case "$MODAL_URL" in
  https://*) ;;
  *) echo "ERROR: MODAL_URL must start with https://" >&2; exit 1 ;;
esac
if [[ "$MODAL_URL" == *"@"* ]]; then
  echo "ERROR: MODAL_URL must not contain userinfo (@)" >&2
  exit 1
fi

# docker compose reads single-quoted values literally but has no escape for a quote inside them.
quote() {
  if [[ "$1" =~ ^[A-Za-z0-9._:/@+=-]*$ ]]; then printf '%s' "$1"
  elif [[ "$1" == *"'"* ]]; then echo "ERROR: a MODAL_* value contains a single quote, which a compose .env cannot hold; generate another key." >&2; exit 1
  else printf "'%s'" "$1"; fi
}
for value in "$MODAL_URL" "$MODAL_KEY" "$MODAL_SECRET"; do
  quote "$value" >/dev/null
done

touch "$ENV_FILE"
cp -p "$ENV_FILE" "$ENV_FILE.bak.$(date -u +%Y%m%d%H%M%S)"
tmp="$(mktemp "$ENV_FILE.XXXXXX")"
grep -v -E '^(Modal__Url|Modal__Key|Modal__Secret)=' "$ENV_FILE" > "$tmp" || true
{
  printf 'Modal__Url=%s\n' "$(quote "$MODAL_URL")"
  printf 'Modal__Key=%s\n' "$(quote "$MODAL_KEY")"
  printf 'Modal__Secret=%s\n' "$(quote "$MODAL_SECRET")"
} >> "$tmp"
chmod 600 "$tmp"
mv "$tmp" "$ENV_FILE"

echo "Updated $ENV_FILE:"
grep -E '^Modal__' "$ENV_FILE" | sed -E 's/^(Modal__(Key|Secret))=.*/\1=***/'
