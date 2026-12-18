#ifndef ROOST_INTERNAL_H
#define ROOST_INTERNAL_H
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include "roost.h"

int roost_config_valid(const roost_config *config);
int roost_same_identity(roost_identity first, roost_identity second);
int roost_pressure(const roost_config *config, const roost_system_sample *sample, int was_high);
uint64_t roost_filetime(FILETIME value);
uint32_t roost_read_system(roost_system_sample *sample);
uint32_t roost_collect(const roost_config *config, roost_process_sample **items, uint32_t *count, int all_processes);
int roost_image_matches(HANDLE process, const wchar_t *image_name);
#endif
