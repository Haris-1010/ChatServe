#!/bin/sh
set -eu

# Railway mounts the persistent volume as root. Run the connector and browser as node.
if [ "$(id -u)" -eq 0 ]; then
    mkdir -p "$BRIDGE_DATA_DIR"
    chown node:node "$BRIDGE_DATA_DIR"
    chmod 700 "$BRIDGE_DATA_DIR"
    exec gosu node "$@"
fi

exec "$@"
