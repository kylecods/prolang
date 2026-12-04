#ifndef PROLANG_HOT_SUPPORT_H
#define PROLANG_HOT_SUPPORT_H
#include <stddef.h>
#include <stdint.h>
#include <stdbool.h>

typedef union pvm_array_header pvm_array_header;
union pvm_array_header
{
    struct
    {
        int32_t length;
        size_t bytes;
        pvm_array_header *previous, *next;
    } info;
    uint64_t align;
};

__attribute__((noreturn)) void Host_Fail(const char *message);
void *pvm_array(int32_t length, size_t element_size);
static inline __attribute__((always_inline)) void *pvm_at(void *array, int32_t index, size_t element_size)
{
    if (!array)
    {
        Host_Fail("null array");
    }
    pvm_array_header *header = (pvm_array_header *)array - 1;
    if (element_size == 0)
    {
        return &header->info.length;
    }
    if ((uint32_t)index >= (uint32_t)header->info.length)
    {
        Host_Fail("array index out of bounds");
    }
    return (unsigned char *)array + (size_t)index * element_size;
}

/* Generated .Length uses the same checked header access. Accesses to an
 * element always pass sizeof(element), so the mode folds away in GCC. */
#define pvm_length(array) (*(const int32_t *)pvm_at((void *)(array), 0, 0))

int Host_Length(const char *text);
uint16_t pvm_string_at(const char *text, int index);
void Host_Ascii(const char *text, uint16_t *output, int length);
int Host_Number(int value, bool uns, uint16_t *output);
void Host_Write(const uint16_t *chars, int length);
void Host_Call(int method, int frame, void *result);
void Host_Collected(int count);
void Host_ReleaseVals(void *values);
void Host_ReleaseChars(void *chars);
void Host_Init(void);
void Host_Clear(int colour);
void Host_Rect(int x, int y, int w, int h, int colour);
void Host_Line(int x, int y, int end_x, int end_y, int colour);
void Host_Text(int x, int y, const uint16_t *chars, int length, int colour);
void Host_Present(int steps, int calls);
void Host_CollectStats(void);
int Host_Millis(void);
void Host_Sleep(int ms);
void Host_Vsync(void);
int Host_Buttons(void);
#endif
