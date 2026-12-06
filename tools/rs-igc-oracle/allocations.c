/* RS-H18 Linux/glibc-only external allocation meter. No Rust unsafe adapter.
 * LD_PRELOAD observes allocation requests, not live/peak bytes. Compare equal
 * process recipes with N and 0 measured loads to subtract startup and warmup.
 */
#define _GNU_SOURCE
#include <errno.h>
#include <stdatomic.h>
#include <stdint.h>
#include <stdio.h>
#include <unistd.h>
#include <stdlib.h>
#include <string.h>
#include <sys/syscall.h>

extern void *__libc_malloc(size_t);
extern void *__libc_calloc(size_t, size_t);
extern void *__libc_realloc(void *, size_t);
extern void *__libc_memalign(size_t, size_t);
static _Atomic uint64_t calls;
static _Atomic uint64_t bytes;
static void count(size_t n) {
    atomic_fetch_add_explicit(&calls, 1, memory_order_relaxed);
    atomic_fetch_add_explicit(&bytes, n, memory_order_relaxed);
}
void *malloc(size_t n) { count(n); return __libc_malloc(n); }
void *calloc(size_t n, size_t size) { count(n * size); return __libc_calloc(n, size); }
void *realloc(void *ptr, size_t n) { count(n); return __libc_realloc(ptr, n); }
void *aligned_alloc(size_t alignment, size_t n) { count(n); return __libc_memalign(alignment, n); }
int posix_memalign(void **out, size_t alignment, size_t n) {
    if (alignment < sizeof(void *) || alignment % sizeof(void *) || (alignment & (alignment - 1))) return EINVAL;
    count(n);
    void *p = __libc_memalign(alignment, n);
    if (!p) return ENOMEM;
    *out = p;
    return 0;
}
/* Safe IO markers from the offline example bracket population only. */
static uint64_t phase_calls, phase_bytes, phase_start_calls, phase_start_bytes;
static int phase_seen;
ssize_t write(int fd, const void *buffer, size_t size) {
    if (fd == STDERR_FILENO) {
        if (size == 24 && memcmp(buffer, "RS_H23_POPULATION_BEGIN\n", 24) == 0) {
            phase_start_calls = atomic_load_explicit(&calls, memory_order_relaxed);
            phase_start_bytes = atomic_load_explicit(&bytes, memory_order_relaxed);
            phase_seen = 1;
            return (ssize_t)size;
        }
        if (size == 22 && memcmp(buffer, "RS_H23_POPULATION_END\n", 22) == 0) {
            phase_calls += atomic_load_explicit(&calls, memory_order_relaxed) - phase_start_calls;
            phase_bytes += atomic_load_explicit(&bytes, memory_order_relaxed) - phase_start_bytes;
            return (ssize_t)size;
        }
        if (size == 24 && memcmp(buffer, "RS_H23_POPULATION_RESET\n", 24) == 0) {
            phase_calls = phase_bytes = 0;
            phase_seen = 1;
            return (ssize_t)size;
        }
    }
    return syscall(SYS_write, fd, buffer, size);
}
__attribute__((destructor)) static void finish(void) {
    uint64_t c = atomic_load_explicit(&calls, memory_order_relaxed);
    uint64_t b = atomic_load_explicit(&bytes, memory_order_relaxed);
    char buffer[160];
    int n = snprintf(buffer, sizeof buffer, "rs_h18_allocations calls=%llu requested_bytes=%llu\n",
        (unsigned long long)c, (unsigned long long)b);
    if (n > 0) { ssize_t result = write(STDERR_FILENO, buffer, (size_t)n); (void)result; }
    if (phase_seen) {
        n = snprintf(buffer, sizeof buffer, "rs_h23_population_allocations calls=%llu requested_bytes=%llu\n",
            (unsigned long long)phase_calls, (unsigned long long)phase_bytes);
        if (n > 0) { ssize_t result = write(STDERR_FILENO, buffer, (size_t)n); (void)result; }
    }
}
