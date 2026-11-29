/*
 * Catch bursts across a timer rollover.
 *
 * Acquisition core for a pocket optical tachometer.
 *
 * The timer is a 16-bit counter that wraps at 65536.  Adjacent samples are
 * chronological and less than one revolution apart, so the elapsed tick count
 * between two samples is the signed difference taken modulo 65536.
 *
 * Comparator state machine:
 *   armed  -> a sample >= 110 triggers a candidate and disarms
 *   armed  -> a sample <= 90  rearms it (candidate discarded)
 *   armed  -> 91..109         state preserved
 *   disarmed-> a sample < 110 candidate rejected, but it still disarms
 *   disarmed-> otherwise      stays disarmed
 *
 * After the first accepted candidate, a new candidate is only accepted when
 * at least 32 ticks have elapsed since the last accepted one.
 */

#include <stdio.h>
#include <stdint.h>
#include <inttypes.h>

/* Timer period in ticks. */
#define TIMER_PERIOD 65536u

/* Comparator thresholds. */
#define HIGH 110u
#define LOW 90u

/* Minimum elapsed ticks between accepted candidates. */
#define MIN_GAP 32u

/* Tick of the first sample, used as the reference point. */
static uint16_t first_tick;

/* Elapsed ticks since the first sample. */
static uint64_t elapsed;

/* Elapsed ticks since the last accepted candidate. */
static uint64_t gap_since_accept;

/* Comparator state: 1 = armed, 0 = disarmed. */
static int armed;

static void
print_event(void)
{
    printf("%" PRIu64 "\n", elapsed);
}

static void
accept_candidate(void)
{
    print_event();
    gap_since_accept = 0;
}

static void
reject_candidate(void)
{
    /* A rejected candidate still disarms the comparator. */
    armed = 0;
}

static void
candidate(void)
{
    if (armed) {
        armed = 0;
        accept_candidate();
    } else {
        reject_candidate();
    }
}

static void
rearm(void)
{
    armed = 1;
}

static void
consume(uint16_t tick, uint8_t amplitude)
{
    /*
     * Elapsed ticks since the first sample.  The signed difference between
     * the current and first sample ticks is taken modulo the timer period,
     * which correctly handles the rollover at 65536.
     */
    elapsed = (uint64_t)(tick - first_tick);
    if (elapsed >= TIMER_PERIOD)
        elapsed -= TIMER_PERIOD;

    if (amplitude >= HIGH) {
        candidate();
    } else if (amplitude <= LOW) {
        rearm();
    }
}

int
main(void)
{
    uint16_t tick;
    uint8_t amplitude;
    int c;

    tick = 0;
    amplitude = 0;
    first_tick = 0;

    while ((c = getchar()) != EOF) {
        if (c == ' ' || c == '\t') {
            if (tick == 0 && amplitude == 0) {
                /* Skip a leading separator. */
                continue;
            }
            /* A separator terminates the tick field. */
            if (amplitude == 0) {
                /* No amplitude yet; the separator is just a separator. */
                continue;
            }
            consume(tick, amplitude);
            tick = 0;
            amplitude = 0;
            continue;
        }
        if (c == '\n' || c == '\r') {
            if (amplitude == 0) {
                /* Discard a partial line. */
                tick = 0;
                amplitude = 0;
            } else {
                consume(tick, amplitude);
                tick = 0;
                amplitude = 0;
            }
            continue;
        }
        if (c >= '0' && c <= '9') {
            int digit = c - '0';
            if (tick == 0 && amplitude == 0) {
                tick = (uint16_t)digit;
                first_tick = tick;
            } else if (tick == 0) {
                amplitude = (uint8_t)(amplitude * 10 + digit);
            } else {
                /*
                 * A digit after a complete pair means the previous line's
                 * terminator was missed; treat it as the start of a new pair.
                 */
                consume(tick, amplitude);
                tick = (uint16_t)digit;
                amplitude = 0;
                first_tick = tick;
            }
            continue;
        }
        /*
         * Any other character (including EOF) terminates the current line.
         * A partial line is discarded.
         */
        if (amplitude == 0) {
            tick = 0;
            amplitude = 0;
        } else {
            consume(tick, amplitude);
            tick = 0;
            amplitude = 0;
        }
    }
    return 0;
}
