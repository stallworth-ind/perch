#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include "roost.h"
#include <stdio.h>
#include <stdlib.h>
#include <wchar.h>
#include <errno.h>
#include <io.h>
#include <fcntl.h>

static volatile LONG stopping = 0;
static HANDLE stop_event = NULL;

static int should_stop(void)
{
    return InterlockedCompareExchange(&stopping, 0, 0) ||
        (stop_event && WaitForSingleObject(stop_event, 0) == WAIT_OBJECT_0);
}

static BOOL WINAPI stop_monitor(DWORD reason)
{
    if (reason == CTRL_C_EVENT || reason == CTRL_BREAK_EVENT)
    {
        InterlockedExchange(&stopping, 1);
        return TRUE;
    }
    return FALSE;
}

static void csv_string(const wchar_t *value)
{
    putwchar(L'"');
    while (*value)
    {
        if (*value == L'"')
            putwchar(L'"');
        if (*value != L'\r' && *value != L'\n')
            putwchar(*value);
        else
            putwchar(L' ');
        ++value;
    }
    putwchar(L'"');
}

static const wchar_t *event_name(uint32_t kind)
{
    switch (kind)
    {
        case ROOST_DISCOVERED: return L"discovered";
        case ROOST_STARTED: return L"started";
        case ROOST_EXITED: return L"exited";
        case ROOST_METRICS_UNAVAILABLE: return L"metrics_unavailable";
        case ROOST_METRICS_RECOVERED: return L"metrics_recovered";
        case ROOST_PRIVATE_COMMIT_HIGH: return L"private_commit_high";
        case ROOST_PRIVATE_COMMIT_GROWTH: return L"private_commit_growth";
        case ROOST_RESIDENT_DROP_STABLE_COMMIT: return L"resident_drop_stable_commit";
        case ROOST_PRESSURE_ENTER: return L"pressure_enter";
        case ROOST_PRESSURE_RECOVERED: return L"pressure_recovered";
        case ROOST_WINDOW_HUNG: return L"window_hung";
        case ROOST_WINDOW_RECOVERED: return L"window_recovered";
        default: return L"unknown";
    }
}

static int positive(const wchar_t *text, uint32_t *value)
{
    wchar_t *end;
    unsigned long parsed;
    errno = 0;
    parsed = wcstoul(text, &end, 10);
    if (errno || !*text || *end || *text == L'-' || parsed == 0 || parsed > 86400000)
        return 0;
    *value = (uint32_t)parsed;
    return 1;
}

int wmain(int argc, wchar_t **argv)
{
    roost_config config;
    roost_context *context = NULL;
    uint32_t interval = 1000, samples = 1, iteration = 0;
    int csv = 0, index, exit_code = 0;
    const wchar_t *output_path = NULL;
    const wchar_t *stop_event_name = NULL;
    _setmode(_fileno(stdout), _O_U8TEXT);
    _setmode(_fileno(stderr), _O_U8TEXT);
    roost_default_config(&config, sizeof(config));
    for (index = 1; index < argc; ++index)
    {
        if (!wcscmp(argv[index], L"--csv"))
            csv = 1;
        else if (!wcscmp(argv[index], L"--watch"))
            samples = UINT32_MAX;
        else if (!wcscmp(argv[index], L"--output") && index + 1 < argc)
            output_path = argv[++index];
        else if (!wcscmp(argv[index], L"--stop-event") && index + 1 < argc)
            stop_event_name = argv[++index];
        else if ((!wcscmp(argv[index], L"--interval-ms") || !wcscmp(argv[index], L"--samples")) && index + 1 < argc)
        {
            int is_interval = !wcscmp(argv[index], L"--interval-ms");
            if (!positive(argv[++index], is_interval ? &interval : &samples))
                return 2;
        }
        else if (!wcscmp(argv[index], L"--image") && index + 1 < argc)
        {
            if (wcslen(argv[++index]) >= ROOST_NAME_CAPACITY)
                return 2;
            wcscpy_s(config.image_name, ROOST_NAME_CAPACITY, argv[index]);
        }
        else
        {
            fwprintf(stderr, L"Usage: roost-monitor [--image HD-Player.exe] [--watch | --samples N] [--interval-ms N] [--csv [--output file.csv]]\n");
            return !wcscmp(argv[index], L"--help") ? 0 : 2;
        }
    }
    if (output_path)
    {
        FILE *output = NULL;
        if (!csv)
        {
            fwprintf(stderr, L"--output requires --csv.\n");
            return 2;
        }
        if (_wfreopen_s(&output, output_path, L"w, ccs=UTF-8", stdout) != 0)
        {
            fwprintf(stderr, L"Could not open CSV output.\n");
            return 1;
        }
    }
    if (roost_create(&config, &context) != ROOST_OK)
        return 2;
    if (stop_event_name)
    {
        stop_event = OpenEventW(SYNCHRONIZE, FALSE, stop_event_name);
        if (!stop_event)
        {
            fwprintf(stderr, L"Could not open the monitor stop event.\n");
            roost_destroy(context);
            return 1;
        }
    }
    SetConsoleCtrlHandler(stop_monitor, TRUE);
    if (csv)
        wprintf(L"sampled_filetime,pid,created_filetime,working_set_bytes,private_working_set_bytes,shared_working_set_bytes,private_commit_bytes,cpu_one_core_percent,flags,win32_error,physical_available_bytes,system_commit_bytes,system_commit_limit_bytes,title,image\n");
    else
        wprintf(L"Roost - Organized Machine Negotiated Instance\nRAM columns are MiB; CPU 100%% = one logical core. '?' means unavailable.\n");
    while (!should_stop() && iteration++ < samples)
    {
        roost_system_sample system;
        roost_launch_decision decision;
        roost_process_sample *processes = NULL;
        roost_event *events = NULL;
        uint32_t count = 0, event_count = 0, item;
        uint32_t status = roost_poll(context);
        if (status != ROOST_OK)
        {
            fwprintf(stderr, L"Poll failed: status=%u Win32=%u\n", status, roost_last_win32_error(context));
            exit_code = 1;
            break;
        }
        roost_get_system(context, &system, sizeof(system));
        roost_copy_processes(context, NULL, 0, &count);
        roost_copy_events(context, NULL, 0, &event_count);
        if (count)
            processes = calloc(count, sizeof(*processes));
        if (event_count)
            events = calloc(event_count, sizeof(*events));
        if ((count && !processes) || (event_count && !events))
        {
            free(processes);
            free(events);
            exit_code = 1;
            break;
        }
        roost_copy_processes(context, processes, count, &count);
        roost_copy_events(context, events, event_count, &event_count);
        if (!csv)
            wprintf(L"\nSample %u | %u players | physical used %u%% | free %.1f MiB | commit %.1f / %.1f MiB\nPID        WS       PrivateWS  SharedWS   Commit     CPU%%   Window\n",
                iteration, count, system.physical_used_percent, system.physical_available_bytes / 1048576.0,
                system.commit_total_bytes / 1048576.0, system.commit_limit_bytes / 1048576.0);
        for (item = 0; item < count; ++item)
        {
            const roost_process_sample *p = &processes[item];
            if (csv)
            {
                wprintf(L"%llu,%u,%llu,", (unsigned long long)p->sampled_100ns, p->identity.pid,
                    (unsigned long long)p->identity.created_100ns);
                if (p->flags & ROOST_MEMORY_VALID)
                    wprintf(L"%llu", (unsigned long long)p->working_set_bytes);
                putwchar(L',');
                if (p->flags & ROOST_PRIVATE_WS_VALID)
                    wprintf(L"%llu", (unsigned long long)p->private_working_set_bytes);
                putwchar(L',');
                if (p->flags & ROOST_PRIVATE_WS_VALID)
                    wprintf(L"%llu", (unsigned long long)p->shared_working_set_bytes);
                putwchar(L',');
                if (p->flags & ROOST_MEMORY_VALID)
                    wprintf(L"%llu", (unsigned long long)p->private_commit_bytes);
                putwchar(L',');
                if (p->flags & ROOST_CPU_VALID)
                    wprintf(L"%.2f", p->cpu_percent_one_core);
                wprintf(L",%u,%u,%llu,%llu,%llu,", p->flags, p->win32_error,
                    (unsigned long long)system.physical_available_bytes, (unsigned long long)system.commit_total_bytes,
                    (unsigned long long)system.commit_limit_bytes);
                csv_string(p->window_title);
                putwchar(L',');
                csv_string(p->image_path);
                putwchar(L'\n');
            }
            else if (!(p->flags & ROOST_MEMORY_VALID))
                wprintf(L"%-8u   ?          ?          ?          ?          ?     %s [Win32 %u]\n", p->identity.pid, p->window_title, p->win32_error);
            else
            {
                wprintf(L"%-8u %8.1f ", p->identity.pid, p->working_set_bytes / 1048576.0);
                if (p->flags & ROOST_PRIVATE_WS_VALID)
                    wprintf(L"%10.1f %10.1f ", p->private_working_set_bytes / 1048576.0, p->shared_working_set_bytes / 1048576.0);
                else
                    wprintf(L"         ?          ? ");
                wprintf(L"%10.1f ", p->private_commit_bytes / 1048576.0);
                if (p->flags & ROOST_CPU_VALID)
                    wprintf(L"%6.1f ", p->cpu_percent_one_core);
                else
                    wprintf(L"     ? ");
                wprintf(L" %s\n", p->window_title);
            }
        }
        for (item = 0; item < event_count; ++item)
            fwprintf(stderr, L"event=%s pid=%u before=%llu after=%llu error=%u\n", event_name(events[item].kind),
                events[item].identity.pid, (unsigned long long)events[item].before_bytes,
                (unsigned long long)events[item].after_bytes, events[item].win32_error);
        roost_plan_launch(context, &decision, sizeof(decision));
        if (!csv)
            wprintf(L"Launch gate: %s (reasons=0x%X, observed=%u, pending=%u)\n",
                decision.blocked_reasons ? L"blocked" : L"ready", decision.blocked_reasons,
                decision.observed_instances, decision.pending_instances);
        free(processes);
        free(events);
        fflush(stdout);
        if (iteration < samples)
        {
            uint32_t elapsed = 0;
            while (elapsed < interval && !should_stop())
            {
                DWORD step = interval - elapsed > 100 ? 100 : interval - elapsed;
                Sleep(step);
                elapsed += step;
            }
        }
    }
    roost_destroy(context);
    if (stop_event)
        CloseHandle(stop_event);
    return stopping ? 130 : exit_code;
}
