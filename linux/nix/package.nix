{
  lib,
  stdenvNoCC,
  python3,
  gobject-introspection,
  wrapGAppsHook4,
  glib,
  gtk4,
  libadwaita,
  gst_all_1,
  pipewire,
  util-linux,
}:

let
  python = python3.withPackages (p: [ p.pygobject3 ]);
  uuid = (lib.importJSON ../extension/metadata.json).uuid;
in
stdenvNoCC.mkDerivation {
  pname = "tv-beam";
  version = (lib.importJSON ../extension/metadata.json).version-name;
  src = lib.fileset.toSource {
    root = ../.;
    fileset = lib.fileset.unions [
      ../tvbeam
      ../extension
      ../data
      ../tests
    ];
  };

  nativeBuildInputs = [
    wrapGAppsHook4
    gobject-introspection
  ];
  buildInputs = [
    glib
    gtk4
    libadwaita
    pipewire # pipewiresrc
  ]
  ++ (with gst_all_1; [
    gstreamer
    gst-plugins-base
    gst-plugins-bad # h264parse, VA-API, NVENC
    gst-plugins-ugly # x264
  ]);

  doCheck = true;
  checkPhase = ''
    runHook preCheck
    ${python}/bin/python -m unittest discover -s tests -t .
    runHook postCheck
  '';

  installPhase = ''
    runHook preInstall
    mkdir -p $out/lib/tv-beam $out/share/gnome-shell/extensions
    cp -r tvbeam $out/lib/tv-beam/
    cp -r extension $out/share/gnome-shell/extensions/${uuid}
    find $out -name __pycache__ -prune -exec rm -r {} +
    ${python}/bin/python -m compileall -q $out/lib/tv-beam

    cp extension/strings.json $out/lib/tv-beam/tvbeam/

    install -Dm644 -t $out/share/applications data/app.tvbeam.Window.desktop
    install -Dm644 -t $out/share/icons/hicolor/symbolic/apps data/*-symbolic.svg
    install -Dm644 ${../../docs/icon.png} $out/share/icons/hicolor/256x256/apps/app.tvbeam.Window.png

    mkdir -p $out/share/dbus-1/services
    cat > $out/share/dbus-1/services/app.tvbeam.TvBeam.service <<EOF
    [D-BUS Service]
    Name=app.tvbeam.TvBeam
    Exec=$out/bin/tv-beam service
    EOF
    runHook postInstall
  '';
  dontWrapGApps = true; # there is no program yet to wrap
  preFixup = ''
    makeWrapper ${python}/bin/python $out/bin/tv-beam \
      --add-flags "-m tvbeam" \
      --prefix PYTHONPATH : $out/lib/tv-beam \
      --prefix PATH : ${lib.makeBinPath [ pipewire util-linux ]} \
      "''${gappsWrapperArgs[@]}"
  '';

  passthru.extensionUuid = uuid;

  meta = {
    description = "Mirrors the desktop, with sound, to TV Beam on a Google TV";
    homepage = "https://github.com/marvinramm/TV-Beam";
    license = [
      {
        fullName = "PolyForm Noncommercial License 1.0.0";
        url = "https://polyformproject.org/licenses/noncommercial/1.0.0";
        free = false;
      }
      lib.licenses.gpl2Plus # the GNOME extension
    ];
    platforms = lib.platforms.linux;
    mainProgram = "tv-beam";
  };
}
