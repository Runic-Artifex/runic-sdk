{
  inputs.runic.url = "github:Runic-Artifex/runic-sdk";
  outputs = { runic, ... }: { packages = runic.lib.buildRunicApplication { }; };
}
