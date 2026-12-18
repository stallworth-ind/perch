#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include "roost.h"
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <wchar.h>

static int failures = 0;
static int hang_fixture = 0;
#define CHECK(expression) do { if (!(expression)) { fprintf(stderr, "FAIL line %d: %s\n", __LINE__, #expression); failures++; } } while (0)

static LRESULT CALLBACK fixture_proc(HWND window, UINT message, WPARAM wparam, LPARAM lparam)
{
    if (message == WM_APP + 1)
    {
        hang_fixture = wparam != 0;
        return 1;
    }
    if (message == WM_NULL && hang_fixture)
        Sleep(750);
    if (message == WM_TIMER || message == WM_CLOSE)
    {
        DestroyWindow(window);
        return 0;
    }
    if (message == WM_DESTROY)
    {
        PostQuitMessage(0);
        return 0;
    }
    return DefWindowProcW(window, message, wparam, lparam);
}

static int fixture(void)
{
    WNDCLASSW cls = {0};
    HWND window;
    MSG message;
    size_t index;
    unsigned char *memory = VirtualAlloc(NULL, 16 * 1024 * 1024, MEM_COMMIT | MEM_RESERVE, PAGE_READWRITE);
    if (!memory)
        return 3;
    for (index = 0; index < 16 * 1024 * 1024; index += 4096)
        memory[index] = 1;
    cls.lpfnWndProc = fixture_proc;
    cls.hInstance = GetModuleHandleW(NULL);
    cls.lpszClassName = L"RoostIsolatedFixture";
    RegisterClassW(&cls);
    window = CreateWindowExW(0, cls.lpszClassName, L"Roost isolated fixture", WS_OVERLAPPEDWINDOW,
        -30000, -30000, 120, 80, NULL, NULL, cls.hInstance, NULL);
    if (!window)
    {
        VirtualFree(memory, 0, MEM_RELEASE);
        return 4;
    }
    ShowWindow(window, SW_SHOWNOACTIVATE);
    SetTimer(window, 1, 15000, NULL);
    while (GetMessageW(&message, NULL, 0, 0) > 0)
    {
        TranslateMessage(&message);
        DispatchMessageW(&message);
    }
    VirtualFree(memory, 0, MEM_RELEASE);
    return 0;
}

static void test_policy(void)
{
    roost_config config;
    roost_process_sample previous = {0}, current;
    roost_event events[3];
    roost_system_sample system = {0};
    uint32_t count = 0, pressure = 0;
    roost_default_config(&config, sizeof(config));
    config.private_commit_warning_bytes = 1000;
    config.growth_bytes_per_sample = 100;
    config.resident_drop_bytes = 100;
    config.stable_commit_tolerance_bytes = 10;
    previous.struct_size = sizeof(previous);
    previous.flags = ROOST_IDENTITY_VALID | ROOST_MEMORY_VALID | ROOST_PRIVATE_WS_VALID;
    previous.identity.pid = 42;
    previous.identity.created_100ns = 100;
    previous.sampled_100ns = 1000;
    previous.private_commit_bytes = 900;
    previous.private_working_set_bytes = 500;
    current = previous;
    current.sampled_100ns++;
    current.private_commit_bytes = 1100;
    CHECK(roost_analyze_pair(&config, &previous, &current, NULL, 0, &count) == ROOST_BUFFER_TOO_SMALL && count == 2);
    memset(events, 0x7f, sizeof(events));
    CHECK(roost_analyze_pair(&config, &previous, &current, events, 1, &count) == ROOST_BUFFER_TOO_SMALL);
    CHECK(events[0].struct_size == 0x7f7f7f7f);
    CHECK(roost_analyze_pair(&config, &previous, &current, events, 3, &count) == ROOST_OK && count == 2);
    CHECK(events[0].kind == ROOST_PRIVATE_COMMIT_HIGH && events[1].kind == ROOST_PRIVATE_COMMIT_GROWTH);
    current = previous;
    current.sampled_100ns++;
    current.private_working_set_bytes = 200;
    current.private_commit_bytes = 905;
    CHECK(roost_analyze_pair(&config, &previous, &current, events, 3, &count) == ROOST_OK && count == 1);
    CHECK(events[0].kind == ROOST_RESIDENT_DROP_STABLE_COMMIT);
    current.identity.created_100ns++;
    CHECK(roost_analyze_pair(&config, &previous, &current, events, 3, &count) == ROOST_OK && count == 0);
    current = previous;
    current.sampled_100ns++;
    current.flags &= ~ROOST_PRIVATE_WS_VALID;
    current.private_working_set_bytes = UINT64_MAX;
    CHECK(roost_analyze_pair(&config, &previous, &current, events, 3, &count) == ROOST_OK && count == 0);
    current.flags = 0;
    CHECK(roost_analyze_pair(&config, &previous, &current, events, 3, &count) == ROOST_OK && count == 0);
    system.struct_size = sizeof(system);
    system.physical_used_percent = 86;
    system.commit_limit_bytes = 1000;
    system.commit_total_bytes = 500;
    CHECK(roost_evaluate_pressure(&config, &system, 0, &pressure) == ROOST_OK && pressure == 1);
    system.physical_used_percent = 80;
    CHECK(roost_evaluate_pressure(&config, &system, 1, &pressure) == ROOST_OK && pressure == 1);
    system.physical_used_percent = 75;
    CHECK(roost_evaluate_pressure(&config, &system, 1, &pressure) == ROOST_OK && pressure == 0);
    system.commit_total_bytes = 950;
    CHECK(roost_evaluate_pressure(&config, &system, 0, &pressure) == ROOST_OK && pressure == 1);
    system.commit_total_bytes = 850;
    CHECK(roost_evaluate_pressure(&config, &system, 1, &pressure) == ROOST_OK && pressure == 1);
    system.commit_total_bytes = 800;
    CHECK(roost_evaluate_pressure(&config, &system, 1, &pressure) == ROOST_OK && pressure == 0);
}

static roost_process_sample *snapshot(roost_context *context, uint32_t *count)
{
    roost_process_sample *items;
    uint32_t status = roost_copy_processes(context, NULL, 0, count);
    CHECK(status == ROOST_BUFFER_TOO_SMALL || (status == ROOST_OK && !*count));
    items = calloc(*count ? *count : 1, sizeof(*items));
    CHECK(items != NULL);
    if (items)
        CHECK(roost_copy_processes(context, items, *count, count) == ROOST_OK);
    return items;
}

static int has_event(roost_context *context, uint32_t kind, uint32_t pid)
{
    roost_event *events;
    uint32_t count = 0, index;
    int found = 0;
    roost_copy_events(context, NULL, 0, &count);
    events = calloc(count ? count : 1, sizeof(*events));
    CHECK(events != NULL);
    if (!events)
        return 0;
    CHECK(roost_copy_events(context, events, count, &count) == ROOST_OK);
    for (index = 0; index < count; ++index)
        if (events[index].kind == kind && events[index].identity.pid == pid)
            found = 1;
    free(events);
    return found;
}

typedef struct fixture_search { DWORD pid; HWND window; } fixture_search;

static BOOL CALLBACK find_fixture(HWND window, LPARAM parameter)
{
    fixture_search *search = (fixture_search *)parameter;
    DWORD pid;
    GetWindowThreadProcessId(window, &pid);
    if (pid == search->pid && IsWindowVisible(window))
        search->window = window;
    return TRUE;
}

static void test_runtime(void)
{
    roost_config config;
    roost_context *context = NULL;
    roost_abi_info abi;
    roost_launch_decision decision;
    roost_identity launched = {0}, wrong;
    roost_process_sample *items;
    wchar_t executable[32768];
    wchar_t *name;
    HANDLE child = NULL;
    uint32_t count = 0, index, status;
    uint64_t before_commit = 0;
    unsigned char *allocation;
    roost_default_config(&config, sizeof(config));
    CHECK(roost_get_abi(&abi, sizeof(abi)) == ROOST_OK && abi.process_bytes == sizeof(roost_process_sample));
    CHECK(roost_get_abi(&abi, 0) == ROOST_INVALID_ARGUMENT);
    CHECK(roost_create(NULL, &context) == ROOST_INVALID_ARGUMENT && context == NULL);
    GetModuleFileNameW(NULL, executable, 32768);
    name = wcsrchr(executable, L'\\');
    wcscpy_s(config.image_name, ROOST_NAME_CAPACITY, name ? name + 1 : executable);
    config.max_instances = 2;
    config.launch_interval_ms = 10000;
    config.physical_enter_percent = 100;
    config.physical_recover_percent = 99;
    config.commit_enter_percent = 100;
    config.commit_recover_percent = 99;
    config.snapshot_max_age_ms = 30000;
    CHECK(roost_create(&config, &context) == ROOST_OK);
    if (!context)
        return;
    CHECK(roost_copy_processes(context, NULL, 0, &count) == ROOST_NO_SNAPSHOT);
    CHECK(roost_plan_launch(context, &decision, sizeof(decision)) == ROOST_OK && (decision.blocked_reasons & ROOST_BLOCK_NO_SNAPSHOT));
    CHECK(roost_poll(context) == ROOST_OK);
    items = snapshot(context, &count);
    for (index = 0; items && index < count; ++index)
    {
        if (items[index].identity.pid == GetCurrentProcessId())
        {
            CHECK(items[index].flags & ROOST_MEMORY_VALID);
            CHECK(items[index].identity.created_100ns != 0);
            before_commit = items[index].private_commit_bytes;
            if (items[index].flags & ROOST_PRIVATE_WS_VALID)
                CHECK(items[index].private_working_set_bytes + items[index].shared_working_set_bytes == items[index].working_set_bytes);
            else
                CHECK(items[index].private_working_set_bytes == UINT64_MAX);
        }
    }
    free(items);
    CHECK(before_commit > 0);
    allocation = VirtualAlloc(NULL, 32 * 1024 * 1024, MEM_COMMIT | MEM_RESERVE, PAGE_READWRITE);
    CHECK(allocation != NULL);
    if (allocation)
    {
        for (index = 0; index < 32 * 1024 * 1024; index += 4096)
            allocation[index] = 1;
        Sleep(30);
        CHECK(roost_poll(context) == ROOST_OK);
        items = snapshot(context, &count);
        for (index = 0; items && index < count; ++index)
            if (items[index].identity.pid == GetCurrentProcessId())
                CHECK(items[index].private_commit_bytes >= before_commit + 16 * 1024 * 1024);
        free(items);
        VirtualFree(allocation, 0, MEM_RELEASE);
    }
    CHECK(roost_launch_instance(context, executable, L"bad\" --injected", &launched, sizeof(launched)) == ROOST_INVALID_ARGUMENT);
    status = roost_launch_instance(context, executable, L"isolated_fixture", &launched, sizeof(launched));
    CHECK(status == ROOST_OK);
    if (status == ROOST_OK)
    {
        fixture_search search = {0};
        DWORD_PTR reply;
        child = OpenProcess(SYNCHRONIZE, FALSE, launched.pid);
        CHECK(child != NULL && launched.created_100ns != 0);
        CHECK(roost_plan_launch(context, &decision, sizeof(decision)) == ROOST_OK);
        CHECK(decision.pending_instances == 1 && (decision.blocked_reasons & ROOST_BLOCK_INSTANCE_LIMIT) &&
            (decision.blocked_reasons & ROOST_BLOCK_LAUNCH_INTERVAL));
        wrong = launched;
        wrong.created_100ns++;
        CHECK(roost_request_close(context, &wrong) == ROOST_IDENTITY_MISMATCH);
        CHECK(!child || WaitForSingleObject(child, 0) == WAIT_TIMEOUT);
        search.pid = launched.pid;
        for (index = 0; index < 30 && !search.window; ++index)
        {
            Sleep(50);
            EnumWindows(find_fixture, (LPARAM)&search);
        }
        CHECK(search.window != NULL);
        CHECK(roost_poll(context) == ROOST_OK);
        CHECK(has_event(context, ROOST_STARTED, launched.pid) || has_event(context, ROOST_DISCOVERED, launched.pid));
        if (search.window)
        {
            CHECK(SendMessageTimeoutW(search.window, WM_APP + 1, 1, 0, SMTO_ABORTIFHUNG, 1000, &reply) != 0);
            CHECK(roost_poll(context) == ROOST_OK && has_event(context, ROOST_WINDOW_HUNG, launched.pid));
            PostMessageW(search.window, WM_APP + 1, 0, 0);
            Sleep(850);
            CHECK(roost_poll(context) == ROOST_OK && has_event(context, ROOST_WINDOW_RECOVERED, launched.pid));
        }
        for (index = 0; index < 30; ++index)
        {
            Sleep(50);
            if (roost_request_close(context, &launched) == ROOST_OK)
                break;
        }
        CHECK(index < 30);
        if (child)
        {
            CHECK(WaitForSingleObject(child, 5000) == WAIT_OBJECT_0);
            CloseHandle(child);
        }
        CHECK(roost_poll(context) == ROOST_OK);
        CHECK(has_event(context, ROOST_EXITED, launched.pid));
    }
    roost_destroy(context);
    context = NULL;
    config.snapshot_max_age_ms = 1;
    CHECK(roost_create(&config, &context) == ROOST_OK && roost_poll(context) == ROOST_OK);
    Sleep(20);
    CHECK(roost_plan_launch(context, &decision, sizeof(decision)) == ROOST_OK &&
        (decision.blocked_reasons & ROOST_BLOCK_STALE_SNAPSHOT));
    roost_destroy(context);
    roost_destroy(NULL);
}

static void test_all_processes(void)
{
    roost_config config;
    roost_context *context = NULL;
    roost_process_sample *items;
    uint32_t count = 0, index;
    int found = 0;
    CHECK(roost_poll_all(NULL) == ROOST_INVALID_ARGUMENT);
    roost_default_config(&config, sizeof(config));
    wcscpy_s(config.image_name, ROOST_NAME_CAPACITY, L"roost-no-such-image-fixture.exe");
    CHECK(roost_create(&config, &context) == ROOST_OK);
    if (!context) return;
    CHECK(roost_poll(context) == ROOST_OK);
    items = snapshot(context, &count);
    CHECK(count == 0);
    free(items);
    CHECK(roost_poll_all(context) == ROOST_OK);
    items = snapshot(context, &count);
    CHECK(count > 0);
    for (index = 0; items && index < count; index++)
        if (items[index].identity.pid == GetCurrentProcessId())
        {
            found = 1;
            CHECK(items[index].flags & ROOST_MEMORY_VALID);
            CHECK(items[index].image_path[0] != 0);
        }
    CHECK(found);
    free(items);
    roost_destroy(context);
}

int wmain(int argc, wchar_t **argv)
{
    if (argc == 3 && !wcscmp(argv[1], L"--instance"))
        return fixture();
    test_policy();
    test_runtime();
    test_all_processes();
    if (!failures)
        puts("PASS: policy, pressure hysteresis, ABI, buffers, real memory allocation, launch reservations/pacing, stale snapshot gate, argument validation, PID identity guard, start/exit events, isolated hung/recovered window events, graceful close.");
    return failures ? 1 : 0;
}
