#!/usr/bin/env bash
set -euo pipefail
set +x
: "${BOOK_SSH_KEY:?}" "${BOOK_SSH_USER:?}" "${BOOK_REVISION:?}"
: "${BOOK_SSH_HOST:?}" "${BOOK_KNOWN_HOSTS:?}" "${BOOK_REVISION_URL:?}"
[[ "$BOOK_REVISION" =~ ^[a-f0-9]{40}$ ]] || exit 2
book_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
ssh -F /dev/null -i "$BOOK_SSH_KEY" \
    -o BatchMode=yes -o IdentitiesOnly=yes -o StrictHostKeyChecking=yes \
    -o UserKnownHostsFile="$BOOK_KNOWN_HOSTS" \
    -o ConnectTimeout=15 -o ServerAliveInterval=15 -o ServerAliveCountMax=4 \
    "$BOOK_SSH_USER@$BOOK_SSH_HOST" "$BOOK_REVISION" < "$book_dir/site.tar.gz"
served_revision="$(curl --fail --silent --show-error -- "$BOOK_REVISION_URL")"
test "$served_revision" = "$BOOK_REVISION"
