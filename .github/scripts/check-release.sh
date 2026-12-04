#!/usr/bin/env bash
set -euo pipefail

url=$1
expected_build=$2
attempts=$3
service=$4
shift 4

format='%{http_code} %header{x-booking-build}'
expected="200 $expected_build"
case "$service" in
    api) ;;
    mvc)
        format+=' %header{x-booking-api-build}'
        expected+=" $expected_build"
        ;;
    *) printf 'Unknown service %s\n' "$service" >&2; exit 2 ;;
esac

for ((attempt = 1; attempt <= attempts; attempt++)); do
    if observed=$(curl --silent --show-error --max-time 10 --output /dev/null \
        --write-out "$format" "$@" -- "$url") &&
        [[ "$observed" == "$expected" ]]; then
        printf 'Verified build %s at %s\n' "$expected_build" "$url"
        exit 0
    fi
    if ((attempt < attempts)); then
        sleep 10
    fi
done

printf 'Expected %s response "%s" at %s, received "%s"\n' "$service" "$expected" "$url" "$observed" >&2
exit 1
