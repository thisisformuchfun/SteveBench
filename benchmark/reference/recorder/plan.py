import json
import sys


def design(request):
    drain = request["drain"]
    frames = request["frames"]

    def search(frame_number, available_from, used_ram):
        if frame_number == len(frames):
            return [] if sum(drain[available_from:]) >= used_ram else None
        first, last, duration, size = frames[frame_number]
        for start in range(max(first, available_from), last+1):
            finish = start+duration-1
            if finish >= len(drain):
                break
            before_drain = max(0, used_ram-sum(drain[available_from:finish]))+size
            if before_drain > request["ram"]:
                continue
            rest = search(frame_number+1, finish+1, max(0, before_drain-drain[finish]))
            if rest is not None:
                return [start]+rest
        return None

    return search(0, 0, 0)


for line in sys.stdin:
    print(json.dumps(design(json.loads(line))))
