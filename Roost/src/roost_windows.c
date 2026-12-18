#include "roost_internal.h"
#include <psapi.h>
#include <tlhelp32.h>
#include <stdlib.h>
#include <string.h>
#include <wchar.h>

/* EX2 layout is explicit so older Windows SDKs can still build the library.
 * Unsupported OS versions fall back to EX and mark private WS unavailable. */
typedef struct roost_memory_counters_ex2 {
    PROCESS_MEMORY_COUNTERS_EX base;
    SIZE_T private_working_set;
    ULONG64 shared_commit;
} roost_memory_counters_ex2;

uint64_t roost_filetime(FILETIME value)
{
    return ((uint64_t)value.dwHighDateTime << 32) | value.dwLowDateTime;
}

uint32_t roost_read_system(roost_system_sample *sample)
{
    MEMORYSTATUSEX memory = {0};
    PERFORMANCE_INFORMATION performance = {0};
    FILETIME now;
    memory.dwLength = sizeof(memory);
    performance.cb = sizeof(performance);
    if (!GlobalMemoryStatusEx(&memory) || !GetPerformanceInfo(&performance, sizeof(performance)))
        return ROOST_OS_ERROR;
    memset(sample, 0, sizeof(*sample));
    GetSystemTimeAsFileTime(&now);
    sample->struct_size = sizeof(*sample);
    sample->sampled_100ns = roost_filetime(now);
    sample->physical_used_percent = memory.dwMemoryLoad;
    sample->physical_total_bytes = memory.ullTotalPhys;
    sample->physical_available_bytes = memory.ullAvailPhys;
    sample->commit_total_bytes = (uint64_t)performance.CommitTotal * performance.PageSize;
    sample->commit_limit_bytes = (uint64_t)performance.CommitLimit * performance.PageSize;
    return ROOST_OK;
}

int roost_image_matches(HANDLE process, const wchar_t *image_name)
{
    wchar_t *path = calloc(32768, sizeof(wchar_t));
    DWORD length = 32768;
    wchar_t *name;
    int matches = 0;
    if (!path)
        return 0;
    if (QueryFullProcessImageNameW(process, 0, path, &length))
    {
        name = wcsrchr(path, L'\\');
        matches = _wcsicmp(name ? name + 1 : path, image_name) == 0;
    }
    free(path);
    return matches;
}

static void inspect_process(DWORD pid, roost_process_sample *sample)
{
    HANDLE process;
    FILETIME created, exited, kernel, user, now;
    roost_memory_counters_ex2 counters;
    DWORD path_length = ROOST_PATH_CAPACITY;
    memset(sample, 0, sizeof(*sample));
    sample->struct_size = sizeof(*sample);
    sample->identity.pid = pid;
    sample->private_working_set_bytes = UINT64_MAX;
    sample->shared_working_set_bytes = UINT64_MAX;
    sample->cpu_percent_one_core = -1.0;
    GetSystemTimeAsFileTime(&now);
    sample->sampled_100ns = roost_filetime(now);
    process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION | PROCESS_VM_READ, FALSE, pid);
    if (!process)
        process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, pid);
    if (!process)
    {
        sample->win32_error = GetLastError();
        return;
    }
    if (GetProcessTimes(process, &created, &exited, &kernel, &user))
    {
        sample->identity.created_100ns = roost_filetime(created);
        sample->kernel_cpu_100ns = roost_filetime(kernel);
        sample->user_cpu_100ns = roost_filetime(user);
        sample->flags |= ROOST_IDENTITY_VALID;
    }
    if (QueryFullProcessImageNameW(process, 0, sample->image_path, &path_length))
        sample->flags |= ROOST_IMAGE_PATH_VALID;
    else
        sample->image_path[0] = 0;
    memset(&counters, 0, sizeof(counters));
    counters.base.cb = sizeof(counters);
    counters.private_working_set = SIZE_MAX;
    if (!GetProcessMemoryInfo(process, (PROCESS_MEMORY_COUNTERS *)&counters, sizeof(counters)))
    {
        memset(&counters, 0, sizeof(counters));
        counters.private_working_set = SIZE_MAX;
        counters.base.cb = sizeof(counters.base);
        if (!GetProcessMemoryInfo(process, (PROCESS_MEMORY_COUNTERS *)&counters.base, sizeof(counters.base)))
        {
            sample->win32_error = GetLastError();
            CloseHandle(process);
            return;
        }
    }
    sample->flags |= ROOST_MEMORY_VALID;
    sample->working_set_bytes = counters.base.WorkingSetSize;
    sample->private_commit_bytes = counters.base.PrivateUsage;
    if (counters.private_working_set != SIZE_MAX && counters.private_working_set <= counters.base.WorkingSetSize)
    {
        sample->flags |= ROOST_PRIVATE_WS_VALID;
        sample->private_working_set_bytes = counters.private_working_set;
        sample->shared_working_set_bytes = counters.base.WorkingSetSize - counters.private_working_set;
    }
    CloseHandle(process);
}

typedef struct window_scan {
    roost_process_sample *items;
    uint32_t count;
    DWORD timeout;
} window_scan;

static BOOL CALLBACK inspect_window(HWND window, LPARAM parameter)
{
    window_scan *scan = (window_scan *)parameter;
    DWORD pid = 0;
    DWORD owner_pid = 0;
    uint32_t index;
    if (!IsWindowVisible(window))
        return TRUE;
    GetWindowThreadProcessId(window, &pid);
    if (GetWindow(window, GW_OWNER))
    {
        GetWindowThreadProcessId(GetWindow(window, GW_OWNER), &owner_pid);
        if (owner_pid == pid)
            return TRUE;
    }
    for (index = 0; index < scan->count; ++index)
    {
        roost_process_sample *sample = &scan->items[index];
        DWORD_PTR response;
        if (sample->identity.pid != pid || sample->window_handle)
            continue;
        if (!GetWindowTextW(window, sample->window_title, ROOST_TITLE_CAPACITY))
            continue;
        sample->window_handle = (uint64_t)(uintptr_t)window;
        sample->flags |= ROOST_WINDOW_PRESENT;
        SetLastError(0);
        if (SendMessageTimeoutW(window, WM_NULL, 0, 0, SMTO_ABORTIFHUNG | SMTO_BLOCK,
            scan->timeout, &response))
            sample->flags |= ROOST_WINDOW_RESPONSIVE;
        else
        {
            sample->window_error = GetLastError();
            if (!sample->window_error || sample->window_error == ERROR_TIMEOUT)
                sample->flags |= ROOST_WINDOW_TIMEOUT;
        }
    }
    return TRUE;
}

uint32_t roost_collect(const roost_config *config, roost_process_sample **items, uint32_t *count, int all_processes)
{
    HANDLE snapshot = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
    PROCESSENTRY32W entry = {0};
    roost_process_sample *result = NULL;
    uint32_t length = 0, capacity = 0;
    BOOL available;
    DWORD error;
    window_scan scan;
    if (snapshot == INVALID_HANDLE_VALUE)
        return ROOST_OS_ERROR;
    entry.dwSize = sizeof(entry);
    available = Process32FirstW(snapshot, &entry);
    while (available)
    {
        if (all_processes || _wcsicmp(entry.szExeFile, config->image_name) == 0)
        {
            if (length == capacity)
            {
                uint32_t next = capacity ? capacity * 2 : 16;
                roost_process_sample *grown;
                if (next > 65536)
                {
                    CloseHandle(snapshot);
                    free(result);
                    return ROOST_OUT_OF_MEMORY;
                }
                grown = realloc(result, (size_t)next * sizeof(*result));
                if (!grown)
                {
                    CloseHandle(snapshot);
                    free(result);
                    return ROOST_OUT_OF_MEMORY;
                }
                result = grown;
                capacity = next;
            }
            inspect_process(entry.th32ProcessID, &result[length]);
            if (!result[length].image_path[0])
                wcscpy_s(result[length].image_path, ROOST_PATH_CAPACITY, entry.szExeFile);
            length++;
        }
        available = Process32NextW(snapshot, &entry);
    }
    error = GetLastError();
    CloseHandle(snapshot);
    if (error != ERROR_NO_MORE_FILES)
    {
        free(result);
        SetLastError(error);
        return ROOST_OS_ERROR;
    }
    scan.items = result;
    scan.count = length;
    scan.timeout = config->window_timeout_ms;
    EnumWindows(inspect_window, (LPARAM)&scan);
    *items = result;
    *count = length;
    return ROOST_OK;
}
