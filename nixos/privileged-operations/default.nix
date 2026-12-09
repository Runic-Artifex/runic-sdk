# Privileged actions against a real Polkit, in a VM. It installs tests/native/RunicArtifex.Privileged.Smoke (published
# with NativeAOT; its publish directory in RAX_PRIVILEGED_SMOKE) and its generated policy, then runs each
# action as an ordinary user: one a rule allows, one with commands, one a rule denies, one that needs a password with no
# authentication agent, and with an agent that dismisses the request, and one while polkitd is stopped. It needs
# KVM and runs outside the sandbox:
#
#   nix build .#privileged-operations-polkit.driver
#   RAX_PRIVILEGED_SMOKE=/path/to/publish result/bin/nixos-test-driver --no-interactive -o out
{ pkgs }:
let
  agentPython = pkgs.python3.withPackages (p: [ p.dbus-next ]);
in
{
  polkit = pkgs.testers.runNixOSTest {
    name = "runic-artifex-privileged-operations-polkit";
    nodes.machine = {
      imports = [ (pkgs.path + "/nixos/tests/common/user-account.nix") ];
      security.polkit.enable = true;
      security.polkit.enablePkexecWrapper = true;
      security.polkit.extraConfig = ''
        polkit.addRule(function(action, subject) {
          if ((action.id == "dev.rax.privileged-smoke.allowed" || action.id == "dev.rax.privileged-smoke.commands") && subject.user == "alice") return polkit.Result.YES;
          if (action.id == "dev.rax.privileged-smoke.denied") return polkit.Result.NO;
        });
      '';
      # The declared program path: a directory only root can change.
      systemd.tmpfiles.rules = [
        "d /var/lib/rax-privileged 0755 root root -"
        "d /etc/polkit-1/actions 0755 root root -"
        "d /run/runic-artifex-privileged-smoke 0755 root root -"
      ];
    };
    testScript = ''
      import os
      import shlex

      program = "/var/lib/rax-privileged/RunicArtifex.Privileged.Smoke"
      policy = "/etc/polkit-1/actions/dev.rax.privileged-smoke.policy"
      publish = os.environ["RAX_PRIVILEGED_SMOKE"]

      def run(*arguments, prefix=""):
          command = " ".join(shlex.quote(a) for a in [program, "run", *arguments])
          # A SHELL that /etc/shells does not list, as in a development shell, made pkexec exit with 127.
          output = machine.succeed(f"cd /tmp && runuser -u alice -- env RAX_CALLER_SECRET=1 SHELL=/nix/store/00000000000000000000000000000000-bash/bin/bash {prefix}{command} 2>&1")
          print(output)
          return output

      def result(output):
          return [line for line in output.splitlines() if line.startswith("result: ")][-1]

      machine.wait_for_unit("multi-user.target")
      machine.copy_from_host(f"{publish}/RunicArtifex.Privileged.Smoke", program)
      machine.copy_from_host(f"{publish}/share/polkit-1/actions/dev.rax.privileged-smoke.policy", policy)
      machine.succeed(f"chown root:root {program} {policy} && chmod 755 {program} && chmod 644 {policy}")
      machine.succeed("systemctl restart polkit.service")
      machine.wait_until_succeeds("pkaction --action-id dev.rax.privileged-smoke.prompt --verbose | grep -q 'exec.argv1.*prompt'")
      print(machine.succeed("pkaction --action-id dev.rax.privileged-smoke.prompt --verbose"))

      with subtest("An allowed action runs as root with only its argument vector"):
          output = run("allowed", "report", "3", "two words", "; touch /tmp/injected", "$(id)", "`id`", "a'b\"c")
          assert result(output) == "result: completed 3", output
          assert "out: helper dev.rax.privileged-smoke.allowed caller=1000 cwd=/\n" in output + "\n", output
          for argument in ["two words", "; touch /tmp/injected", "$(id)", "`id`", "a'b\"c"]:
              assert f"out: arg <{argument}>" in output, argument
          assert "err: helper stderr line" in output, output
          assert "RAX_CALLER_SECRET" not in output, "pkexec passed the caller's environment"
          machine.fail("test -e /tmp/injected")

      with subtest("Commands share one action, and both sides check their arguments by position"):
          output = run("commands", "report", "4", "two words")
          assert result(output) == "result: completed 4", output
          assert "out: helper dev.rax.privileged-smoke.commands caller=1000 cwd=/\n" in output + "\n", output
          assert "out: arg <two words>" in output, output
          assert result(run("commands", "report", "0")) == "result: completed 0", "a trailing argument may be left out"
          # The caller refuses arguments outside the command before pkexec runs; the helper refuses them too.
          output = machine.fail(f"runuser -u alice -- {program} run commands report 0 'not;allowed' 2>&1")
          assert "ArgumentException" in output, output
          for arguments in ["report 0 'not;allowed'", "report", "state extra", "unknown"]:
              output = machine.fail(f"runuser -u alice -- /run/wrappers/bin/pkexec {program} commands {arguments} 2>&1")
              assert "helper: rejected arguments" in output, f"{arguments}: {output}"

      with subtest("A rule that refuses is denied"):
          output = run("denied", "report", "0")
          assert result(output) == "result: denied", output
          assert "out: helper" not in output, output

      with subtest("No authentication agent is unavailable"):
          output = run("prompt", "report", "0")
          assert result(output) == "result: unavailable BackendUnavailable", output

      with subtest("Dismissing the authentication request is distinct from denial"):
          output = run("prompt", "--wait-for-go", "report", "0", prefix="AGENT_MODE=dismiss ${agentPython}/bin/python3 ${./agent.py} ")
          assert "agent: dismissing dev.rax.privileged-smoke.prompt: Authentication is required to run the <prompt> smoke step & check escaping." in output, output
          assert result(output) == "result: dismissed", output

      with subtest("Cancelling while the authentication dialog is open stops pkexec before the program starts"):
          output = run("prompt", "--wait-for-go", "--cancel-on", "agent-ready", "report", "0",
                       prefix="AGENT_MODE=hold ${agentPython}/bin/python3 ${./agent.py} ")
          assert "agent: holding dev.rax.privileged-smoke.prompt" in output, output
          assert result(output) == "result: cancelled", output
          assert "out: helper" not in output, output

      with subtest("Cancelling a running action closes its input and reports how it ended"):
          output = run("allowed", "--cancel-on", "helper waiting", "wait")
          assert "out: helper stopped by caller" in output, output
          assert result(output) == "result: completed 5", output

      with subtest("A program other users could replace is never started"):
          machine.succeed(f"chmod 777 {program}")
          output = machine.succeed(f"runuser -u alice -- {program} run allowed report 0 2>&1")
          print(output)
          assert result(output).startswith("result: failed InvalidData"), output
          machine.succeed(f"chmod 755 {program}")

      with subtest("Without polkitd the action is unavailable"):
          # NixOS's unit lives in /etc, which outranks a runtime mask; a runtime drop-in makes D-Bus activation fail.
          machine.succeed("mkdir -p /run/systemd/system/polkit.service.d"
                          " && printf '[Service]\\nExecStartPre=/run/current-system/sw/bin/false\\n' > /run/systemd/system/polkit.service.d/fail.conf"
                          " && systemctl daemon-reload && systemctl stop polkit.service")
          output = run("allowed", "report", "0")
          assert result(output) == "result: unavailable BackendUnavailable", output
          machine.succeed("rm -r /run/systemd/system/polkit.service.d && systemctl daemon-reload"
                          " && systemctl reset-failed polkit.service && systemctl start polkit.service")
          assert result(run("allowed", "report", "0")) == "result: completed 0"

      smoke_log = "/run/runic-artifex-privileged-smoke/log"

      def logged(line):
          machine.wait_until_succeeds(f"grep -qF -- '{line}' {smoke_log}", timeout=30)

      def start_caller(*arguments):
          # setpriv executes the caller directly, so its process ID is the caller's.
          command = " ".join(shlex.quote(a) for a in [program, "run", *arguments])
          machine.succeed(f"rm -f {smoke_log}")
          return machine.succeed(f"setpriv --reuid=alice --regid=users --init-groups {command} >/dev/null 2>&1 & echo $!").strip()

      with subtest("The helper resets the working directory, umask, ignored signals, limits, nice value and OOM score the caller chose"):
          state = machine.succeed(
              # nohup ignores SIGHUP; an ignored signal survives exec.
              "runuser -u alice -- sh -c \"umask 000; ulimit -S -n 256; ulimit -t 100; echo 500 > /proc/self/oom_score_adj; cd /tmp;"
              f" exec nice -n 5 nohup /run/wrappers/bin/pkexec --keep-cwd {program} allowed state\" 2>&1")
          print(state)
          before_line = next(l for l in state.splitlines() if l.startswith("state before "))
          after_line = next(l for l in state.splitlines() if l.startswith("state after "))
          field = lambda line, key: line.split(f" {key}=")[1].split()[0]
          assert field(before_line, "cwd") == "/tmp" and field(before_line, "umask") == "0000", f"--keep-cwd and the caller's umask reach the program: {before_line}"
          assert field(after_line, "cwd") == "/" and field(after_line, "umask") == "0022", after_line
          assert "state created mode=644" in state, state
          before, after = int(field(before_line, "sigign"), 16), int(field(after_line, "sigign"), 16)
          assert before & 1 and not after & 1, f"SIGHUP was ignored ({before:x}) and is default again ({after:x})"
          assert after & ~(1 << 12) == 0, f"only SIGPIPE, which .NET ignores itself, stays ignored: {after:x}"
          assert int(field(after_line, "sigblk"), 16) == 0, after_line
          assert "state limit Max core file size: 0 0" in state, state
          assert "state limit Max cpu time: unlimited unlimited" in state, "the caller's CPU time limit of 100 s was lifted"
          assert "state limit Max address space: unlimited unlimited" in state and "state limit Max data size: unlimited unlimited" in state, state
          assert "state nice=0 oom_score_adj=0" in state, "nice 5 and oom_score_adj 500 from the caller were reset"
          nofile = int(state.split("state limit Max open files: ")[1].split()[0])
          assert nofile >= 1024, f"the caller's soft limit of 256 open files was raised: {nofile}"

      with subtest("When the caller dies, a helper that watches its input stops"):
          caller = start_caller("allowed", "wait")
          logged("waiting")
          machine.succeed(f"kill -KILL {caller}")
          logged("stopped by caller")
          machine.wait_until_fails("pgrep -u root -f '[R]unic.Privileged.Smoke allowed wait'", timeout=30)

      with subtest("When the caller dies, a helper that ignores its input runs on, and a child writing to the closed output fails"):
          caller = start_caller("allowed", "ignore")
          logged("ignoring input")
          machine.succeed(f"kill -KILL {caller}")
          logged("finished")
          ignore = machine.succeed(f"cat {smoke_log}")
          print(ignore)
          # .NET's console drops writes to a closed pipe silently, so the helper itself goes on.
          assert "still running 6" in ignore and "standard output is closed" not in ignore, ignore
          # The child inherits an ignored SIGPIPE from the .NET helper, so its write fails with EPIPE instead.
          assert "child exited with 1" in ignore, "a child writing to the closed output fails"

      with subtest("Without pam_systemd the root helper stays in the caller's cgroup, which the caller can kill"):
          machine.succeed("loginctl enable-linger alice")
          machine.wait_for_unit("user@1000.service")
          machine.succeed(f"rm -f {smoke_log}")
          machine.succeed("runuser -u alice -- env XDG_RUNTIME_DIR=/run/user/1000 DBUS_SESSION_BUS_ADDRESS=unix:path=/run/user/1000/bus"
                          f" systemd-run --user --unit=privileged-cgroup {program} run allowed ignore")
          logged("ignoring input")
          helper = machine.succeed(f"grep -o 'pid [0-9]*' {smoke_log}").split()[1]
          cgroup = machine.succeed(f"cut -d: -f3 /proc/{helper}/cgroup").strip()
          print(f"helper {helper} (uid {machine.succeed(f'stat -c %u /proc/{helper}').strip()}) is in {cgroup}")
          assert "/user@1000.service/" in cgroup, cgroup
          machine.succeed(f"runuser -u alice -- sh -c 'echo 1 > /sys/fs/cgroup{cgroup}/cgroup.kill'")
          machine.wait_until_fails(f"test -e /proc/{helper}", timeout=30)
          machine.fail(f"grep -q finished {smoke_log}")

      print(machine.succeed("journalctl -t pkexec --no-pager"))
    '';
  };
}
