#ifndef ROOST_H
#define ROOST_H

#include <stdint.h>
#include <stddef.h>
#include <wchar.h>

#ifdef ROOST_BUILD
#define ROOST_API __declspec(dllexport)
#else
#define ROOST_API __declspec(dllimport)
#endif
#define ROOST_CALL __cdecl
#define ROOST_ABI_VERSION 1u
#define ROOST_PATH_CAPACITY 1024
#define ROOST_TITLE_CAPACITY 512
#define ROOST_NAME_CAPACITY 260

#ifdef __cplusplus
extern "C" {
#endif

typedef struct roost_context roost_context;

typedef enum roost_status {
    ROOST_OK = 0,
    ROOST_INVALID_ARGUMENT = 1,
    ROOST_OS_ERROR = 2,
    ROOST_OUT_OF_MEMORY = 3,
    ROOST_BUFFER_TOO_SMALL = 4,
    ROOST_LAUNCH_BLOCKED = 5,
    ROOST_IDENTITY_MISMATCH = 6,
    ROOST_NOT_FOUND = 7,
    ROOST_NO_SNAPSHOT = 8
} roost_status;

enum roost_sample_flags {
    ROOST_IDENTITY_VALID = 1u,
    ROOST_MEMORY_VALID = 2u,
    ROOST_PRIVATE_WS_VALID = 4u,
    ROOST_IMAGE_PATH_VALID = 8u,
    ROOST_WINDOW_PRESENT = 16u,
    ROOST_WINDOW_RESPONSIVE = 32u,
    ROOST_CPU_VALID = 64u,
    ROOST_WINDOW_TIMEOUT = 128u
};

enum roost_event_kind {
    ROOST_DISCOVERED = 1,
    ROOST_STARTED = 2,
    ROOST_EXITED = 3,
    ROOST_METRICS_UNAVAILABLE = 4,
    ROOST_METRICS_RECOVERED = 5,
    ROOST_PRIVATE_COMMIT_HIGH = 6,
    ROOST_PRIVATE_COMMIT_GROWTH = 7,
    ROOST_RESIDENT_DROP_STABLE_COMMIT = 8,
    ROOST_PRESSURE_ENTER = 9,
    ROOST_PRESSURE_RECOVERED = 10,
    ROOST_WINDOW_HUNG = 11,
    ROOST_WINDOW_RECOVERED = 12
};

enum roost_launch_reason {
    ROOST_BLOCK_NO_SNAPSHOT = 1u,
    ROOST_BLOCK_STALE_SNAPSHOT = 2u,
    ROOST_BLOCK_INSTANCE_LIMIT = 4u,
    ROOST_BLOCK_MEMORY_PRESSURE = 8u,
    ROOST_BLOCK_LAUNCH_INTERVAL = 16u
};

#pragma pack(push, 8)
typedef struct roost_identity {
    uint32_t pid;
    uint32_t reserved;
    uint64_t created_100ns;
} roost_identity;

typedef struct roost_config {
    uint32_t struct_size;
    uint32_t abi_version;
    uint32_t max_instances;
    uint32_t launch_interval_ms;
    uint32_t snapshot_max_age_ms;
    uint32_t physical_enter_percent;
    uint32_t physical_recover_percent;
    uint32_t commit_enter_percent;
    uint32_t commit_recover_percent;
    uint32_t window_timeout_ms;
    uint64_t private_commit_warning_bytes;
    uint64_t growth_bytes_per_sample;
    uint64_t resident_drop_bytes;
    uint64_t stable_commit_tolerance_bytes;
    wchar_t image_name[ROOST_NAME_CAPACITY];
} roost_config;

typedef struct roost_system_sample {
    uint32_t struct_size;
    uint32_t physical_used_percent;
    uint64_t sampled_100ns;
    uint64_t physical_total_bytes;
    uint64_t physical_available_bytes;
    uint64_t commit_total_bytes;
    uint64_t commit_limit_bytes;
} roost_system_sample;

typedef struct roost_process_sample {
    uint32_t struct_size;
    uint32_t flags;
    roost_identity identity;
    uint64_t sampled_100ns;
    uint64_t working_set_bytes;
    uint64_t private_working_set_bytes;
    uint64_t shared_working_set_bytes;
    uint64_t private_commit_bytes;
    uint64_t user_cpu_100ns;
    uint64_t kernel_cpu_100ns;
    uint64_t window_handle;
    double cpu_percent_one_core;
    uint32_t win32_error;
    uint32_t window_error;
    wchar_t image_path[ROOST_PATH_CAPACITY];
    wchar_t window_title[ROOST_TITLE_CAPACITY];
} roost_process_sample;

typedef struct roost_event {
    uint32_t struct_size;
    uint32_t kind;
    roost_identity identity;
    uint64_t sampled_100ns;
    uint64_t before_bytes;
    uint64_t after_bytes;
    uint32_t win32_error;
    uint32_t reserved;
} roost_event;

typedef struct roost_launch_decision {
    uint32_t struct_size;
    uint32_t blocked_reasons;
    uint32_t observed_instances;
    uint32_t pending_instances;
    uint64_t retry_after_ms;
} roost_launch_decision;

typedef struct roost_abi_info {
    uint32_t abi_version;
    uint32_t wchar_bytes;
    uint32_t config_bytes;
    uint32_t system_bytes;
    uint32_t process_bytes;
    uint32_t event_bytes;
    uint32_t identity_bytes;
    uint32_t launch_decision_bytes;
} roost_abi_info;
#pragma pack(pop)

/* All strings are UTF-16, memory values bytes, timestamps UTC FILETIME units.
 * Context calls must be serialized by the caller. No callbacks/background threads.
 * Snapshot copies remain stable until the next successful poll. */
ROOST_API uint32_t ROOST_CALL roost_get_abi(roost_abi_info *info, uint32_t size);
ROOST_API uint32_t ROOST_CALL roost_default_config(roost_config *config, uint32_t size);
ROOST_API uint32_t ROOST_CALL roost_create(const roost_config *config, roost_context **context);
ROOST_API void ROOST_CALL roost_destroy(roost_context *context);
ROOST_API uint32_t ROOST_CALL roost_poll(roost_context *context);
/* Read-only all-process snapshot. Does not broaden launch/close image policy.
 * Use a dedicated context per polling scope. */
ROOST_API uint32_t ROOST_CALL roost_poll_all(roost_context *context);
ROOST_API uint32_t ROOST_CALL roost_get_system(roost_context *context, roost_system_sample *sample, uint32_t size);
ROOST_API uint32_t ROOST_CALL roost_copy_processes(roost_context *context, roost_process_sample *items, uint32_t capacity, uint32_t *required);
ROOST_API uint32_t ROOST_CALL roost_copy_events(roost_context *context, roost_event *items, uint32_t capacity, uint32_t *required);
ROOST_API uint32_t ROOST_CALL roost_last_win32_error(roost_context *context);

/* Stateless, reproducible policy handler. Events describe observations, not causes. */
ROOST_API uint32_t ROOST_CALL roost_analyze_pair(const roost_config *config,
    const roost_process_sample *previous, const roost_process_sample *current,
    roost_event *events, uint32_t capacity, uint32_t *required);
ROOST_API uint32_t ROOST_CALL roost_evaluate_pressure(const roost_config *config,
    const roost_system_sample *sample, uint32_t previously_high, uint32_t *is_high);

/* Explicit control operations only. Launch requires a fresh, pressure-checked poll.
 * No shell is used. instance_id is a restricted identifier, never a command line.
 * The returned PID identifies the process CreateProcess started, not Android readiness. */
ROOST_API uint32_t ROOST_CALL roost_plan_launch(roost_context *context, roost_launch_decision *decision, uint32_t size);
ROOST_API uint32_t ROOST_CALL roost_launch_instance(roost_context *context, const wchar_t *absolute_executable,
    const wchar_t *instance_id, roost_identity *launched, uint32_t size);
ROOST_API uint32_t ROOST_CALL roost_request_close(roost_context *context, const roost_identity *identity);

#ifdef __cplusplus
}
#endif
#endif
