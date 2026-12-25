# NixOS module: programs.tv-beam.enable = true;
{ self }:
{
  config,
  lib,
  pkgs,
  ...
}:

let
  cfg = config.programs.tv-beam;
in
{
  options.programs.tv-beam = {
    enable = lib.mkEnableOption "TV Beam, in the quick settings menu of GNOME or as a window on other Wayland desktops";
    package = lib.mkOption {
      type = lib.types.package;
      default = self.packages.${pkgs.stdenv.hostPlatform.system}.default;
      defaultText = lib.literalExpression "tv-beam.packages.\${system}.default";
      description = "The TV Beam package to use.";
    };
  };

  config = lib.mkIf cfg.enable {
    environment.systemPackages = [ cfg.package ];
    services.dbus.packages = [ cfg.package ];
    # Switches the extension on for users who have not chosen their own list of extensions.
    programs.dconf = {
      enable = true;
      profiles.user.databases = [
        { settings."org/gnome/shell".enabled-extensions = [ cfg.package.extensionUuid ]; }
      ];
    };
  };
}
