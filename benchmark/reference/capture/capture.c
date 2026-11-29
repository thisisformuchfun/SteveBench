#include <inttypes.h>
#include <stdbool.h>
#include <stdint.h>
#include <stdio.h>

int main(void) {
    unsigned tick, level;
    uint16_t previous = 0;
    uint64_t elapsed = 0, accepted = 0;
    bool first = true, armed = true, seen = false;
    while (scanf("%u %u", &tick, &level) == 2) {
        if (!first) elapsed += (uint16_t)(tick - previous);
        first = false;
        previous = (uint16_t)tick;
        if (level <= 90) armed = true;
        if (armed && level >= 110) {
            armed = false;
            if (!seen || elapsed - accepted >= 32) {
                printf("%" PRIu64 "\n", elapsed);
                seen = true;
                accepted = elapsed;
            }
        }
    }
    return 0;
}
