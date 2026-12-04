#ifndef OMNI_H
#define OMNI_H

#include <stdint.h>
#include <stddef.h>
#include <wchar.h>

#ifdef OMNI_BUILD
#define OMNI_API __declspec(dllexport)
#else
#define OMNI_API __declspec(dllimport)
#endif
#define OMNI_CALL __cdecl
#define OMNI_ABI_VERSION 1u
#define OMNI_PATH_CAPACITY 1024
#define OMNI_TITLE_CAPACITY 512
#define OMNI_NAME_CAPACITY 260

#ifdef __cplusplus
extern "C" {
#endif

typedef struct omni_context omni_context;

typedef enum omni_status {
    OMNI_OK = 0,
    OMNI_INVALID_ARGUMENT = 1,
    OMNI_OS_ERROR = 2,
    OMNI_OUT_OF_MEMORY = 3,
    OMNI_BUFFER_TOO_SMALL = 4,
    OMNI_LAUNCH_BLOCKED = 5,
    OMNI_IDENTITY_MISMATCH = 6,
    OMNI_NOT_FOUND = 7,
    OMNI_NO_SNAPSHOT = 8
} omni_status;

enum omni_sample_flags {
    OMNI_IDENTITY_VALID = 1u,
    OMNI_MEMORY_VALID = 2u,
    OMNI_PRIVATE_WS_VALID = 4u,
    OMNI_IMAGE_PATH_VALID = 8u,
    OMNI_WINDOW_PRESENT = 16u,
    OMNI_WINDOW_RESPONSIVE = 32u,
    OMNI_CPU_VALID = 64u,
    OMNI_WINDOW_TIMEOUT = 128u
};

enum omni_event_kind {
    OMNI_DISCOVERED = 1,
    OMNI_STARTED = 2,
    OMNI_EXITED = 3,
    OMNI_METRICS_UNAVAILABLE = 4,
    OMNI_METRICS_RECOVERED = 5,
    OMNI_PRIVATE_COMMIT_HIGH = 6,
    OMNI_PRIVATE_COMMIT_GROWTH = 7,
    OMNI_RESIDENT_DROP_STABLE_COMMIT = 8,
    OMNI_PRESSURE_ENTER = 9,
    OMNI_PRESSURE_RECOVERED = 10,
    OMNI_WINDOW_HUNG = 11,
    OMNI_WINDOW_RECOVERED = 12
};

enum omni_launch_reason {
    OMNI_BLOCK_NO_SNAPSHOT = 1u,
    OMNI_BLOCK_STALE_SNAPSHOT = 2u,
    OMNI_BLOCK_INSTANCE_LIMIT = 4u,
    OMNI_BLOCK_MEMORY_PRESSURE = 8u,
    OMNI_BLOCK_LAUNCH_INTERVAL = 16u
};

#pragma pack(push, 8)
typedef struct omni_identity {
    uint32_t pid;
    uint32_t reserved;
    uint64_t created_100ns;
} omni_identity;

typedef struct omni_config {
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
    wchar_t image_name[OMNI_NAME_CAPACITY];
} omni_config;

typedef struct omni_system_sample {
    uint32_t struct_size;
    uint32_t physical_used_percent;
    uint64_t sampled_100ns;
    uint64_t physical_total_bytes;
    uint64_t physical_available_bytes;
    uint64_t commit_total_bytes;
    uint64_t commit_limit_bytes;
} omni_system_sample;

typedef struct omni_process_sample {
    uint32_t struct_size;
    uint32_t flags;
    omni_identity identity;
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
    wchar_t image_path[OMNI_PATH_CAPACITY];
    wchar_t window_title[OMNI_TITLE_CAPACITY];
} omni_process_sample;

typedef struct omni_event {
    uint32_t struct_size;
    uint32_t kind;
    omni_identity identity;
    uint64_t sampled_100ns;
    uint64_t before_bytes;
    uint64_t after_bytes;
    uint32_t win32_error;
    uint32_t reserved;
} omni_event;

typedef struct omni_launch_decision {
    uint32_t struct_size;
    uint32_t blocked_reasons;
    uint32_t observed_instances;
    uint32_t pending_instances;
    uint64_t retry_after_ms;
} omni_launch_decision;

typedef struct omni_abi_info {
    uint32_t abi_version;
    uint32_t wchar_bytes;
    uint32_t config_bytes;
    uint32_t system_bytes;
    uint32_t process_bytes;
    uint32_t event_bytes;
    uint32_t identity_bytes;
    uint32_t launch_decision_bytes;
} omni_abi_info;
#pragma pack(pop)

/* All strings are UTF-16, memory values bytes, timestamps UTC FILETIME units.
 * Context calls must be serialized by the caller. No callbacks/background threads.
 * Snapshot copies remain stable until the next successful poll. */
OMNI_API uint32_t OMNI_CALL omni_get_abi(omni_abi_info *info, uint32_t size);
OMNI_API uint32_t OMNI_CALL omni_default_config(omni_config *config, uint32_t size);
OMNI_API uint32_t OMNI_CALL omni_create(const omni_config *config, omni_context **context);
OMNI_API void OMNI_CALL omni_destroy(omni_context *context);
OMNI_API uint32_t OMNI_CALL omni_poll(omni_context *context);
/* Read-only all-process snapshot. Does not broaden launch/close image policy.
 * Use a dedicated context per polling scope. */
OMNI_API uint32_t OMNI_CALL omni_poll_all(omni_context *context);
OMNI_API uint32_t OMNI_CALL omni_get_system(omni_context *context, omni_system_sample *sample, uint32_t size);
OMNI_API uint32_t OMNI_CALL omni_copy_processes(omni_context *context, omni_process_sample *items, uint32_t capacity, uint32_t *required);
OMNI_API uint32_t OMNI_CALL omni_copy_events(omni_context *context, omni_event *items, uint32_t capacity, uint32_t *required);
OMNI_API uint32_t OMNI_CALL omni_last_win32_error(omni_context *context);

/* Stateless, reproducible policy handler. Events describe observations, not causes. */
OMNI_API uint32_t OMNI_CALL omni_analyze_pair(const omni_config *config,
    const omni_process_sample *previous, const omni_process_sample *current,
    omni_event *events, uint32_t capacity, uint32_t *required);
OMNI_API uint32_t OMNI_CALL omni_evaluate_pressure(const omni_config *config,
    const omni_system_sample *sample, uint32_t previously_high, uint32_t *is_high);

/* Explicit control operations only. Launch requires a fresh, pressure-checked poll.
 * No shell is used. instance_id is a restricted identifier, never a command line.
 * The returned PID identifies the process CreateProcess started, not Android readiness. */
OMNI_API uint32_t OMNI_CALL omni_plan_launch(omni_context *context, omni_launch_decision *decision, uint32_t size);
OMNI_API uint32_t OMNI_CALL omni_launch_instance(omni_context *context, const wchar_t *absolute_executable,
    const wchar_t *instance_id, omni_identity *launched, uint32_t size);
OMNI_API uint32_t OMNI_CALL omni_request_close(omni_context *context, const omni_identity *identity);

#ifdef __cplusplus
}
#endif
#endif
