#include "roost_internal.h"
#include <string.h>
#include <wchar.h>

int roost_config_valid(const roost_config *c)
{
    return c && c->struct_size == sizeof(*c) && c->abi_version == ROOST_ABI_VERSION &&
        c->max_instances > 0 && c->max_instances <= 128 &&
        c->snapshot_max_age_ms > 0 && c->snapshot_max_age_ms <= 60000 &&
        c->window_timeout_ms > 0 && c->window_timeout_ms <= 1000 &&
        c->physical_enter_percent > 0 && c->physical_enter_percent <= 100 &&
        c->physical_recover_percent < c->physical_enter_percent &&
        c->commit_enter_percent > 0 && c->commit_enter_percent <= 100 &&
        c->commit_recover_percent < c->commit_enter_percent &&
        c->image_name[0] && wmemchr(c->image_name, 0, ROOST_NAME_CAPACITY) &&
        !wcspbrk(c->image_name, L"\\/:*?\"");
}

int roost_same_identity(roost_identity first, roost_identity second)
{
    return first.pid == second.pid && first.created_100ns != 0 &&
        first.created_100ns == second.created_100ns;
}

int roost_pressure(const roost_config *c, const roost_system_sample *s, int was_high)
{
    double commit = s->commit_limit_bytes ? 100.0 * (double)s->commit_total_bytes / (double)s->commit_limit_bytes : 100.0;
    if (was_high)
        return s->physical_used_percent > c->physical_recover_percent || commit > c->commit_recover_percent;
    return s->physical_used_percent >= c->physical_enter_percent || commit >= c->commit_enter_percent;
}

uint32_t ROOST_CALL roost_evaluate_pressure(const roost_config *config,
    const roost_system_sample *sample, uint32_t previously_high, uint32_t *is_high)
{
    if (!roost_config_valid(config) || !sample || sample->struct_size != sizeof(*sample) ||
        !is_high || previously_high > 1 || sample->physical_used_percent > 100)
        return ROOST_INVALID_ARGUMENT;
    *is_high = (uint32_t)roost_pressure(config, sample, (int)previously_high);
    return ROOST_OK;
}

static void add_event(roost_event *events, uint32_t *count, uint32_t kind,
    const roost_process_sample *current, uint64_t before, uint64_t after)
{
    roost_event *event = &events[(*count)++];
    memset(event, 0, sizeof(*event));
    event->struct_size = sizeof(*event);
    event->kind = kind;
    event->identity = current->identity;
    event->sampled_100ns = current->sampled_100ns;
    event->before_bytes = before;
    event->after_bytes = after;
}

uint32_t ROOST_CALL roost_analyze_pair(const roost_config *c, const roost_process_sample *previous,
    const roost_process_sample *current, roost_event *events, uint32_t capacity, uint32_t *required)
{
    roost_event pending[3];
    uint32_t count = 0;
    int baseline;
    if (!roost_config_valid(c) || !current || current->struct_size != sizeof(*current) || !required ||
        (capacity && !events) || (previous && previous->struct_size != sizeof(*previous)))
        return ROOST_INVALID_ARGUMENT;
    *required = 0;
    if (!(current->flags & ROOST_MEMORY_VALID))
        return ROOST_OK;
    baseline = previous && (previous->flags & ROOST_MEMORY_VALID) &&
        roost_same_identity(previous->identity, current->identity) && current->sampled_100ns > previous->sampled_100ns;
    if (c->private_commit_warning_bytes && current->private_commit_bytes >= c->private_commit_warning_bytes &&
        (!baseline || previous->private_commit_bytes < c->private_commit_warning_bytes))
        add_event(pending, &count, ROOST_PRIVATE_COMMIT_HIGH, current,
            baseline ? previous->private_commit_bytes : 0, current->private_commit_bytes);
    if (baseline)
    {
        uint64_t difference = current->private_commit_bytes >= previous->private_commit_bytes ?
            current->private_commit_bytes - previous->private_commit_bytes : previous->private_commit_bytes - current->private_commit_bytes;
        if (c->growth_bytes_per_sample && current->private_commit_bytes > previous->private_commit_bytes &&
            current->private_commit_bytes - previous->private_commit_bytes >= c->growth_bytes_per_sample)
            add_event(pending, &count, ROOST_PRIVATE_COMMIT_GROWTH, current,
                previous->private_commit_bytes, current->private_commit_bytes);
        if (c->resident_drop_bytes && (previous->flags & ROOST_PRIVATE_WS_VALID) && (current->flags & ROOST_PRIVATE_WS_VALID) &&
            previous->private_working_set_bytes > current->private_working_set_bytes &&
            previous->private_working_set_bytes - current->private_working_set_bytes >= c->resident_drop_bytes &&
            difference <= c->stable_commit_tolerance_bytes)
            add_event(pending, &count, ROOST_RESIDENT_DROP_STABLE_COMMIT, current,
                previous->private_working_set_bytes, current->private_working_set_bytes);
    }
    *required = count;
    if (capacity < count)
        return ROOST_BUFFER_TOO_SMALL;
    if (count)
        memcpy(events, pending, count * sizeof(*events));
    return ROOST_OK;
}
