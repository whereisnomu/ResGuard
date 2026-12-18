#include "present_hook.h"

#include <windows.h>

#include <d3d11.h>
#include <dxgi1_4.h>

#include <algorithm>
#include <atomic>

namespace resguard {
namespace {

using PresentFn = HRESULT(WINAPI*)(IDXGISwapChain*, UINT, UINT);

PresentFn g_originalPresent = nullptr;
void** g_presentSlot = nullptr;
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
        const double fps = static_cast<double>(frames) * static_cast<double>(g_qpcFrequency) /
            (static_cast<double>(elapsed) * 100.0);
        InterlockedExchange(
            reinterpret_cast<volatile LONG*>(&g_state->measuredFpsX100),
            static_cast<LONG>(fps));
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

HRESULT WINAPI PresentDetour(IDXGISwapChain* swapChain, UINT syncInterval, UINT flags) {
    const uint64_t frameIndex = g_frameCounter.fetch_add(1, std::memory_order_relaxed);

    if (g_state != nullptr) {
        InterlockedExchange64(
            reinterpret_cast<volatile LONG64*>(&g_state->frameCount),
            static_cast<LONG64>(frameIndex));
        InterlockedExchange64(
            reinterpret_cast<volatile LONG64*>(&g_state->lastFrameQpc),
            NowQpc());
        UpdateFps();
        UpdateVram(swapChain, frameIndex);
        PaceFrame();
    }

    return g_originalPresent(swapChain, syncInterval, flags);
}

bool CreateDummySwapChain(HWND window, IDXGISwapChain** swapChain) {
    DXGI_SWAP_CHAIN_DESC description{};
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
        void** slot = &vtable[8];

        DWORD oldProtect = 0;
        if (VirtualProtect(slot, sizeof(void*), PAGE_READWRITE, &oldProtect)) {
            g_originalPresent = reinterpret_cast<PresentFn>(*slot);
            InterlockedExchangePointer(
                reinterpret_cast<void* volatile*>(slot),
                reinterpret_cast<void*>(&PresentDetour));
            DWORD ignored = 0;
            VirtualProtect(slot, sizeof(void*), oldProtect, &ignored);
            g_presentSlot = slot;
            installed = true;
        }
        swapChain->Release();
    }

    DestroyWindow(window);

    if (!installed) {
        g_state = nullptr;
    }
    return installed;
}

void UninstallPresentHook() {
    if (g_presentSlot != nullptr && g_originalPresent != nullptr) {
        DWORD oldProtect = 0;
        if (VirtualProtect(g_presentSlot, sizeof(void*), PAGE_READWRITE, &oldProtect)) {
            *g_presentSlot = reinterpret_cast<void*>(g_originalPresent);
            DWORD ignored = 0;
            VirtualProtect(g_presentSlot, sizeof(void*), oldProtect, &ignored);
        }
    }

    g_presentSlot = nullptr;
    g_originalPresent = nullptr;
    g_state = nullptr;
}

} // namespace resguard
