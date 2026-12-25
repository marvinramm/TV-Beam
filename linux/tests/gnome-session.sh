#!/bin/sh
# Tests the installed package in a headless GNOME session of a fresh Ubuntu or Debian container:
#   linux/tests/gnome-session.sh <output directory>     (as root, with TV Beam installed)
set -eu
out=$(realpath "${1:?output directory}")
here=$(dirname "$(realpath "$0")")
export HOME=/tmp/home XDG_RUNTIME_DIR=/tmp/runtime XDG_CURRENT_DESKTOP=GNOME LANG=C.UTF-8 LANGUAGE=de
export LIBGL_ALWAYS_SOFTWARE=1 GTK_A11Y=none PYTHONDONTWRITEBYTECODE=1 OUT="$out"
mkdir -p "$out" "$HOME" "$XDG_RUNTIME_DIR" /run/dbus
mkdir -p -m 1777 /tmp/.X11-unix
chmod 1777 /tmp/.X11-unix
chmod 700 "$XDG_RUNTIME_DIR"
dbus-uuidgen --ensure
[ -S /run/dbus/system_bus_socket ] || dbus-daemon --system --fork 2>/dev/null

cat > /tmp/session.sh <<'EOF'
pipewire 2> "$OUT/pipewire.log" &
sleep 1
mkdir -p /run/systemd/seats /run/systemd/sessions /run/systemd/users  # WirePlumber needs them
wireplumber 2> "$OUT/wireplumber.log" &
sleep 2
rm -r /run/systemd/seats  # with it, GNOME would look for logind
gnome-shell --headless --unsafe-mode --virtual-monitor 1920x1200 > "$OUT/gnome-shell.log" 2>&1 &
exec python3 "$1" "$OUT"
EOF
exec timeout -k 5 300 dbus-run-session -- sh /tmp/session.sh "$here/gnome_check.py" 2>&1
