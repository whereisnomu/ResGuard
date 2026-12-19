// In-process GDI overlay: a topmost, click-through, layered window owned by the
// target process. Visibility and content are driven by the shared state.
#include "overlay.h"

#include <windows.h>

#include <atomic>
#include <cstdio>
#include <cstdint>

namespace resguard {
namespace {

constexpr wchar_t kClassName[] = L"ResGuardOverlayWindow";
constexpr int kWidth = 310;
constexpr int kHeight = 84;
constexpr UINT_PTR kTimerId = 1;

std::atomic<bool> g_stop{false};
HANDLE g_thread = nullptr;
HWND g_window = nullptr;
SharedState* g_state = nullptr;
wchar_t g_text[256] = L"ResGuard";
uint32_t g_lastReserved = 0xFFFFFFFF;

void Paint(HWND window) {
    PAINTSTRUCT paint{};
    HDC dc = BeginPaint(window, &paint);
    RECT rect{};
    GetClientRect(window, &rect);

    HBRUSH background = CreateSolidBrush(RGB(16, 16, 16));
    FillRect(dc, &rect, background);
    DeleteObject(background);

    SetBkMode(dc, TRANSPARENT);
    SetTextColor(dc, RGB(240, 240, 240));
    rect.left += 10;
    rect.top += 8;
    DrawTextW(dc, g_text, -1, &rect, DT_LEFT | DT_TOP | DT_NOPREFIX);
    EndPaint(window, &paint);
}

LRESULT CALLBACK OverlayProc(HWND window, UINT message, WPARAM wParam, LPARAM lParam) {
    switch (message) {
    case WM_TIMER: {
        const uint32_t flags = g_state != nullptr
            ? static_cast<uint32_t>(InterlockedCompareExchange(
                reinterpret_cast<volatile LONG*>(&g_state->flags), 0, 0))
            : 0;
        if ((flags & kFlagOverlayEnabled) == 0) {
            ShowWindow(window, SW_HIDE);
            return 0;
        }

        ShowWindow(window, SW_SHOWNOACTIVATE);

        const uint32_t reserved = g_state != nullptr
            ? static_cast<uint32_t>(InterlockedCompareExchange(
                reinterpret_cast<volatile LONG*>(&g_state->reserved), 0, 0))
            : 0;
        if (reserved != g_lastReserved) {
            g_lastReserved = reserved;

            const BYTE opacity = static_cast<BYTE>((reserved >> 8) & 0xFF);
            SetLayeredWindowAttributes(window, 0, opacity == 0 ? 225 : opacity, LWA_ALPHA);

            const uint32_t corner = (reserved >> 16) & 0x3;
            RECT workArea{};
            SystemParametersInfoW(SPI_GETWORKAREA, 0, &workArea, 0);
            const int x = (corner & 1) != 0 ? workArea.left + 16 : workArea.right - kWidth - 16;
            const int y = (corner & 2) != 0 ? workArea.bottom - kHeight - 16 : workArea.top + 16;
            SetWindowPos(window, HWND_TOPMOST, x, y, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);
        }
        const uint32_t fpsX100 = g_state != nullptr
            ? static_cast<uint32_t>(InterlockedCompareExchange(
                reinterpret_cast<volatile LONG*>(&g_state->measuredFpsX100), 0, 0))
            : 0;
        const uint32_t target = g_state != nullptr
            ? static_cast<uint32_t>(InterlockedCompareExchange(
                reinterpret_cast<volatile LONG*>(&g_state->targetFps), 0, 0))
            : 0;
        const uint64_t vramUsed = g_state != nullptr ? g_state->vramUsedBytes : 0;
        const uint64_t vramBudget = g_state != nullptr ? g_state->vramBudgetBytes : 0;
        const double fps = fpsX100 / 100.0;
        const double frameMs = fps > 0 ? 1000.0 / fps : 0;

        if (vramBudget > 0) {
            swprintf_s(
                g_text,
                L"ResGuard  FPS %.1f / %u\nframe %.1f ms\nVRAM %llu / %llu MB",
                fps, target, frameMs,
                static_cast<unsigned long long>(vramUsed >> 20),
                static_cast<unsigned long long>(vramBudget >> 20));
        } else if (target > 0) {
            swprintf_s(g_text, L"ResGuard  FPS %.1f / %u\nframe %.1f ms", fps, target, frameMs);
        } else {
            swprintf_s(g_text, L"ResGuard  FPS %.1f (no cap)\nframe %.1f ms", fps, frameMs);
        }

        // The title is not visible, but it lets tests and diagnostics read the state.
        SetWindowTextW(window, g_text);
        InvalidateRect(window, nullptr, TRUE);
        return 0;
    }
    case WM_PAINT:
        Paint(window);
        return 0;
    case WM_DESTROY:
        PostQuitMessage(0);
        return 0;
    default:
        return DefWindowProcW(window, message, wParam, lParam);
    }
}

DWORD WINAPI OverlayThread(LPVOID) {
    WNDCLASSEXW windowClass{};
    windowClass.cbSize = sizeof(windowClass);
    windowClass.lpfnWndProc = OverlayProc;
    windowClass.hInstance = GetModuleHandleW(nullptr);
    windowClass.lpszClassName = kClassName;
    RegisterClassExW(&windowClass);

    g_window = CreateWindowExW(
        WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST,
        kClassName,
        L"ResGuard Overlay",
        WS_POPUP,
        0, 0, kWidth, kHeight,
        nullptr, nullptr, windowClass.hInstance, nullptr);
    if (g_window == nullptr) {
        return 1;
    }

    SetLayeredWindowAttributes(g_window, 0, 225, LWA_ALPHA);
    RECT workArea{};
    SystemParametersInfoW(SPI_GETWORKAREA, 0, &workArea, 0);
    SetWindowPos(
        g_window, HWND_TOPMOST,
        workArea.right - kWidth - 16, workArea.top + 16,
        0, 0, SWP_NOSIZE | SWP_NOACTIVATE);
    SetTimer(g_window, kTimerId, 500, nullptr);

    MSG message{};
    while (!g_stop.load() && GetMessageW(&message, nullptr, 0, 0) > 0) {
        TranslateMessage(&message);
        DispatchMessageW(&message);
    }

    KillTimer(g_window, kTimerId);
    DestroyWindow(g_window);
    g_window = nullptr;
    UnregisterClassW(kClassName, windowClass.hInstance);
    return 0;
}

} // namespace

void StartOverlayThread(SharedState* state) {
    g_state = state;
    g_stop.store(false);
    if (g_thread == nullptr) {
        g_thread = CreateThread(nullptr, 0, OverlayThread, nullptr, 0, nullptr);
    }
}

void StopOverlayThread() {
    g_stop.store(true);
    if (g_window != nullptr) {
        PostMessageW(g_window, WM_CLOSE, 0, 0);
    }

    if (g_thread != nullptr) {
        WaitForSingleObject(g_thread, 3000);
        CloseHandle(g_thread);
        g_thread = nullptr;
    }
}

} // namespace resguard
