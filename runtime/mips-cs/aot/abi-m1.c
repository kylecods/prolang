#include <stdint.h>

typedef struct {
    int32_t count, result, has_this;
    int32_t *types;
} MethodSignature;

extern MethodSignature callee(int32_t tag, uint64_t mask, int32_t a, int32_t b,
                              int32_t c, int32_t d, int32_t e, int32_t f, int32_t g);
volatile MethodSignature result;

void caller(void) {
    result = callee(1, UINT64_C(0x1234567887654321), 3, 4, 5, 6, 7, 8, 9);
}

MethodSignature larger_return(int32_t count, uint64_t mask, int32_t *types) {
    return (MethodSignature){count, (int32_t)(mask >> 32), (int32_t)mask, types};
}

extern uint64_t split_probe(int32_t a, int32_t b, int32_t c, int32_t d, int32_t e,
                            int32_t f, int32_t g, uint64_t mask, int32_t tail);
uint64_t split_caller(void) {
    return split_probe(1, 2, 3, 4, 5, 6, 7, UINT64_C(0x1234567887654321), 9);
}
