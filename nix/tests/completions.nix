# buildRunicArtifexApplication's completions: a RunicArtifex.CommandLine program's bash, zsh and fish scripts, printed by its
# built-in completion command and installed where the shells look, from tests/fixtures/nix/completions.
{ pkgs, runic-artifex }:
let
  fixture = ../../tests/fixtures/nix/completions;
in
runic-artifex.buildRunicArtifexApplication pkgs {
  pname = "runic-artifex-completions-fixture";
  version = "0.0.0";
  # The flake's source has only the files Git tracks, without build output.
  src = fixture;
  projectFile = "App/App.csproj";
  nugetLockFiles = [ (fixture + "/App/packages.lock.json") ];
  host = null;
  executables = [ "hello" ];
  completions = { };
  meta.mainProgram = "hello";
  doInstallCheck = true;
  installCheckPhase = ''
    runHook preInstallCheck
    grep -q _rax_hello $out/share/bash-completion/completions/hello.bash
    grep -qx '#compdef hello' <(head -n 1 $out/share/zsh/site-functions/_hello)
    grep -q "complete -c 'hello'" $out/share/fish/vendor_completions.d/hello.fish
    # The output selector is --format; its hidden alias --output is not offered.
    for script in $out/share/bash-completion/completions/hello.bash $out/share/zsh/site-functions/_hello \
      $out/share/fish/vendor_completions.d/hello.fish; do
      grep -q -- "'--format'" "$script"
      ! grep -q -- '--output' "$script"
    done
    runHook postInstallCheck
  '';
}
