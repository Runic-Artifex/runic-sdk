{ lib, pkgs, ... }:
let
  accessibilityInspector = pkgs.writeShellApplication {
    name = "runic-artifex-atspi";
    runtimeInputs = [ (pkgs.python3.withPackages (ps: [ ps.pyatspi ps.pygobject3 ])) ];
    text = ''
      export RAX_LIBX11="${pkgs.libX11}/lib/libX11.so.6"
      export RAX_LIBXTST="${pkgs.libXtst}/lib/libXtst.so.6"
      export RAX_LIBEI="${pkgs.libei}/lib/libei.so.1"
      export GI_TYPELIB_PATH="${lib.makeSearchPath "lib/girepository-1.0" [ pkgs.at-spi2-core pkgs.glib pkgs.gobject-introspection ]}''${GI_TYPELIB_PATH:+:$GI_TYPELIB_PATH}"
      exec python3 "$@"
    '';
  };
  portalAutomation = pkgs.writeShellApplication {
    name = "runic-artifex-portal-automate";
    text = ''
      exec ${accessibilityInspector}/bin/runic-artifex-atspi ${../tests/native/RunicArtifex.Desktop.Gtk4.Smoke}/automate-usability.py "$@"
    '';
  };
  notificationAutomation = pkgs.writeShellApplication {
    name = "runic-artifex-notification-automate";
    text = ''
      exec ${accessibilityInspector}/bin/runic-artifex-atspi ${../tests/native/RunicArtifex.Desktop.Gtk4.Smoke}/automate-notifications.py "$@"
    '';
  };
in {
  system.build.raxAtspi = accessibilityInspector;
  system.build.raxAutomation = portalAutomation;
  system.build.raxNotificationAutomation = notificationAutomation;
  environment.systemPackages = [ accessibilityInspector portalAutomation notificationAutomation pkgs.orca pkgs.xprop ];
}
