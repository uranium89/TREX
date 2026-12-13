#!/bin/sh
# Render the server template into /tmp (writable even with a read-only rootfs
# and a non-root user) and start nginx with the baked main configuration.
set -eu

upstream="${TREX_API_UPSTREAM:-http://api:8080}"
mkdir -p /tmp/nginx-conf.d
TREX_API_UPSTREAM="$upstream" envsubst '${TREX_API_UPSTREAM}' \
    < /etc/nginx/templates/default.conf.template \
    > /tmp/nginx-conf.d/default.conf

exec nginx -c /usr/local/etc/nginx.conf -g 'daemon off;'
