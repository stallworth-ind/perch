#include "omni_internal.h"
#include <stdlib.h>
#include <string.h>
#include <wchar.h>
#include <wctype.h>

_Static_assert(sizeof(wchar_t) == 2, "Omni's Windows ABI uses UTF-16.");
_Static_assert(sizeof(void *) == 8, "Build Omni for Windows x64.");

typedef struct pending_launch {
    HANDLE process;
    omni_identity identity;
} pending_launch;

struct omni_context {
    omni_config config;
    omni_system_sample system;
    omni_process_sample *processes;
    omni_event *events;
    uint32_t process_count;
    uint32_t event_count;
    uint32_t last_error;
    uint64_t sampled_tick;
    uint64_t last_launch_tick;
    int has_snapshot;
    int pressure_high;
    int launched_once;
    pending_launch pending[128];
};

uint32_t OMNI_CALL omni_get_abi(omni_abi_info *info, uint32_t size)
{
    omni_abi_info result = { OMNI_ABI_VERSION, sizeof(wchar_t), sizeof(omni_config), sizeof(omni_system_sample),
        sizeof(omni_process_sample), sizeof(omni_event), sizeof(omni_identity), sizeof(omni_launch_decision) };
    if (!info || size != sizeof(*info))
        return OMNI_INVALID_ARGUMENT;
    *info = result;
    return OMNI_OK;
}

uint32_t OMNI_CALL omni_default_config(omni_config *config, uint32_t size)
{
    if (!config || size != sizeof(*config))
        return OMNI_INVALID_ARGUMENT;
    memset(config, 0, sizeof(*config));
    config->struct_size = sizeof(*config);
    config->abi_version = OMNI_ABI_VERSION;
    config->max_instances = 6;
    config->launch_interval_ms = 3000;
    config->snapshot_max_age_ms = 5000;
    config->physical_enter_percent = 85;
    config->physical_recover_percent = 75;
    config->commit_enter_percent = 90;
    config->commit_recover_percent = 80;
    config->window_timeout_ms = 100;
    /* Guest RAM settings are not host private-commit limits. Opt in after measuring. */
    config->private_commit_warning_bytes = 0;
    config->growth_bytes_per_sample = 64ull * 1024 * 1024;
    config->resident_drop_bytes = 64ull * 1024 * 1024;
    config->stable_commit_tolerance_bytes = 8ull * 1024 * 1024;
    wcscpy_s(config->image_name, OMNI_NAME_CAPACITY, L"HD-Player.exe");
    return OMNI_OK;
}

uint32_t OMNI_CALL omni_create(const omni_config *config, omni_context **context)
{
    omni_context *created;
    if (!context)
        return OMNI_INVALID_ARGUMENT;
    *context = NULL;
    if (!omni_config_valid(config))
        return OMNI_INVALID_ARGUMENT;
    created = calloc(1, sizeof(*created));
    if (!created)
        return OMNI_OUT_OF_MEMORY;
    created->config = *config;
    *context = created;
    return OMNI_OK;
}

void OMNI_CALL omni_destroy(omni_context *context)
{
    uint32_t index;
    if (!context)
        return;
    for (index = 0; index < 128; ++index)
        if (context->pending[index].process)
            CloseHandle(context->pending[index].process);
    free(context->processes);
    free(context->events);
    free(context);
}

static omni_process_sample *find_process(omni_process_sample *items, uint32_t count, omni_identity identity)
{
    uint32_t index;
    for (index = 0; index < count; ++index)
        if (omni_same_identity(items[index].identity, identity) ||
            (items[index].identity.pid == identity.pid && !items[index].identity.created_100ns && !identity.created_100ns))
            return &items[index];
    return NULL;
}

static void append_event(omni_event *events, uint32_t *count, uint32_t kind, omni_identity identity, uint64_t now, uint32_t error)
{
    omni_event *event = &events[(*count)++];
    memset(event, 0, sizeof(*event));
    event->struct_size = sizeof(*event);
    event->kind = kind;
    event->identity = identity;
    event->sampled_100ns = now;
    event->win32_error = error;
}

static uint32_t poll_scope(omni_context *context, int all_processes)
{
    omni_process_sample *current = NULL;
    omni_event *events;
    omni_system_sample system;
    uint32_t count = 0, event_count = 0, index, status;
    uint64_t tick = GetTickCount64();
    int pressure;
    if (!context)
        return OMNI_INVALID_ARGUMENT;
    context->last_error = 0;
    status = omni_read_system(&system);
    if (status != OMNI_OK)
    {
        context->last_error = GetLastError();
        return status;
    }
    status = omni_collect(&context->config, &current, &count, all_processes);
    if (status != OMNI_OK)
    {
        context->last_error = status == OMNI_OS_ERROR ? GetLastError() : 0;
        return status;
    }
    events = calloc((size_t)count * 6 + context->process_count + 2, sizeof(*events));
    if (!events)
    {
        free(current);
        return OMNI_OUT_OF_MEMORY;
    }
    for (index = 0; index < count; ++index)
    {
        omni_process_sample *item = &current[index];
        omni_process_sample *previous = find_process(context->processes, context->process_count, item->identity);
        uint32_t produced = 0;
        if (!previous)
        {
            uint32_t kind = context->has_snapshot && item->identity.created_100ns > context->system.sampled_100ns ? OMNI_STARTED : OMNI_DISCOVERED;
            append_event(events, &event_count, kind, item->identity, item->sampled_100ns, 0);
        }
        if (!(item->flags & OMNI_MEMORY_VALID) && (!previous || (previous->flags & OMNI_MEMORY_VALID) || previous->win32_error != item->win32_error))
            append_event(events, &event_count, OMNI_METRICS_UNAVAILABLE, item->identity, item->sampled_100ns, item->win32_error);
        if (previous && !(previous->flags & OMNI_MEMORY_VALID) && (item->flags & OMNI_MEMORY_VALID))
            append_event(events, &event_count, OMNI_METRICS_RECOVERED, item->identity, item->sampled_100ns, 0);
        if ((item->flags & OMNI_WINDOW_TIMEOUT) && (!previous || !(previous->flags & OMNI_WINDOW_TIMEOUT)))
            append_event(events, &event_count, OMNI_WINDOW_HUNG, item->identity, item->sampled_100ns, item->window_error);
        if (previous && (previous->flags & OMNI_WINDOW_TIMEOUT) && (item->flags & OMNI_WINDOW_RESPONSIVE))
            append_event(events, &event_count, OMNI_WINDOW_RECOVERED, item->identity, item->sampled_100ns, 0);
        if (previous && tick > context->sampled_tick &&
            item->user_cpu_100ns >= previous->user_cpu_100ns && item->kernel_cpu_100ns >= previous->kernel_cpu_100ns &&
            (item->flags & OMNI_IDENTITY_VALID) && (previous->flags & OMNI_IDENTITY_VALID))
        {
            uint64_t cpu = item->user_cpu_100ns - previous->user_cpu_100ns + item->kernel_cpu_100ns - previous->kernel_cpu_100ns;
            item->cpu_percent_one_core = 100.0 * (double)cpu / ((double)(tick - context->sampled_tick) * 10000.0);
            item->flags |= OMNI_CPU_VALID;
        }
        omni_analyze_pair(&context->config, previous, item, events + event_count, 3, &produced);
        event_count += produced;
    }
    for (index = 0; index < context->process_count; ++index)
    {
        omni_process_sample *previous = &context->processes[index];
        uint32_t next;
        int still_present = 0;
        for (next = 0; next < count; ++next)
        {
            if (current[next].identity.pid == previous->identity.pid &&
                (!current[next].identity.created_100ns || !previous->identity.created_100ns ||
                    omni_same_identity(current[next].identity, previous->identity)))
                still_present = 1;
        }
        if (!still_present)
            append_event(events, &event_count, OMNI_EXITED, previous->identity, system.sampled_100ns, 0);
    }
    pressure = omni_pressure(&context->config, &system, context->pressure_high);
    if (pressure != context->pressure_high)
    {
        omni_identity none = {0};
        append_event(events, &event_count, pressure ? OMNI_PRESSURE_ENTER : OMNI_PRESSURE_RECOVERED, none, system.sampled_100ns, 0);
    }
    free(context->processes);
    free(context->events);
    context->processes = current;
    context->process_count = count;
    context->events = events;
    context->event_count = event_count;
    context->system = system;
    context->sampled_tick = tick;
    context->pressure_high = pressure;
    context->has_snapshot = 1;
    return OMNI_OK;
}

uint32_t OMNI_CALL omni_poll(omni_context *context)
{
    return poll_scope(context, 0);
}

uint32_t OMNI_CALL omni_poll_all(omni_context *context)
{
    return poll_scope(context, 1);
}

uint32_t OMNI_CALL omni_get_system(omni_context *context, omni_system_sample *sample, uint32_t size)
{
    if (!context || !sample || size != sizeof(*sample))
        return OMNI_INVALID_ARGUMENT;
    if (!context->has_snapshot)
        return OMNI_NO_SNAPSHOT;
    *sample = context->system;
    return OMNI_OK;
}

uint32_t OMNI_CALL omni_copy_processes(omni_context *context, omni_process_sample *items, uint32_t capacity, uint32_t *required)
{
    if (!context || !required || (capacity && !items))
        return OMNI_INVALID_ARGUMENT;
    if (!context->has_snapshot)
        return OMNI_NO_SNAPSHOT;
    *required = context->process_count;
    if (capacity < *required)
        return OMNI_BUFFER_TOO_SMALL;
    if (*required)
        memcpy(items, context->processes, (size_t)*required * sizeof(*items));
    return OMNI_OK;
}

uint32_t OMNI_CALL omni_copy_events(omni_context *context, omni_event *items, uint32_t capacity, uint32_t *required)
{
    if (!context || !required || (capacity && !items))
        return OMNI_INVALID_ARGUMENT;
    if (!context->has_snapshot)
        return OMNI_NO_SNAPSHOT;
    *required = context->event_count;
    if (capacity < *required)
        return OMNI_BUFFER_TOO_SMALL;
    if (*required)
        memcpy(items, context->events, (size_t)*required * sizeof(*items));
    return OMNI_OK;
}

uint32_t OMNI_CALL omni_last_win32_error(omni_context *context)
{
    return context ? context->last_error : ERROR_INVALID_PARAMETER;
}

uint32_t OMNI_CALL omni_plan_launch(omni_context *context, omni_launch_decision *decision, uint32_t size)
{
    uint32_t index;
    uint64_t now = GetTickCount64();
    if (!context || !decision || size != sizeof(*decision))
        return OMNI_INVALID_ARGUMENT;
    memset(decision, 0, sizeof(*decision));
    decision->struct_size = sizeof(*decision);
    decision->observed_instances = context->process_count;
    if (!context->has_snapshot)
        decision->blocked_reasons |= OMNI_BLOCK_NO_SNAPSHOT;
    else if (now - context->sampled_tick > context->config.snapshot_max_age_ms)
        decision->blocked_reasons |= OMNI_BLOCK_STALE_SNAPSHOT;
    if (context->pressure_high)
        decision->blocked_reasons |= OMNI_BLOCK_MEMORY_PRESSURE;
    for (index = 0; index < 128; ++index)
    {
        pending_launch *pending = &context->pending[index];
        if (!pending->process)
            continue;
        if (WaitForSingleObject(pending->process, 0) != WAIT_TIMEOUT ||
            find_process(context->processes, context->process_count, pending->identity))
        {
            CloseHandle(pending->process);
            memset(pending, 0, sizeof(*pending));
        }
        else
            decision->pending_instances++;
    }
    if (decision->observed_instances + decision->pending_instances >= context->config.max_instances)
        decision->blocked_reasons |= OMNI_BLOCK_INSTANCE_LIMIT;
    if (context->launched_once && now - context->last_launch_tick < context->config.launch_interval_ms)
    {
        decision->blocked_reasons |= OMNI_BLOCK_LAUNCH_INTERVAL;
        decision->retry_after_ms = context->config.launch_interval_ms - (now - context->last_launch_tick);
    }
    return OMNI_OK;
}

uint32_t OMNI_CALL omni_launch_instance(omni_context *context, const wchar_t *executable,
    const wchar_t *instance_id, omni_identity *launched, uint32_t size)
{
    omni_launch_decision decision;
    omni_system_sample fresh;
    STARTUPINFOW startup = {0};
    PROCESS_INFORMATION process = {0};
    FILETIME created, exited, kernel, user;
    wchar_t command[32768];
    const wchar_t *name;
    size_t length, index;
    uint32_t slot, status;
    if (!context || !executable || !instance_id || !launched || size != sizeof(*launched))
        return OMNI_INVALID_ARGUMENT;
    memset(launched, 0, sizeof(*launched));
    context->last_error = 0;
    length = wcsnlen_s(instance_id, 129);
    if (!length || length > 128 || wcslen(executable) > 30000 || wcschr(executable, L'"') ||
        !(executable[0] == L'\\' || (wcslen(executable) > 2 && executable[1] == L':' && executable[2] == L'\\')))
        return OMNI_INVALID_ARGUMENT;
    for (index = 0; index < length; ++index)
        if (!((instance_id[index] >= L'A' && instance_id[index] <= L'Z') ||
            (instance_id[index] >= L'a' && instance_id[index] <= L'z') ||
            (instance_id[index] >= L'0' && instance_id[index] <= L'9') || wcschr(L"_-.", instance_id[index])))
            return OMNI_INVALID_ARGUMENT;
    name = wcsrchr(executable, L'\\');
    if (_wcsicmp(name ? name + 1 : executable, context->config.image_name))
        return OMNI_INVALID_ARGUMENT;
    status = omni_plan_launch(context, &decision, sizeof(decision));
    if (status != OMNI_OK)
        return status;
    if (decision.blocked_reasons)
        return OMNI_LAUNCH_BLOCKED;
    if (omni_read_system(&fresh) != OMNI_OK)
    {
        context->last_error = GetLastError();
        return OMNI_OS_ERROR;
    }
    if (omni_pressure(&context->config, &fresh, context->pressure_high))
        return OMNI_LAUNCH_BLOCKED;
    for (slot = 0; slot < 128 && context->pending[slot].process; ++slot) { }
    if (slot == 128)
        return OMNI_LAUNCH_BLOCKED;
    swprintf_s(command, 32768, L"\"%s\" --instance \"%s\"", executable, instance_id);
    startup.cb = sizeof(startup);
    if (!CreateProcessW(executable, command, NULL, NULL, FALSE, 0, NULL, NULL, &startup, &process))
    {
        context->last_error = GetLastError();
        return OMNI_OS_ERROR;
    }
    CloseHandle(process.hThread);
    if (!GetProcessTimes(process.hProcess, &created, &exited, &kernel, &user))
    {
        context->last_error = GetLastError();
        CloseHandle(process.hProcess);
        return OMNI_OS_ERROR;
    }
    launched->pid = process.dwProcessId;
    launched->created_100ns = omni_filetime(created);
    context->pending[slot].identity = *launched;
    context->pending[slot].process = process.hProcess;
    context->last_launch_tick = GetTickCount64();
    context->launched_once = 1;
    return OMNI_OK;
}

typedef struct close_scan {
    DWORD pid;
    int posted;
    DWORD error;
} close_scan;

static BOOL CALLBACK request_close_window(HWND window, LPARAM parameter)
{
    close_scan *scan = (close_scan *)parameter;
    DWORD pid;
    DWORD owner_pid = 0;
    GetWindowThreadProcessId(window, &pid);
    if (GetWindow(window, GW_OWNER))
        GetWindowThreadProcessId(GetWindow(window, GW_OWNER), &owner_pid);
    if (pid == scan->pid && IsWindowVisible(window) && owner_pid != pid)
    {
        if (PostMessageW(window, WM_CLOSE, 0, 0))
            scan->posted++;
        else
            scan->error = GetLastError();
    }
    return TRUE;
}

uint32_t OMNI_CALL omni_request_close(omni_context *context, const omni_identity *identity)
{
    HANDLE process;
    FILETIME created, exited, kernel, user;
    close_scan scan = {0};
    if (!context || !identity || !identity->pid || !identity->created_100ns)
        return OMNI_INVALID_ARGUMENT;
    context->last_error = 0;
    process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION | SYNCHRONIZE, FALSE, identity->pid);
    if (!process)
    {
        context->last_error = GetLastError();
        return OMNI_OS_ERROR;
    }
    if (!GetProcessTimes(process, &created, &exited, &kernel, &user) ||
        omni_filetime(created) != identity->created_100ns ||
        !omni_image_matches(process, context->config.image_name))
    {
        CloseHandle(process);
        return OMNI_IDENTITY_MISMATCH;
    }
    if (WaitForSingleObject(process, 0) != WAIT_TIMEOUT)
    {
        CloseHandle(process);
        return OMNI_NOT_FOUND;
    }
    scan.pid = identity->pid;
    EnumWindows(request_close_window, (LPARAM)&scan);
    CloseHandle(process);
    context->last_error = scan.error;
    return scan.posted ? OMNI_OK : (scan.error ? OMNI_OS_ERROR : OMNI_NOT_FOUND);
}
