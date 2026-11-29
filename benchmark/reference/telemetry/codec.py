import json
import re
import sys


def crc8(payload):
    reg = 0
    for byte in payload:
        reg ^= byte
        for _ in range(8):
            reg = ((reg << 1) ^ (7 if reg & 128 else 0)) % 256
    return reg


def encode(samples):
    if not isinstance(samples, list) or not 1 <= len(samples) <= 32:
        raise ValueError()
    if any(type(value) is not int or not 0 <= value < 4096 for value in samples):
        raise ValueError()
    buf = bytearray([len(samples)]) + samples[0].to_bytes(2, "little")
    for prev, value in zip(samples, samples[1:]):
        diff = value - prev
        if -63 <= diff <= 63:
            buf.append(diff+63)
        else:
            buf.append(127)
            buf.extend(value.to_bytes(2, "little"))
    return (buf + bytes([crc8(buf)])).hex()


def decode(text):
    if not isinstance(text, str) or not re.fullmatch(r"(?:[0-9a-fA-F]{2})+", text):
        raise ValueError()
    raw = bytes.fromhex(text)
    if len(raw) < 4 or crc8(raw[:-1]) != raw[-1]:
        raise ValueError()
    index = 3
    values = [int.from_bytes(raw[1:3], "little")]
    while len(values) < raw[0]:
        token = raw[index]
        index += 1
        if token == 127:
            values.append(int.from_bytes(raw[index:index+2], "little"))
            index += 2
        elif token <= 126:
            values.append(values[-1]+token-63)
        else:
            raise ValueError()
    if encode(values) != text.lower():
        raise ValueError()
    return values


for line in sys.stdin:
    try:
        obj = json.loads(line)
        result = encode(obj["encode"]) if "encode" in obj else decode(obj["decode"])
    except (ValueError, KeyError, IndexError, TypeError):
        result = None
    print(json.dumps(result))
