// Bounded D3D11 swapchain exercise used to verify the Present/Present1 hook and FPS cap.
#include <windows.h>

#include <d3d11.h>
#include <dxgi1_2.h>

#include <cstdio>
#include <cstdlib>
#include <string>

int main(int argc, char** argv) {
    int seconds = 4;
    for (int i = 1; i < argc; i++) {
        if (std::string(argv[i]) == "--seconds" && i + 1 < argc) {
            seconds = std::atoi(argv[++i]);
        }
    }

    WNDCLASSEXW windowClass{};
    windowClass.cbSize = sizeof(windowClass);
    windowClass.lpfnWndProc = DefWindowProcW;
    windowClass.hInstance = GetModuleHandleW(nullptr);
    windowClass.lpszClassName = L"ResGuardHookTestWindow";
    RegisterClassExW(&windowClass);

    HWND window = CreateWindowExW(
        0, windowClass.lpszClassName, L"ResGuard hook test", WS_OVERLAPPEDWINDOW,
        0, 0, 320, 200, nullptr, nullptr, windowClass.hInstance, nullptr);
    if (window == nullptr) {
        std::printf("window failed %lu\n", GetLastError());
        return 1;
    }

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
        std::printf("device failed 0x%08lX\n", result);
        return 1;
    }

    IDXGISwapChain1* swapChain1 = nullptr;
    swapChain->QueryInterface(
        __uuidof(IDXGISwapChain1), reinterpret_cast<void**>(&swapChain1));

    LARGE_INTEGER frequency{}, start{}, now{};
    QueryPerformanceFrequency(&frequency);
    QueryPerformanceCounter(&start);

    unsigned long long frames = 0;
    while (true) {
        QueryPerformanceCounter(&now);
        const double elapsed = static_cast<double>(now.QuadPart - start.QuadPart) /
            static_cast<double>(frequency.QuadPart);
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

    QueryPerformanceCounter(&now);
    const double total = static_cast<double>(now.QuadPart - start.QuadPart) /
        static_cast<double>(frequency.QuadPart);
    std::printf("presents=%llu seconds=%.3f fps=%.1f\n", frames, total, frames / total);

    if (swapChain1 != nullptr) {
        swapChain1->Release();
    }
    swapChain->Release();
    context->Release();
    device->Release();
    DestroyWindow(window);
    return 0;
}
