#!/usr/bin/env bash
set -euo pipefail

url=$1
expected_build=$2
attempts=$3
shift 3

for ((attempt = 1; attempt <= attempts; attempt++)); do
    if observed=$(curl --silent --show-error --max-time 10 --output /dev/null \
        --write-out '%{http_code} %header{x-booking-build}' "$@" -- "$url") &&
        [[ "$observed" == "200 $expected_build" ]]; then
        printf 'Verified build %s at %s\n' "$expected_build" "$url"
        exit 0
    fi
    if ((attempt < attempts)); then
        sleep 10
    fi
done

printf 'Expected HTTP 200 from build %s at %s, received %s\n' "$expected_build" "$url" "$observed" >&2
exit 1
