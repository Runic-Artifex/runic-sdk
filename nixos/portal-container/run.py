#!/usr/bin/env python3
"""Boot an isolated managed desktop, run its native suite, collect logs, shut down."""
import argparse
import os
from pathlib import Path
import signal
import subprocess
import tarfile
import time
import uuid

HOST = Path('/run/current-system/sw/bin')
GUEST = '/run/current-system/sw/bin/'


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--desktop', choices=['gnome', 'kde'], required=True)
    parser.add_argument('--system', type=Path, required=True, help='Built NixOS system')
    parser.add_argument('--root', type=Path, required=True, help='Prepared foreign-owned disposable root')
    parser.add_argument('--inputs', type=Path, required=True, help='Immutable Nix store directory containing fixtures')
    parser.add_argument('--runtime', type=Path, help='Immutable prepared Flatpak installation')
    parser.add_argument('--output', type=Path, required=True, help='New host results directory')
    parser.add_argument('--backend', choices=['wayland', 'x11'], help='GTK display backend; defaults to the selected session')
    parser.add_argument('--session', choices=['wayland', 'xorg'], default='wayland', help='Container desktop session')
    parser.add_argument('--flatpak', action='store_true')
    parser.add_argument('--orca', action='store_true')
    parser.add_argument('--notifications', action='store_true', help='Check visible live/cold notification actions')
    parser.add_argument('--keyboard', action='store_true')
    parser.add_argument('--scaling', action='store_true', help='Desktop scaling and pointer checks')
    args = parser.parse_args()
    args.backend = args.backend or ('x11' if args.session == 'xorg' else 'wayland')
    if args.session == 'xorg' and (args.desktop != 'kde' or args.backend != 'x11'):
        parser.error('Standalone Xorg requires KDE and the X11 backend')
    if args.backend == 'x11' and args.desktop != 'kde':
        parser.error('The X11 integration adapter currently requires KDE')
    args.root = args.root.resolve(strict=True)
    args.system = args.system.resolve(strict=True)
    args.inputs = args.inputs.resolve(strict=True)
    if args.runtime:
        args.runtime = args.runtime.resolve(strict=True)
    if not (args.system / 'init').is_file():
        parser.error('--system must contain a built NixOS init')
    if args.root == Path('/') or args.root.stat().st_uid != 0x7ffe0000:
        parser.error('--root must be a disposable directory shifted to foreign root ownership')
    for artifact in [args.inputs, args.runtime]:
        if artifact is not None and (not artifact.is_dir() or not artifact.is_relative_to('/nix/store')):
            parser.error('Input/runtime directories must be immutable Nix store paths')
    if args.flatpak and not args.runtime:
        parser.error('--flatpak requires --runtime')
    required = ['install-flatpak.sh', 'RunicArtifex.Desktop.Gtk4.Smoke.flatpak'] if args.flatpak else ['RunicArtifex.Desktop.Gtk4.Smoke']
    if args.notifications and args.flatpak:
        required.append('RunicArtifex.Desktop.Gtk4.Smoke')
    if any(not (args.inputs / name).is_file() for name in required):
        parser.error('Missing fixture inputs: ' + ', '.join(required))
    args.output.mkdir(parents=True, exist_ok=False)
    machine = 'rax-test-' + uuid.uuid4().hex[:12]
    guest_output = '/home/rax/.cache/' + machine
    wayland = 'rax-wayland' if args.desktop == 'gnome' else 'wayland-0'
    process = None
    leader = None
    x11_env = {}

    def command(argv, **kwargs):
        return subprocess.run(argv, check=True, timeout=kwargs.pop('timeout', 30), **kwargs)

    def enter(argv):
        return [str(HOST / 'nsenter'), '-t', str(leader), '-m', '-U', '-p', '-n', '-i', '-u', '--', *argv]

    def guest(argv, timeout=60, **kwargs):
        env = dict(HOME='/home/rax', XDG_RUNTIME_DIR='/run/user/1000',
                   DBUS_SESSION_BUS_ADDRESS='unix:path=/run/user/1000/bus',
                   WAYLAND_DISPLAY=wayland, XDG_SESSION_TYPE='wayland',
                   XDG_CURRENT_DESKTOP='GNOME' if args.desktop == 'gnome' else 'KDE', PATH=GUEST[:-1])
        if args.session == 'xorg':
            env.pop('WAYLAND_DISPLAY')
            env.update(DISPLAY=':0', XDG_SESSION_TYPE='x11')
        env.update(x11_env)
        return command(enter([GUEST + 'systemd-run', '--wait', '--collect', '--pipe', '--uid=rax',
                              '--working-directory=/home/rax',
                              *['--setenv=' + key + '=' + value for key, value in env.items()], *argv]), timeout=timeout, **kwargs)

    def interrupted(signum, frame):
        raise KeyboardInterrupt('Container test interrupted')

    signal.signal(signal.SIGTERM, interrupted)
    try:
        with (args.output / 'boot.log').open('w') as boot:
            launch = [str(HOST / 'systemd-nspawn'), '--user', '--machine=' + machine,
                      '--directory=' + str(args.root), '--private-users=managed',
                      '--private-users-ownership=foreign', '--volatile=yes', '--tmpfs=/usr/bin:mode=0755',
                      '--private-network', '--bind-ro=/nix/store',
                      '--bind-ro=' + str(args.inputs) + ':/run/rax-test-input', '--console=pipe']
            if args.runtime:
                launch.append('--bind-ro=' + str(args.runtime) + ':/var/lib/flatpak')
            launch.append(str(args.system / 'init'))
            print('Starting', machine, 'from', args.system, flush=True)
            process = subprocess.Popen(launch, stdin=subprocess.PIPE, stdout=boot, stderr=subprocess.STDOUT)
        deadline = time.monotonic() + 90
        while time.monotonic() < deadline:
            if process.poll() is not None:
                raise RuntimeError('Container exited during startup; see boot.log')
            result = subprocess.run([str(HOST / 'machinectl'), 'show', machine, '-p', 'Leader', '--value'],
                                    text=True, capture_output=True, timeout=5)
            if result.returncode == 0 and result.stdout.strip().isdigit():
                leader = int(result.stdout.strip())
                display_socket = '/tmp/.X11-unix/X0' if args.session == 'xorg' else '/run/user/1000/' + wayland
                probe = subprocess.run(enter([GUEST + 'test', '-S', display_socket]),
                                       capture_output=True, timeout=5)
                if probe.returncode == 0:
                    break
            time.sleep(1)
        else:
            raise TimeoutError('Container display did not become ready')
        with (args.output / 'session.log').open('w') as log:
            while time.monotonic() < deadline:
                try:
                    guest([GUEST + 'runic-artifex-session-probe'], stdout=log, stderr=subprocess.STDOUT, timeout=20)
                    break
                except subprocess.CalledProcessError:
                    time.sleep(2)
            else:
                raise TimeoutError('Desktop/portal session did not become ready')
        if args.backend == 'x11':
            environment = guest([GUEST + 'systemctl', '--user', 'show-environment'], capture_output=True, text=True)
            session_env = dict(line.split('=', 1) for line in environment.stdout.splitlines() if '=' in line)
            if not session_env.get('DISPLAY'):
                raise RuntimeError('Guest session did not publish its Xwayland DISPLAY')
            x11_env = {key: session_env[key] for key in ('DISPLAY', 'XAUTHORITY') if key in session_env}
            x11_env.update(GDK_BACKEND='x11', GTK_IM_MODULE='xim', XMODIFIERS='@im=fcitx')
        with (args.output / 'suite.log').open('w') as log:
            if args.flatpak:
                guest([GUEST + 'bash', '/run/rax-test-input/install-flatpak.sh',
                       '/run/rax-test-input/RunicArtifex.Desktop.Gtk4.Smoke.flatpak', args.backend], stdout=log, stderr=subprocess.STDOUT)
                fixture = [GUEST + 'flatpak', 'run', '--user']
                if args.backend == 'x11':
                    fixture += ['--env=GTK_IM_MODULE=xim', '--env=XMODIFIERS=@im=fcitx']
                fixture.append('com.rax.tests.Sandbox')
            else:
                guest([GUEST + 'cp', '/run/rax-test-input/RunicArtifex.Desktop.Gtk4.Smoke', '/home/rax/RunicArtifex.Desktop.Gtk4.Smoke'],
                      stdout=log, stderr=subprocess.STDOUT)
                fixture = [GUEST + 'runic-artifex-container-fixture', '/home/rax/RunicArtifex.Desktop.Gtk4.Smoke', '--usability']
            options = ['--orca'] if args.orca else []
            if args.backend == 'x11':
                options.append('--xorg' if args.session == 'xorg' else '--x11')
            if args.keyboard:
                options.append('--gnome-keyboard' if args.desktop == 'gnome' else '--kde-keyboard')
            if args.scaling:
                options.append('--kde-scaling' if args.desktop == 'kde' else '--gnome-scaling')
            if args.flatpak:
                options.append('--gnome-pickers' if args.desktop == 'gnome' else '--kde-pickers')
            guest([GUEST + 'runic-artifex-portal-automate', '--output', guest_output, '--startup-timeout', '60',
                   *options, '--', *fixture], timeout=660, stdout=log, stderr=subprocess.STDOUT)
            if args.notifications:
                if args.flatpak:
                    guest([GUEST + 'cp', '/run/rax-test-input/RunicArtifex.Desktop.Gtk4.Smoke', '/home/rax/RunicArtifex.Desktop.Gtk4.Smoke'])
                guest([GUEST + 'runic-artifex-notification-automate', '--output', guest_output + '/notifications',
                       '--fixture', '/home/rax/RunicArtifex.Desktop.Gtk4.Smoke'], timeout=180, stdout=log, stderr=subprocess.STDOUT)
    finally:
        # Even failed log collection or shutdown must reap our nspawn process.
        try:
            if leader and process and process.poll() is None:
                try:
                    with (args.output / 'journal.log').open('w') as log:
                        command(enter([GUEST + 'journalctl', '-b', '--no-pager', '-n', '500']), stdout=log, stderr=subprocess.STDOUT)
                    archive = args.output / 'guest-results.tar'
                    with archive.open('wb') as stream:
                        result = subprocess.run(enter([GUEST + 'tar', '-C', guest_output, '-cf', '-', '.']),
                                                stdout=stream, stderr=subprocess.DEVNULL, timeout=20)
                    if result.returncode == 0:
                        with tarfile.open(archive) as contents:
                            contents.extractall(args.output / 'results', filter='data')
                        archive.unlink()
                finally:
                    command(enter([GUEST + 'systemctl', 'poweroff']))
        finally:
            if process:
                try:
                    process.wait(timeout=30)
                except subprocess.TimeoutExpired:
                    process.terminate()
                    try:
                        process.wait(timeout=10)
                    except subprocess.TimeoutExpired:
                        process.kill()
                        process.wait(timeout=10)
                finally:
                    if process.stdin:
                        process.stdin.close()

    print('PASS; results:', args.output, flush=True)


if __name__ == '__main__':
    main()
