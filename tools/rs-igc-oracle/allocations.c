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
__attribute__((destructor)) static void finish(void) {
    uint64_t c = atomic_load_explicit(&calls, memory_order_relaxed);
    uint64_t b = atomic_load_explicit(&bytes, memory_order_relaxed);
    char buffer[160];
    int n = snprintf(buffer, sizeof buffer, "rs_h18_allocations calls=%llu requested_bytes=%llu\n",
        (unsigned long long)c, (unsigned long long)b);
    if (n > 0) { ssize_t result = write(STDERR_FILENO, buffer, (size_t)n); (void)result; }
}
