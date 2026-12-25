#!/bin/sh
# Builds the package for Ubuntu and Debian: linux/deb/build.sh <output directory>
# It contains only scripts, so the same file fits every release and processor.
set -eu
umask 022
mkdir -p "${1:?output directory}"
out=$(realpath "$1")
cd "$(dirname "$0")/.."
version=$(sed -n 's/^VERSION = "\(.*\)"/\1/p' tvbeam/__init__.py)
uuid=$(sed -n 's/^ *"uuid": "\(.*\)",/\1/p' extension/metadata.json)
root=$(mktemp -d)
trap 'rm -r "$root"' EXIT
chmod 755 "$root"

put() { install -Dm644 -t "$root/$1" "$2"; }

for file in tvbeam/*.py extension/strings.json; do put usr/share/tv-beam/tvbeam "$file"; done
for file in extension/*.js extension/*.json extension/LICENSE; do
    put "usr/share/gnome-shell/extensions/$uuid" "$file"
done
put "usr/share/gnome-shell/extensions/$uuid/icons" extension/icons/tv-beam-symbolic.svg
put usr/share/applications data/app.tvbeam.Window.desktop
put usr/share/icons/hicolor/symbolic/apps data/tvbeam-symbolic.svg
put usr/share/icons/hicolor/symbolic/apps data/tvbeam-live-symbolic.svg
install -Dm644 ../docs/icon.png "$root/usr/share/icons/hicolor/256x256/apps/app.tvbeam.Window.png"
put usr/share/doc/tv-beam deb/copyright

mkdir -p "$root/usr/bin" "$root/usr/share/dbus-1/services" "$root/usr/share/glib-2.0/schemas" "$root/DEBIAN"
cat > "$root/usr/bin/tv-beam" <<EOF
#!/bin/sh
export PYTHONPATH=/usr/share/tv-beam PYTHONDONTWRITEBYTECODE=1
exec /usr/bin/python3 -m tvbeam "\$@"
EOF
chmod 755 "$root/usr/bin/tv-beam"
cat > "$root/usr/share/dbus-1/services/app.tvbeam.TvBeam.service" <<EOF
[D-BUS Service]
Name=app.tvbeam.TvBeam
Exec=/usr/bin/tv-beam service
EOF
# Switches the extension on for users who have not chosen their own list of extensions.
cat > "$root/usr/share/glib-2.0/schemas/50_tv-beam.gschema.override" <<EOF
[org.gnome.shell]
enabled-extensions=['$uuid']
EOF

cat > "$root/DEBIAN/control" <<EOF
Package: tv-beam
Version: $version
Architecture: all
Maintainer: Marvin Ramm <marvin@ramm-eng.de>
Installed-Size: $(du -sk "$root/usr" | cut -f1)
Section: video
Priority: optional
Homepage: https://github.com/marvinramm/TV-Beam
Depends: python3 (>= 3.11), python3-gi, gir1.2-glib-2.0, gir1.2-gstreamer-1.0,
 gir1.2-gst-plugins-base-1.0, gir1.2-gtk-4.0, gir1.2-adw-1 (>= 1.5),
 gstreamer1.0-pipewire, gstreamer1.0-plugins-base, gstreamer1.0-plugins-bad,
 gstreamer1.0-plugins-ugly, pipewire-bin (>= 1.0), util-linux, wireplumber,
 default-dbus-session-bus | dbus-session-bus
Recommends: avahi-daemon, va-driver-all
Description: Mirror the desktop, with sound, to TV Beam on a Google TV
 TV Beam sits in the quick settings menu of GNOME 46 to 51. KDE Plasma 6 and
 other Wayland desktops get a small window and an icon in the system tray.
 .
 The picture goes straight to the TV over the local network, without Google
 Home, an account or a cloud. The TV needs the TV Beam app.
EOF
dpkg-deb --root-owner-group -Zxz --build "$root" "$out/TVBeam-Linux-$version.deb"
