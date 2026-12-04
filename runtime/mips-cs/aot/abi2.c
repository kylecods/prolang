#include <stdint.h>
#include <stdbool.h>
typedef struct { int32_t Kind, Data; } Value;
extern int ext9(int, int, int, int, int, int, int, int, int);
extern int ext_value(int, Value, int);
extern uint8_t ext_u8(void);
extern uint16_t ext_u16(void);
extern bool ext_bool(void);
__attribute__((noinline)) int caller9(void)
{
    return ext9(11, 22, 33, 44, 55, 66, 77, 88, 99);
}
__attribute__((noinline)) int callee9(int a, int b, int c, int d, int e, int f, int g, int h, int i)
{
    return a + 2 * b + 3 * c + 4 * d + 5 * e + 6 * f + 7 * g + 8 * h + 9 * i;
}
__attribute__((noinline)) int caller_value(void)
{
    Value v = {123, 456};
    return ext_value(42, v, 99);
}
__attribute__((noinline)) int callee_value(int a, Value v, int b)
{
    return a + v.Kind + v.Data + b;
}
__attribute__((noinline)) uint8_t ret_u8(int x)
{
    return x;
}
__attribute__((noinline)) uint16_t ret_u16(int x)
{
    return x;
}
__attribute__((noinline)) bool ret_bool(int x)
{
    return x;
}
__attribute__((noinline)) int use_u8(void)
{
    return ext_u8() + 1234;
}
__attribute__((noinline)) int use_u16(void)
{
    return ext_u16() + 1234;
}
__attribute__((noinline)) int use_bool(void)
{
    return ext_bool() + 1234;
}
__attribute__((noinline)) int saved_regs(int a, int b, int c, int d, int e, int f, int g, int h, int i)
{
    asm volatile ("" ::: "$16", "$17", "$18", "$19", "$20", "$21", "$22", "$23", "$30");
    return ext9(a, b, c, d, e, f, g, h, i) + a;
}
extern int ext5(int, int, int, int, int);
extern int ext6(int, int, int, int, int, int);
extern int ext7(int, int, int, int, int, int, int);
extern int ext8(int, int, int, int, int, int, int, int);
__attribute__((noinline)) int caller5(void)
{
    return ext5(11, 22, 33, 44, 55);
}
__attribute__((noinline)) int caller6(void)
{
    return ext6(11, 22, 33, 44, 55, 66);
}
__attribute__((noinline)) int caller7(void)
{
    return ext7(11, 22, 33, 44, 55, 66, 77);
}
__attribute__((noinline)) int caller8(void)
{
    return ext8(11, 22, 33, 44, 55, 66, 77, 88);
}
