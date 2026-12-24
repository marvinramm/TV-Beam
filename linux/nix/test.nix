# Casts a real GNOME session to a stand-in for the TV on another machine:
#   nix build .#checks.x86_64-linux.desktop -L
{ module }:
{ pkgs, ... }:

let
  # Quick settings are driven through GNOME Shell itself, like with the mouse.
  shellEval = pkgs.writeShellScriptBin "shell-eval" ''
    exec busctl --user --json=short call org.gnome.Shell /org/gnome/Shell org.gnome.Shell Eval s "$1"
  '';
in
{
  name = "tv-beam-desktop";

  nodes.tv = {
    networking.firewall.enable = false;
    virtualisation.memorySize = 512;
    systemd.services.fake-tv = {
      wantedBy = [ "multi-user.target" ];
      serviceConfig.ExecStart = "${pkgs.python3}/bin/python ${
        pkgs.lib.fileset.toSource {
          root = ../.;
          fileset = pkgs.lib.fileset.unions [
            ../tvbeam
            ../tests
          ];
        }
      }/tests/fake_tv.py Wohnzimmer /tmp/tv";
    };
    environment.systemPackages = [ pkgs.ffmpeg-headless ];
  };

  nodes.pc =
    { lib, ... }:
    {
      imports = [ module ];
      programs.tv-beam.enable = true;

      services.displayManager.gdm.enable = true;
      services.displayManager.autoLogin = {
        enable = true;
        user = "alice";
      };
      services.desktopManager.gnome.enable = true;
      environment.gnome.excludePackages = [ pkgs.gnome-tour ];
      services.gnome.gnome-initial-setup.enable = false;
      services.pipewire = {
        enable = true;
        alsa.enable = true;
        pulse.enable = true;
      };
      users.users.alice = {
        isNormalUser = true;
        uid = 1000;
      };
      i18n.defaultLocale = "de_DE.UTF-8";

      # org.gnome.Shell.Eval only works in unsafe mode
      systemd.user.services."org.gnome.Shell@".serviceConfig.ExecStart = [
        ""
        "${pkgs.gnome-shell}/bin/gnome-shell --unsafe-mode"
      ];

      environment.systemPackages = [
        shellEval
        pkgs.ffmpeg-headless
      ];
      virtualisation = {
        cores = 4;
        memorySize = 2560;
        qemu.options = [
          "-vga none -device virtio-gpu-pci,xres=1280,yres=800"
          "-audiodev none,id=sound -device intel-hda -device hda-output,audiodev=sound"
        ];
      };
      networking.firewall.enable = lib.mkForce true;
    };

  testScript = builtins.readFile ./test.py;
}
