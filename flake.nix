{
  description = "TV Beam for NixOS: mirror the desktop to Google TV, from the quick settings menu of GNOME or on KDE Plasma";

  inputs.nixpkgs.url = "github:NixOS/nixpkgs/nixos-26.11";

  outputs =
    { self, nixpkgs }:
    let
      inherit (nixpkgs) lib;
      systems = [
        "x86_64-linux"
        "aarch64-linux"
      ];
      forAllSystems =
        f:
        lib.genAttrs systems (
          system:
          f (
            import nixpkgs {
              inherit system;
              config.allowUnfreePredicate = p: lib.getName p == "tv-beam"; # PolyForm Noncommercial
            }
          )
        );
    in
    {
      packages = forAllSystems (pkgs: rec {
        tv-beam = pkgs.callPackage ./linux/nix/package.nix { };
        default = tv-beam;
      });

      nixosModules.default = import ./linux/nix/module.nix { inherit self; };

      # Two virtual machines each: a desktop and a stand-in for the TV
      checks.x86_64-linux =
        let
          test =
            file:
            nixpkgs.legacyPackages.x86_64-linux.testers.runNixOSTest (
              import file { module = self.nixosModules.default; }
            );
        in
        {
          desktop = test ./linux/nix/test.nix;
          kde = test ./linux/nix/kde-test.nix;
        };
    };
}
