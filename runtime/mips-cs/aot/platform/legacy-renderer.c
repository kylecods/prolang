/* M4a uses the shared renderer through this adapter. M4b omits this unit. */
#include <stdint.h>
#include "../../../../native/prl_psp.h"

void Legacy_Init(void)
{
    prl_psp_init();
}
void Legacy_Clear(int color)
{
    prl_psp_clear(color);
}
void Legacy_Rect(int x, int y, int w, int h, int color)
{
    prl_psp_fill_rect(x, y, w, h, color);
}
void Legacy_Line(int x, int y, int xx, int yy, int color)
{
    prl_psp_draw_line(x, y, xx, yy, color);
}
void Legacy_Text(int x, int y, char *s, int len, int color)
{
    prl_psp_draw_text(x, y, (PrlString){s, len}, color);
}
void Legacy_Swap(void)
{
    prl_psp_swap_buffers();
}
void Legacy_Vsync(void)
{
    prl_psp_vsync();
}
int Legacy_Buttons(void)
{
    return prl_psp_buttons_held();
}
void *Legacy_List(void)
{
    return prl_psp_dlist;
}
void Legacy_ConsoleWrite(char *s, int len)
{
    prl_psp_console_write((PrlString){s, len});
}
