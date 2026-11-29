#include <stdio.h>
#include <stdint.h>

#define MOD 65536u

int main(void)
{
    unsigned tick, amp;
    uint32_t prev_tick = 0;
    unsigned long long elapsed = 0;
    int have_first = 0;
    int armed = 1;
    int have_accepted = 0;
    unsigned long long last_accepted = 0;

    while (scanf("%u %u", &tick, &amp) == 2) {
        if (!have_first) {
            have_first = 1;
            prev_tick = tick;
            elapsed = 0;
        } else {
            elapsed += (unsigned long long)((tick - prev_tick) & (MOD - 1u));
            prev_tick = tick;
        }

        if (amp >= 110) {
            if (armed) {
                armed = 0; /* candidate: disarm immediately, even if rejected */
                if (!have_accepted || elapsed - last_accepted >= 32) {
                    printf("%llu\n", elapsed);
                    last_accepted = elapsed;
                    have_accepted = 1;
                }
            }
        } else if (amp <= 90) {
            armed = 1;
        }
        /* middle band (91..109): state preserved */
    }

    return 0;
}
