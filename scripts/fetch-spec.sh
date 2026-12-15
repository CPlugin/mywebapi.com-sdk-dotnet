#!/usr/bin/env bash
# * Copies the canonical merged v2 document into spec/v2.json.
# *
# * The service publishes two documents — the x64 one and the one of the x86 companion
# * host — and the SDK exposes their union. Fetching a single host drops the 13 companion
# * operations silently, so this script takes the merged file the WebAPI repository
# * produces (clients/_tooling/fetch-spec.ts) instead of merging here a second time.
# * Point WEBAPI_SPEC at that file; the default is the sibling WebAPI checkout.
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
SRC="${WEBAPI_SPEC:-$ROOT/../webapi/clients/spec/v2.json}"

if [ ! -f "$SRC" ]; then
  echo "canonical merged spec not found at $SRC — set WEBAPI_SPEC to the merged document" >&2
  exit 1
fi

# * A document without the companion operations is the x64 document alone: refuse it.
for operation in CfgRequestPlugin PluginParamGet ExternalCommandBinary MailSend MailsRequest \
                 NewsSend CfgUpdatePlugin PluginUpdate PluginsGet TradesSnapshot TradesSyncRead \
                 UsersSnapshot UsersSyncRead; do
  if ! grep -q "/api/v2/MT4/{tradePlatform}/$operation" "$SRC"; then
    echo "$SRC has no /$operation — it is not the merged x64 + x86 document" >&2
    exit 1
  fi
done

cp "$SRC" "$ROOT/spec/v2.json"
echo "wrote $ROOT/spec/v2.json from $SRC"
