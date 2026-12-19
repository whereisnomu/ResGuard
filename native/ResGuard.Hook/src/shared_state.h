#pragma once

#include <cstddef>
#include <cstdint>

namespace resguard {

inline constexpr uint32_t kSharedMagic = 0x52475344; // 'RGSD'
inline constexpr uint32_t kSharedVersion = 1;

enum SharedFlag : uint32_t {
    kFlagLimiterEnabled = 1u << 0,
    kFlagOverlayEnabled = 1u << 1,
};

enum HookStatus : uint32_t {
    kStatusInitializing = 0,
    kStatusReady = 1,
    kStatusHookFailed = 2,
    kStatusSharedMemoryFailed = 3,
};

// Layout is mirrored by ResGuard.Core.Graphics.HookSharedStateNative.
struct SharedState {
    uint32_t magic;
    uint32_t version;
    uint32_t size;
    uint32_t flags;
    uint32_t targetFps;
    uint32_t measuredFpsX100;
    uint64_t frameCount;
    int64_t lastFrameQpc;
    uint64_t vramUsedBytes;
    uint64_t vramBudgetBytes;
    uint32_t adapterLuidLow;
    uint32_t adapterLuidHigh;
    uint32_t status;
    uint32_t reserved;
};

static_assert(sizeof(SharedState) == 72, "SharedState layout must match HookSharedStateNative");
static_assert(offsetof(SharedState, frameCount) == 24, "frameCount offset");
static_assert(offsetof(SharedState, vramUsedBytes) == 40, "vramUsedBytes offset");
static_assert(offsetof(SharedState, status) == 64, "status offset");

} // namespace resguard
