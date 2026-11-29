#!/usr/bin/env python3
"""Byte codec for a narrow radio link field recorder.

Consumes newline-delimited JSON requests on stdin:

    {"encode": [samples]}   -> JSON hex string of one frame
    {"decode": "hex"}       -> JSON list of samples

Anything else (including malformed input) yields JSON null.
"""

import json
import sys

MIN_COUNT = 1
MAX_COUNT = 32
MIN_SAMPLE = 0
MAX_SAMPLE = 4095
DELTA_MAX = 63
ESCAPE = 0x7F

POLY = 0x07
INIT = 0


def crc8(data: bytes) -> int:
    """CRC-8: poly 0x07, init 0, MSB first, no reflection, no final XOR."""
    crc = INIT
    for byte in data:
        crc ^= byte
        for _ in range(8):
            if crc & 0x80:
                crc = ((crc << 1) ^ POLY) & 0xFF
            else:
                crc = (crc << 1) & 0xFF
    return crc


def _check_sample(value):
    if isinstance(value, bool) or not isinstance(value, int):
        raise ValueError("sample must be an integer")
    if value < MIN_SAMPLE or value > MAX_SAMPLE:
        raise ValueError("sample out of range")


def encode(samples):
    """Encode samples into a hex frame (body + CRC trailer)."""
    if not samples:
        raise ValueError("no samples")
    if len(samples) > MAX_COUNT:
        raise ValueError("count exceeds 32")
    for sample in samples:
        _check_sample(sample)

    body = bytearray()
    body.append(len(samples))
    body += samples[0].to_bytes(2, "little")
    prev = samples[0]
    for sample in samples[1:]:
        delta = sample - prev
        if -DELTA_MAX <= delta <= DELTA_MAX:
            body.append(delta + 63)
        else:
            body.append(ESCAPE)
            body += sample.to_bytes(2, "little")
        prev = sample
    body.append(crc8(bytes(body)))
    return body.hex()


def _decode_hex(hexstr):
    """Return the frame bytes for a hex string, or None if malformed."""
    if not isinstance(hexstr, str):
        return None
    if not hexstr:
        return None
    if " " in hexstr:
        return None
    try:
        raw = bytes.fromhex(hexstr)
    except ValueError:
        return None
    if len(raw) % 2:
        return None
    return raw


def decode(hexstr):
    """Decode a hex frame back into samples. Returns None on any error."""
    frame = _decode_hex(hexstr)
    if frame is None:
        raise ValueError("bad hex")

    if len(frame) < 3:
        raise ValueError("truncated")

    count = frame[0]
    if count < MIN_COUNT or count > MAX_COUNT:
        raise ValueError("invalid count")

    pos = 1
    samples = []
    try:
        first = frame[pos] | (frame[pos + 1] << 8)
        pos += 2
        if first < MIN_SAMPLE or first > MAX_SAMPLE:
            raise ValueError("first sample out of range")
        samples.append(first)
        prev = first

        for _ in range(count - 1):
            if pos >= len(frame):
                raise ValueError("truncated")
            token = frame[pos]
            pos += 1
            if token <= 0x7E:
                # Single-byte delta token: 0..126 -> delta -63..63.
                delta = token - 63
                if -DELTA_MAX <= delta <= DELTA_MAX:
                    sample = prev + delta
                    if sample < MIN_SAMPLE or sample > MAX_SAMPLE:
                        raise ValueError("sample out of range")
                    samples.append(sample)
                    prev = sample
                else:
                    raise ValueError("bad delta token")
            elif token == ESCAPE:
                if pos + 2 >= len(frame):
                    raise ValueError("truncated")
                sample = frame[pos] | (frame[pos + 1] << 8)
                pos += 2
                if sample < MIN_SAMPLE or sample > MAX_SAMPLE:
                    raise ValueError("sample out of range")
                samples.append(sample)
                prev = sample
            else:
                raise ValueError("invalid token")
    except (IndexError, ValueError):
        raise ValueError("truncated")

    if pos != len(frame) - 1:
        raise ValueError("trailing data")

    trailer = frame[pos]
    expected = crc8(frame[:pos])
    if trailer != expected:
        raise ValueError("bad crc")

    return samples


def main():
    try:
        for line in sys.stdin:
            line = line.strip()
            if not line:
                continue
            request = json.loads(line)
            if not isinstance(request, dict):
                print("null", flush=True)
                continue
            command = request.get("encode")
            if command is not None:
                samples = command
                if not isinstance(samples, list):
                    print("null", flush=True)
                    continue
                print(json.dumps(encode(samples)), flush=True)
                continue
            command = request.get("decode")
            if command == "hex":
                print(json.dumps(decode(command)), flush=True)
                continue
            print("null", flush=True)
    except (json.JSONDecodeError, TypeError, ValueError):
        print("null", flush=True)


if __name__ == "__main__":
    main()
