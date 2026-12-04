#ifndef OMNI_INTERNAL_H
#define OMNI_INTERNAL_H
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include "omni.h"

int omni_config_valid(const omni_config *config);
int omni_same_identity(omni_identity first, omni_identity second);
int omni_pressure(const omni_config *config, const omni_system_sample *sample, int was_high);
uint64_t omni_filetime(FILETIME value);
uint32_t omni_read_system(omni_system_sample *sample);
uint32_t omni_collect(const omni_config *config, omni_process_sample **items, uint32_t *count, int all_processes);
int omni_image_matches(HANDLE process, const wchar_t *image_name);
#endif
