// Bounded D3D11/D3D9 swapchain exercise used to verify the Present hooks and FPS cap.
#include <windows.h>

#include <d3d11.h>
#include <d3d9.h>
#include <dxgi1_2.h>

#include <cstdio>
#include <cstdlib>
#include <string>

namespace {

HWND CreateHiddenWindow() {
    WNDCLASSEXW windowClass{};
    windowClass.cbSize = sizeof(windowClass);
    windowClass.lpfnWndProc = DefWindowProcW;
    windowClass.hInstance = GetModuleHandleW(nullptr);
    windowClass.lpszClassName = L"ResGuardHookTestWindow";
    RegisterClassExW(&windowClass);

    return CreateWindowExW(
        0, windowClass.lpszClassName, L"ResGuard hook test", WS_OVERLAPPEDWINDOW,
        0, 0, 320, 200, nullptr, nullptr, windowClass.hInstance, nullptr);
}

double SecondsSince(const LARGE_INTEGER& start, const LARGE_INTEGER& frequency) {
    LARGE_INTEGER now{};
    QueryPerformanceCounter(&now);
    return static_cast<double>(now.QuadPart - start.QuadPart) /
        static_cast<double>(frequency.QuadPart);
}

int RunD3D11(HWND window, int seconds) {
    DXGI_SWAP_CHAIN_DESC description{};
    description.BufferCount = 2;
    description.BufferDesc.Format = DXGI_FORMAT_R8G8B8A8_UNORM;
    description.BufferUsage = DXGI_USAGE_RENDER_TARGET_OUTPUT;
    description.OutputWindow = window;
    description.SampleDesc.Count = 1;
    description.Windowed = TRUE;
    description.SwapEffect = DXGI_SWAP_EFFECT_DISCARD;

    ID3D11Device* device = nullptr;
    ID3D11DeviceContext* context = nullptr;
    IDXGISwapChain* swapChain = nullptr;
    D3D_FEATURE_LEVEL featureLevel{};
    HRESULT result = D3D11CreateDeviceAndSwapChain(
        nullptr, D3D_DRIVER_TYPE_HARDWARE, nullptr, 0, nullptr, 0, D3D11_SDK_VERSION,
        &description, &swapChain, &device, &featureLevel, &context);
    if (FAILED(result)) {
        std::printf("d3d11 device failed 0x%08lX\n", result);
        return 1;
    }

    IDXGISwapChain1* swapChain1 = nullptr;
    swapChain->QueryInterface(__uuidof(IDXGISwapChain1), reinterpret_cast<void**>(&swapChain1));

    LARGE_INTEGER frequency{}, start{};
    QueryPerformanceFrequency(&frequency);
    QueryPerformanceCounter(&start);

    unsigned long long frames = 0;
    while (true) {
        const double elapsed = SecondsSince(start, frequency);
        if (elapsed >= seconds) {
            break;
        }

        if (swapChain1 != nullptr && (frames % 2) == 0) {
            DXGI_PRESENT_PARAMETERS parameters{};
            swapChain1->Present1(0, 0, &parameters);
        } else {
            swapChain->Present(0, 0);
        }
        frames++;
    }

    const double total = SecondsSince(start, frequency);
    std::printf("api=d3d11 presents=%llu seconds=%.3f fps=%.1f\n", frames, total, frames / total);

    if (swapChain1 != nullptr) {
        swapChain1->Release();
    }
    swapChain->Release();
    context->Release();
    device->Release();
    return 0;
}

int RunD3D9(HWND window, int seconds, int delaySeconds, const char* reportPath) {
    IDirect3D9* d3d = Direct3DCreate9(D3D_SDK_VERSION);
    if (d3d == nullptr) {
        std::printf("d3d9 creation failed\n");
        return 1;
    }

    D3DPRESENT_PARAMETERS parameters{};
    parameters.Windowed = TRUE;
    parameters.SwapEffect = D3DSWAPEFFECT_DISCARD;
    parameters.hDeviceWindow = window;
    parameters.BackBufferWidth = 320;
    parameters.BackBufferHeight = 200;
    parameters.BackBufferFormat = D3DFMT_X8R8G8B8;
    parameters.PresentationInterval = D3DPRESENT_INTERVAL_IMMEDIATE;

    IDirect3DDevice9* device = nullptr;
    HRESULT result = d3d->CreateDevice(
        D3DADAPTER_DEFAULT, D3DDEVTYPE_HAL, window,
        D3DCREATE_SOFTWARE_VERTEXPROCESSING, &parameters, &device);
    d3d->Release();
    if (FAILED(result) || device == nullptr) {
        std::printf("d3d9 device failed 0x%08lX\n", result);
        return 1;
    }

    void** deviceVtable = *reinterpret_cast<void***>(device);
    std::printf("api=d3d9 vtable=%p present=%p\n", static_cast<void*>(deviceVtable), deviceVtable[17]);

    if (delaySeconds > 0) {
        Sleep(static_cast<DWORD>(delaySeconds) * 1000);
    }

    using Present9Fn = HRESULT(WINAPI*)(IDirect3DDevice9*, const RECT*, const RECT*, HWND, const RGNDATA*);
    LARGE_INTEGER frequency{}, start{};
    QueryPerformanceFrequency(&frequency);
    QueryPerformanceCounter(&start);

    unsigned long long frames = 0;
    while (true) {
        const double elapsed = SecondsSince(start, frequency);
        if (elapsed >= seconds) {
            break;
        }

        device->Clear(0, nullptr, D3DCLEAR_TARGET, D3DCOLOR_XRGB(0, 0, 0), 1.0f, 0);
        device->BeginScene();
        device->EndScene();

        // Reload the vtable entry every frame, like a real render loop, so an
        // installed hook cannot be bypassed by a cached function pointer.
        auto present = reinterpret_cast<Present9Fn>(InterlockedCompareExchangePointer(
            reinterpret_cast<void* volatile*>(&deviceVtable[17]), nullptr, nullptr));
        present(device, nullptr, nullptr, nullptr, nullptr);
        frames++;
    }

    const double total = SecondsSince(start, frequency);
    std::printf("api=d3d9 presents=%llu seconds=%.3f fps=%.1f\n", frames, total, frames / total);
    if (reportPath != nullptr) {
        FILE* report = std::fopen(reportPath, "w");
        if (report != nullptr) {
            std::fprintf(report, "api=d3d9 presents=%llu seconds=%.3f fps=%.1f\n", frames, total, frames / total);
            std::fclose(report);
        }
    }

    device->Release();
    return 0;
}

} // namespace

int main(int argc, char** argv) {
    int seconds = 4;
    int delaySeconds = 0;
    std::string api = "d3d11";
    const char* reportPath = nullptr;
    for (int i = 1; i < argc; i++) {
        std::string argument = argv[i];
        if (argument == "--seconds" && i + 1 < argc) {
            seconds = std::atoi(argv[++i]);
        } else if (argument == "--delay" && i + 1 < argc) {
            delaySeconds = std::atoi(argv[++i]);
        } else if (argument == "--api" && i + 1 < argc) {
            api = argv[++i];
        } else if (argument == "--report" && i + 1 < argc) {
            reportPath = argv[++i];
        }
    }

    HWND window = CreateHiddenWindow();
    if (window == nullptr) {
        std::printf("window failed %lu\n", GetLastError());
        return 1;
    }

    const int result = api == "d3d9"
        ? RunD3D9(window, seconds, delaySeconds, reportPath)
        : RunD3D11(window, seconds);
    DestroyWindow(window);
    return result;
}
