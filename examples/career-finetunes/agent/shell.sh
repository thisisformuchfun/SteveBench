#!/bin/bash
# Start one real Bash command in an unprivileged, offline Ubuntu workspace.
set -euo pipefail
if [[ ${1:-} != --inside ]]; then
    root=$(mktemp -d)
    trap 'rmdir -- "$root"' EXIT
    /usr/bin/timeout --kill-after=3 75 /usr/bin/unshare --user --map-root-user --mount --net --ipc --uts --pid --fork --kill-child \
        /bin/bash "$0" --inside "$root" "$1"
    exit
fi
root=$2
workspace=$3
mount --make-rprivate /
mount -t tmpfs -o size=128m,mode=0755 tmpfs "$root"
mkdir -p "$root"/{usr,dev,proc,tmp,work,etc}
chmod 1777 "$root/tmp"
for entry in bin sbin lib lib64; do ln -s "usr/$entry" "$root/$entry"; done
for source in /usr/bin /usr/sbin /usr/lib64 /usr/lib/*-linux-gnu /usr/lib/python3* /usr/lib/gcc /usr/libexec/gcc /usr/lib/git-core /usr/include /usr/share; do
    [[ -d $source ]] || continue
    mkdir -p "$root$source"
    mount --bind "$source" "$root$source"
    mount -o remount,bind,ro,nosuid,nodev "$root$source"
done
# Debian's cc launcher points through /etc/alternatives. Expose only the compiler target.
if [[ -x /usr/bin/cc ]]; then
    mkdir -p "$root/etc/alternatives"
    ln -s "$(readlink -f /usr/bin/cc)" "$root/etc/alternatives/cc"
fi
for device in null zero urandom; do
    touch "$root/dev/$device"
    mount --bind "/dev/$device" "$root/dev/$device"
done
mount -t proc -o nosuid,nodev,noexec proc "$root/proc"
mount --bind "$workspace" "$root/work"
mount -o remount,bind,nosuid,nodev "$root/work"
ulimit -t 60 -f 65536 -n 256 -v 1572864 -u 256
exec /usr/sbin/chroot "$root" /usr/bin/setpriv --no-new-privs \
    --bounding-set=-all --inh-caps=-all --ambient-caps=-all \
    /usr/bin/env -i HOME=/tmp PATH=/usr/bin:/bin LANG=C.UTF-8 TMPDIR=/tmp PYTHONDONTWRITEBYTECODE=1 \
    /bin/bash --noprofile --norc -c 'cd /work && exec /bin/bash --noprofile --norc -s'
