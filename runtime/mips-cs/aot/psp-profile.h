/* Included only in the profiling build, after the PSP host definitions. */
extern uint32_t ProLang_AotProfileCounters[AOT_PROFILE_BLOCKS];
static uint32_t aot_profile_start[AOT_PROFILE_BLOCKS];
static uint32_t aot_profile_total[AOT_PROFILE_BLOCKS];
static int aot_profile_frames;

static void aot_profile_present(void)
{
    if (prl_test_frames < 2)
    {
        return;
    }
    if (prl_frames == 1)
    {
        memcpy(aot_profile_start, ProLang_AotProfileCounters, sizeof(aot_profile_start));
    }
    else if (prl_frames == prl_test_frames)
    {
        for (int i = 0; i < AOT_PROFILE_BLOCKS; ++i)
        {
            aot_profile_total[i] = ProLang_AotProfileCounters[i] - aot_profile_start[i];
        }
        aot_profile_frames = prl_frames - 1;
    }
}

static int aot_profile_write(void)
{
    if (!aot_profile_frames)
    {
        return 0;
    }
    FILE *file = fopen("aot-profile.csv", "w");
    if (!file)
    {
        return 1;
    }
    fprintf(file, "frames,%d\n", aot_profile_frames);
    for (int i = 0; i < AOT_PROFILE_BLOCKS; ++i)
    {
        fprintf(file, "%d,%u\n", i, (unsigned)aot_profile_total[i]);
    }
    return fclose(file) != 0;
}
