# Casts a KDE Plasma session, where the picture comes through the desktop portal:
#   nix build .#checks.x86_64-linux.kde -L
{ module }:
{ pkgs, ... }:

{
  name = "tv-beam-kde";

  nodes.tv = import ./fake-tv.nix { name = "Living room"; };

  nodes.pc =
    { lib, ... }:
    {
      imports = [ module ];
      programs.tv-beam.enable = true;

      services.displayManager.sddm = {
        enable = true;
        wayland.enable = true;
      };
      services.displayManager.autoLogin = {
        enable = true;
        user = "alice";
      };
      services.desktopManager.plasma6.enable = true;
      environment.plasma6.excludePackages = with pkgs.kdePackages; [
        elisa
        khelpcenter
        kate
        okular
        gwenview
      ];
      services.pipewire = {
        enable = true;
        alsa.enable = true;
        pulse.enable = true;
      };
      users.users.alice = {
        isNormalUser = true;
        uid = 1000;
      };
      i18n.defaultLocale = "en_US.UTF-8";

      environment.etc."xdg/kscreenlockerrc".text = "[Daemon]\nAutolock=false\n";
      environment.systemPackages = [ pkgs.ffmpeg-headless ];
      virtualisation = {
        cores = 4;
        memorySize = 3072;
        qemu.options = [
          "-vga none -device virtio-gpu-pci,xres=1280,yres=800"
          "-audiodev none,id=sound -device intel-hda -device hda-output,audiodev=sound"
        ];
      };
      networking.firewall.enable = lib.mkForce true;
    };

  skipTypeCheck = true; # the driver has no types for mouse clicks
  testScript = builtins.readFile ./kde-test.py;
}
