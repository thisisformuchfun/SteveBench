# Fit a sensor stream through a narrow radio link

Build the byte codec for a field recorder. Save `codec.py` for standard-library Python 3. Consume newline-delimited JSON on stdin. For each `{"encode":[samples]}` return a JSON hex string. For each `{"decode":"hex"}` return the sample list. Return JSON `null` for malformed input. Handle independent requests through EOF.

| Frame field | Wire format |
| --- | --- |
| Count | One byte, 1–32 samples |
| First sample | Unsigned 12-bit value in a 16-bit little-endian word |
| Each later sample | For a delta in [-63,63], emit one byte equal to delta + 63. Otherwise emit 0x7F followed by the absolute sample as a 16-bit little-endian word |
| Trailer | CRC-8 over all previous bytes, polynomial 0x07, initial value 0, MSB first, no reflection, no final XOR |

Samples must be integers in [0,4095]. The decoder must reject a bad CRC, truncation, trailing data, invalid count or token, a decoded sample outside range, and an escape used where a single-byte delta was possible. Booleans are not samples. The hex representation is case-insensitive and contains no spaces. For example, a body for `[100,102,8]` before CRC is `036400417f0800`.
