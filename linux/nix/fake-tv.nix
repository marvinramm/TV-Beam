# A machine that stands in for the TV
{ name }:
{ pkgs, ... }:
{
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
    }/tests/fake_tv.py '${name}' /tmp/tv";
  };
  environment.systemPackages = [ pkgs.ffmpeg-headless ];
}
