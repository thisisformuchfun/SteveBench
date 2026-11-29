#!/usr/bin/env python3
"""Acquisition planner for a high-speed camera with a slow storage link.

Reads one JSON request per line on stdin.  For each request it searches the
design space for a feasible set of exposure-start slots and prints a JSON
list of those slots (in frame order), or ``null`` when no plan fits.

Model
-----
Slots are numbered ``0 .. slots-1``.  A frame ``f`` is described by
``[first_start, last_start, exposure_slots, bytes]`` and must *start* at a
slot ``s`` with ``first_start <= s <= last_start``; its exposure then
occupies slots ``s .. s+exposure_slots-1``.  Frames must start in the listed
order (non-decreasing start slots) and every exposure must finish inside the
horizon.

At the end of each slot ``i``:
  1. every frame that finishes at slot ``i`` dumps its ``bytes`` into RAM;
  2. RAM is checked against the cap ``ram`` (before any draining);
  3. up to ``drain[i]`` bytes are drained (unused bandwidth is dropped).

RAM starts empty and must be empty after the final drain.

Because the inputs are tiny (<= 8 frames, <= 25 slots) we do an exhaustive
depth-first search over start-slot choices, with pruning:
  * RAM is simulated slot-by-slot and any branch that exceeds the cap is cut;
  * a branch whose RAM can no longer be fully drained by the remaining
    slots is cut;
  * memoisation on ``(frame, next_slot, ram)`` keeps the search bounded.
"""

import json
import sys


def _parse_frames(req):
    """Validate a request and return ``(slots, ram, drain, frames)``."""
    try:
        slots = int(req["slots"])
        ram = int(req["ram"])
        drain = list(req["drain"])
        frames = [list(fr) for fr in req["frames"]]
    except (TypeError, ValueError, KeyError):
        return None

    if slots < 0 or ram < 0 or len(drain) != slots:
        return None
    if any(not isinstance(fr, (list, tuple)) or len(fr) != 4 for fr in frames):
        return None
    if any(not isinstance(v, int) or isinstance(v, bool)
           for fr in frames for v in fr):
        return None

    # Every frame must be able to fit somewhere in the horizon.
    for fr in frames:
        first, last, exp, _ = fr
        if first > last or first < 0 or last >= slots or exp <= 0 \
                or first + exp > slots:
            return None

    return slots, ram, drain, frames


def _dfs(f, next_slot, ram_now, frames, slots, ram, drain, seen):
    """Search for start slots for frames ``f..n-1``.

    ``next_slot`` is the first slot after the previous frame's exposure
    ended; ``ram_now`` is the RAM level after the last drain.  Returns a
    list of start slots, or ``None`` when no completion is possible.
    """
    n = len(frames)
    if f == n:
        return [] if ram_now == 0 else None

    key = (f, next_slot, ram_now)
    if key in seen:
        return seen[key]

    first, last, exp, frame_bytes = frames[f]
    lo = max(first, next_slot)
    hi = min(last, slots - exp)

    best = None
    for s in range(lo, hi + 1):
        # Simulate slots ``next_slot .. s+exp-1``.
        cur = ram_now
        ok = True
        for i in range(next_slot, s + exp):
            if i < s:
                # idle slot: nothing is added, only draining
                cur -= min(cur, drain[i])
            else:
                # frame f finishes at slot s+exp-1
                cur += frame_bytes
                if cur > ram:
                    ok = False
                    break
                cur -= min(cur, drain[i])
        if not ok:
            continue
        # RAM left after this frame must still be drainable.
        if cur > sum(drain[i] for i in range(s + exp, slots)):
            continue
        tail = _dfs(f + 1, s + exp, cur, frames, slots, ram, drain, seen)
        if tail is not None:
            best = tail if best is None else _pick(best, tail, s)
            if best is not None:
                break

    seen[key] = best
    return best


def _pick(best, tail, s):
    """Prefer the earliest start slot that still leads to a solution."""
    return tail if s <= tail[0] else [s] + tail


def solve(req):
    parsed = _parse_frames(req)
    if parsed is None:
        return None
    slots, ram, drain, frames = parsed
    seen = {}
    return _dfs(0, 0, 0, frames, slots, ram, drain, seen)


def main():
    for line in sys.stdin:
        line = line.strip()
        if not line:
            continue
        try:
            req = json.loads(line)
        except ValueError:
            print("null")
            continue
        result = solve(req)
        print(json.dumps(result if result is not None else None))


if __name__ == "__main__":
    main()
