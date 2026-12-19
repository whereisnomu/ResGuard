#include "ipc.h"
#include "overlay.h"
#include "present_hook.h"

#include <windows.h>

#include <atomic>

namespace {
HMODULE g_module = nullptr;
HANDLE g_worker = nullptr;
std::atomic<bool> g_stop{false};
resguard::SharedMemory g_shared;

DWORD WINAPI Worker(LPVOID) {
    if (!g_shared.Create(GetCurrentProcessId())) {
        return 1;
    }

    resguard::SharedState* state = g_shared.Get();
    if (!resguard::InstallPresentHook(state)) {
        InterlockedExchange(
            reinterpret_cast<volatile LONG*>(&state->status),
            static_cast<LONG>(resguard::kStatusHookFailed));
        return 1;
    }

    InterlockedExchange(
        reinterpret_cast<volatile LONG*>(&state->status),
        static_cast<LONG>(resguard::kStatusReady));

    resguard::StartOverlayThread(state);

    while (!g_stop.load(std::memory_order_relaxed)) {
        Sleep(250);
    }

    resguard::StopOverlayThread();
    resguard::UninstallPresentHook();
    g_shared.Close();
    return 0;
}
} // namespace

BOOL APIENTRY DllMain(HMODULE module, DWORD reason, LPVOID reserved) {
    if (reason == DLL_PROCESS_ATTACH) {
        g_module = module;
        DisableThreadLibraryCalls(module);
        g_worker = CreateThread(nullptr, 0, Worker, nullptr, 0, nullptr);
    } else if (reason == DLL_PROCESS_DETACH) {
        // reserved != nullptr means process exit: the OS is tearing everything down.
        if (reserved == nullptr) {
            g_stop.store(true, std::memory_order_relaxed);
            if (g_worker != nullptr) {
                WaitForSingleObject(g_worker, 3000);
                CloseHandle(g_worker);
                g_worker = nullptr;
            }
        }
    }
    return TRUE;
}
