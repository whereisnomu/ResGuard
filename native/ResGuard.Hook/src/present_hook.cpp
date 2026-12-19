#include "present_hook.h"

#include <windows.h>

#include <d3d11.h>
#include <d3d9.h>
#include <dxgi1_4.h>

#include <algorithm>
#include <atomic>
#include <cstdio>
#include <cstring>
#include <string>
#include <vector>

#include <tlhelp32.h>

namespace resguard {
namespace {

using PresentFn = HRESULT(WINAPI*)(IDXGISwapChain*, UINT, UINT);
using Present1Fn = HRESULT(WINAPI*)(IDXGISwapChain1*, UINT, UINT, const DXGI_PRESENT_PARAMETERS*);
using Present9Fn = HRESULT(WINAPI*)(IDirect3DDevice9*, const RECT*, const RECT*, HWND, const RGNDATA*);

// IDirect3DDevice9::Present is vtable slot 17 (IUnknown 3 + 14 methods before it).
constexpr int kD3D9PresentIndex = 17;

PresentFn g_originalPresent = nullptr;
Present1Fn g_originalPresent1 = nullptr;
Present9Fn g_originalPresent9 = nullptr;
void** g_presentSlot = nullptr;
void** g_present1Slot = nullptr;

struct InlineHookRecord {
    void* target = nullptr;
    size_t patchSize = 0;
    unsigned char original[32]{};
};

InlineHookRecord g_d3d9Record;
InlineHookRecord g_openglRecord;
InlineHookRecord g_vulkanRecord;

constexpr uint32_t kDiagD3D9 = 1u << 0;
constexpr uint32_t kDiagOpenGl = 1u << 1;
constexpr uint32_t kDiagVulkan = 1u << 2;
SharedState* g_state = nullptr;
int64_t g_qpcFrequency = 0;

std::atomic<int64_t> g_nextFrameDeadline{0};
std::atomic<int64_t> g_fpsWindowStart{0};
std::atomic<uint32_t> g_fpsWindowFrames{0};
std::atomic<uint64_t> g_frameCounter{0};

int64_t NowQpc() {
    LARGE_INTEGER now{};
    QueryPerformanceCounter(&now);
    return now.QuadPart;
}

void HookLog(const char* message) {
    char temp[MAX_PATH]{};
    if (GetTempPathA(MAX_PATH, temp) == 0) {
        return;
    }

    std::string path = std::string(temp) + "ResGuard";
    CreateDirectoryA(path.c_str(), nullptr);
    path += "\\hook.log";

    HANDLE file = CreateFileA(
        path.c_str(), FILE_APPEND_DATA, FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr,
        OPEN_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (file == INVALID_HANDLE_VALUE) {
        return;
    }

    DWORD written = 0;
    WriteFile(file, message, static_cast<DWORD>(std::strlen(message)), &written, nullptr);
    WriteFile(file, "\r\n", 2, &written, nullptr);
    CloseHandle(file);
}

void UpdateFps() {
    const int64_t now = NowQpc();
    int64_t start = g_fpsWindowStart.load(std::memory_order_relaxed);
    if (start == 0 || g_qpcFrequency <= 0) {
        g_fpsWindowStart.store(now, std::memory_order_relaxed);
        g_fpsWindowFrames.store(0, std::memory_order_relaxed);
        return;
    }

    const uint32_t frames = g_fpsWindowFrames.fetch_add(1, std::memory_order_relaxed) + 1;
    const int64_t elapsed = now - start;
    if (elapsed >= g_qpcFrequency / 2) {
        const double fpsX100 = static_cast<double>(frames) *
            static_cast<double>(g_qpcFrequency) * 100.0 / static_cast<double>(elapsed);
        InterlockedExchange(
            reinterpret_cast<volatile LONG*>(&g_state->measuredFpsX100),
            static_cast<LONG>(fpsX100));
        g_fpsWindowStart.store(now, std::memory_order_relaxed);
        g_fpsWindowFrames.store(0, std::memory_order_relaxed);
    }
}

void UpdateVram(IDXGISwapChain* swapChain, uint64_t frameIndex) {
    if (g_state == nullptr || (frameIndex % 30) != 0) {
        return;
    }

    IDXGIDevice* device = nullptr;
    if (FAILED(swapChain->GetDevice(__uuidof(IDXGIDevice), reinterpret_cast<void**>(&device)))) {
        return;
    }

    IDXGIAdapter* adapter = nullptr;
    if (SUCCEEDED(device->GetAdapter(&adapter))) {
        DXGI_ADAPTER_DESC adapterDesc{};
        if (SUCCEEDED(adapter->GetDesc(&adapterDesc))) {
            InterlockedExchange(
                reinterpret_cast<volatile LONG*>(&g_state->adapterLuidLow),
                static_cast<LONG>(adapterDesc.AdapterLuid.LowPart));
            InterlockedExchange(
                reinterpret_cast<volatile LONG*>(&g_state->adapterLuidHigh),
                static_cast<LONG>(adapterDesc.AdapterLuid.HighPart));
        }

        IDXGIAdapter3* adapter3 = nullptr;
        if (SUCCEEDED(adapter->QueryInterface(__uuidof(IDXGIAdapter3), reinterpret_cast<void**>(&adapter3)))) {
            DXGI_QUERY_VIDEO_MEMORY_INFO memoryInfo{};
            if (SUCCEEDED(adapter3->QueryVideoMemoryInfo(
                    0, DXGI_MEMORY_SEGMENT_GROUP_LOCAL, &memoryInfo))) {
                InterlockedExchange64(
                    reinterpret_cast<volatile LONG64*>(&g_state->vramUsedBytes),
                    static_cast<LONG64>(memoryInfo.CurrentUsage));
                InterlockedExchange64(
                    reinterpret_cast<volatile LONG64*>(&g_state->vramBudgetBytes),
                    static_cast<LONG64>(memoryInfo.Budget));
            }
            adapter3->Release();
        }
        adapter->Release();
    }
    device->Release();
}

void PaceFrame() {
    if (g_state == nullptr || g_qpcFrequency <= 0) {
        return;
    }

    const uint32_t flags = static_cast<uint32_t>(InterlockedCompareExchange(
        reinterpret_cast<volatile LONG*>(&g_state->flags), 0, 0));
    const uint32_t targetFps = static_cast<uint32_t>(InterlockedCompareExchange(
        reinterpret_cast<volatile LONG*>(&g_state->targetFps), 0, 0));

    if ((flags & kFlagLimiterEnabled) == 0 || targetFps < 1 || targetFps > 1000) {
        g_nextFrameDeadline.store(0, std::memory_order_relaxed);
        return;
    }

    const int64_t frameTicks = std::max<int64_t>(1, g_qpcFrequency / targetFps);
    const int64_t now = NowQpc();
    int64_t deadline = g_nextFrameDeadline.load(std::memory_order_relaxed);
    if (deadline == 0) {
        deadline = now;
    }
    deadline += frameTicks;

    if (deadline > now) {
        const int64_t waitTicks = deadline - now;
        const int64_t waitMs = waitTicks * 1000 / g_qpcFrequency;
        if (waitMs > 1) {
            Sleep(static_cast<DWORD>(waitMs - 1));
        }
        while (NowQpc() < deadline) {
            YieldProcessor();
        }
    } else {
        deadline = now;
    }

    g_nextFrameDeadline.store(deadline, std::memory_order_relaxed);
}

void OnFrame(IDXGISwapChain* swapChain) {
    static thread_local bool inFrame = false;
    if (g_state == nullptr || inFrame) {
        return;
    }

    inFrame = true;
    const uint64_t frameIndex = g_frameCounter.fetch_add(1, std::memory_order_relaxed);

    InterlockedExchange64(
        reinterpret_cast<volatile LONG64*>(&g_state->frameCount),
        static_cast<LONG64>(frameIndex));
    InterlockedExchange64(
        reinterpret_cast<volatile LONG64*>(&g_state->lastFrameQpc),
        NowQpc());
    UpdateFps();
    if (swapChain != nullptr) {
        UpdateVram(swapChain, frameIndex);
    }
    PaceFrame();
    inFrame = false;
}

HRESULT WINAPI PresentDetour(IDXGISwapChain* swapChain, UINT syncInterval, UINT flags) {
    OnFrame(swapChain);
    return g_originalPresent(swapChain, syncInterval, flags);
}

HRESULT WINAPI Present1Detour(
    IDXGISwapChain1* swapChain,
    UINT syncInterval,
    UINT flags,
    const DXGI_PRESENT_PARAMETERS* parameters) {
    OnFrame(swapChain);
    return g_originalPresent1(swapChain, syncInterval, flags, parameters);
}

HRESULT WINAPI Present9Detour(
    IDirect3DDevice9* device,
    const RECT* sourceRect,
    const RECT* destRect,
    HWND destWindowOverride,
    const RGNDATA* dirtyRegion) {
    static std::atomic<bool> logged{false};
    if (!logged.exchange(true, std::memory_order_relaxed)) {
        HookLog("Present9 detour called");
    }

    OnFrame(nullptr);
    return g_originalPresent9(device, sourceRect, destRect, destWindowOverride, dirtyRegion);
}

bool CreateDummySwapChain(HWND window, IDXGISwapChain** swapChain) {    DXGI_SWAP_CHAIN_DESC description{};
    description.BufferCount = 1;
    description.BufferDesc.Format = DXGI_FORMAT_R8G8B8A8_UNORM;
    description.BufferUsage = DXGI_USAGE_RENDER_TARGET_OUTPUT;
    description.OutputWindow = window;
    description.SampleDesc.Count = 1;
    description.Windowed = TRUE;
    description.SwapEffect = DXGI_SWAP_EFFECT_DISCARD;

    for (D3D_DRIVER_TYPE driverType : {D3D_DRIVER_TYPE_HARDWARE, D3D_DRIVER_TYPE_WARP}) {
        ID3D11Device* device = nullptr;
        ID3D11DeviceContext* context = nullptr;
        D3D_FEATURE_LEVEL featureLevel{};
        HRESULT result = D3D11CreateDeviceAndSwapChain(
            nullptr,
            driverType,
            nullptr,
            0,
            nullptr,
            0,
            D3D11_SDK_VERSION,
            &description,
            swapChain,
            &device,
            &featureLevel,
            &context);

        if (context != nullptr) {
            context->Release();
        }
        if (device != nullptr) {
            device->Release();
        }

        if (SUCCEEDED(result)) {
            return true;
        }
    }

    return false;
}

void RestoreSlot(void** slot, void* original) {
    if (slot == nullptr || original == nullptr) {
        return;
    }

    DWORD oldProtect = 0;
    if (VirtualProtect(slot, sizeof(void*), PAGE_READWRITE, &oldProtect)) {
        *slot = original;
        DWORD ignored = 0;
        VirtualProtect(slot, sizeof(void*), oldProtect, &ignored);
    }
}

// Suspends every other thread while a code patch is written.
class ThreadSuspender {
public:
    ThreadSuspender() {
        HANDLE snapshot = CreateToolhelp32Snapshot(TH32CS_SNAPTHREAD, 0);
        if (snapshot == INVALID_HANDLE_VALUE) {
            return;
        }

        THREADENTRY32 entry{};
        entry.dwSize = sizeof(entry);
        if (Thread32First(snapshot, &entry)) {
            do {
                if (entry.th32OwnerProcessID != GetCurrentProcessId() ||
                    entry.th32ThreadID == GetCurrentThreadId()) {
                    continue;
                }

                HANDLE thread = OpenThread(THREAD_SUSPEND_RESUME, FALSE, entry.th32ThreadID);
                if (thread != nullptr) {
                    if (SuspendThread(thread) != static_cast<DWORD>(-1)) {
                        threads_.push_back(thread);
                    } else {
                        CloseHandle(thread);
                    }
                }
            } while (Thread32Next(snapshot, &entry));
        }

        CloseHandle(snapshot);
    }

    ~ThreadSuspender() {
        for (HANDLE thread : threads_) {
            ResumeThread(thread);
            CloseHandle(thread);
        }
    }

    ThreadSuspender(const ThreadSuspender&) = delete;
    ThreadSuspender& operator=(const ThreadSuspender&) = delete;

private:
    std::vector<HANDLE> threads_;
};

// Instruction length for the prologue forms we can relocate safely, 0 otherwise.
size_t SafeInstructionLength(const unsigned char* code) {
    if (code[0] == 0xF3 && code[1] == 0x0F && code[2] == 0x1E && code[3] == 0xFA) {
        return 4; // endbr64
    }

    if (code[0] == 0x48 && code[1] == 0x89 && (code[2] & 0xC7) == 0x44 && code[3] == 0x24) {
        return 5; // mov [rsp+disp8], r64
    }

    if (code[0] == 0x53 || code[0] == 0x55 || code[0] == 0x56 || code[0] == 0x57) {
        return 1; // push rbx/rbp/rsi/rdi
    }

    if (code[0] == 0x40 && code[1] >= 0x50 && code[1] <= 0x57) {
        return 2; // REX + push r8..r15 (also push rbp/rsi/rdi with a REX prefix)
    }

    if (code[0] == 0x41 && code[1] >= 0x50 && code[1] <= 0x57) {
        return 2; // push r8..r15
    }

    if (code[0] == 0x48 && code[1] == 0x83 && code[2] == 0xEC) {
        return 4; // sub rsp, imm8
    }

    if (code[0] == 0x48 && code[1] == 0x8B && code[2] == 0xC4) {
        return 3; // mov rax, rsp
    }

    if (code[0] == 0x48 && code[1] == 0x85 && (code[2] & 0xC0) == 0xC0) {
        return 3; // test r/m64, r64 (register form)
    }

    if (code[0] == 0x90) {
        return 1; // nop
    }

    return 0;
}

// Follows leading jump thunks (FF 25 / 48 FF 25 / E9) to the real implementation.
void* ResolveThunk(void* target, int depth = 0) {
    if (target == nullptr || depth > 4) {
        return target;
    }

    auto* code = static_cast<unsigned char*>(target);
    if (code[0] == 0xFF && code[1] == 0x25) {
        const int32_t displacement = *reinterpret_cast<int32_t*>(code + 2);
        void* destination = *reinterpret_cast<void**>(code + 6 + displacement);
        return destination != nullptr ? ResolveThunk(destination, depth + 1) : target;
    }

    if (code[0] == 0x48 && code[1] == 0xFF && code[2] == 0x25) {
        const int32_t displacement = *reinterpret_cast<int32_t*>(code + 3);
        void* destination = *reinterpret_cast<void**>(code + 7 + displacement);
        return destination != nullptr ? ResolveThunk(destination, depth + 1) : target;
    }

    if (code[0] == 0xE9) {
        const int32_t displacement = *reinterpret_cast<int32_t*>(code + 1);
        return ResolveThunk(code + 5 + displacement, depth + 1);
    }

    return target;
}

// Reserves executable memory within the rel32 range of the target.
void* AllocateNear(void* target, size_t size) {
    SYSTEM_INFO info{};
    GetSystemInfo(&info);
    const uintptr_t granularity = info.dwAllocationGranularity;
    const uintptr_t targetAddress = reinterpret_cast<uintptr_t>(target);
    constexpr uintptr_t maxDistance = 0x70000000; // 1.75 GB, safely below the 2 GB rel32 range

    for (uintptr_t delta = granularity; delta < maxDistance; delta += granularity) {
        if (targetAddress > delta) {
            uintptr_t below = (targetAddress - delta) & ~(granularity - 1);
            void* memory = VirtualAlloc(
                reinterpret_cast<void*>(below), size, MEM_COMMIT | MEM_RESERVE, PAGE_EXECUTE_READWRITE);
            if (memory != nullptr) {
                return memory;
            }
        }

        uintptr_t above = (targetAddress + delta + granularity - 1) & ~(granularity - 1);
        void* memoryAbove = VirtualAlloc(
            reinterpret_cast<void*>(above), size, MEM_COMMIT | MEM_RESERVE, PAGE_EXECUTE_READWRITE);
        if (memoryAbove != nullptr) {
            return memoryAbove;
        }
    }

    return nullptr;
}

// Refuses to patch when the prologue is not fully understood (fail closed).
bool InstallInlineHook(void* target, void* detour, void** trampolineOut, InlineHookRecord& record) {
    target = ResolveThunk(target);
    auto* code = static_cast<unsigned char*>(target);

    auto* trampoline = static_cast<unsigned char*>(
        VirtualAlloc(nullptr, 4096, MEM_COMMIT | MEM_RESERVE, PAGE_EXECUTE_READWRITE));
    if (trampoline == nullptr) {
        return false;
    }

    // A 5-byte relative jump through a nearby relay is preferred because it needs
    // only a few relocatable prologue bytes. Fall back to a 14-byte absolute jump.
    auto* relay = static_cast<unsigned char*>(AllocateNear(target, 64));
    const size_t required = relay != nullptr ? 5 : 14;

    size_t copied = 0;
    while (copied < required) {
        size_t length = SafeInstructionLength(code + copied);
        if (length == 0 || copied + length > sizeof(record.original)) {
            char refuseBuffer[200]{};
            std::snprintf(
                refuseBuffer, sizeof(refuseBuffer),
                "InstallInlineHook: refused prologue at %p: %02X %02X %02X %02X %02X %02X %02X %02X",
                static_cast<void*>(code),
                code[0], code[1], code[2], code[3], code[4], code[5], code[6], code[7]);
            HookLog(refuseBuffer);
            VirtualFree(trampoline, 0, MEM_RELEASE);
            if (relay != nullptr) {
                VirtualFree(relay, 0, MEM_RELEASE);
            }
            return false;
        }

        std::memcpy(trampoline + copied, code + copied, length);
        copied += length;
    }

    unsigned char* jumpBack = trampoline + copied;
    jumpBack[0] = 0xFF;
    jumpBack[1] = 0x25;
    *reinterpret_cast<uint32_t*>(jumpBack + 2) = 0;
    *reinterpret_cast<void**>(jumpBack + 6) = code + copied;

    {
        ThreadSuspender suspend;
        DWORD oldProtect = 0;
        if (!VirtualProtect(code, copied, PAGE_EXECUTE_READWRITE, &oldProtect)) {
            VirtualFree(trampoline, 0, MEM_RELEASE);
            if (relay != nullptr) {
                VirtualFree(relay, 0, MEM_RELEASE);
            }
            return false;
        }

        std::memcpy(record.original, code, copied);

        if (relay != nullptr) {
            relay[0] = 0xFF;
            relay[1] = 0x25;
            *reinterpret_cast<uint32_t*>(relay + 2) = 0;
            *reinterpret_cast<void**>(relay + 6) = detour;

            code[0] = 0xE9;
            *reinterpret_cast<int32_t*>(code + 1) =
                static_cast<int32_t>(reinterpret_cast<intptr_t>(relay) - reinterpret_cast<intptr_t>(code + 5));
            for (size_t index = 5; index < copied; index++) {
                code[index] = 0x90;
            }
        } else {
            code[0] = 0xFF;
            code[1] = 0x25;
            *reinterpret_cast<uint32_t*>(code + 2) = 0;
            *reinterpret_cast<void**>(code + 6) = detour;
            for (size_t index = 14; index < copied; index++) {
                code[index] = 0x90;
            }
        }

        FlushInstructionCache(GetCurrentProcess(), code, copied);
        DWORD ignored = 0;
        VirtualProtect(code, copied, oldProtect, &ignored);
    }

    record.target = target;
    record.patchSize = copied;
    *trampolineOut = trampoline;
    return true;
}

void RestoreInlineHook(InlineHookRecord& record) {
    if (record.target == nullptr || record.patchSize == 0) {
        return;
    }

    ThreadSuspender suspend;
    DWORD oldProtect = 0;
    if (VirtualProtect(record.target, record.patchSize, PAGE_EXECUTE_READWRITE, &oldProtect)) {
        std::memcpy(record.target, record.original, record.patchSize);
        FlushInstructionCache(GetCurrentProcess(), record.target, record.patchSize);
        DWORD ignored = 0;
        VirtualProtect(record.target, record.patchSize, oldProtect, &ignored);
    }

    record.target = nullptr;
    record.patchSize = 0;
    // The trampoline is intentionally leaked: a thread may still be executing it.
}

bool InstallD3D9Hook(HWND window) {
    HookLog("InstallD3D9Hook: start");
    IDirect3D9* d3d = Direct3DCreate9(D3D_SDK_VERSION);
    if (d3d == nullptr) {
        HookLog("InstallD3D9Hook: Direct3DCreate9 failed");
        return false;
    }

    D3DPRESENT_PARAMETERS parameters{};
    parameters.Windowed = TRUE;
    parameters.SwapEffect = D3DSWAPEFFECT_DISCARD;
    parameters.hDeviceWindow = window;
    parameters.BackBufferWidth = 1;
    parameters.BackBufferHeight = 1;
    parameters.BackBufferFormat = D3DFMT_X8R8G8B8;
    parameters.PresentationInterval = D3DPRESENT_INTERVAL_IMMEDIATE;

    IDirect3DDevice9* device = nullptr;
    HRESULT result = d3d->CreateDevice(
        D3DADAPTER_DEFAULT, D3DDEVTYPE_HAL, window,
        D3DCREATE_SOFTWARE_VERTEXPROCESSING, &parameters, &device);

    char buffer[160]{};
    std::snprintf(buffer, sizeof(buffer), "InstallD3D9Hook: HAL hr=0x%08lX", static_cast<unsigned long>(result));
    HookLog(buffer);

    if (FAILED(result)) {
        result = d3d->CreateDevice(
            D3DADAPTER_DEFAULT, D3DDEVTYPE_NULLREF, window,
            D3DCREATE_SOFTWARE_VERTEXPROCESSING, &parameters, &device);
        std::snprintf(buffer, sizeof(buffer), "InstallD3D9Hook: NULLREF hr=0x%08lX", static_cast<unsigned long>(result));
        HookLog(buffer);
    }
    d3d->Release();

    if (FAILED(result) || device == nullptr) {
        HookLog("InstallD3D9Hook: no D3D9 device");
        return false;
    }

    void** vtable = *reinterpret_cast<void***>(device);
    void* presentAddress = vtable[kD3D9PresentIndex];

    char pointerBuffer[200]{};
    std::snprintf(
        pointerBuffer, sizeof(pointerBuffer),
        "InstallD3D9Hook: vtable=%p present=%p detour=%p",
        static_cast<void*>(vtable), presentAddress, reinterpret_cast<void*>(&Present9Detour));
    HookLog(pointerBuffer);

    auto* code = reinterpret_cast<const unsigned char*>(presentAddress);
    char byteBuffer[128]{};
    int offset = std::snprintf(byteBuffer, sizeof(byteBuffer), "InstallD3D9Hook: prologue=");
    for (int index = 0; index < 16 && offset > 0; index++) {
        offset += std::snprintf(
            byteBuffer + offset, sizeof(byteBuffer) - static_cast<size_t>(offset), "%02X ", code[index]);
    }
    HookLog(byteBuffer);

    bool installed = InstallInlineHook(
        presentAddress,
        reinterpret_cast<void*>(&Present9Detour),
        reinterpret_cast<void**>(&g_originalPresent9),
        g_d3d9Record);

    device->Release();
    HookLog(installed ? "InstallD3D9Hook: inline hook installed" : "InstallD3D9Hook: inline hook refused");
    return installed;
}

using WglSwapBuffersFn = BOOL(WINAPI*)(HDC);
WglSwapBuffersFn g_originalWglSwapBuffers = nullptr;

BOOL WINAPI WglSwapBuffersDetour(HDC dc) {
    OnFrame(nullptr);
    return g_originalWglSwapBuffers(dc);
}

bool InstallOpenGlHook() {
    HMODULE opengl = LoadLibraryW(L"opengl32.dll");
    if (opengl == nullptr) {
        HookLog("InstallOpenGlHook: opengl32 not available");
        return false;
    }

    void* address = reinterpret_cast<void*>(GetProcAddress(opengl, "wglSwapBuffers"));
    if (address == nullptr) {
        HookLog("InstallOpenGlHook: wglSwapBuffers export missing");
        return false;
    }

    char buffer[160]{};
    std::snprintf(buffer, sizeof(buffer), "InstallOpenGlHook: address=%p", address);
    HookLog(buffer);

    bool installed = InstallInlineHook(
        address,
        reinterpret_cast<void*>(&WglSwapBuffersDetour),
        reinterpret_cast<void**>(&g_originalWglSwapBuffers),
        g_openglRecord);
    HookLog(installed ? "InstallOpenGlHook: inline hook installed" : "InstallOpenGlHook: refused");
    return installed;
}

using VkQueuePresentFn = int32_t(WINAPI*)(void*, const void*);
VkQueuePresentFn g_originalVkQueuePresent = nullptr;

int32_t WINAPI VkQueuePresentDetour(void* queue, const void* presentInfo) {
    OnFrame(nullptr);
    return g_originalVkQueuePresent(queue, presentInfo);
}

bool InstallVulkanHook() {
    HMODULE vulkan = GetModuleHandleW(L"vulkan-1.dll");
    if (vulkan == nullptr) {
        HookLog("InstallVulkanHook: vulkan-1.dll not loaded");
        return false;
    }

    void* address = reinterpret_cast<void*>(GetProcAddress(vulkan, "vkQueuePresentKHR"));
    if (address == nullptr) {
        HookLog("InstallVulkanHook: vkQueuePresentKHR export missing");
        return false;
    }

    char buffer[160]{};
    std::snprintf(buffer, sizeof(buffer), "InstallVulkanHook: address=%p", address);
    HookLog(buffer);

    bool installed = InstallInlineHook(
        address,
        reinterpret_cast<void*>(&VkQueuePresentDetour),
        reinterpret_cast<void**>(&g_originalVkQueuePresent),
        g_vulkanRecord);
    HookLog(installed ? "InstallVulkanHook: inline hook installed" : "InstallVulkanHook: refused");
    return installed;
}

} // namespace

bool InstallPresentHook(SharedState* state) {
    if (state == nullptr || g_presentSlot != nullptr) {
        return false;
    }

    g_state = state;

    LARGE_INTEGER frequency{};
    QueryPerformanceFrequency(&frequency);
    g_qpcFrequency = frequency.QuadPart;

    WNDCLASSEXW windowClass{};
    windowClass.cbSize = sizeof(windowClass);
    windowClass.lpfnWndProc = DefWindowProcW;
    windowClass.hInstance = GetModuleHandleW(nullptr);
    windowClass.lpszClassName = L"ResGuardHookWindow";
    if (RegisterClassExW(&windowClass) == 0 && GetLastError() != ERROR_CLASS_ALREADY_EXISTS) {
        g_state = nullptr;
        return false;
    }

    HWND window = CreateWindowExW(
        0,
        windowClass.lpszClassName,
        L"ResGuard",
        WS_OVERLAPPEDWINDOW,
        0, 0, 1, 1,
        nullptr, nullptr, windowClass.hInstance, nullptr);
    if (window == nullptr) {
        g_state = nullptr;
        return false;
    }

    IDXGISwapChain* swapChain = nullptr;
    bool installed = false;
    if (CreateDummySwapChain(window, &swapChain)) {
        void** vtable = *reinterpret_cast<void***>(swapChain);

        void** presentSlot = &vtable[8];
        DWORD oldProtect = 0;
        if (VirtualProtect(presentSlot, sizeof(void*), PAGE_READWRITE, &oldProtect)) {
            g_originalPresent = reinterpret_cast<PresentFn>(*presentSlot);
            InterlockedExchangePointer(
                reinterpret_cast<void* volatile*>(presentSlot),
                reinterpret_cast<void*>(&PresentDetour));
            DWORD ignored = 0;
            VirtualProtect(presentSlot, sizeof(void*), oldProtect, &ignored);
            g_presentSlot = presentSlot;
            installed = true;
        }

        // Present1 is slot 22 of the IDXGISwapChain1 vtable; flip-model games use it.
        void** present1Slot = &vtable[22];
        if (installed && VirtualProtect(present1Slot, sizeof(void*), PAGE_READWRITE, &oldProtect)) {
            auto candidate = reinterpret_cast<Present1Fn>(*present1Slot);
            if (candidate != nullptr) {
                g_originalPresent1 = candidate;
                InterlockedExchangePointer(
                    reinterpret_cast<void* volatile*>(present1Slot),
                    reinterpret_cast<void*>(&Present1Detour));
                DWORD ignored = 0;
                VirtualProtect(present1Slot, sizeof(void*), oldProtect, &ignored);
                g_present1Slot = present1Slot;
            } else {
                DWORD ignored = 0;
                VirtualProtect(present1Slot, sizeof(void*), oldProtect, &ignored);
            }
        }

        swapChain->Release();
    }

    if (installed) {
        HookLog("InstallPresentHook: DXGI hooked");
        uint32_t diagnostics = 0;
        if (InstallD3D9Hook(window)) {
            diagnostics |= kDiagD3D9;
        }
        if (InstallOpenGlHook()) {
            diagnostics |= kDiagOpenGl;
        }
        if (InstallVulkanHook()) {
            diagnostics |= kDiagVulkan;
        }
        InterlockedExchange(
            reinterpret_cast<volatile LONG*>(&g_state->reserved),
            static_cast<LONG>(diagnostics));
    }

    DestroyWindow(window);

    if (!installed) {
        g_state = nullptr;
    }
    return installed;
}

void UninstallPresentHook() {
    RestoreSlot(g_presentSlot, reinterpret_cast<void*>(g_originalPresent));
    RestoreSlot(g_present1Slot, reinterpret_cast<void*>(g_originalPresent1));
    RestoreInlineHook(g_d3d9Record);
    RestoreInlineHook(g_openglRecord);
    RestoreInlineHook(g_vulkanRecord);

    g_presentSlot = nullptr;
    g_present1Slot = nullptr;
    g_originalPresent = nullptr;
    g_originalPresent1 = nullptr;
    g_originalPresent9 = nullptr;
    g_originalWglSwapBuffers = nullptr;
    g_originalVkQueuePresent = nullptr;
    g_state = nullptr;
}

} // namespace resguard
